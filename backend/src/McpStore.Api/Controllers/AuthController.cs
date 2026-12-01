using System.Security.Claims;
using McpStore.Api.Authentication;
using McpStore.Application.Auth;
using McpStore.Application.Options;
using McpStore.Application.Abstractions;
using McpStore.Application.DTOs;
using McpStore.Application.Exceptions;
using McpStore.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace McpStore.Api.Controllers;

/// <summary>Authentication configuration, the current user and personal access tokens.</summary>
[ApiController]
[Route("api/auth")]
[Tags("auth")]
public sealed partial class AuthController(
    ICurrentUser currentUser,
    IAccessTokenService tokens,
    IStoreDbContext db,
    ILogger<AuthController> logger) : ControllerBase
{
    /// <summary>
    /// Everything the SPA needs to run Authorization Code + PKCE against the enabled sign-in providers (public clients,
    /// no secrets). The top-level fields describe the primary provider.
    /// </summary>
    [HttpGet("config")]
    [AllowAnonymous]
    public async Task<ActionResult<AuthConfigDto>> Config(
        [FromServices] AuthProviderRegistry providers,
        [FromServices] IOidcMetadataProvider metadata,
        CancellationToken cancellationToken)
    {
        var primary = providers.Primary;
        string? authorize = null, token = null, endSession = null;
        try
        {
            var document = await metadata.GetAsync(primary, cancellationToken);
            authorize = document["authorization_endpoint"]?.GetValue<string>();
            token = document["token_endpoint"]?.GetValue<string>();
            endSession = document["end_session_endpoint"]?.GetValue<string>();
        }
        catch (HttpRequestException ex)
        {
            LogDiscoveryFailed(logger, ex);
        }

        return new AuthConfigDto
        {
            Mode = primary.IsDev ? "dev" : "oidc",
            Issuer = primary.Issuer,
            ClientId = primary.ClientId,
            Scopes = primary.Scopes,
            Audience = primary.Audience,
            AuthorizationEndpoint = authorize,
            TokenEndpoint = token,
            EndSessionEndpoint = endSession,
            Providers = providers.All.Select(p => new AuthProviderDto
            {
                Name = p.Name,
                Type = p.Type.ToString().ToLowerInvariant(),
                DisplayName = p.DisplayName,
                Issuer = p.Issuer,
                ClientId = p.ClientId,
                Scopes = p.Scopes,
                Audience = p.Audience,
                RedirectUri = p.RedirectUri,
            }).ToList(),
        };
    }

    /// <summary>
    /// Agentic-style sign-in: validates the ID token the SPA got from <paramref name="provider"/> (signature, issuer,
    /// audience, lifetime), provisions the user and returns a store session token for the API.
    /// </summary>
    [HttpPost("{provider}/token")]
    [AllowAnonymous]
    [EnableRateLimiting("auth")]
    public async Task<ActionResult<SessionTokenDto>> ExchangeToken(
        string provider,
        ProviderTokenRequest request,
        [FromServices] AuthProviderRegistry providers,
        [FromServices] ProviderTokenValidator validator,
        [FromServices] IUserProvisioningService provisioning,
        [FromServices] StoreSessionTokens sessions,
        [FromServices] IOptions<AuthOptions> auth,
        CancellationToken cancellationToken)
    {
        var p = providers.Find(provider) ?? throw new NotFoundException($"Sign-in provider '{provider}' is not enabled");
        var token = !string.IsNullOrWhiteSpace(request.IdToken) ? request.IdToken : request.AccessToken;
        if (string.IsNullOrWhiteSpace(token))
        {
            throw new ValidationException("An ID token (or access token) is required", new Dictionary<string, string[]> { ["id_token"] = ["Required"] });
        }

        ClaimsIdentity identity;
        try
        {
            identity = await validator.ValidateAsync(p, token, cancellationToken);
        }
        catch (Exception ex) when (ex is SecurityTokenException or ArgumentException or InvalidOperationException or HttpRequestException)
        {
            LogExchangeRejected(logger, p.Name, ex.GetType().Name);
            throw new UnauthorizedException($"{p.DisplayName} token rejected: {Describe(ex)}");
        }

        var principal = ClaimsNormalizer.Normalize(identity.Claims, auth.Value, p.Issuer, TokenKinds.Session, p.RolesClaim);
        var user = await provisioning.UpsertAsync(principal, cancellationToken);
        var (session, expires) = sessions.Issue(user, principal, p);
        LogSessionIssued(logger, p.Name, user.Id);
        return new SessionTokenDto { Token = session, ExpiresAt = expires, Provider = p.Name, User = user.ToDto() };
    }

    private static string Describe(Exception ex) => ex switch
    {
        SecurityTokenExpiredException => "the token has expired",
        SecurityTokenInvalidAudienceException => "the token was issued for another client (check ClientId)",
        SecurityTokenInvalidIssuerException => "the token issuer is not trusted (check Authority / TenantId)",
        SecurityTokenSignatureKeyNotFoundException or SecurityTokenInvalidSignatureException => "the signature is invalid",
        HttpRequestException or InvalidOperationException => "the provider's discovery document could not be loaded",
        _ => "the token is invalid",
    };

    /// <summary>The signed-in user, with the roles and scopes of the presented token.</summary>
    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<MeDto>> Me(CancellationToken cancellationToken)
    {
        var id = currentUser.RequireUserId();
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == id, cancellationToken)
            ?? throw new UnauthorizedException("Token owner no longer exists");
        var dto = user.ToDto();
        return new MeDto
        {
            Id = dto.Id,
            Username = dto.Username,
            DisplayName = dto.DisplayName,
            Email = dto.Email,
            AvatarUrl = dto.AvatarUrl,
            IsAdmin = dto.IsAdmin,
            CreatedAt = dto.CreatedAt,
            Issuer = user.Issuer,
            Roles = currentUser.Roles,
            Scopes = currentUser.Scopes,
            TokenKind = currentUser.TokenKind,
        };
    }

    /// <summary>Lists the caller's personal access tokens.</summary>
    [HttpGet("tokens")]
    [Authorize]
    public Task<IReadOnlyList<ApiTokenDto>> ListTokens(CancellationToken cancellationToken) =>
        tokens.ListAsync(currentUser.RequireUserId(), cancellationToken);

    /// <summary>Creates a personal access token; the raw value is only returned in this response.</summary>
    [HttpPost("tokens")]
    [Authorize]
    public async Task<ActionResult<ApiTokenCreatedDto>> CreateToken(ApiTokenCreateRequest request, CancellationToken cancellationToken)
    {
        var created = await tokens.CreateAsync(currentUser.RequireUserId(), request, cancellationToken);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    /// <summary>Revokes a personal access token.</summary>
    [HttpDelete("tokens/{tokenId:guid}")]
    [Authorize]
    public async Task<IActionResult> DeleteToken(Guid tokenId, CancellationToken cancellationToken)
    {
        await tokens.DeleteAsync(currentUser.RequireUserId(), tokenId, cancellationToken);
        return NoContent();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sign-in with provider {Provider} rejected ({Reason})")]
    private static partial void LogExchangeRejected(ILogger logger, string provider, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Store session issued after {Provider} sign-in for user {UserId}")]
    private static partial void LogSessionIssued(ILogger logger, string provider, Guid userId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "OIDC discovery failed")]
    private static partial void LogDiscoveryFailed(ILogger logger, Exception exception);
}
