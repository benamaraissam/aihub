namespace McpStore.Infrastructure.Gateway;

/// <summary>Store gateway settings (<c>Gateway</c> section).</summary>
public sealed class GatewayOptions
{
    public const string SectionName = "Gateway";

    /// <summary>Stops upstreams that served no request for this long.</summary>
    public TimeSpan IdleTimeout { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>Maximum time to start an upstream and complete the MCP handshake (npx/uvx may download packages).</summary>
    public TimeSpan StartTimeout { get; set; } = TimeSpan.FromMinutes(2);

    /// <summary>Host environment variables passed to hosted stdio processes (everything else is withheld).</summary>
    public IList<string> PassthroughEnvironment { get; } =
    [
        "PATH", "HOME", "TMPDIR", "TEMP", "TMP", "LANG", "LC_ALL", "SYSTEMROOT", "USERPROFILE", "APPDATA", "LOCALAPPDATA",
        "NVM_DIR", "UV_CACHE_DIR", "UV_TOOL_DIR", "XDG_CACHE_HOME", "npm_config_cache", "DOTNET_ROOT", "DOTNET_CLI_HOME", "NUGET_PACKAGES",
    ];
}
