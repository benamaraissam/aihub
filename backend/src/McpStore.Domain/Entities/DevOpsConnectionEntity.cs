using McpStore.Domain.Enums;

namespace McpStore.Domain.Entities;

/// <summary>A user's Azure DevOps connection (OAuth tokens or a PAT), encrypted at rest.</summary>
public class DevOpsConnectionEntity : EntityBase
{
    public Guid UserId { get; set; }

    public UserEntity? User { get; set; }

    public DevOpsCredentialKind Kind { get; set; }

    /// <summary>Organization of a PAT (OAuth connections list the user's organizations).</summary>
    public string? Organization { get; set; }

    /// <summary>Display name of the Azure DevOps profile.</summary>
    public string? AccountName { get; set; }

    /// <summary>Protected dictionary: <c>access_token</c> / <c>refresh_token</c>, or <c>pat</c>.</summary>
    public required string SecretsProtected { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
