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
public sealed class StoreSessionTokens(StoreSigningKey key, IOptions<AuthOptions> auth, TimeProvider clock)
{
    public const string Audience = "mcp-store-session";

    /// <summary>The store itself (<c>Store:PublicUrl</c>).</summary>
    public string Issuer => key.Issuer;

    public SecurityKey SigningKey => key.Key;

    public (string Token, DateTimeOffset ExpiresAt) Issue(UserEntity user, IdentityPrincipal principal, AuthProvider provider)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(principal);
        ArgumentNullException.ThrowIfNull(provider);
        var now = clock.GetUtcNow();
        var expires = now.AddMinutes(Math.Max(5, auth.Value.SessionLifetimeMinutes));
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
            SigningCredentials = key.Credentials,
        });
        return (token, expires);
    }
}
