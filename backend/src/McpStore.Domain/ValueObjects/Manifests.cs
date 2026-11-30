using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace McpStore.Domain.ValueObjects;

/// <summary>Environment variable a stdio server expects.</summary>
public sealed record EnvVarDefinition
{
    public required string Name { get; init; }
    public string? Description { get; init; }
    public bool Required { get; init; }
    public bool Secret { get; init; }
    public string? Default { get; init; }
}

/// <summary>HTTP header a remote server expects (value is a placeholder, never a secret).</summary>
public sealed record HeaderDefinition
{
    public required string Name { get; init; }
    public string? Value { get; init; }
    public string? Description { get; init; }
    public bool Secret { get; init; }
}

/// <summary>Tool advertised by a server (manifest, informational).</summary>
public sealed record ToolDefinition
{
    public required string Name { get; init; }
    public string? Description { get; init; }

    [JsonPropertyName("inputSchema")]
    public JsonObject? InputSchema { get; init; }
}

/// <summary>Subset of RFC 9728 OAuth 2.0 Protected Resource Metadata a remote server can declare.</summary>
public sealed record OAuthResourceMetadata
{
    public string? Resource { get; init; }
    public IReadOnlyList<string> AuthorizationServers { get; init; } = [];
    public IReadOnlyList<string> ScopesSupported { get; init; } = [];
    public IReadOnlyList<string> BearerMethodsSupported { get; init; } = ["header"];
    public string? ResourceDocumentation { get; init; }
}
