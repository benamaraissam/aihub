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
/// Token and revocation endpoints of the store's authorization server, and the grant check run on every request that
/// carries an MCP access token.
/// </summary>
public interface IOAuthTokenService
{
    /// <summary><c>authorization_code</c> (with PKCE) and <c>refresh_token</c> (with rotation) grants.</summary>
    /// <exception cref="OAuthException">Any protocol error.</exception>
    Task<TokenResponse> ExchangeAsync(TokenRequest request, ClientCredentials credentials, CancellationToken cancellationToken = default);

    /// <summary>RFC 7009: revokes the grant of a refresh token. Unknown tokens are ignored (the spec requires a 200).</summary>
    Task RevokeAsync(string? token, ClientCredentials credentials, CancellationToken cancellationToken = default);

    /// <summary>
    /// The user behind an access token if its grant is still active and its client still allowed, else <c>null</c>.
    /// This is what makes revoking a grant or blocking a client immediate.
    /// </summary>
    Task<UserEntity?> FindActiveGrantUserAsync(Guid grantId, Guid userId, CancellationToken cancellationToken = default);
}

internal sealed partial class OAuthTokenService(
    IStoreDbContext db,
    IOAuthClientRegistry clients,
    IUpstreamIdentity upstream,
    IUserProvisioningService provisioning,
    IMcpAccessTokenIssuer accessTokens,
    IUserConnectionFlow userConnections,
    ISecretProtector secrets,
    IOptions<OAuthServerOptions> oauthOptions,
    IOptions<StoreOptions> storeOptions,
    TimeProvider clock,
    ILogger<OAuthTokenService> logger) : IOAuthTokenService
{
    private const string UpstreamRefreshKey = "refresh_token";

    private OAuthServerOptions Options => oauthOptions.Value;

    public async Task<TokenResponse> ExchangeAsync(TokenRequest request, ClientCredentials credentials, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var client = await clients.AuthenticateAsync(credentials, cancellationToken);
        var response = request.GrantType switch
        {
            "authorization_code" => await RedeemCodeAsync(client, request, cancellationToken),
            "refresh_token" => await RefreshAsync(client, request, cancellationToken),
            null or "" => throw OAuthException.InvalidRequest("grant_type is required"),
            _ => throw new OAuthException(OAuthErrors.UnsupportedGrantType, "Supported grant types: authorization_code, refresh_token"),
        };
        client.LastUsedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        return response;
    }

    public async Task RevokeAsync(string? token, ClientCredentials credentials, CancellationToken cancellationToken = default)
    {
        var client = await clients.AuthenticateAsync(credentials, cancellationToken);
        if (string.IsNullOrEmpty(token))
        {
            throw OAuthException.InvalidRequest("token is required");
        }

        // Access tokens are self-contained JWTs: revoking one means revoking its grant, which needs the refresh token.
        var hash = SecureTokens.Hash(token);
        var grant = await db.OAuthRefreshTokens.Where(t => t.TokenHash == hash).Select(t => t.Grant).FirstOrDefaultAsync(cancellationToken);
        if (grant is not null && grant.OAuthClientId == client.Id)
        {
            grant.Revoke(clock.GetUtcNow(), "revoked by the client");
            await db.SaveChangesAsync(cancellationToken);
            LogGrantRevoked(logger, grant.Id, "revoked by the client");
        }
    }

    public async Task<UserEntity?> FindActiveGrantUserAsync(Guid grantId, Guid userId, CancellationToken cancellationToken = default)
    {
        var grant = await db.OAuthGrants.AsNoTracking()
            .Where(g => g.Id == grantId && g.UserId == userId)
            .Select(g => new { g.RevokedAt, g.ExpiresAt, ClientStatus = g.Client!.Status, g.User })
            .FirstOrDefaultAsync(cancellationToken);
        return grant is { RevokedAt: null, ClientStatus: OAuthClientStatus.Active } && grant.ExpiresAt > clock.GetUtcNow()
            ? grant.User
            : null;
    }

    private async Task<TokenResponse> RedeemCodeAsync(OAuthClientEntity client, TokenRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(request.Code))
        {
            throw OAuthException.InvalidRequest("code is required");
        }

        var hash = SecureTokens.Hash(request.Code);
        var code = await db.OAuthAuthorizationCodes.FirstOrDefaultAsync(c => c.CodeHash == hash, cancellationToken);
        var now = clock.GetUtcNow();
        if (code is null || code.OAuthClientId != client.Id)
        {
            throw OAuthException.InvalidGrant("The authorization code is invalid");
        }

        if (code.RedeemedAt is not null)
        {
            // Replay: the code leaked. Revoke what the first redemption produced (RFC 6749 §4.1.2).
            await RevokeGrantAsync(code.GrantId, "authorization code replayed", cancellationToken);
            throw OAuthException.InvalidGrant("The authorization code has already been used");
        }

        // Single use, atomically: a concurrent redemption of the same code loses here.
        var claimed = await db.OAuthAuthorizationCodes
            .Where(c => c.Id == code.Id && c.RedeemedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.RedeemedAt, now), cancellationToken);
        if (claimed == 0)
        {
            throw OAuthException.InvalidGrant("The authorization code has already been used");
        }

        if (code.ExpiresAt < now)
        {
            throw OAuthException.InvalidGrant("The authorization code has expired");
        }

        if (request.RedirectUri != code.RedirectUri)
        {
            throw OAuthException.InvalidGrant("redirect_uri does not match the authorization request");
        }

        if (!Pkce.Verify(request.CodeVerifier, code.CodeChallenge))
        {
            throw OAuthException.InvalidGrant("PKCE verification failed (code_verifier)");
        }

        if (!string.IsNullOrEmpty(request.Resource) && (!McpResources.TryNormalize(storeOptions.Value.PublicBase, request.Resource, out var resource) || resource != code.Resource))
        {
            throw new OAuthException(OAuthErrors.InvalidTarget, "resource does not match the authorization request");
        }

        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == code.UserId, cancellationToken)
            ?? throw OAuthException.InvalidGrant("The user no longer exists");
        var grant = new OAuthGrantEntity
        {
            OAuthClientId = client.Id,
            UserId = user.Id,
            Resource = code.Resource,
            Scope = code.Scope,
            Provider = code.Provider,
            UpstreamRefreshTokenProtected = code.UpstreamRefreshTokenProtected,
            Roles = code.Roles,
            ExpiresAt = code.UpstreamRefreshTokenProtected is null
                ? now.AddHours(Options.GrantLifetimeWithoutUpstreamRefreshHours)
                : now.AddDays(Options.GrantLifetimeDays),
            CreatedAt = now,
        };
        db.OAuthGrants.Add(grant);
        await db.OAuthAuthorizationCodes.Where(c => c.Id == code.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.GrantId, grant.Id), cancellationToken);

        LogGrantCreated(logger, grant.Id, client.ClientId, user.Id, grant.Resource);
        return Issue(client, user, grant, now);
    }

    private async Task<TokenResponse> RefreshAsync(OAuthClientEntity client, TokenRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(request.RefreshToken))
        {
            throw OAuthException.InvalidRequest("refresh_token is required");
        }

        var hash = SecureTokens.Hash(request.RefreshToken);
        var token = await db.OAuthRefreshTokens.Include(t => t.Grant).FirstOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
        var now = clock.GetUtcNow();
        if (token?.Grant is not { } grant || grant.OAuthClientId != client.Id)
        {
            throw OAuthException.InvalidGrant("The refresh token is invalid");
        }

        if (token.RotatedAt is not null)
        {
            await RevokeGrantAsync(grant.Id, "refresh token reused", cancellationToken);
            throw OAuthException.InvalidGrant("The refresh token has already been used; sign in again");
        }

        if (!grant.IsActive(now) || token.ExpiresAt < now)
        {
            throw OAuthException.InvalidGrant("The sign-in has expired or was revoked; sign in again");
        }

        if (!string.IsNullOrEmpty(request.Resource) && (!McpResources.TryNormalize(storeOptions.Value.PublicBase, request.Resource, out var resource) || resource != grant.Resource))
        {
            throw new OAuthException(OAuthErrors.InvalidTarget, "resource does not match the grant");
        }

        if (!OAuthScopes.IsSubset(request.Scope, grant.Scope))
        {
            throw new OAuthException(OAuthErrors.InvalidScope, "A refresh cannot add scopes");
        }

        var user = await RefreshUpstreamAsync(grant, cancellationToken);

        // A gateway server the user must still authorize at: no silent refresh, the client signs in again and the
        // store chains the server's authorization into that sign-in.
        if (await userConnections.NeedsConnectionAsync(user, grant.Resource, cancellationToken))
        {
            await RevokeGrantAsync(grant.Id, "account not connected to the server", cancellationToken);
            throw OAuthException.InvalidGrant("Connect your account to this server: sign in again");
        }

        // Rotate atomically: of two concurrent refreshes with the same token, the second is treated as a reuse.
        var rotated = await db.OAuthRefreshTokens
            .Where(t => t.Id == token.Id && t.RotatedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RotatedAt, now), cancellationToken);
        if (rotated == 0)
        {
            await RevokeGrantAsync(grant.Id, "refresh token reused", cancellationToken);
            throw OAuthException.InvalidGrant("The refresh token has already been used; sign in again");
        }

        grant.LastRefreshedAt = now;
        await db.OAuthRefreshTokens.Where(t => t.GrantId == grant.Id && t.ExpiresAt < now).ExecuteDeleteAsync(cancellationToken);
        return Issue(client, user, grant, now);
    }

    /// <summary>
    /// Redeems the provider's refresh token, which fails once the account is disabled or deleted there, and re-syncs
    /// the user's profile and roles. Without a provider refresh token the grant is short-lived anyway.
    /// </summary>
    private async Task<UserEntity> RefreshUpstreamAsync(OAuthGrantEntity grant, CancellationToken cancellationToken)
    {
        var refreshToken = grant.UpstreamRefreshTokenProtected is { } sealedToken
            ? secrets.Unprotect(sealedToken).GetValueOrDefault(UpstreamRefreshKey)
            : null;
        if (string.IsNullOrEmpty(refreshToken))
        {
            return await db.Users.FirstOrDefaultAsync(u => u.Id == grant.UserId, cancellationToken)
                ?? throw OAuthException.InvalidGrant("The user no longer exists");
        }

        UpstreamSignIn signIn;
        try
        {
            signIn = await upstream.RefreshAsync(grant.Provider, refreshToken, cancellationToken);
        }
        catch (UpstreamRejectedException ex)
        {
            await RevokeGrantAsync(grant.Id, "sign-in provider refused the refresh", cancellationToken);
            LogUpstreamRefreshRejected(logger, grant.Id, grant.Provider, ex.Message);
            throw OAuthException.InvalidGrant($"Your {grant.Provider} sign-in is no longer valid; sign in again");
        }
        catch (UpstreamException ex)
        {
            // Not the user's fault: keep the refresh token usable so the client can retry.
            throw new OAuthException(OAuthErrors.TemporarilyUnavailable, ex.Message, 503);
        }

        if (signIn.RefreshToken is { Length: > 0 } next && next != refreshToken)
        {
            grant.UpstreamRefreshTokenProtected = secrets.Protect(new Dictionary<string, string> { [UpstreamRefreshKey] = next });
        }

        if (signIn.Principal is null)
        {
            return await db.Users.FirstOrDefaultAsync(u => u.Id == grant.UserId, cancellationToken)
                ?? throw OAuthException.InvalidGrant("The user no longer exists");
        }

        var user = await provisioning.UpsertAsync(signIn.Principal, cancellationToken);
        if (user.Id != grant.UserId)
        {
            await RevokeGrantAsync(grant.Id, "provider returned another account", cancellationToken);
            throw OAuthException.InvalidGrant("The sign-in provider returned another account; sign in again");
        }

        grant.Roles = signIn.Principal.Roles.ToList();
        return user;
    }

    private TokenResponse Issue(OAuthClientEntity client, UserEntity user, OAuthGrantEntity grant, DateTimeOffset now)
    {
        var refreshToken = SecureTokens.Create();
        db.OAuthRefreshTokens.Add(new OAuthRefreshTokenEntity
        {
            GrantId = grant.Id,
            TokenHash = SecureTokens.Hash(refreshToken),
            ExpiresAt = Min(now.AddDays(Options.RefreshTokenLifetimeDays), grant.ExpiresAt),
            CreatedAt = now,
        });

        var lifetime = TimeSpan.FromMinutes(Math.Clamp(Options.AccessTokenLifetimeMinutes, 1, 24 * 60));
        var access = accessTokens.Issue(new McpAccessTokenClaims(user.Id, user.Username, client.ClientId, grant.Id, grant.Resource, grant.Scope, grant.Roles, lifetime));
        return new TokenResponse
        {
            AccessToken = access.Token,
            ExpiresIn = (int)lifetime.TotalSeconds,
            RefreshToken = refreshToken,
            Scope = grant.Scope,
        };
    }

    private async Task RevokeGrantAsync(Guid? grantId, string reason, CancellationToken cancellationToken)
    {
        if (grantId is not { } id)
        {
            return;
        }

        var now = clock.GetUtcNow();
        await db.OAuthGrants.Where(g => g.Id == id && g.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(g => g.RevokedAt, now).SetProperty(g => g.RevokedReason, reason), cancellationToken);
        LogGrantRevoked(logger, id, reason);
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    [LoggerMessage(Level = LogLevel.Information, Message = "OAuth grant {GrantId} created for client {ClientId}, user {UserId}, resource {Resource}")]
    private static partial void LogGrantCreated(ILogger logger, Guid grantId, string clientId, Guid userId, string resource);

    [LoggerMessage(Level = LogLevel.Warning, Message = "OAuth grant {GrantId} revoked: {Reason}")]
    private static partial void LogGrantRevoked(ILogger logger, Guid grantId, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Provider {Provider} refused the refresh of grant {GrantId}: {Reason}")]
    private static partial void LogUpstreamRefreshRejected(ILogger logger, Guid grantId, string provider, string reason);
}
