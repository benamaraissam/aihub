namespace McpStore.Application.Options;

/// <summary>Authentication mode.</summary>
public enum AuthMode
{
    /// <summary>Built-in development OIDC issuer at <c>{PublicUrl}/dev-idp</c>.</summary>
    Dev,

    /// <summary>Any external OAuth 2.0 / OpenID Connect provider.</summary>
    Oidc,
}

/// <summary>Provider-agnostic OAuth 2.0 / OIDC settings (<c>Auth</c> configuration section).</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public const string DevAudience = "mcp-store-api";

    public AuthMode Mode { get; set; } = AuthMode.Dev;

    /// <summary>Issuer URL, e.g. <c>https://login.microsoftonline.com/&lt;tenant&gt;/v2.0</c> or <c>https://identity.example.com</c>.</summary>
    public string? Authority { get; set; }

    /// <summary>Override of the discovery document URL.</summary>
    public string? MetadataAddress { get; set; }

    /// <summary>Expected <c>aud</c> of access tokens. Empty = audience not validated (not recommended).</summary>
    public string? Audience { get; set; }

    /// <summary>Public (PKCE) client id used by the SPA.</summary>
    public string ClientId { get; set; } = "mcp-store-web";

    /// <summary>Scopes the SPA requests.</summary>
    public string Scopes { get; set; } = "openid profile email";

    /// <summary>Claim carrying roles: <c>roles</c> (Entra), <c>role</c> (Duende). Keycloak's <c>realm_access.roles</c> is auto-detected.</summary>
    public string RolesClaim { get; set; } = "roles";

    public IList<string> AdminRoles { get; } = new List<string> { "admin", "mcp-store-admin", "MCPStore.Admin" };

    /// <summary>Extra accepted issuers (Entra v1 tokens use <c>https://sts.windows.net/&lt;tenant&gt;/</c>).</summary>
    public IList<string> AcceptedIssuers { get; } = new List<string>();

    /// <summary>Accept opaque/reference tokens by calling the provider's userinfo endpoint.</summary>
    public bool UserInfoFallback { get; set; } = true;

    public bool RequireHttpsMetadata { get; set; } = true;

    public string NameClaim { get; set; } = "name";

    public string EmailClaim { get; set; } = "email";

    public string UsernameClaim { get; set; } = "preferred_username";

    public int ClockSkewSeconds { get; set; } = 60;

    /// <summary>Issuer actually trusted, given the mode.</summary>
    public string EffectiveIssuer(StoreOptions store)
    {
        ArgumentNullException.ThrowIfNull(store);
        return Mode == AuthMode.Dev ? $"{store.PublicBase}/dev-idp" : (Authority ?? string.Empty).TrimEnd('/');
    }

    /// <summary>Audience actually validated; an empty setting means "not configured".</summary>
    public string? EffectiveAudience => !string.IsNullOrWhiteSpace(Audience) ? Audience : Mode == AuthMode.Dev ? DevAudience : null;

    public string EffectiveScopes => Mode == AuthMode.Dev ? $"openid profile email {EffectiveAudience} offline_access" : Scopes;
}
