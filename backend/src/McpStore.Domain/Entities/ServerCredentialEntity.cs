namespace McpStore.Domain.Entities;

/// <summary>A user's own credential for a remote server (API key or OAuth tokens), encrypted at rest.</summary>
public class ServerCredentialEntity : EntityBase
{
    public Guid ServerId { get; set; }

    public ServerEntity? Server { get; set; }

    public Guid UserId { get; set; }

    public UserEntity? User { get; set; }

    /// <summary>Protected dictionary: <c>api_key</c>, or <c>access_token</c> / <c>refresh_token</c>.</summary>
    public required string SecretsProtected { get; set; }

    /// <summary>Access token expiry (OAuth).</summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
