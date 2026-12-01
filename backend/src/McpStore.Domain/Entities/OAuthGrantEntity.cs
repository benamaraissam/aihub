namespace McpStore.Domain.Entities;

/// <summary>
/// What a user allowed a client to do: access one MCP resource (<c>{store}/mcp</c> or a gateway endpoint) with some
/// scopes. A grant is created when an authorization code is redeemed and owns a family of rotating refresh tokens;
/// revoking it (user, admin, refresh token reuse, upstream account disabled) invalidates every token of the family,
/// including access tokens already issued, which are checked against their grant on each request.
/// </summary>
public class OAuthGrantEntity : EntityBase
{
    public Guid OAuthClientId { get; set; }

    public OAuthClientEntity? Client { get; set; }

    public Guid UserId { get; set; }

    public UserEntity? User { get; set; }

    /// <summary>Audience of the access tokens (RFC 8707 resource indicator).</summary>
    public required string Resource { get; set; }

    /// <summary>Granted scopes, space separated.</summary>
    public required string Scope { get; set; }

    /// <summary>Sign-in provider the user authenticated with (<c>Auth:Providers:&lt;name&gt;</c>).</summary>
    public required string Provider { get; set; }

    /// <summary>
    /// The provider's refresh token, encrypted. Redeemed on every store refresh so that a user disabled (or whose roles
    /// changed) in Entra ID / Duende is noticed within one access token lifetime.
    /// </summary>
    public string? UpstreamRefreshTokenProtected { get; set; }

    /// <summary>Roles of the user at the last sign-in or refresh, copied into access tokens.</summary>
    public List<string> Roles { get; set; } = [];

    /// <summary>Absolute end of the grant; refreshing never extends it.</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? LastRefreshedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public string? RevokedReason { get; set; }

    public ICollection<OAuthRefreshTokenEntity> RefreshTokens { get; } = new List<OAuthRefreshTokenEntity>();

    public bool IsActive(DateTimeOffset now) => RevokedAt is null && ExpiresAt > now;

    public void Revoke(DateTimeOffset now, string reason)
    {
        if (RevokedAt is null)
        {
            RevokedAt = now;
            RevokedReason = reason;
        }
    }
}
