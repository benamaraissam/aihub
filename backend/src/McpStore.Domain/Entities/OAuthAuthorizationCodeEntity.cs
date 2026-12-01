namespace McpStore.Domain.Entities;

/// <summary>
/// A short-lived, single-use authorization code issued to a client after the user signed in upstream. Only the
/// SHA-256 hash is stored. Redeeming it twice revokes the grant created by the first redemption (RFC 6749 §4.1.2).
/// </summary>
public class OAuthAuthorizationCodeEntity : EntityBase
{
    public required string CodeHash { get; set; }

    public Guid OAuthClientId { get; set; }

    public OAuthClientEntity? Client { get; set; }

    public Guid UserId { get; set; }

    public UserEntity? User { get; set; }

    public required string RedirectUri { get; set; }

    public required string Resource { get; set; }

    public required string Scope { get; set; }

    /// <summary>PKCE S256 challenge sent by the client.</summary>
    public required string CodeChallenge { get; set; }

    public required string Provider { get; set; }

    public string? UpstreamRefreshTokenProtected { get; set; }

    public List<string> Roles { get; set; } = [];

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? RedeemedAt { get; set; }

    /// <summary>Grant created by the redemption (revoked if the code is replayed).</summary>
    public Guid? GrantId { get; set; }
}
