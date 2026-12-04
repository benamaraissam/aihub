using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using McpStore.Application.Options;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace McpStore.Api.DevIdp;

/// <summary>
/// Built-in development OAuth 2.0 / OpenID Connect authorization server. NOT for production: it lets the SPA, the
/// API and MCP clients exercise exactly the same code paths as with Duende IdentityServer, Entra ID or Keycloak.
/// Implements discovery, JWKS, Authorization Code + PKCE (S256), refresh tokens, userinfo, Dynamic Client
/// Registration (RFC 7591) and RP-initiated logout.
/// </summary>
public sealed class DevIdentityProvider
{
    public const string DefaultClientId = "mcp-store-web";

    private readonly RSA _rsa;
    private readonly RsaSecurityKey _key;
    private readonly IOptions<StoreOptions> _store;
    private readonly IOptions<AuthOptions> _auth;
    private readonly DevIdpOptions _options;
    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, AuthorizationCode> _codes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, RefreshGrant> _refreshTokens = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, RegisteredClient> _clients = new(StringComparer.Ordinal);

    public DevIdentityProvider(IOptions<StoreOptions> store, IOptions<AuthOptions> auth, IOptions<DevIdpOptions> options, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(options);
        _store = store;
        _auth = auth;
        _options = options.Value;
        _clock = clock;
        _rsa = LoadOrCreateKey(store.Value, _options);
        var thumbprint = SHA256.HashData(_rsa.ExportRSAPublicKey());
        _key = new RsaSecurityKey(_rsa) { KeyId = Convert.ToHexStringLower(thumbprint)[..16] };
        Users = _options.Users.Count > 0 ? _options.Users.ToList() : DevIdpOptions.DefaultUsers();
    }

    public IReadOnlyList<DevIdpUser> Users { get; }

    public string Issuer => $"{_store.Value.PublicBase}/dev-idp";

    /// <summary>Audience of issued access tokens (the dev provider's <c>Audience</c>, default <c>mcp-store-api</c>).</summary>
    private string DefaultAudience =>
        _auth.Value.ResolveProviders(_store.Value).FirstOrDefault(p => p.IsDev)?.Audience ?? AuthOptions.DevAudience;

    /// <summary>Verification key used by the API's JwtBearer handler in dev mode (no HTTP round trip).</summary>
    public SecurityKey SigningKey => _key;

    public JsonObject DiscoveryDocument()
    {
        var iss = Issuer;
        return new JsonObject
        {
            ["issuer"] = iss,
            ["authorization_endpoint"] = $"{iss}/authorize",
            ["token_endpoint"] = $"{iss}/token",
            ["userinfo_endpoint"] = $"{iss}/userinfo",
            ["jwks_uri"] = $"{iss}/jwks",
            ["registration_endpoint"] = $"{iss}/register",
            ["end_session_endpoint"] = $"{iss}/end_session",
            ["scopes_supported"] = new JsonArray("openid", "profile", "email", "offline_access", AuthOptions.DevAudience),
            ["response_types_supported"] = new JsonArray("code"),
            ["response_modes_supported"] = new JsonArray("query"),
            ["grant_types_supported"] = new JsonArray("authorization_code", "refresh_token"),
            ["subject_types_supported"] = new JsonArray("public"),
            ["id_token_signing_alg_values_supported"] = new JsonArray("RS256"),
            ["token_endpoint_auth_methods_supported"] = new JsonArray("none", "client_secret_post"),
            ["code_challenge_methods_supported"] = new JsonArray("S256"),
            ["claims_supported"] = new JsonArray("sub", "name", "email", "preferred_username", "roles"),
        };
    }

    public JsonObject Jwks()
    {
        var p = _rsa.ExportParameters(includePrivateParameters: false);
        return new JsonObject
        {
            ["keys"] = new JsonArray(new JsonObject
            {
                ["kty"] = "RSA",
                ["use"] = "sig",
                ["alg"] = "RS256",
                ["kid"] = _key.KeyId,
                ["n"] = Base64UrlEncoder.Encode(p.Modulus),
                ["e"] = Base64UrlEncoder.Encode(p.Exponent),
            }),
        };
    }

    public DevIdpUser? FindUser(string username) =>
        Users.FirstOrDefault(u => string.Equals(u.Username, username.Trim(), StringComparison.OrdinalIgnoreCase));

    public DevIdpUser? FindBySubject(string subject) =>
        Users.FirstOrDefault(u => string.Equals(u.Subject, subject, StringComparison.Ordinal));

    /// <summary>Validates an <c>/authorize</c> request. Returns an error description or <c>null</c>.</summary>
    public string? ValidateAuthorizeRequest(IReadOnlyDictionary<string, string> p)
    {
        ArgumentNullException.ThrowIfNull(p);
        if (p.GetValueOrDefault("response_type") != "code")
        {
            return "unsupported_response_type";
        }

        if (string.IsNullOrEmpty(p.GetValueOrDefault("client_id")))
        {
            return "missing client_id";
        }

        var redirect = p.GetValueOrDefault("redirect_uri");
        if (string.IsNullOrEmpty(redirect) || !IsRedirectAllowed(p["client_id"], redirect))
        {
            return "redirect_uri is not allowed for this client";
        }

        if (string.IsNullOrEmpty(p.GetValueOrDefault("code_challenge")) || (p.GetValueOrDefault("code_challenge_method") ?? "S256") != "S256")
        {
            return "PKCE with S256 is required";
        }

        return null;
    }

    public string CreateAuthorizationCode(IReadOnlyDictionary<string, string> p, DevIdpUser user)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(user);
        var code = RandomToken();
        _codes[code] = new AuthorizationCode(
            p["client_id"], p["redirect_uri"], user.Username, p.GetValueOrDefault("scope") ?? "openid",
            p.GetValueOrDefault("nonce"), p["code_challenge"], _clock.GetUtcNow().AddMinutes(5));
        return code;
    }

    /// <summary>Token endpoint logic. Returns (response, error, errorDescription).</summary>
    public (JsonObject? Tokens, string? Error, string? Description) ExchangeToken(IReadOnlyDictionary<string, string> form)
    {
        ArgumentNullException.ThrowIfNull(form);
        var now = _clock.GetUtcNow();
        switch (form.GetValueOrDefault("grant_type"))
        {
            case "authorization_code":
                if (!_codes.TryRemove(form.GetValueOrDefault("code") ?? string.Empty, out var code) || code.Expires < now)
                {
                    return (null, "invalid_grant", "Authorization code is invalid or expired");
                }

                if (form.GetValueOrDefault("redirect_uri") != code.RedirectUri)
                {
                    return (null, "invalid_grant", "redirect_uri mismatch");
                }

                if (form.TryGetValue("client_id", out var clientId) && !string.IsNullOrEmpty(clientId) && clientId != code.ClientId)
                {
                    return (null, "invalid_client", "client_id mismatch");
                }

                var verifier = form.GetValueOrDefault("code_verifier") ?? string.Empty;
                var challenge = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
                if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(challenge), Encoding.ASCII.GetBytes(code.CodeChallenge)))
                {
                    return (null, "invalid_grant", "PKCE verification failed");
                }

                return (IssueTokens(code.Username, code.ClientId, code.Scope, code.Nonce), null, null);

            case "refresh_token":
                if (!_refreshTokens.TryRemove(form.GetValueOrDefault("refresh_token") ?? string.Empty, out var grant) || grant.Expires < now)
                {
                    return (null, "invalid_grant", "Refresh token is invalid or expired");
                }

                var scope = form.GetValueOrDefault("scope");
                return (IssueTokens(grant.Username, grant.ClientId, string.IsNullOrEmpty(scope) ? grant.Scope : scope, null), null, null);

            case "urn:ietf:params:oauth:grant-type:jwt-bearer":
                return OnBehalfOf(form);

            default:
                return (null, "unsupported_grant_type", $"Unsupported grant_type '{form.GetValueOrDefault("grant_type")}'");
        }
    }

    /// <summary>
    /// On-Behalf-Of like Entra ID: a valid access token of this provider (the assertion) is exchanged for a token whose
    /// audience is the API of <c>scope</c> (<c>api://app/.default</c> → <c>api://app</c>), for the same user.
    /// </summary>
    private (JsonObject? Tokens, string? Error, string? Description) OnBehalfOf(IReadOnlyDictionary<string, string> form)
    {
        if (form.GetValueOrDefault("requested_token_use") != "on_behalf_of")
        {
            return (null, "invalid_request", "requested_token_use must be on_behalf_of");
        }

        var result = new Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler().ValidateTokenAsync(form.GetValueOrDefault("assertion") ?? string.Empty, new TokenValidationParameters
        {
            ValidIssuer = Issuer,
            ValidateAudience = false,
            IssuerSigningKey = _key,
        }).GetAwaiter().GetResult();
        if (!result.IsValid || !result.Claims.TryGetValue("sub", out var sub) || sub?.ToString() is not { } subject || FindBySubject(subject) is not { } user)
        {
            return (null, "invalid_grant", "The assertion is not a valid access token of this provider");
        }

        var scope = form.GetValueOrDefault("scope") ?? string.Empty;
        var first = scope.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        var slash = first.LastIndexOf('/');
        var audience = slash > first.IndexOf("://", StringComparison.Ordinal) + 2 ? first[..slash] : first;
        if (audience.Length == 0)
        {
            return (null, "invalid_scope", "A scope is required");
        }

        var clientId = form.GetValueOrDefault("client_id") ?? DefaultClientId;
        var lifetime = TimeSpan.FromSeconds(_options.AccessTokenLifetimeSeconds);
        var tokens = new JsonObject
        {
            ["access_token"] = CreateAccessToken(user, clientId, scope, new Dictionary<string, object> { ["aud"] = audience, ["azp"] = clientId }),
            ["token_type"] = "Bearer",
            ["expires_in"] = (int)lifetime.TotalSeconds,
            ["scope"] = scope,
        };
        if (scope.Split(' ').Contains("offline_access"))
        {
            // Like Entra ID: a refresh token of the middle tier for the user.
            var refresh = RandomToken();
            _refreshTokens[refresh] = new RefreshGrant(clientId, user.Username, scope, _clock.GetUtcNow().AddDays(_options.RefreshTokenLifetimeDays));
            tokens["refresh_token"] = refresh;
        }

        return (tokens, null, null);
    }

    public JsonObject IssueTokens(string username, string clientId, string scope, string? nonce)
    {
        var user = FindUser(username) ?? throw new InvalidOperationException($"Unknown dev user {username}");
        var scopes = scope.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var lifetime = TimeSpan.FromSeconds(_options.AccessTokenLifetimeSeconds);
        var result = new JsonObject
        {
            ["access_token"] = CreateAccessToken(user, clientId, scope),
            ["token_type"] = "Bearer",
            ["expires_in"] = (int)lifetime.TotalSeconds,
            ["scope"] = scope,
        };
        if (scopes.Contains("openid"))
        {
            var claims = UserClaims(user);
            if (!string.IsNullOrEmpty(nonce))
            {
                claims["nonce"] = nonce;
            }

            result["id_token"] = Sign(claims, clientId, lifetime);
        }

        if (scopes.Contains("offline_access"))
        {
            var refresh = RandomToken();
            _refreshTokens[refresh] = new RefreshGrant(clientId, user.Username, scope, _clock.GetUtcNow().AddDays(_options.RefreshTokenLifetimeDays));
            result["refresh_token"] = refresh;
        }

        return result;
    }

    /// <summary>Signs an access token for a dev user. <paramref name="overrides"/> lets tests forge variants.</summary>
    public string CreateAccessToken(DevIdpUser user, string clientId, string scope, IDictionary<string, object>? overrides = null, TimeSpan? lifetime = null)
    {
        ArgumentNullException.ThrowIfNull(user);
        var claims = UserClaims(user);
        claims["client_id"] = clientId;
        claims["scope"] = scope;
        claims["jti"] = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
        foreach (var (key, value) in overrides ?? new Dictionary<string, object>())
        {
            claims[key] = value;
        }

        var audience = claims.Remove("aud", out var aud) ? aud.ToString() : DefaultAudience;
        return Sign(claims, audience, lifetime ?? TimeSpan.FromSeconds(_options.AccessTokenLifetimeSeconds));
    }

    public JsonObject? UserInfo(string subject)
    {
        var user = FindBySubject(subject);
        return user is null
            ? null
            : new JsonObject
            {
                ["sub"] = user.Subject,
                ["name"] = user.Name,
                ["preferred_username"] = user.Username,
                ["email"] = user.Email,
                ["roles"] = new JsonArray(user.Roles.Select(r => (JsonNode)r).ToArray()),
            };
    }

    /// <summary>Dynamic Client Registration (RFC 7591), public clients only.</summary>
    public JsonObject RegisterClient(JsonObject request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var clientId = $"dyn-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6))}";
        var redirectUris = request["redirect_uris"] is JsonArray uris
            ? uris.Select(u => u?.GetValue<string>() ?? string.Empty).Where(u => u.Length > 0).ToList()
            : [];
        _clients[clientId] = new RegisteredClient(clientId, redirectUris);
        return new JsonObject
        {
            ["client_id"] = clientId,
            ["client_id_issued_at"] = _clock.GetUtcNow().ToUnixTimeSeconds(),
            ["client_name"] = request["client_name"]?.GetValue<string>() ?? clientId,
            ["redirect_uris"] = new JsonArray(redirectUris.Select(u => (JsonNode)u).ToArray()),
            ["grant_types"] = request["grant_types"]?.DeepClone() ?? new JsonArray("authorization_code", "refresh_token"),
            ["response_types"] = new JsonArray("code"),
            ["token_endpoint_auth_method"] = "none",
            ["scope"] = request["scope"]?.GetValue<string>() ?? $"openid profile {AuthOptions.DevAudience} offline_access",
        };
    }

    public bool IsRedirectAllowed(string clientId, string redirectUri)
    {
        if (_clients.TryGetValue(clientId, out var client))
        {
            return client.RedirectUris.Contains(redirectUri, StringComparer.Ordinal);
        }

        if (!Uri.TryCreate(redirectUri, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return uri.IsLoopback
            || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
            || redirectUri.StartsWith(_store.Value.FrontendBase, StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Scheme, "vscode", StringComparison.OrdinalIgnoreCase);
    }

    private Dictionary<string, object> UserClaims(DevIdpUser user) => new(StringComparer.Ordinal)
    {
        ["sub"] = user.Subject,
        ["preferred_username"] = user.Username,
        ["name"] = user.Name,
        ["email"] = user.Email,
        ["roles"] = user.Roles.ToArray(),
    };

    private string Sign(Dictionary<string, object> claims, string? audience, TimeSpan lifetime)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var expires = now.Add(lifetime);
        var notBefore = lifetime < TimeSpan.Zero ? expires.AddMinutes(-5) : now;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audience,
            Claims = claims,
            IssuedAt = notBefore,
            NotBefore = notBefore,
            Expires = expires,
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256),
        };
        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(descriptor);
    }

    private static string RandomToken() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    private static RSA LoadOrCreateKey(StoreOptions store, DevIdpOptions options)
    {
        var rsa = RSA.Create();
        if (!string.IsNullOrWhiteSpace(options.SigningKeyPem))
        {
            rsa.ImportFromPem(options.SigningKeyPem);
            return rsa;
        }

        // Persist the generated key so tokens survive restarts / hot reloads.
        Directory.CreateDirectory(store.DataDirectory);
        var path = Path.Combine(store.DataDirectory, "dev-idp-key.pem");
        if (File.Exists(path))
        {
            rsa.ImportFromPem(File.ReadAllText(path));
        }
        else
        {
            rsa.KeySize = 2048;
            File.WriteAllText(path, rsa.ExportPkcs8PrivateKeyPem());
        }

        return rsa;
    }

    private sealed record AuthorizationCode(string ClientId, string RedirectUri, string Username, string Scope, string? Nonce, string CodeChallenge, DateTimeOffset Expires);

    private sealed record RefreshGrant(string ClientId, string Username, string Scope, DateTimeOffset Expires);

    private sealed record RegisteredClient(string ClientId, IReadOnlyList<string> RedirectUris);
}
