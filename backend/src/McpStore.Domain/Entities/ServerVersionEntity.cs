using System.Text.Json.Nodes;
using McpStore.Domain.Enums;
using McpStore.Domain.ValueObjects;

namespace McpStore.Domain.Entities;

/// <summary>An immutable published version of a server: distribution + capability manifest.</summary>
public class ServerVersionEntity : EntityBase
{
    public Guid ServerId { get; set; }

    public ServerEntity? Server { get; set; }

    public required string Version { get; set; }

    public string? Changelog { get; set; }

    public bool IsLatest { get; set; } = true;

    public TransportType Transport { get; set; } = TransportType.Stdio;

    public PackageRegistry RegistryType { get; set; } = PackageRegistry.Npm;

    /// <summary>e.g. <c>@acme/mcp-weather</c>, <c>acme-weather</c>, <c>ghcr.io/acme/weather</c>.</summary>
    public string? PackageIdentifier { get; set; }

    public string? RemoteUrl { get; set; }

    /// <summary>npx, uvx, docker, dnx… (derived from the registry when empty).</summary>
    public string? RuntimeHint { get; set; }

    public List<string> RunArgs { get; set; } = [];

    public List<EnvVarDefinition> EnvVars { get; set; } = [];

    public List<HeaderDefinition> Headers { get; set; } = [];

    public List<ToolDefinition> Tools { get; set; } = [];

    public List<JsonObject> Resources { get; set; } = [];

    public List<JsonObject> Prompts { get; set; } = [];

    /// <summary>Names of skills this server ships or relies on.</summary>
    public List<string> BundledSkills { get; set; } = [];

    /// <summary>Remote distribution (no local process): a remote registry entry or an HTTP transport.</summary>
    public bool IsRemote => RegistryType == PackageRegistry.Remote || Transport != TransportType.Stdio;
}
