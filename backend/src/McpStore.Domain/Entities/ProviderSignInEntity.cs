namespace McpStore.Domain.Entities;

/// <summary>
/// A user's renewable sign-in at a provider, kept for the store website: when the user signs in to the website, the
/// store's backend application exchanges the browser's access token once (On-Behalf-Of) for a refresh token of its own,
/// so that On-Behalf-Of and token exchange work from the website (for example <b>Test connection</b>) without an MCP
/// client. One per user and provider; replaced at every website sign-in, removed at sign-out.
/// </summary>
public class ProviderSignInEntity : EntityBase
{
    public Guid UserId { get; set; }

    public UserEntity? User { get; set; }

    /// <summary>Sign-in provider (<c>AuthProviders:&lt;name&gt;</c>, normalized name).</summary>
    public required string Provider { get; set; }

    /// <summary>The backend application's refresh token for the user, encrypted (<c>ISecretProtector</c>).</summary>
    public required string RefreshTokenProtected { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
