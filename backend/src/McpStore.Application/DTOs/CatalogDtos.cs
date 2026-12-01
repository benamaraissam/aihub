using System.Text.Json.Nodes;
using McpStore.Domain.Enums;
using McpStore.Domain.ValueObjects;

namespace McpStore.Application.DTOs;

public sealed record PageDto<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public sealed record CategoryDto
{
    public Guid Id { get; init; }

    public required string Slug { get; init; }

    public required string Name { get; init; }

    public string? Description { get; init; }

    public string? Icon { get; init; }

    public int ServerCount { get; init; }

    public int SkillCount { get; init; }
}

public sealed record TagCountDto(string Tag, int Count);

public sealed record ServerVersionDto
{
    public Guid Id { get; init; }

    public required string Version { get; init; }

    public string? Changelog { get; init; }

    public bool IsLatest { get; init; }

    public TransportType Transport { get; init; }

    public PackageRegistry RegistryType { get; init; }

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

    public DateTimeOffset CreatedAt { get; init; }
}

public record ServerSummaryDto
{
    public Guid Id { get; init; }

    public required string Name { get; init; }

    public required string Slug { get; init; }

    public required string Title { get; init; }

    public required string Summary { get; init; }

    public string? IconUrl { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];

    public AuthType AuthType { get; init; }

    public PublicationStatus Status { get; init; }

    public bool IsFeatured { get; init; }

    public bool IsVerified { get; init; }

    public bool GatewayEnabled { get; init; }

    public string? GatewayUrl { get; init; }

    public Visibility Visibility { get; init; }

    public int InstallCount { get; init; }

    public double RatingAvg { get; init; }

    public int RatingCount { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public CategoryDto? Category { get; init; }

    public required UserDto Owner { get; init; }

    public ServerVersionDto? LatestVersion { get; init; }
}

public sealed record ServerDetailDto : ServerSummaryDto
{
    public string Readme { get; init; } = string.Empty;

    public string? Homepage { get; init; }

    public string? RepositoryUrl { get; init; }

    public string? License { get; init; }

    public OAuthResourceMetadata? OauthMetadata { get; init; }

    public string? ModerationNote { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public IReadOnlyList<ServerVersionDto> Versions { get; init; } = [];

    public bool Installed { get; init; }

    /// <summary>The caller's permission: <c>viewer</c>, <c>manager</c>, <c>owner</c> or <c>admin</c>.</summary>
    public AccessLevel Access { get; init; }

    /// <summary>
    /// Headers each user sets in their MCP client for this server behind the gateway (forwarded, never stored); the
    /// upstream <c>Authorization</c> is sent as <c>X-Upstream-Authorization</c>.
    /// </summary>
    public IReadOnlyList<string> ClientHeaders { get; init; } = [];
}

public sealed record ReviewDto
{
    public Guid Id { get; init; }

    public int Rating { get; init; }

    public string? Title { get; init; }

    public string? Body { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public required UserDto User { get; init; }
}

public sealed record InstallResultDto(bool Installed, int InstallCount);

public sealed record SkillFileDto
{
    public Guid Id { get; init; }

    public required string Path { get; init; }

    public int Size { get; init; }

    public bool IsBinary { get; init; }

    public bool Executable { get; init; }
}

public sealed record SkillFileContentDto
{
    public Guid Id { get; init; }

    public required string Path { get; init; }

    public int Size { get; init; }

    public bool IsBinary { get; init; }

    public bool Executable { get; init; }

    public required string Content { get; init; }
}

public sealed record SkillVersionDto
{
    public Guid Id { get; init; }

    public required string Version { get; init; }

    public bool IsLatest { get; init; }

    public string? Changelog { get; init; }

    public JsonObject Frontmatter { get; init; } = [];

    public IReadOnlyList<string> AllowedTools { get; init; } = [];

    public string? Compatibility { get; init; }

    public int TotalBytes { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public IReadOnlyList<SkillFileDto> Files { get; init; } = [];
}

public record SkillSummaryDto
{
    public Guid Id { get; init; }

    public required string Name { get; init; }

    public required string Description { get; init; }

    /// <summary>Uploaded icon (absolute URL), if any.</summary>
    public string? IconUrl { get; init; }

    public string? License { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];

    public PublicationStatus Status { get; init; }

    public Visibility Visibility { get; init; }

    public bool IsFeatured { get; init; }

    public int InstallCount { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    public CategoryDto? Category { get; init; }

    public required UserDto Owner { get; init; }

    public SkillVersionDto? LatestVersion { get; init; }
}

public sealed record SkillDetailDto : SkillSummaryDto
{
    public string? RepositoryUrl { get; init; }

    public string? ModerationNote { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public string BodyMarkdown { get; init; } = string.Empty;

    public IReadOnlyList<SkillVersionDto> Versions { get; init; } = [];

    public bool Installed { get; init; }

    /// <summary>The caller's permission: <c>viewer</c>, <c>manager</c>, <c>owner</c> or <c>admin</c>.</summary>
    public AccessLevel Access { get; init; }

    /// <summary>Git folder the skill is synchronised from (Azure DevOps).</summary>
    public SkillSourceDto? Source { get; init; }
}

/// <summary>Dry-run result of a skill validation (publish wizard).</summary>
public sealed record SkillValidationResultDto
{
    public required string Name { get; init; }

    public required string Description { get; init; }

    public string? License { get; init; }

    public IReadOnlyList<string> AllowedTools { get; init; } = [];

    public string? Compatibility { get; init; }

    public JsonObject Frontmatter { get; init; } = [];

    public IReadOnlyList<SkillValidationFileDto> Files { get; init; } = [];

    public int TotalBytes { get; init; }
}

public sealed record SkillValidationFileDto(string Path, int Size);

public sealed record MyInstallsDto(IReadOnlyList<ServerSummaryDto> Servers, IReadOnlyList<SkillSummaryDto> Skills);

public sealed record ModerationQueueDto(IReadOnlyList<ServerSummaryDto> Servers, IReadOnlyList<SkillSummaryDto> Skills);

public sealed record StatsDto(int ServersTotal, int ServersPending, int SkillsTotal, int SkillsPending, int UsersTotal, int InstallsTotal);

/// <summary>Gateway configuration change (admin). For stdio servers <c>env</c> is the process environment; for remote servers each entry is an HTTP header sent upstream.</summary>
public sealed record GatewayConfigRequest
{
    public bool Enabled { get; init; }

    public IReadOnlyDictionary<string, string> Env { get; init; } = new Dictionary<string, string>();

    public IReadOnlyList<string> RemoveEnv { get; init; } = [];
}

/// <summary>Gateway state of a server (secret values are never returned).</summary>
public sealed record GatewayConfigDto(bool Enabled, string? Url, IReadOnlyList<string> EnvKeys, bool Running, string? Error, IReadOnlyList<string> Tools, string Kind);

/// <summary>Effective icon after an upload or removal (<c>null</c> when the entry has none).</summary>
public sealed record IconDto(string? IconUrl);

/// <summary>Tools read from the running server and saved in the manifest of its latest version.</summary>
/// <param name="Version">The version whose manifest was updated.</param>
/// <param name="Tools">The tools the server exposes now.</param>
/// <param name="Source"><c>remote</c> (the remote URL, with the store's connection credentials) or <c>gateway</c> (the hosted process).</param>
public sealed record ServerToolsDto(string Version, IReadOnlyList<ToolDefinition> Tools, string Source);

/// <summary>Store name and naming defaults (<c>Store:Organization</c>).</summary>
public sealed record StoreInfoDto(string AppName, string Organization, string ServerNamespace);
