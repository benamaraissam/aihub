namespace McpStore.Application.Options;

/// <summary>
/// Azure DevOps integration (<c>AzureDevOps</c> section). OAuth goes through a Microsoft Entra app registration with a
/// client secret and the Web redirect URI <see cref="RedirectUri"/>; client and tenant default to the AzureAd sign-in
/// provider. Users can always connect with a personal access token instead.
/// </summary>
public sealed class AzureDevOpsOptions
{
    public const string SectionName = "AzureDevOps";

    /// <summary>Azure DevOps resource (<c>499b84ac-…</c>) with delegated user impersonation.</summary>
    public const string DefaultScope = "499b84ac-1321-427f-aa17-267ca6975798/user_impersonation offline_access";

    public bool Enabled { get; set; } = true;

    public string? ClientId { get; set; }

    public string? ClientSecret { get; set; }

    public string? TenantId { get; set; }

    public string Instance { get; set; } = "https://login.microsoftonline.com";

    public string Scope { get; set; } = DefaultScope;

    /// <summary>Defaults to <c>{Store:PublicUrl}/api/devops/oauth/callback</c>.</summary>
    public string? RedirectUri { get; set; }

    /// <summary>Base URL of Azure DevOps Services (tests and Azure DevOps Server can override it).</summary>
    public string BaseUrl { get; set; } = "https://dev.azure.com";

    public string ProfileUrl { get; set; } = "https://app.vssps.visualstudio.com";

    /// <summary>How often skills with auto-update are checked for new commits.</summary>
    public TimeSpan SyncInterval { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>Shared secret of the service hook URL <c>/api/devops/hooks/{secret}</c> (git push → immediate sync).</summary>
    public string? WebhookSecret { get; set; }

    public bool OAuthAvailable => Enabled && !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret);

    public string Tenant => string.IsNullOrWhiteSpace(TenantId) ? "organizations" : TenantId;

    public string AuthorizeEndpoint => $"{Instance.TrimEnd('/')}/{Tenant}/oauth2/v2.0/authorize";

    public string TokenEndpoint => $"{Instance.TrimEnd('/')}/{Tenant}/oauth2/v2.0/token";
}
