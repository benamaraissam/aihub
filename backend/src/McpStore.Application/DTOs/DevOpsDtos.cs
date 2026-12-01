using System.Text.Json.Serialization;
using McpStore.Domain.Enums;

namespace McpStore.Application.DTOs;

/// <summary>The caller's Azure DevOps connection.</summary>
public sealed record DevOpsStatusDto
{
    /// <summary>The store has an Entra app (client id + secret) for the OAuth sign-in.</summary>
    [JsonPropertyName("oauth_available")]
    public bool OAuthAvailable { get; init; }

    public bool Connected { get; init; }

    public DevOpsCredentialKind? Kind { get; init; }

    public string? Organization { get; init; }

    public string? AccountName { get; init; }

    public DateTimeOffset? ExpiresAt { get; init; }

    /// <summary>Redirect URI to register on the Entra app (Web platform).</summary>
    public string? RedirectUri { get; init; }
}

public sealed record DevOpsPatRequest
{
    public string Organization { get; init; } = string.Empty;

    public string Token { get; init; } = string.Empty;
}

/// <summary>A folder with a SKILL.md found in a repository.</summary>
public sealed record DevOpsSkillCandidateDto(string Path, string? Name, string? Description, string? Error, string? ExistingSkill, bool SyncedFromHere);

public sealed record DevOpsImportRequest
{
    public string Organization { get; init; } = string.Empty;

    public string Project { get; init; } = string.Empty;

    public string RepositoryId { get; init; } = string.Empty;

    public string Branch { get; init; } = string.Empty;

    /// <summary>Folder that contains SKILL.md.</summary>
    public string Path { get; init; } = "/";

    public bool AutoUpdate { get; init; } = true;

    public Visibility? Visibility { get; init; }

    public string? CategorySlug { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];
}

public sealed record SkillSourceDto(
    string Provider,
    string Organization,
    string Project,
    string Repository,
    string Branch,
    string Path,
    string? LastCommit,
    bool AutoUpdate,
    DateTimeOffset? LastSyncAt,
    string? LastError,
    string WebUrl);

public sealed record SkillSourceUpdateRequest
{
    public bool AutoUpdate { get; init; }
}

public sealed record SkillSyncResultDto(bool Updated, string? Version, string? Commit, string? Error);

public sealed record DevOpsCallbackRequest
{
    public string Code { get; init; } = string.Empty;

    public string State { get; init; } = string.Empty;
}
