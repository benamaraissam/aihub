using McpStore.Application.Auth;

namespace McpStore.Application.Abstractions;

/// <summary>A sign-in provider the authorization server can send users to.</summary>
public sealed record UpstreamProvider(string Name, string DisplayName);

/// <summary>The user's current tokens at their sign-in provider (the subject of an RFC 8693 token exchange).</summary>
public sealed record UpstreamSubjectToken(string AccessToken, string? IdToken, string RefreshToken);

/// <summary>Parameters of the authorization request the store sends to a provider (the store is its client).</summary>
public sealed record UpstreamAuthorizeParameters(string RedirectUri, string State, string CodeChallenge, string Nonce);

/// <summary>An authorization code the provider returned to the store's callback.</summary>
public sealed record UpstreamCodeRedemption(string Code, string CodeVerifier, string RedirectUri, string Nonce);

/// <summary>
/// The outcome of a sign-in or refresh at the provider. <see cref="Principal"/> is <c>null</c> when a refresh response
/// carried no ID token (the account is still valid, its claims are unknown).
/// </summary>
public sealed record UpstreamSignIn(IdentityPrincipal? Principal, string? RefreshToken);

/// <summary>A token of another API obtained On-Behalf-Of the user, and the user's (possibly rotated) refresh token.</summary>
public sealed record UpstreamDelegation(string AccessToken, int? ExpiresIn, string RefreshToken);

/// <summary>A token of another API obtained On-Behalf-Of the user from an access token the caller presented.</summary>
public sealed record UpstreamOnBehalfOf(string AccessToken, int? ExpiresIn);

/// <summary>An app-only token of the store's own application (client credentials).</summary>
public sealed record UpstreamAppToken(string AccessToken, int? ExpiresIn);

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

    /// <summary>
    /// On-Behalf-Of (<c>urn:ietf:params:oauth:grant-type:jwt-bearer</c>, Entra ID): the refresh token gives an access
    /// token for the store's own API (the assertion), exchanged for a token of <paramref name="scope"/>.
    /// </summary>
    /// <exception cref="UpstreamSignInException">The refresh token could not be renewed: the user must sign in again.</exception>
    /// <exception cref="UpstreamRejectedException">The exchange was refused (missing consent…).</exception>
    /// <exception cref="Exceptions.UpstreamException">The provider could not be reached or the store is misconfigured.</exception>
    Task<UpstreamDelegation> OnBehalfOfAsync(string provider, string refreshToken, string scope, CancellationToken cancellationToken);

    /// <summary>
    /// On-Behalf-Of from an access token the caller presented to the store (the assertion as is, no stored sign-in):
    /// <c>null</c> when the provider cannot (not Entra ID, no client secret, or the token was issued for another
    /// application than the store's backend app).
    /// </summary>
    /// <exception cref="UpstreamRejectedException">The exchange was refused (missing consent, expired assertion…).</exception>
    /// <exception cref="Exceptions.UpstreamException">The provider could not be reached or the store is misconfigured.</exception>
    Task<UpstreamOnBehalfOf?> OnBehalfOfCallerAsync(string provider, string accessToken, string scope, CancellationToken cancellationToken);

    /// <summary>The user's fresh access token (and ID token) at the provider, from their refresh token.</summary>
    /// <exception cref="UpstreamSignInException">The provider refused the refresh token: the user must sign in again.</exception>
    /// <exception cref="Exceptions.UpstreamException">The provider could not be reached.</exception>
    Task<UpstreamSubjectToken> SubjectTokenAsync(string provider, string refreshToken, CancellationToken cancellationToken);

    /// <summary>
    /// Website sign-in: exchanges the access token the browser got for the store's backend application (On-Behalf-Of)
    /// for a refresh token of that application, so that the website can act as the user later. <c>null</c> when the
    /// provider cannot (not Entra ID, no client secret, or the token was issued for another application).
    /// </summary>
    /// <exception cref="UpstreamRejectedException">The provider refused.</exception>
    /// <exception cref="Exceptions.UpstreamException">The provider could not be reached or refused for a configuration reason.</exception>
    Task<string?> WebSignInRefreshTokenAsync(string provider, string accessToken, CancellationToken cancellationToken);

    /// <summary>The enabled provider whose tokens <paramref name="issuer"/> issues, if any.</summary>
    bool IsProviderIssuer(string? issuer);

    /// <summary>Client id of the store's own application (the first provider with a <c>ClientSecret</c>), if any.</summary>
    string? AppClientId { get; }

    /// <summary>Client credentials grant with the store's own application (its <c>ClientId</c> / <c>ClientSecret</c>).</summary>
    /// <exception cref="Exceptions.UpstreamException">No provider has a secret, or the provider refused or failed.</exception>
    Task<UpstreamAppToken> AppTokenAsync(string scope, CancellationToken cancellationToken);
}

/// <summary>The sign-in provider refused a code or refresh token, or returned an invalid ID token.</summary>
public sealed class UpstreamRejectedException(string message) : Exception(message);

/// <summary>
/// The user's stored sign-in at the provider could not be renewed (expired, revoked, or obtained by another
/// application, e.g. before the store's backend app changed): the user must sign in again.
/// </summary>
public sealed class UpstreamSignInException(string message) : Exception(message);
