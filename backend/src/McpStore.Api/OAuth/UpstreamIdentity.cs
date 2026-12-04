using System.Net;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Nodes;
using McpStore.Api.Authentication;
using McpStore.Api.DevIdp;
using McpStore.Application.Abstractions;
using McpStore.Application.Auth;
using McpStore.Application.Exceptions;
using McpStore.Application.Options;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace McpStore.Api.OAuth;

/// <summary>
/// The store as the OAuth client of the sign-in providers: Authorization Code + PKCE with the provider's
/// <c>ClientId</c> (and <c>ClientSecret</c> when configured), <c>openid offline_access</c> so that an ID token and a
/// refresh token come back, ID token validation by <see cref="ProviderTokenValidator"/> (signature, issuer, audience,
/// lifetime) plus the nonce. The development provider is called in-process.
/// </summary>
internal sealed partial class UpstreamIdentity(
    AuthProviderRegistry registry,
    IOidcMetadataProvider metadata,
    ProviderTokenValidator validator,
    IHttpClientFactory httpFactory,
    IOptions<AuthOptions> auth,
    IServiceProvider services,
    ILogger<UpstreamIdentity> logger) : IUpstreamIdentity
{
    public IReadOnlyList<UpstreamProvider> Providers => registry.All.Select(p => new UpstreamProvider(p.Name, p.DisplayName)).ToList();

    public async Task<Uri> AuthorizeUrlAsync(string provider, UpstreamAuthorizeParameters parameters, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var p = Find(provider);
        var endpoint = p.IsDev
            ? $"{services.GetRequiredService<DevIdentityProvider>().Issuer}/authorize"
            : await EndpointAsync(p, "authorization_endpoint", cancellationToken);
        var query = new Dictionary<string, string>
        {
            ["response_type"] = "code",
            ["client_id"] = p.ClientId,
            ["redirect_uri"] = parameters.RedirectUri,
            ["scope"] = Scopes(p),
            ["state"] = parameters.State,
            ["nonce"] = parameters.Nonce,
            ["code_challenge"] = parameters.CodeChallenge,
            ["code_challenge_method"] = "S256",
            ["response_mode"] = "query",
        };
        var separator = endpoint.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        return new Uri(endpoint + separator + string.Join('&', query.Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value)}")));
    }

    public async Task<UpstreamSignIn> RedeemCodeAsync(string provider, UpstreamCodeRedemption redemption, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(redemption);
        var p = Find(provider);
        var tokens = await RequestTokensAsync(p, new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = redemption.Code,
            ["redirect_uri"] = redemption.RedirectUri,
            ["code_verifier"] = redemption.CodeVerifier,
        }, cancellationToken);
        var idToken = Text(tokens, "id_token") ?? throw new UpstreamRejectedException($"{p.DisplayName} returned no ID token (is 'openid' allowed for this client?)");
        return new UpstreamSignIn(await PrincipalAsync(p, idToken, redemption.Nonce, cancellationToken), Text(tokens, "refresh_token"));
    }

    public async Task<UpstreamSignIn> RefreshAsync(string provider, string refreshToken, CancellationToken cancellationToken)
    {
        var p = Find(provider);
        var tokens = await RequestTokensAsync(p, new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["scope"] = Scopes(p),
        }, cancellationToken);
        var principal = Text(tokens, "id_token") is { } idToken ? await PrincipalAsync(p, idToken, expectedNonce: null, cancellationToken) : null;
        return new UpstreamSignIn(principal, Text(tokens, "refresh_token") ?? refreshToken);
    }

    public async Task<UpstreamDelegation> OnBehalfOfAsync(string provider, string refreshToken, string scope, CancellationToken cancellationToken)
    {
        var p = Find(provider);
        var assertion = await RenewAsync(p, new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["scope"] = AssertionScope(p),
        }, cancellationToken);
        var userToken = Text(assertion, "access_token") ?? throw new UpstreamException($"{p.DisplayName} returned no access token for the store API");
        var delegated = await RequestTokensAsync(p, new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
            ["assertion"] = userToken,
            ["requested_token_use"] = "on_behalf_of",
            ["scope"] = scope,
        }, cancellationToken);
        return new UpstreamDelegation(
            Text(delegated, "access_token") ?? throw new UpstreamException($"{p.DisplayName} returned no On-Behalf-Of token"),
            ExpiresIn(delegated),
            Text(assertion, "refresh_token") ?? refreshToken);
    }

    public async Task<UpstreamSubjectToken> SubjectTokenAsync(string provider, string refreshToken, CancellationToken cancellationToken)
    {
        var p = Find(provider);
        var tokens = await RenewAsync(p, new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["scope"] = Scopes(p),
        }, cancellationToken);
        return new UpstreamSubjectToken(
            Text(tokens, "access_token") ?? throw new UpstreamException($"{p.DisplayName} returned no access token"),
            Text(tokens, "id_token"),
            Text(tokens, "refresh_token") ?? refreshToken);
    }

    public async Task<UpstreamOnBehalfOf?> OnBehalfOfCallerAsync(string provider, string accessToken, string scope, CancellationToken cancellationToken)
    {
        var p = Find(provider);
        if (!CanDelegate(p) || !IssuedFor(p, accessToken))
        {
            return null;
        }

        var delegated = await RequestTokensAsync(p, new Dictionary<string, string>
        {
            ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
            ["assertion"] = accessToken,
            ["requested_token_use"] = "on_behalf_of",
            ["scope"] = scope,
        }, cancellationToken);
        return new UpstreamOnBehalfOf(
            Text(delegated, "access_token") ?? throw new UpstreamException($"{p.DisplayName} returned no On-Behalf-Of token"),
            ExpiresIn(delegated));
    }

    public async Task<string?> WebSignInRefreshTokenAsync(string provider, string accessToken, CancellationToken cancellationToken)
    {
        var p = Find(provider);
        if (!CanDelegate(p) || !IssuedFor(p, accessToken))
        {
            return null;
        }

        // A token of the backend app itself (by client id, as Entra ID requires for an app's own API), else Microsoft
        // Graph: either way the response carries the backend app's refresh token for the user.
        string? refused = null;
        foreach (var scope in new[] { $"{p.ClientId}/.default offline_access", "https://graph.microsoft.com/User.Read offline_access" })
        {
            try
            {
                var tokens = await RequestTokensAsync(p, new Dictionary<string, string>
                {
                    ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                    ["assertion"] = accessToken,
                    ["requested_token_use"] = "on_behalf_of",
                    ["scope"] = scope,
                }, cancellationToken);
                if (Text(tokens, "refresh_token") is { } refresh)
                {
                    return refresh;
                }
            }
            catch (UpstreamRejectedException ex)
            {
                refused = ex.Message;
            }
            catch (UpstreamException ex) when (ex.Rejected)
            {
                refused = ex.Message;
            }
        }

        throw new UpstreamRejectedException(refused ?? $"{p.DisplayName} returned no refresh token");
    }

    public bool IsProviderIssuer(string? issuer) => registry.ForIssuer(issuer?.TrimEnd('/')) is not null || registry.ForIssuer(issuer) is not null;

    public string? AppClientId => AppProvider()?.ClientId;

    public async Task<UpstreamAppToken> AppTokenAsync(string scope, CancellationToken cancellationToken)
    {
        var p = AppProvider() ?? throw new UpstreamException("No sign-in provider has a ClientSecret: enter the client id and secret of a service account");
        JsonObject tokens;
        try
        {
            tokens = await RequestTokensAsync(p, new Dictionary<string, string> { ["grant_type"] = "client_credentials", ["scope"] = scope }, cancellationToken);
        }
        catch (UpstreamRejectedException ex)
        {
            throw new UpstreamException(ex.Message);
        }

        return new UpstreamAppToken(Text(tokens, "access_token") ?? throw new UpstreamException($"{p.DisplayName} returned no access token"), ExpiresIn(tokens));
    }

    /// <summary>The store's own application: the first enabled provider (button order) with a client secret.</summary>
    private AuthProvider? AppProvider() => registry.All.FirstOrDefault(p => !p.IsDev && auth.Value.ClientSecretFor(p.Name) is not null);

    private static int? ExpiresIn(JsonObject tokens) =>
        tokens["expires_in"] is JsonValue v && (v.TryGetValue<int>(out var n) || (v.TryGetValue<string>(out var t) && int.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, out n))) ? n : null;

    /// <summary>
    /// The store API scopes of the provider (its <c>Scopes</c> without the OpenID ones), whose access tokens are addressed
    /// to the store's app: the On-Behalf-Of assertion. Falls back to <c>{ClientId}/.default</c>.
    /// </summary>
    /// <summary>A refresh of a stored sign-in: any refusal means the user must sign in again.</summary>
    private async Task<JsonObject> RenewAsync(AuthProvider provider, Dictionary<string, string> form, CancellationToken cancellationToken)
    {
        try
        {
            return await RequestTokensAsync(provider, form, cancellationToken);
        }
        catch (UpstreamRejectedException ex)
        {
            throw new UpstreamSignInException(ex.Message);
        }
        catch (UpstreamException ex) when (ex.Rejected)
        {
            throw new UpstreamSignInException(ex.Message);
        }
    }

    /// <summary>On-Behalf-Of needs Entra ID and the backend app's secret (the dev provider imitates it).</summary>
    private bool CanDelegate(AuthProvider provider) =>
        provider.IsDev || (provider.Type == AuthProviderType.AzureAd && auth.Value.ClientSecretFor(provider.Name) is not null);

    /// <summary>Whether an access token was issued for the store's backend app (the On-Behalf-Of assertion).</summary>
    private static bool IssuedFor(AuthProvider provider, string accessToken)
    {
        try
        {
            var audiences = new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(accessToken).Audiences;
            return audiences.Any(a => a == provider.ClientId || (provider.Audience is { } audience && a == audience));
        }
        catch (ArgumentException)
        {
            return false; // opaque or malformed: not a token we can exchange
        }
    }

    private static string AssertionScope(AuthProvider provider)
    {
        string[] oidc = ["openid", "profile", "email", "offline_access", "address", "phone"];
        var api = provider.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(s => !oidc.Contains(s, StringComparer.Ordinal)).ToList();
        return string.Join(' ', (api.Count > 0 ? api : [$"{provider.ClientId}/.default"]).Append("offline_access"));
    }

    /// <summary>The provider's scopes plus <c>openid</c> (ID token) and <c>offline_access</c> (refresh token).</summary>
    private static string Scopes(AuthProvider provider) =>
        string.Join(' ', provider.Scopes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Concat(["openid", "offline_access"]).Distinct(StringComparer.Ordinal));

    private AuthProvider Find(string name) =>
        registry.Find(name) ?? throw new UpstreamRejectedException($"Sign-in provider '{name}' is not enabled");

    private async Task<string> EndpointAsync(AuthProvider provider, string name, CancellationToken cancellationToken)
    {
        try
        {
            var document = await metadata.GetAsync(provider, cancellationToken);
            return document[name]?.GetValue<string>() ?? throw new UpstreamException($"{provider.DisplayName} publishes no {name}");
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException)
        {
            throw new UpstreamException($"{provider.DisplayName} discovery document could not be loaded");
        }
    }

    private async Task<JsonObject> RequestTokensAsync(AuthProvider provider, Dictionary<string, string> form, CancellationToken cancellationToken)
    {
        form["client_id"] = provider.ClientId;
        if (provider.IsDev)
        {
            var (tokens, error, description) = services.GetRequiredService<DevIdentityProvider>().ExchangeToken(form);
            return tokens ?? throw Refused(provider, error, description);
        }

        if (auth.Value.ClientSecretFor(provider.Name) is { } secret)
        {
            form["client_secret"] = secret; // client_secret_post: accepted by Entra ID, Duende and Keycloak alike
        }

        var endpoint = await EndpointAsync(provider, "token_endpoint", cancellationToken);
        HttpResponseMessage response;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, endpoint) { Content = new FormUrlEncodedContent(form) };
            request.Headers.Accept.ParseAdd("application/json");
            response = await httpFactory.CreateClient("oidc").SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            LogTokenEndpointUnreachable(logger, provider.Name, ex.GetType().Name);
            throw new UpstreamException($"{provider.DisplayName} could not be reached");
        }

        using (response)
        {
            JsonObject? json = null;
            try
            {
                json = JsonNode.Parse(await response.Content.ReadAsStringAsync(cancellationToken)) as JsonObject;
            }
            catch (JsonException)
            {
                // reported below
            }

            if (response.IsSuccessStatusCode && json is not null)
            {
                return json;
            }

            if (response.StatusCode >= HttpStatusCode.InternalServerError || json is null)
            {
                throw new UpstreamException($"{provider.DisplayName} token endpoint failed ({(int)response.StatusCode})");
            }

            throw Refused(provider, Text(json, "error"), Text(json, "error_description"));
        }
    }

    /// <summary>
    /// <c>invalid_grant</c> means the user's sign-in is over (disabled account, revoked consent, expired token);
    /// anything else is a configuration problem of the store (secret, redirect URI…) and must not sign users out.
    /// </summary>
    private Exception Refused(AuthProvider provider, string? error, string? description)
    {
        var detail = string.IsNullOrEmpty(description) ? null : FirstLine(description);
        LogTokenRequestRefused(logger, provider.Name, error ?? "unknown", detail ?? "no description");
        var message = $"{provider.DisplayName}: {error ?? "error"}{(detail is null ? string.Empty : " - " + detail)}";
        return error == "invalid_grant" ? new UpstreamRejectedException(message) : new UpstreamException(message, rejected: true);
    }

    private async Task<IdentityPrincipal> PrincipalAsync(AuthProvider provider, string idToken, string? expectedNonce, CancellationToken cancellationToken)
    {
        ClaimsIdentity identity;
        try
        {
            identity = await validator.ValidateAsync(provider, idToken, cancellationToken);
        }
        catch (Exception ex) when (ex is SecurityTokenException or ArgumentException or InvalidOperationException or HttpRequestException)
        {
            LogIdTokenRejected(logger, provider.Name, ex.GetType().Name);
            throw new UpstreamRejectedException($"{provider.DisplayName} returned an invalid ID token");
        }

        if (expectedNonce is not null && identity.FindFirst("nonce")?.Value != expectedNonce)
        {
            throw new UpstreamRejectedException($"{provider.DisplayName} returned an ID token for another sign-in (nonce)");
        }

        return ClaimsNormalizer.Normalize(identity.Claims, auth.Value, provider.Issuer, TokenKinds.OAuth, provider.RolesClaim);
    }

    private static string? Text(JsonObject json, string key) => json[key] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    private static string FirstLine(string text) => text.Split('\n', 2)[0].Trim();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Token endpoint of provider {Provider} unreachable ({Reason})")]
    private static partial void LogTokenEndpointUnreachable(ILogger logger, string provider, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Provider {Provider} refused a token request: {Error} ({Description})")]
    private static partial void LogTokenRequestRefused(ILogger logger, string provider, string error, string description);

    [LoggerMessage(Level = LogLevel.Warning, Message = "ID token from provider {Provider} rejected ({Reason})")]
    private static partial void LogIdTokenRejected(ILogger logger, string provider, string reason);
}
