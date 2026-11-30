namespace McpStore.Domain.Entities;

/// <summary>Personal access token (<c>mcps_…</c>) for CLIs and headless MCP clients. Only the SHA-256 hash is stored.</summary>
public class ApiTokenEntity : EntityBase
{
    public const string Prefix = "mcps_";

    public Guid UserId { get; set; }

    public UserEntity? User { get; set; }

    public required string Name { get; set; }

    public required string TokenHash { get; set; }

    /// <summary>First characters of the raw token, shown in the UI to recognise it.</summary>
    public required string DisplayPrefix { get; set; }

    public List<string> Scopes { get; set; } = [];

    public DateTimeOffset? ExpiresAt { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }

    public bool IsExpired(DateTimeOffset now) => ExpiresAt is { } expires && expires < now;
}
