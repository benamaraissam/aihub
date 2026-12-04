using System.Security.Claims;
using System.Text.Json;
using McpStore.Application.Options;

namespace McpStore.Application.Auth;

/// <summary>
/// Maps provider-specific claims (Entra <c>roles</c>/<c>scp</c>/<c>upn</c>, Duende <c>role</c>/<c>scope</c>,
/// Keycloak <c>realm_access.roles</c>, …) onto an <see cref="IdentityPrincipal"/>.
/// </summary>
public static class ClaimsNormalizer
{
    /// <summary>Builds the provider-neutral identity; <paramref name="rolesClaim"/> overrides <see cref="AuthOptions.RolesClaim"/> per provider.</summary>
    public static IdentityPrincipal Normalize(IEnumerable<Claim> claims, AuthOptions options, string fallbackIssuer, string tokenKind, string? rolesClaim = null)
    {
        ArgumentNullException.ThrowIfNull(claims);
        ArgumentNullException.ThrowIfNull(options);
        var list = claims.ToList();

        string? First(params string[] types) =>
            types.Select(t => list.FirstOrDefault(c => string.Equals(c.Type, t, StringComparison.Ordinal))?.Value)
                .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));

        // Microsoft Entra ID (oid + tid): 'sub' is pairwise per application, so the same user signing in through the
        // store website, an MCP client or another client app would get several accounts. 'oid' is the user's object id
        // in the tenant (the issuer names the tenant), the same for every application.
        var sub = First("sub", ClaimTypes.NameIdentifier);
        var oid = First("oid", "http://schemas.microsoft.com/identity/claims/objectidentifier");
        var tenant = First("tid", "http://schemas.microsoft.com/identity/claims/tenantid");
        var entra = oid is not null && tenant is not null;

        // Entra ID v1 and v2 tokens of the same tenant name different issuers (sts.windows.net/{tid}/ and
        // login.microsoftonline.com/{tid}/v2.0): one account per user, keyed by the provider's issuer for that tenant.
        var tokenIssuer = First("iss");
        var issuer = tokenIssuer ?? fallbackIssuer;
        if (entra && tokenIssuer is not null && tokenIssuer != fallbackIssuer && fallbackIssuer.Contains(tenant!, StringComparison.OrdinalIgnoreCase))
        {
            issuer = fallbackIssuer;
        }
        var subject = (entra ? oid : sub ?? oid)
            ?? throw new InvalidOperationException("Token has no 'sub' claim");

        var roles = Values(list, rolesClaim ?? options.RolesClaim);
        if (roles.Count == 0)
        {
            roles = KeycloakRealmRoles(list);
        }

        if (roles.Count == 0)
        {
            roles = Values(list, "role");
        }

        if (roles.Count == 0)
        {
            roles = Values(list, ClaimTypes.Role);
        }

        var scopes = Values(list, "scope");
        if (scopes.Count == 0)
        {
            scopes = Values(list, "scp");
        }

        var admin = new HashSet<string>(options.AdminRoles, StringComparer.OrdinalIgnoreCase);
        var adminUsers = new HashSet<string>(options.AdminUsers.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim()), StringComparer.OrdinalIgnoreCase);
        var username = First(options.UsernameClaim, "upn", "unique_name", "email", "name") ?? subject;
        var email = First(options.EmailClaim, "upn");
        return new IdentityPrincipal
        {
            Issuer = issuer,
            LegacyIssuer = tokenIssuer is not null && tokenIssuer != issuer ? tokenIssuer : null,
            Subject = subject,
            LegacySubject = entra && sub is not null && sub != subject ? sub : null,
            Username = username,
            DisplayName = First(options.NameClaim, "given_name"),
            Email = email,
            Roles = roles,
            Scopes = scopes,
            IsAdmin = roles.Any(admin.Contains) || adminUsers.Contains(username) || (email is not null && adminUsers.Contains(email)),
            ClientId = First("client_id", "azp", "appid"),
            TokenKind = tokenKind,
        };
    }

    /// <summary>Values of a claim: repeated claims, space separated strings or JSON arrays.</summary>
    private static List<string> Values(List<Claim> claims, string type)
    {
        var result = new List<string>();
        foreach (var claim in claims.Where(c => string.Equals(c.Type, type, StringComparison.Ordinal)))
        {
            var value = claim.Value.Trim();
            if (value.StartsWith('[') && TryParseArray(value, out var items))
            {
                result.AddRange(items);
            }
            else
            {
                result.AddRange(value.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
        }

        return result.Distinct(StringComparer.Ordinal).ToList();
    }

    private static List<string> KeycloakRealmRoles(List<Claim> claims)
    {
        var realm = claims.FirstOrDefault(c => c.Type == "realm_access")?.Value;
        if (string.IsNullOrWhiteSpace(realm))
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(realm);
            if (doc.RootElement.TryGetProperty("roles", out var roles) && roles.ValueKind == JsonValueKind.Array)
            {
                return roles.EnumerateArray().Select(r => r.ToString()).ToList();
            }
        }
        catch (JsonException)
        {
            // not JSON: ignore
        }

        return [];
    }

    private static bool TryParseArray(string json, out List<string> items)
    {
        items = [];
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
            {
                return false;
            }

            items = doc.RootElement.EnumerateArray().Select(e => e.ToString()).ToList();
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
