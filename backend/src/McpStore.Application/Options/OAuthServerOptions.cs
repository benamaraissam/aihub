namespace McpStore.Application.Options;

/// <summary>
/// The store's own OAuth 2.1 authorization server for MCP clients (<c>OAuthServer</c> configuration section).
/// MCP clients register with the store and get store-issued access tokens; users still sign in with the configured
/// providers (<c>Auth:Providers:*</c>), so Entra ID / Duende stay the source of truth for identities and roles.
/// See <c>docs/mcp-oauth.md</c>.
/// </summary>
public sealed class OAuthServerOptions
{
    public const string SectionName = "OAuthServer";

    /// <summary>Redirect URI hosts trusted for every client, on top of <see cref="TrustedRedirectHosts"/>.</summary>
    public static readonly IReadOnlyList<string> DefaultTrustedRedirectHosts = ["vscode.dev", "insiders.vscode.dev"];

    /// <summary>
    /// <c>true</c> (default): the store is the authorization server advertised to MCP clients. <c>false</c>: the
    /// protected resource metadata lists the sign-in providers directly (only works with providers that support dynamic
    /// client registration and resource indicators, i.e. not Entra ID).
    /// </summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Redirect URI registered at the sign-in providers (Web platform, confidential client). Default
    /// <c>{Store:PublicUrl}/oauth/callback</c>. Its host must be the host of <c>Store:PublicUrl</c> (the sign-in is bound
    /// to the browser with a cookie); the scheme and port may differ, e.g. <c>https://127.0.0.1:5443/oauth/callback</c>.
    /// </summary>
    public string? CallbackUrl { get; set; }

    public int AccessTokenLifetimeMinutes { get; set; } = 60;

    /// <summary>Lifetime of each refresh token; every refresh issues a new one.</summary>
    public int RefreshTokenLifetimeDays { get; set; } = 30;

    /// <summary>Absolute lifetime of a grant: after it the user signs in again, whatever the refreshes.</summary>
    public int GrantLifetimeDays { get; set; } = 90;

    /// <summary>
    /// Grant lifetime when the provider returned no refresh token (no <c>offline_access</c>): without one the store
    /// cannot check the account is still enabled, so the user signs in again after this many hours.
    /// </summary>
    public int GrantLifetimeWithoutUpstreamRefreshHours { get; set; } = 8;

    public int AuthorizationCodeLifetimeSeconds { get; set; } = 120;

    /// <summary>Accept RFC 7591 dynamic client registration (public clients) at <c>/oauth/register</c>.</summary>
    public bool DynamicClientRegistration { get; set; } = true;

    /// <summary>Accept HTTPS URLs as client ids (OAuth Client ID Metadata Documents).</summary>
    public bool ClientIdMetadataDocuments { get; set; } = true;

    /// <summary>Every new dynamic / metadata document client starts <c>pending</c> until an administrator approves it.</summary>
    public bool RequireApproval { get; set; }

    /// <summary>
    /// Extra HTTPS redirect URI hosts approved automatically (exact host or <c>*.example.com</c>). Loopback and native
    /// app (private-use scheme) redirect URIs are always accepted; other HTTPS hosts need an administrator.
    /// </summary>
    public IList<string> TrustedRedirectHosts { get; } = new List<string>();

    /// <summary>Allow client metadata documents on private / loopback addresses. Local development only.</summary>
    public bool AllowPrivateNetworkMetadata { get; set; }

    /// <summary>How long a fetched client metadata document is reused before being fetched again.</summary>
    public int MetadataCacheHours { get; set; } = 24;

    public string ResolveCallbackUrl(StoreOptions store)
    {
        ArgumentNullException.ThrowIfNull(store);
        return string.IsNullOrWhiteSpace(CallbackUrl) ? $"{store.PublicBase}/oauth/callback" : CallbackUrl.Trim();
    }

    public IReadOnlyList<string> ResolveTrustedRedirectHosts() =>
        DefaultTrustedRedirectHosts.Concat(TrustedRedirectHosts.Where(h => !string.IsNullOrWhiteSpace(h)).Select(h => h.Trim().ToLowerInvariant()))
            .Distinct(StringComparer.Ordinal)
            .ToList();
}
