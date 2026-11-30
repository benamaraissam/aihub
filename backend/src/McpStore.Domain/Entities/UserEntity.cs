namespace McpStore.Domain.Entities;

/// <summary>A person known to the store, keyed by the identity provider's issuer + subject.</summary>
public class UserEntity : EntityBase
{
    public required string Issuer { get; set; }

    public required string Subject { get; set; }

    public required string Username { get; set; }

    public string? DisplayName { get; set; }

    public string? Email { get; set; }

    public string? AvatarUrl { get; set; }

    /// <summary>Mirrors the identity provider's role assignment at last sign-in.</summary>
    public bool IsAdmin { get; set; }

    public DateTimeOffset LastLoginAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<ApiTokenEntity> ApiTokens { get; } = new List<ApiTokenEntity>();
}
