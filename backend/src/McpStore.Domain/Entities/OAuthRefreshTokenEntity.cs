namespace McpStore.Domain.Entities;

/// <summary>
/// One refresh token of a <see cref="OAuthGrantEntity"/>. Tokens rotate: using one marks it rotated and issues the
/// next; presenting a rotated token again is treated as theft and revokes the whole grant (OAuth 2.1 §4.3.1).
/// Only the SHA-256 hash is stored.
/// </summary>
public class OAuthRefreshTokenEntity : EntityBase
{
    public Guid GrantId { get; set; }

    public OAuthGrantEntity? Grant { get; set; }

    public required string TokenHash { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? RotatedAt { get; set; }
}
