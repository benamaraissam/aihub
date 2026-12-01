namespace McpStore.Domain.ValueObjects;

/// <summary>Where a skill is synchronised from (an Azure DevOps git folder).</summary>
public sealed class SkillSource
{
    public string Provider { get; set; } = "azure_devops";

    public required string Organization { get; set; }

    public required string Project { get; set; }

    public required string RepositoryId { get; set; }

    public required string RepositoryName { get; set; }

    public required string Branch { get; set; }

    /// <summary>Folder that contains SKILL.md (<c>/</c> for the repository root).</summary>
    public required string Path { get; set; }

    public string? LastCommit { get; set; }

    /// <summary>Publish a new version automatically when the folder changes.</summary>
    public bool AutoUpdate { get; set; }

    public DateTimeOffset? LastSyncAt { get; set; }

    public string? LastError { get; set; }

    /// <summary>The user whose Azure DevOps connection is used to synchronise.</summary>
    public Guid SyncUserId { get; set; }
}
