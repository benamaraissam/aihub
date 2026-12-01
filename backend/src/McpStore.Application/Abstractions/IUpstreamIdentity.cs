using McpStore.Application.Auth;

namespace McpStore.Application.Abstractions;

/// <summary>A sign-in provider the authorization server can send users to.</summary>
public sealed record UpstreamProvider(string Name, string DisplayName);

/// <summary>Parameters of the authorization request the store sends to a provider (the store is its client).</summary>
public sealed record UpstreamAuthorizeParameters(string RedirectUri, string State, string CodeChallenge, string Nonce);

/// <summary>An authorization code the provider returned to the store's callback.</summary>
public sealed record UpstreamCodeRedemption(string Code, string CodeVerifier, string RedirectUri, string Nonce);

/// <summary>
/// The outcome of a sign-in or refresh at the provider. <see cref="Principal"/> is <c>null</c> when a refresh response
/// carried no ID token (the account is still valid, its claims are unknown).
/// </summary>
public sealed record UpstreamSignIn(IdentityPrincipal? Principal, string? RefreshToken);

/// <summary>
/// The store acting as an OAuth client of the configured sign-in providers (Entra ID, Duende, OIDC, dev IdP): one
/// confidential client registration per provider, whatever the number of MCP client apps. Implemented in the API layer.
/// </summary>
public interface IUpstreamIdentity
{
    /// <summary>Enabled providers, in button order.</summary>
    IReadOnlyList<UpstreamProvider> Providers { get; }

    Task<Uri> AuthorizeUrlAsync(string provider, UpstreamAuthorizeParameters parameters, CancellationToken cancellationToken);

    /// <summary>Redeems the code and validates the ID token (signature, issuer, audience, nonce).</summary>
    /// <exception cref="UpstreamRejectedException">The provider refused the code or returned an invalid ID token.</exception>
    /// <exception cref="Exceptions.UpstreamException">The provider could not be reached.</exception>
    Task<UpstreamSignIn> RedeemCodeAsync(string provider, UpstreamCodeRedemption redemption, CancellationToken cancellationToken);

    /// <summary>Redeems the provider refresh token (proves the account is still enabled, refreshes roles).</summary>
    /// <exception cref="UpstreamRejectedException">The provider refused the refresh token: the user must sign in again.</exception>
    /// <exception cref="Exceptions.UpstreamException">The provider could not be reached.</exception>
    Task<UpstreamSignIn> RefreshAsync(string provider, string refreshToken, CancellationToken cancellationToken);
}

/// <summary>The sign-in provider refused a code or refresh token, or returned an invalid ID token.</summary>
public sealed class UpstreamRejectedException(string message) : Exception(message);
