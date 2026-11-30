using System.Security.Cryptography;
using McpStore.Application.Auth;
using McpStore.Application.Options;
using McpStore.Domain.Entities;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace McpStore.Api.Authentication;

/// <summary>
/// Issues the store's own session tokens (Agentic behaviour): the SPA trades a provider's ID token for one of these
/// at <c>POST /api/auth/{provider}/token</c> and uses it for every API call until it expires.
/// </summary>
public sealed class StoreSessionTokens : IDisposable
{
    public const string Audience = "mcp-store-session";

    private readonly RSA _rsa;
    private readonly AuthOptions _auth;
    private readonly TimeProvider _clock;

    public StoreSessionTokens(IOptions<StoreOptions> store, IOptions<AuthOptions> auth, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(auth);
        _auth = auth.Value;
        _clock = clock;
        Issuer = store.Value.PublicBase;
        _rsa = LoadOrCreateKey(store.Value, _auth.SessionSigningKeyPem);
        var thumbprint = SHA256.HashData(_rsa.ExportRSAPublicKey());
        SigningKey = new RsaSecurityKey(_rsa) { KeyId = "session-" + Convert.ToHexStringLower(thumbprint)[..12] };
    }

    /// <summary>The store itself (<c>Store:PublicUrl</c>).</summary>
    public string Issuer { get; }

    public SecurityKey SigningKey { get; }

    public (string Token, DateTimeOffset ExpiresAt) Issue(UserEntity user, IdentityPrincipal principal, AuthProvider provider)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(provider);
        var now = _clock.GetUtcNow();
        var expires = now.AddMinutes(Math.Max(5, _auth.SessionLifetimeMinutes));
        var claims = new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["sub"] = user.Id.ToString(),
            ["preferred_username"] = user.Username,
            ["provider"] = provider.Name,
            ["idp_iss"] = user.Issuer,
            ["roles"] = principal.Roles.ToArray(),
            ["jti"] = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)),
        };
        if (!string.IsNullOrEmpty(user.DisplayName))
        {
            claims["name"] = user.DisplayName;
        }

        if (!string.IsNullOrEmpty(user.Email))
        {
            claims["email"] = user.Email;
        }

        var token = new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Claims = claims,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.RsaSha256),
        });
        return (token, expires);
    }

    public void Dispose() => _rsa.Dispose();

    private static RSA LoadOrCreateKey(StoreOptions store, string? pem)
    {
        var rsa = RSA.Create();
        if (!string.IsNullOrWhiteSpace(pem))
        {
            rsa.ImportFromPem(pem);
            return rsa;
        }

        // Persisted so sessions survive restarts.
        Directory.CreateDirectory(store.DataDirectory);
        var path = Path.Combine(store.DataDirectory, "session-signing-key.pem");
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
}
