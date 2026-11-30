using System.Globalization;
using System.Security.Claims;
using McpStore.Application.Auth;
using McpStore.Domain.Entities;

namespace McpStore.Api.Authentication;

/// <summary>Builds the store identity attached to authenticated requests.</summary>
public static class PrincipalFactory
{
    public static ClaimsIdentity StoreIdentity(UserEntity user, IdentityPrincipal principal, string authenticationType)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(principal);
        var identity = new ClaimsIdentity(authenticationType, "preferred_username", StoreClaims.Role);
        identity.AddClaim(new Claim(StoreClaims.UserId, user.Id.ToString()));
        identity.AddClaim(new Claim(StoreClaims.IsAdmin, user.IsAdmin.ToString(CultureInfo.InvariantCulture).ToLowerInvariant()));
        identity.AddClaim(new Claim(StoreClaims.TokenKind, principal.TokenKind));
        identity.AddClaim(new Claim("preferred_username", user.Username));
        foreach (var role in principal.Roles)
        {
            identity.AddClaim(new Claim(StoreClaims.Role, role));
        }

        foreach (var scope in principal.Scopes)
        {
            identity.AddClaim(new Claim(StoreClaims.Scope, scope));
        }

        return identity;
    }
}
