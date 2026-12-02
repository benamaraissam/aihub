using System.Globalization;
using System.Security.Cryptography;
using McpStore.Application.Abstractions;
using McpStore.Application.Exceptions;
using McpStore.Application.Interfaces;
using McpStore.Application.Options;
using McpStore.Domain.Entities;
using McpStore.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace McpStore.Application.OAuth;

/// <summary>
/// The authorization endpoint of the store, in three steps:
/// <list type="number">
/// <item><see cref="PrepareAsync"/> validates the client's request and returns what the consent page shows.</item>
/// <item><see cref="StartAsync"/> (the user clicked a sign-in provider) sends the user to that provider, the store being
/// its confidential client, with the client's request sealed in the <c>state</c>.</item>
/// <item><see cref="CompleteAsync"/> (the provider's redirect) redeems the provider's code, provisions the user and
/// returns the client's redirect URI with a store authorization code.</item>
/// </list>
/// </summary>
public interface IOAuthAuthorizationService
{
    /// <exception cref="OAuthException">Invalid request (with <see cref="OAuthException.RedirectUri"/> once the client's redirect URI is trusted).</exception>
    Task<AuthorizationPrompt> PrepareAsync(AuthorizeRequest request, CancellationToken cancellationToken = default);

    /// <param name="request">The request, posted back by the consent page.</param>
    /// <param name="provider">The chosen sign-in provider.</param>
    /// <param name="browserBinding">Random value the caller stores in a cookie: <see cref="CompleteAsync"/> requires it back.</param>
    /// <param name="cancellationToken">Cancellation.</param>
    /// <returns>The provider's authorization URL.</returns>
    Task<Uri> StartAsync(AuthorizeRequest request, string provider, string browserBinding, CancellationToken cancellationToken = default);

    /// <returns>
    /// The client's redirect URI with <c>code</c> (or <c>error</c>), <c>state</c> and <c>iss</c>; or, when the user still has
    /// to connect their account to the gateway server they signed in for, that server's authorization URL (the browser
    /// binding must then be kept for <see cref="IUserConnectionFlow.CallbackAsync"/>).
    /// </returns>
    Task<AuthorizationStep> CompleteAsync(UpstreamCallback callback, string? browserBinding, CancellationToken cancellationToken = default);
}

/// <summary>Where the browser goes after the provider callback; <see cref="KeepsBrowserBinding"/> when the sign-in continues.</summary>
public sealed record AuthorizationStep(Uri Target, bool KeepsBrowserBinding);

internal sealed partial class OAuthAuthorizationService(
    IStoreDbContext db,
    IOAuthClientRegistry clients,
    IUpstreamIdentity upstream,
    IUserProvisioningService provisioning,
    IUserConnectionFlow userConnections,
    ISecretProtector secrets,
    IOptions<OAuthServerOptions> oauthOptions,
    IOptions<StoreOptions> storeOptions,
    TimeProvider clock,
    ILogger<OAuthAuthorizationService> logger) : IOAuthAuthorizationService
{
    private const string StateKind = "mcp-oauth-authorize";

    /// <summary>Time the user has to sign in at the provider.</summary>
    private static readonly TimeSpan SignInLifetime = TimeSpan.FromMinutes(10);

    private OAuthServerOptions Options => oauthOptions.Value;

    private string Issuer => storeOptions.Value.PublicBase;

    public async Task<AuthorizationPrompt> PrepareAsync(AuthorizeRequest request, CancellationToken cancellationToken = default)
    {
        var valid = await ValidateAsync(request, cancellationToken);
        return new AuthorizationPrompt
        {
            ClientName = valid.Client.Name,
            ClientId = valid.Client.ClientId,
            ClientUri = valid.Client.ClientUri,
            LogoUri = valid.Client.LogoUri,
            RedirectHost = RedirectHost(valid.RedirectUri),
            Resource = valid.Resource,
            Scope = valid.Scope,
            Providers = upstream.Providers,
        };
    }

    public async Task<Uri> StartAsync(AuthorizeRequest request, string provider, string browserBinding, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(browserBinding);
        var valid = await ValidateAsync(request, cancellationToken);
        var chosen = upstream.Providers.FirstOrDefault(p => string.Equals(p.Name, provider, StringComparison.OrdinalIgnoreCase))
            ?? throw Redirect(valid, OAuthErrors.InvalidRequest, "Unknown sign-in provider");

        var verifier = Pkce.NewVerifier();
        var nonce = SecureTokens.Create();
        var state = secrets.Protect(new Dictionary<string, string>
        {
            [StateKeys.Kind] = StateKind,
            [StateKeys.ClientId] = valid.Client.ClientId,
            [StateKeys.RedirectUri] = valid.RedirectUri,
            [StateKeys.ClientState] = valid.State ?? string.Empty,
            [StateKeys.CodeChallenge] = valid.CodeChallenge,
            [StateKeys.Resource] = valid.Resource,
            [StateKeys.Scope] = valid.Scope,
            [StateKeys.Provider] = chosen.Name,
            [StateKeys.Verifier] = verifier,
            [StateKeys.Nonce] = nonce,
            [StateKeys.Binding] = SecureTokens.Hash(browserBinding),
            [StateKeys.Expires] = clock.GetUtcNow().Add(SignInLifetime).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
        });

        LogSignInStarted(logger, valid.Client.ClientId, chosen.Name);
        return await upstream.AuthorizeUrlAsync(
            chosen.Name,
            new UpstreamAuthorizeParameters(Options.ResolveCallbackUrl(storeOptions.Value), state, Pkce.Challenge(verifier), nonce),
            cancellationToken);
    }

    public async Task<AuthorizationStep> CompleteAsync(UpstreamCallback callback, string? browserBinding, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(callback);
        var state = ReadState(callback.State);

        // The client's redirect URI is trusted from here on, but only for a sign-in started in this very browser:
        // otherwise someone could make a victim complete a sign-in they started and receive the victim's code.
        if (string.IsNullOrEmpty(browserBinding) || !SecureTokens.HashEquals(browserBinding, state.Binding))
        {
            LogBindingMismatch(logger, state.ClientId);
            throw new OAuthException(OAuthErrors.AccessDenied, "This sign-in was not started in this browser (or another sign-in replaced it). Start again from your application.", 403);
        }

        if (callback.Error is { Length: > 0 } error)
        {
            throw state.Redirect(OAuthErrors.AccessDenied, $"Sign-in at {state.Provider} failed: {callback.ErrorDescription ?? error}");
        }

        if (state.ExpiresAt < clock.GetUtcNow())
        {
            throw state.Redirect(OAuthErrors.AccessDenied, "The sign-in took too long; try again");
        }

        if (string.IsNullOrEmpty(callback.Code))
        {
            throw state.Redirect(OAuthErrors.InvalidRequest, "The sign-in provider returned no code");
        }

        var client = await clients.FindAsync(state.ClientId, cancellationToken);
        if (client is not { Status: OAuthClientStatus.Active } || !RedirectUriPolicy.Matches(client.RedirectUris, state.RedirectUri))
        {
            throw new OAuthException(OAuthErrors.UnauthorizedClient, "This application is no longer allowed to sign in");
        }

        UpstreamSignIn signIn;
        try
        {
            signIn = await upstream.RedeemCodeAsync(
                state.Provider,
                new UpstreamCodeRedemption(callback.Code, state.Verifier, Options.ResolveCallbackUrl(storeOptions.Value), state.Nonce),
                cancellationToken);
        }
        catch (UpstreamRejectedException ex)
        {
            LogUpstreamRejected(logger, state.Provider, ex.Message);
            throw state.Redirect(OAuthErrors.AccessDenied, $"Sign-in at {state.Provider} was rejected: {ex.Message}");
        }
        catch (UpstreamException ex)
        {
            throw state.Redirect(OAuthErrors.TemporarilyUnavailable, ex.Message);
        }

        if (signIn.Principal is null)
        {
            throw state.Redirect(OAuthErrors.ServerError, "The sign-in provider returned no ID token");
        }

        var user = await provisioning.UpsertAsync(signIn.Principal, cancellationToken);
        var code = SecureTokens.Create();
        var now = clock.GetUtcNow();
        var clientRedirect = AuthorizationResponse.Build(state.RedirectUri, new Dictionary<string, string?>
        {
            ["code"] = code,
            ["state"] = state.ClientState,
            ["iss"] = Issuer,
        });

        // A gateway server whose users connect their own account: chained right here, once per user and server. The
        // code then waits (unknown to anyone) until the user is back from the server's authorization server.
        var chained = await userConnections.ChainAsync(user, state.Resource, state.Binding, clientRedirect, cancellationToken);
        var codeLifetime = TimeSpan.FromSeconds(Options.AuthorizationCodeLifetimeSeconds) + (chained is null ? TimeSpan.Zero : UserConnectionFlowLifetime);
        db.OAuthAuthorizationCodes.Add(new OAuthAuthorizationCodeEntity
        {
            CodeHash = SecureTokens.Hash(code),
            OAuthClientId = client.Id,
            UserId = user.Id,
            RedirectUri = state.RedirectUri,
            Resource = state.Resource,
            Scope = state.Scope,
            CodeChallenge = state.CodeChallenge,
            Provider = state.Provider,
            UpstreamRefreshTokenProtected = signIn.RefreshToken is { Length: > 0 } refresh ? secrets.Protect(new Dictionary<string, string> { ["refresh_token"] = refresh }) : null,
            Roles = signIn.Principal.Roles.ToList(),
            ExpiresAt = now.Add(codeLifetime),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(cancellationToken);
        await db.OAuthAuthorizationCodes.Where(c => c.ExpiresAt < now.AddHours(-1)).ExecuteDeleteAsync(cancellationToken);

        LogCodeIssued(logger, client.ClientId, user.Id, state.Provider);
        return chained is null ? new AuthorizationStep(clientRedirect, false) : new AuthorizationStep(chained, true);
    }

    private static TimeSpan UserConnectionFlowLifetime => Services.UserConnectionFlow.Lifetime;

    private async Task<ValidRequest> ValidateAsync(AuthorizeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Until the client and its redirect URI are verified, errors are shown to the user, never redirected.
        if (string.IsNullOrWhiteSpace(request.ClientId))
        {
            throw OAuthException.InvalidRequest("client_id is required");
        }

        var client = await clients.FindAsync(request.ClientId, cancellationToken)
            ?? throw new OAuthException(OAuthErrors.InvalidClient, "Unknown application (client_id). It may have been deleted: reconnect from your application.");
        if (string.IsNullOrWhiteSpace(request.RedirectUri) || !RedirectUriPolicy.Matches(client.RedirectUris, request.RedirectUri))
        {
            throw OAuthException.InvalidRequest("redirect_uri is missing or not registered for this application");
        }

        switch (client.Status)
        {
            case OAuthClientStatus.Pending:
                throw new OAuthException(OAuthErrors.AccessDenied, $"“{client.Name}” is waiting for an administrator's approval before it can sign in to {storeOptions.Value.AppName}.", 403);
            case OAuthClientStatus.Blocked:
                throw new OAuthException(OAuthErrors.AccessDenied, $"“{client.Name}” has been blocked by an administrator.", 403);
        }

        var valid = new ValidRequest(client, request.RedirectUri, request.State, request.CodeChallenge ?? string.Empty, string.Empty, OAuthScopes.Grant(request.Scope));
        if (request.ResponseType != "code")
        {
            throw Redirect(valid, OAuthErrors.UnsupportedResponseType, "response_type must be code");
        }

        if (!Pkce.IsValidChallenge(request.CodeChallenge) || (request.CodeChallengeMethod ?? Pkce.Method) != Pkce.Method)
        {
            throw Redirect(valid, OAuthErrors.InvalidRequest, "PKCE is required: code_challenge (S256, 43 characters) and code_challenge_method=S256");
        }

        if (!McpResources.TryNormalize(Issuer, request.Resource, out var resource))
        {
            throw Redirect(valid, OAuthErrors.InvalidTarget, $"resource must be {Issuer}/mcp, {Issuer}/mcp/saved or a gateway endpoint {Issuer}/gateway/<server>/mcp");
        }

        return valid with { Resource = resource };
    }

    private SealedState ReadState(string? value)
    {
        IReadOnlyDictionary<string, string> data;
        try
        {
            data = string.IsNullOrEmpty(value) ? new Dictionary<string, string>() : secrets.Unprotect(value);
        }
        catch (CryptographicException)
        {
            data = new Dictionary<string, string>();
        }

        if (data.GetValueOrDefault(StateKeys.Kind) != StateKind
            || !long.TryParse(data.GetValueOrDefault(StateKeys.Expires), NumberStyles.Integer, CultureInfo.InvariantCulture, out var expires))
        {
            throw OAuthException.InvalidRequest("Invalid or tampered sign-in state. Start again from your application.");
        }

        return new SealedState(data, DateTimeOffset.FromUnixTimeSeconds(expires), Issuer);
    }

    private OAuthException Redirect(ValidRequest request, string error, string description) =>
        new(error, description, AuthorizationResponse.Build(request.RedirectUri, new Dictionary<string, string?>
        {
            ["error"] = error,
            ["error_description"] = description,
            ["state"] = request.State,
            ["iss"] = Issuer,
        }).AbsoluteUri, request.State);

    private static string RedirectHost(string redirectUri) =>
        Uri.TryCreate(redirectUri, UriKind.Absolute, out var uri)
            ? uri.Scheme is "http" or "https" ? uri.Authority : uri.Scheme + ":"
            : redirectUri;

    [LoggerMessage(Level = LogLevel.Information, Message = "OAuth sign-in started for client {ClientId} with provider {Provider}")]
    private static partial void LogSignInStarted(ILogger logger, string clientId, string provider);

    [LoggerMessage(Level = LogLevel.Information, Message = "Authorization code issued to client {ClientId} for user {UserId} ({Provider})")]
    private static partial void LogCodeIssued(ILogger logger, string clientId, Guid userId, string provider);

    [LoggerMessage(Level = LogLevel.Warning, Message = "OAuth callback for client {ClientId} rejected: browser binding cookie missing or different")]
    private static partial void LogBindingMismatch(ILogger logger, string clientId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Provider {Provider} rejected the sign-in: {Reason}")]
    private static partial void LogUpstreamRejected(ILogger logger, string provider, string reason);

    private sealed record ValidRequest(OAuthClientEntity Client, string RedirectUri, string? State, string CodeChallenge, string Resource, string Scope);

    private static class StateKeys
    {
        public const string Kind = "kind";
        public const string ClientId = "client_id";
        public const string RedirectUri = "redirect_uri";
        public const string ClientState = "state";
        public const string CodeChallenge = "code_challenge";
        public const string Resource = "resource";
        public const string Scope = "scope";
        public const string Provider = "provider";
        public const string Verifier = "verifier";
        public const string Nonce = "nonce";
        public const string Binding = "binding";
        public const string Expires = "expires";
    }

    /// <summary>The client's request and the upstream secrets, sealed in the provider round trip's <c>state</c>.</summary>
    private sealed class SealedState(IReadOnlyDictionary<string, string> data, DateTimeOffset expiresAt, string issuer)
    {
        public string ClientId => data[StateKeys.ClientId];

        public string RedirectUri => data[StateKeys.RedirectUri];

        public string? ClientState => data.GetValueOrDefault(StateKeys.ClientState) is { Length: > 0 } s ? s : null;

        public string CodeChallenge => data[StateKeys.CodeChallenge];

        public string Resource => data[StateKeys.Resource];

        public string Scope => data[StateKeys.Scope];

        public string Provider => data[StateKeys.Provider];

        public string Verifier => data[StateKeys.Verifier];

        public string Nonce => data[StateKeys.Nonce];

        public string Binding => data[StateKeys.Binding];

        public DateTimeOffset ExpiresAt => expiresAt;

        public OAuthException Redirect(string error, string description) =>
            new(error, description, AuthorizationResponse.Build(RedirectUri, new Dictionary<string, string?>
            {
                ["error"] = error,
                ["error_description"] = description,
                ["state"] = ClientState,
                ["iss"] = issuer,
            }).AbsoluteUri, ClientState);
    }
}

/// <summary>
/// Builds authorization responses: the client's redirect URI with extra query parameters. Use the result's
/// <see cref="Uri.AbsoluteUri"/> (percent-encoded), never <c>ToString()</c>, which decodes non-ASCII characters and
/// makes the <c>Location</c> header invalid.
/// </summary>
public static class AuthorizationResponse
{
    public static Uri Build(string redirectUri, IReadOnlyDictionary<string, string?> parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var query = string.Join('&', parameters
            .Where(p => !string.IsNullOrEmpty(p.Value))
            .Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value!)}"));
        var separator = redirectUri.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        return new Uri(query.Length == 0 ? redirectUri : redirectUri + separator + query);
    }
}
