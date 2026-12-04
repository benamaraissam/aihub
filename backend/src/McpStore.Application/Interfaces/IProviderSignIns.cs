namespace McpStore.Application.Interfaces;

/// <summary>
/// The user's renewable sign-in for the store website (see <c>ProviderSignInEntity</c>): kept at every website sign-in
/// so that On-Behalf-Of and token exchange work from the website, forgotten at sign-out.
/// </summary>
public interface IProviderSignIns
{
    /// <summary>
    /// Exchanges the browser's access token for the backend application's refresh token and stores it encrypted.
    /// Best effort: never fails the sign-in (nothing is kept when the provider cannot or refuses).
    /// </summary>
    Task KeepAsync(Guid userId, string provider, string? accessToken, CancellationToken cancellationToken = default);

    /// <summary>Removes the user's website sign-ins (sign-out).</summary>
    Task ForgetAsync(Guid userId, CancellationToken cancellationToken = default);
}
