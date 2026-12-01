namespace McpStore.Application.Options;

/// <summary>Platform behaviour (<c>Store</c> configuration section).</summary>
public sealed class StoreOptions
{
    public const string SectionName = "Store";

    public string AppName { get; set; } = "MCP Store";

    /// <summary>Externally reachable base URL of the API (OAuth resource metadata, gateway and marketplace URLs).</summary>
    public string PublicUrl { get; set; } = "http://127.0.0.1:5080";

    /// <summary>
    /// Base URL of icon links (<c>/api/icons/…</c>), defaults to <see cref="PublicUrl"/>. VS Code only loads https
    /// images, so a local http deployment can point icons at an https endpoint of the same API.
    /// </summary>
    public string? IconBaseUrl { get; set; }

    /// <summary>Base URL of the web UI (links in generated plugins).</summary>
    public string FrontendUrl { get; set; } = "http://127.0.0.1:4200";

    /// <summary>New publications need admin approval before being listed.</summary>
    public bool RequireModeration { get; set; } = true;

    public int MaxSkillFileBytes { get; set; } = 512 * 1024;

    public int MaxSkillTotalBytes { get; set; } = 20 * 1024 * 1024;

    /// <summary>Name of the generated Claude Code / VS Code plugin marketplace.</summary>
    public string MarketplaceName { get; set; } = "mcp-store";

    /// <summary>Where generated artefacts (marketplace git repository, dev IdP key) are stored.</summary>
    public string DataDirectory { get; set; } = "./data";

    /// <summary>
    /// Organization name used in default registry names: new MCP servers are suggested as
    /// <c>io.&lt;organization&gt;.mcp/&lt;slug&gt;</c>. Defaults to <see cref="MarketplaceName"/>.
    /// </summary>
    public string? Organization { get; set; }

    /// <summary>The organization as a reverse-DNS label: lowercase letters, digits, hyphens (dots kept between labels).</summary>
    public string OrganizationLabel
    {
        get
        {
            var labels = (string.IsNullOrWhiteSpace(Organization) ? MarketplaceName : Organization)
                .ToLowerInvariant()
                .Split('.', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => string.Join('-', l.Split(l.Where(c => !char.IsAsciiLetterOrDigit(c)).Distinct().ToArray(), StringSplitOptions.RemoveEmptyEntries)))
                .Where(l => l.Length > 0)
                .ToList();
            return labels.Count > 0 ? string.Join('.', labels) : "store";
        }
    }

    /// <summary>Namespace of default MCP server names, e.g. <c>io.contoso.mcp</c>.</summary>
    public string ServerNamespace => $"io.{OrganizationLabel}.mcp";

    public string PublicBase => PublicUrl.TrimEnd('/');

    public string FrontendBase => FrontendUrl.TrimEnd('/');

    public string GatewayUrl(string slug) => $"{PublicBase}/gateway/{slug}/mcp";

    public string IconUrl(Guid iconId) => $"{(string.IsNullOrWhiteSpace(IconBaseUrl) ? PublicBase : IconBaseUrl.TrimEnd('/'))}/api/icons/{iconId:N}";
}
