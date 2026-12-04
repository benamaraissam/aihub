namespace McpStore.Application.Options;

/// <summary>Legacy single-provider switch (<c>Auth:Mode</c>); prefer <see cref="AuthOptions.Providers"/>.</summary>
public enum AuthMode
{
    /// <summary>Built-in development OIDC issuer at <c>{PublicUrl}/dev-idp</c>.</summary>
    Dev,

    /// <summary>One external OAuth 2.0 / OpenID Connect provider configured by the top-level <c>Auth:*</c> settings.</summary>
    Oidc,
}

/// <summary>Kind of identity provider; drives defaults (authority, role claim, accepted issuers) and the sign-in button.</summary>
public enum AuthProviderType
{
    /// <summary>
    /// Agentic's provider type: an OIDC provider the SPA signs in to. The concrete kind is inferred from the provider name
    /// and authority (<c>AzureAd</c> / <c>login.microsoftonline.com</c> → Entra ID, <c>Duende</c>, <c>Keycloak</c> /
    /// <c>/realms/</c>, <c>Dev</c>), otherwise a generic OIDC provider. The default.
    /// </summary>
    FrontendOidc,

    /// <summary>Any OpenID Connect provider.</summary>
    Oidc,

    /// <summary>Microsoft Entra ID (Azure AD), v2.0 endpoints.</summary>
    AzureAd,

    /// <summary>Duende IdentityServer (or TheIdServer).</summary>
    Duende,

    /// <summary>Keycloak realm.</summary>
    Keycloak,

    /// <summary>The embedded development issuer. Local work and tests only.</summary>
    Dev,
}

/// <summary>
/// One sign-in provider, Agentic schema (<c>AuthProviders:&lt;name&gt;</c>): <c>Enabled</c>, <c>Type</c>, <c>Authority</c>,
/// <c>ClientId</c>, <c>SpaClientId</c>, <c>TenantId</c>, <c>Scopes</c>; the other settings are optional store extras.
/// The legacy <c>Auth:Providers:&lt;name&gt;</c> section is still read.
/// </summary>
public sealed class AuthProviderOptions
{
    public bool Enabled { get; set; }

    public AuthProviderType Type { get; set; } = AuthProviderType.FrontendOidc;

    /// <summary>Label of the sign-in button, e.g. "Microsoft".</summary>
    public string? DisplayName { get; set; }

    /// <summary>Sort order of the buttons; the first provider is also the one advertised first to MCP clients.</summary>
    public int Order { get; set; } = 100;

    /// <summary>Issuer URL. For <see cref="AuthProviderType.AzureAd"/> it defaults to <c>https://login.microsoftonline.com/{TenantId}/v2.0</c>.</summary>
    public string? Authority { get; set; }

    /// <summary>Entra tenant id (AzureAd only).</summary>
    public string? TenantId { get; set; }

    /// <summary>Override of the discovery document URL.</summary>
    public string? MetadataAddress { get; set; }

    /// <summary>Expected <c>aud</c> of access tokens. Empty = audience not validated.</summary>
    public string? Audience { get; set; }

    /// <summary>
    /// The backend's app at this provider (Agentic: the API registration). Accepted as token audience and used by the
    /// store's MCP authorization server to sign users in server-side (<c>OAuthServer:CallbackUrl</c>, with
    /// <see cref="ClientSecret"/>). Defaults to <see cref="SpaClientId"/>.
    /// </summary>
    public string? ClientId { get; set; }

    /// <summary>The SPA's public (PKCE) app, served to the browser by <c>/api/auth/config</c>. Defaults to <see cref="ClientId"/>.</summary>
    public string? SpaClientId { get; set; }

    /// <summary>
    /// Secret of <see cref="ClientId"/> (Web platform redirect URI <c>OAuthServer:CallbackUrl</c>). Only the MCP
    /// authorization server uses it, to redeem codes and refresh tokens; leave empty for a public client (PKCE only), which
    /// Entra ID accepts for "Mobile and desktop applications" redirect URIs. Never returned by the API.
    /// </summary>
    public string? ClientSecret { get; set; }

    /// <summary>Scopes requested by the SPA.</summary>
    public string? Scopes { get; set; }

    /// <summary>Claim carrying roles; defaults per type (<c>roles</c> for Entra/Keycloak, <c>role</c> for Duende).</summary>
    public string? RolesClaim { get; set; }

    /// <summary>
    /// Redirect URI the SPA sends to this provider, exactly as registered there (case-sensitive), e.g.
    /// <c>http://localhost:4200/auth/callback/AzureAd</c>. Absolute or a path on the SPA origin. Empty =
    /// <c>{spa origin}/auth/callback/{name}</c>.
    /// </summary>
    public string? RedirectUri { get; set; }

    /// <summary>Extra accepted issuers (Entra v1 issuer is added automatically when <see cref="TenantId"/> is set).</summary>
    public IList<string> AcceptedIssuers { get; } = new List<string>();

    /// <summary>
    /// Extra accepted token audiences besides <see cref="Audience"/>. Entra ID: v2 tokens carry the app id (GUID), v1
    /// tokens the Application ID URI the client asked for; the backend app's id and <c>api://{ClientId}</c> are added
    /// automatically, a custom Application ID URI (e.g. <c>api://mcp-store</c>) goes here.
    /// </summary>
    public IList<string> AcceptedAudiences { get; } = new List<string>();

    public bool? RequireHttpsMetadata { get; set; }

    /// <summary>Accept opaque/reference tokens of this provider through its userinfo endpoint.</summary>
    public bool? UserInfoFallback { get; set; }
}

/// <summary>A provider with every default applied: what validation, discovery and the SPA actually use.</summary>
public sealed record AuthProvider
{
    public required string Name { get; init; }

    public required AuthProviderType Type { get; init; }

    public required string DisplayName { get; init; }

    public required string Issuer { get; init; }

    public string? MetadataAddress { get; init; }

    public string? Audience { get; init; }

    private readonly IReadOnlyList<string>? _validAudiences;

    /// <summary>
    /// Accepted <c>aud</c> values of access tokens (empty: not validated): <see cref="Audience"/>, the configured extras
    /// and, for Entra ID, the backend app's id and <c>api://{ClientId}</c> (v2 and v1 tokens of the same API).
    /// </summary>
    public IReadOnlyList<string> ValidAudiences
    {
        get => _validAudiences ?? (Audience is { } audience ? [audience] : []);
        init => _validAudiences = value;
    }

    /// <summary>The backend's app (server-side sign-in of the MCP authorization server, accepted audience).</summary>
    public required string ClientId { get; init; }

    /// <summary>The SPA's public app (browser sign-in, accepted audience of its ID tokens).</summary>
    public required string SpaClientId { get; init; }

    /// <summary>Configured key, e.g. <c>AzureAd</c>: the name the SPA uses (callback <c>/auth/callback/AzureAd</c>, like Agentic).</summary>
    public required string ConfiguredName { get; init; }

    /// <summary>Entra tenant id, when configured.</summary>
    public string? TenantId { get; init; }

    public required string Scopes { get; init; }

    public required string RolesClaim { get; init; }

    /// <summary>Registered redirect URI override (see <see cref="AuthProviderOptions.RedirectUri"/>).</summary>
    public string? RedirectUri { get; init; }

    /// <summary><see cref="Issuer"/> plus accepted aliases (with and without trailing slash).</summary>
    public required IReadOnlyList<string> ValidIssuers { get; init; }

    public bool RequireHttpsMetadata { get; init; } = true;

    public bool UserInfoFallback { get; init; }

    public bool IsDev => Type == AuthProviderType.Dev;

    /// <summary>JwtBearer scheme validating this provider's tokens.</summary>
    public string Scheme => "Jwt." + Name;

    public string DiscoveryUrl => MetadataAddress ?? $"{Issuer}/.well-known/openid-configuration";

    public bool Accepts(string issuer) => ValidIssuers.Contains(issuer, StringComparer.Ordinal);
}

/// <summary>OAuth 2.0 / OIDC settings (<c>Auth</c> configuration section): one or more sign-in providers.</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public const string DevAudience = "mcp-store-api";

    public const string DevProviderName = "dev";

    /// <summary>Agentic's provider section, read on top of <c>Auth:Providers</c> (same keys, it wins).</summary>
    public const string ProvidersSectionName = "AuthProviders";

    /// <summary>Sign-in providers by name (Agentic style): <c>AzureAd</c>, <c>Duende</c>, <c>Dev</c>, … (<c>AuthProviders</c> and <c>Auth:Providers</c>).</summary>
    public IDictionary<string, AuthProviderOptions> Providers { get; } = new Dictionary<string, AuthProviderOptions>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Legacy switch: <c>Oidc</c> adds the provider described by the top-level settings and disables the dev issuer.</summary>
    public AuthMode? Mode { get; set; }

    /// <summary>Legacy single provider: issuer URL.</summary>
    public string? Authority { get; set; }

    /// <summary>Legacy single provider: discovery document URL override.</summary>
    public string? MetadataAddress { get; set; }

    /// <summary>Legacy single provider: expected audience.</summary>
    public string? Audience { get; set; }

    /// <summary>Legacy single provider: SPA client id.</summary>
    public string ClientId { get; set; } = "mcp-store-web";

    /// <summary>Legacy single provider: scopes.</summary>
    public string Scopes { get; set; } = "openid profile email";

    /// <summary>Legacy single provider: roles claim.</summary>
    public string RolesClaim { get; set; } = "roles";

    /// <summary>Legacy single provider: accepted issuers.</summary>
    public IList<string> AcceptedIssuers { get; } = new List<string>();

    /// <summary>Legacy single provider: extra accepted audiences.</summary>
    public IList<string> AcceptedAudiences { get; } = new List<string>();

    /// <summary>Legacy single provider: opaque token support.</summary>
    public bool UserInfoFallback { get; set; } = true;

    /// <summary>Legacy single provider: HTTPS metadata requirement.</summary>
    public bool RequireHttpsMetadata { get; set; } = true;

    /// <summary>Role values granting the admin console, for every provider.</summary>
    public IList<string> AdminRoles { get; } = new List<string> { "admin", "mcp-store-admin", "MCPStore.Admin" };

    /// <summary>
    /// Users (email or username, case-insensitive) who are administrators whatever their roles — handy to bootstrap the
    /// first admin when the identity provider does not emit an admin role yet.
    /// </summary>
    public IList<string> AdminUsers { get; } = new List<string>();

    public string NameClaim { get; set; } = "name";

    public string EmailClaim { get; set; } = "email";

    public string UsernameClaim { get; set; } = "preferred_username";

    public int ClockSkewSeconds { get; set; } = 60;

    /// <summary>Lifetime of the store session token the SPA gets in exchange for a provider's ID token.</summary>
    public int SessionLifetimeMinutes { get; set; } = 480;

    /// <summary>
    /// PEM (PKCS#8) RSA key signing store session tokens. Empty = generated under <c>Store:DataDirectory</c>; set it (or
    /// share the data directory) when running several API instances.
    /// </summary>
    public string? SessionSigningKeyPem { get; set; }

    /// <summary>The confidential client secret of a provider (kept out of <see cref="AuthProvider"/> so it is never serialized or logged).</summary>
    public string? ClientSecretFor(string providerName) =>
        Providers.TryGetValue(providerName, out var provider) && !string.IsNullOrWhiteSpace(provider.ClientSecret) ? provider.ClientSecret : null;

    /// <summary>
    /// Enabled providers with defaults applied, in button order. <c>Auth:Mode=Oidc</c> appends the legacy provider and
    /// drops the dev issuer; <c>Auth:Mode=Dev</c> (or no enabled provider at all) guarantees the dev issuer.
    /// </summary>
    public IReadOnlyList<AuthProvider> ResolveProviders(StoreOptions store)
    {
        ArgumentNullException.ThrowIfNull(store);
        var result = Providers
            .Where(p => p.Value.Enabled)
            .OrderBy(p => p.Value.Order)
            .ThenBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
            .Select(p => Resolve(p.Key, p.Value, store))
            .ToList();

        if (Mode == AuthMode.Oidc)
        {
            result.RemoveAll(p => p.IsDev);
            if (!string.IsNullOrWhiteSpace(Authority) && result.TrueForAll(p => p.Name != "oidc"))
            {
                result.Add(Resolve("oidc", LegacyProvider(), store));
            }
        }
        else if ((Mode == AuthMode.Dev || result.Count == 0) && !result.Exists(p => p.IsDev))
        {
            result.Add(Resolve(DevProviderName, new AuthProviderOptions { Enabled = true, Type = AuthProviderType.Dev, Audience = Audience }, store));
        }

        if (result.Count == 0)
        {
            throw new InvalidOperationException("No authentication provider is enabled (AuthProviders:<name>:Enabled)");
        }

        if (result.Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != result.Count)
        {
            throw new InvalidOperationException("Authentication provider names must be unique (case-insensitive)");
        }

        return result;
    }

    private AuthProviderOptions LegacyProvider()
    {
        var legacy = new AuthProviderOptions
        {
            Enabled = true,
            Type = AuthProviderType.Oidc,
            DisplayName = "Single sign-on",
            Authority = Authority,
            MetadataAddress = MetadataAddress,
            Audience = Audience,
            ClientId = ClientId,
            Scopes = Scopes,
            RolesClaim = RolesClaim,
            RequireHttpsMetadata = RequireHttpsMetadata,
            UserInfoFallback = UserInfoFallback,
        };
        foreach (var issuer in AcceptedIssuers)
        {
            legacy.AcceptedIssuers.Add(issuer);
        }

        foreach (var audience in AcceptedAudiences)
        {
            legacy.AcceptedAudiences.Add(audience);
        }

        return legacy;
    }

    /// <summary>The concrete kind of a provider: its <c>Type</c>, or for <c>FrontendOidc</c> what its name and authority say.</summary>
    public static AuthProviderType KindOf(string key, AuthProviderOptions options)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(options);
        if (options.Type != AuthProviderType.FrontendOidc)
        {
            return options.Type;
        }

        var name = key.Trim().ToLowerInvariant();
        var authority = options.Authority ?? string.Empty;
        if (name == DevProviderName)
        {
            return AuthProviderType.Dev;
        }

        if (name.Contains("azure", StringComparison.Ordinal) || name.Contains("entra", StringComparison.Ordinal) || name.Contains("microsoft", StringComparison.Ordinal)
            || authority.Contains("login.microsoftonline.com", StringComparison.OrdinalIgnoreCase)
            || (string.IsNullOrWhiteSpace(authority) && !string.IsNullOrWhiteSpace(options.TenantId)))
        {
            return AuthProviderType.AzureAd;
        }

        if (name.Contains("duende", StringComparison.Ordinal) || name.Contains("identityserver", StringComparison.Ordinal) || name.Contains("idserver", StringComparison.Ordinal))
        {
            return AuthProviderType.Duende;
        }

        return name.Contains("keycloak", StringComparison.Ordinal) || authority.Contains("/realms/", StringComparison.OrdinalIgnoreCase)
            ? AuthProviderType.Keycloak
            : AuthProviderType.Oidc;
    }

    private static AuthProvider Resolve(string key, AuthProviderOptions o, StoreOptions store)
    {
        var name = key.Trim().ToLowerInvariant();
        var kind = KindOf(key, o);
        var serverClient = NullIfBlank(o.ClientId) ?? NullIfBlank(o.SpaClientId);
        var spaClient = NullIfBlank(o.SpaClientId) ?? NullIfBlank(o.ClientId);
        if (kind == AuthProviderType.Dev)
        {
            var devIssuer = $"{store.PublicBase}/dev-idp";
            var audience = string.IsNullOrWhiteSpace(o.Audience) ? DevAudience : o.Audience;
            return new AuthProvider
            {
                Name = name,
                ConfiguredName = key.Trim(),
                Type = kind,
                DisplayName = string.IsNullOrWhiteSpace(o.DisplayName) ? "Development sign-in" : o.DisplayName,
                Issuer = devIssuer,
                Audience = audience,
                ClientId = serverClient ?? "mcp-store-web",
                SpaClientId = spaClient ?? "mcp-store-web",
                Scopes = string.IsNullOrWhiteSpace(o.Scopes) ? $"openid profile email {audience} offline_access" : o.Scopes,
                RolesClaim = o.RolesClaim ?? "roles",
            RedirectUri = NullIfBlank(o.RedirectUri),
                ValidIssuers = [devIssuer],
                RequireHttpsMetadata = false,
                UserInfoFallback = false,
            };
        }

        var authority = o.Authority;
        if (string.IsNullOrWhiteSpace(authority) && kind == AuthProviderType.AzureAd && !string.IsNullOrWhiteSpace(o.TenantId))
        {
            authority = $"https://login.microsoftonline.com/{o.TenantId.Trim()}/v2.0";
        }

        if (string.IsNullOrWhiteSpace(authority))
        {
            throw new InvalidOperationException($"AuthProviders:{key}: Authority (or TenantId for AzureAd) is required");
        }

        if (serverClient is null || spaClient is null)
        {
            throw new InvalidOperationException($"AuthProviders:{key}: ClientId or SpaClientId is required");
        }

        var issuer = authority.Trim().TrimEnd('/');
        var accepted = new List<string> { issuer };
        if (kind == AuthProviderType.AzureAd && !string.IsNullOrWhiteSpace(o.TenantId))
        {
            accepted.Add($"https://sts.windows.net/{o.TenantId.Trim()}/");
        }

        accepted.AddRange(o.AcceptedIssuers.Where(i => !string.IsNullOrWhiteSpace(i)).Select(i => i.Trim()));
        var valid = accepted.SelectMany(i => new[] { i, i.TrimEnd('/'), i.TrimEnd('/') + "/" }).Distinct(StringComparer.Ordinal).ToList();

        var configuredAudience = string.IsNullOrWhiteSpace(o.Audience) ? null : o.Audience.Trim();
        var audiences = new List<string>();
        if (configuredAudience is not null || o.AcceptedAudiences.Any(a => !string.IsNullOrWhiteSpace(a)))
        {
            if (configuredAudience is not null)
            {
                audiences.Add(configuredAudience);
            }

            audiences.AddRange(o.AcceptedAudiences.Where(a => !string.IsNullOrWhiteSpace(a)).Select(a => a.Trim()));
            if (kind == AuthProviderType.AzureAd)
            {
                // The same API in both Entra token versions: v2 'aud' is the app id, v1 'aud' its Application ID URI.
                audiences.Add(serverClient);
                audiences.Add($"api://{serverClient}");
            }
        }

        return new AuthProvider
        {
            Name = name,
            ConfiguredName = key.Trim(),
            Type = kind,
            DisplayName = string.IsNullOrWhiteSpace(o.DisplayName) ? DefaultDisplayName(kind) : o.DisplayName,
            Issuer = issuer,
            MetadataAddress = string.IsNullOrWhiteSpace(o.MetadataAddress) ? null : o.MetadataAddress,
            Audience = configuredAudience,
            ValidAudiences = audiences.Distinct(StringComparer.Ordinal).ToList(),
            ClientId = serverClient,
            SpaClientId = spaClient,
            TenantId = NullIfBlank(o.TenantId),
            Scopes = string.IsNullOrWhiteSpace(o.Scopes) ? "openid profile email" : o.Scopes,
            RolesClaim = string.IsNullOrWhiteSpace(o.RolesClaim) ? (kind == AuthProviderType.Duende ? "role" : "roles") : o.RolesClaim,
            RedirectUri = NullIfBlank(o.RedirectUri),
            ValidIssuers = valid,
            RequireHttpsMetadata = o.RequireHttpsMetadata ?? true,
            UserInfoFallback = o.UserInfoFallback ?? true,
        };
    }

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string DefaultDisplayName(AuthProviderType type) => type switch
    {
        AuthProviderType.AzureAd => "Microsoft",
        AuthProviderType.Duende => "Duende IdentityServer",
        AuthProviderType.Keycloak => "Keycloak",
        _ => "Single sign-on",
    };
}
