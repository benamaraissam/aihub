using System.Text.Json.Nodes;
using McpStore.Domain.Enums;
using McpStore.Domain.ValueObjects;

namespace McpStore.Application.DTOs;

public sealed record ServerVersionRequest
{
    public string Version { get; init; } = string.Empty;

    public string? Changelog { get; init; }

    public TransportType Transport { get; init; } = TransportType.Stdio;

    public PackageRegistry RegistryType { get; init; } = PackageRegistry.Npm;

    public string? PackageIdentifier { get; init; }

    public string? RemoteUrl { get; init; }

    public string? RuntimeHint { get; init; }

    public IReadOnlyList<string> RunArgs { get; init; } = [];

    public IReadOnlyList<EnvVarDefinition> EnvVars { get; init; } = [];

    public IReadOnlyList<HeaderDefinition> Headers { get; init; } = [];

    public IReadOnlyList<ToolDefinition> Tools { get; init; } = [];

    public IReadOnlyList<JsonObject> Resources { get; init; } = [];

    public IReadOnlyList<JsonObject> Prompts { get; init; } = [];

    public IReadOnlyList<string> BundledSkills { get; init; } = [];
}

/// <summary>Replaces the Agent Skills bundled with a server's latest version.</summary>
public sealed record BundledSkillsRequest
{
    public IReadOnlyList<string> BundledSkills { get; init; } = [];
}

public sealed record ServerCreateRequest
{
    public string Name { get; init; } = string.Empty;

    public string Title { get; init; } = string.Empty;

    public string Summary { get; init; } = string.Empty;

    public string Readme { get; init; } = string.Empty;

    public string? IconUrl { get; init; }

    public string? Homepage { get; init; }

    public string? RepositoryUrl { get; init; }

    public string? License { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];

    public string? CategorySlug { get; init; }

    /// <summary>Declared authentication; omitted, it is derived (a package with a secret variable is an API key server).
    /// For remote servers the Connection settings keep it up to date.</summary>
    public AuthType? AuthType { get; init; }

    public OAuthResourceMetadata? OauthMetadata { get; init; }

    /// <summary><c>public</c> (listed for everyone after moderation) or <c>private</c> (owner, shares, admins).</summary>
    public Visibility Visibility { get; init; } = Visibility.Public;

    public ServerVersionRequest? InitialVersion { get; init; }
}

/// <summary>Partial update; <c>null</c> leaves a field unchanged (empty <c>category_slug</c> clears the category).</summary>
public sealed record ServerUpdateRequest
{
    public string? Title { get; init; }

    public string? Summary { get; init; }

    public string? Readme { get; init; }

    public string? IconUrl { get; init; }

    public string? Homepage { get; init; }

    public string? RepositoryUrl { get; init; }

    public string? License { get; init; }

    public IReadOnlyList<string>? Tags { get; init; }

    public string? CategorySlug { get; init; }

    public AuthType? AuthType { get; init; }

    public OAuthResourceMetadata? OauthMetadata { get; init; }

    public Visibility? Visibility { get; init; }
}

public sealed record ReviewRequest
{
    public int Rating { get; init; }

    public string? Title { get; init; }

    public string? Body { get; init; }
}

public sealed record SkillFileRequest
{
    public string Path { get; init; } = string.Empty;

    public string Content { get; init; } = string.Empty;

    public bool IsBinary { get; init; }

    public bool Executable { get; init; }
}

public sealed record SkillPublishRequest
{
    public string Version { get; init; } = "1.0.0";

    public string? Changelog { get; init; }

    public IReadOnlyList<SkillFileRequest> Files { get; init; } = [];

    public IReadOnlyList<string> Tags { get; init; } = [];

    public string? CategorySlug { get; init; }

    public string? RepositoryUrl { get; init; }

    /// <summary>Visibility of a new skill (ignored for new versions of an existing one; default public).</summary>
    public Visibility? Visibility { get; init; }
}

public sealed record SkillUpdateRequest
{
    public IReadOnlyList<string>? Tags { get; init; }

    public string? CategorySlug { get; init; }

    public string? RepositoryUrl { get; init; }

    public Visibility? Visibility { get; init; }
}

public sealed record ModerationRequest
{
    public PublicationStatus Status { get; init; }

    public string? Note { get; init; }

    public bool? IsFeatured { get; init; }

    public bool? IsVerified { get; init; }
}
