using System.Security.Claims;
using System.Security.Cryptography;
using McpStore.Application.Abstractions;
using McpStore.Application.Auth;
using McpStore.Application.OAuth;
using McpStore.Application.Options;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace McpStore.Api.Authentication;

/// <summary>
/// MCP access tokens of the store's authorization server: RFC 9068 JWTs (<c>typ: at+jwt</c>) signed with the store
/// key, audience-bound to one MCP resource (<c>{store}/mcp</c> or <c>{store}/gateway/{slug}/mcp</c>), carrying the
/// grant id (<c>sid</c>) so that revocation and client blocking apply to tokens already issued.
/// </summary>
public sealed class McpAccessTokens(StoreSigningKey key, TimeProvider clock) : IMcpAccessTokenIssuer
{
    public const string TokenType = "at+jwt";

    public const string GrantClaim = "sid";

    public string Issuer => key.Issuer;

    public IssuedAccessToken Issue(McpAccessTokenClaims claims)
    {
        ArgumentNullException.ThrowIfNull(claims);
        var now = clock.GetUtcNow();
        var expires = now.Add(claims.Lifetime);
        var token = new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            TokenType = TokenType,
            Issuer = Issuer,
            Audience = claims.Resource,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expires.UtcDateTime,
            SigningCredentials = key.Credentials,
            Claims = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["sub"] = claims.UserId.ToString(),
                ["client_id"] = claims.ClientId,
                ["scope"] = claims.Scope,
                [GrantClaim] = claims.GrantId.ToString(),
                ["preferred_username"] = claims.Username,
                ["roles"] = claims.Roles.ToArray(),
                ["jti"] = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(12)),
            },
        });
        return new IssuedAccessToken(token, expires);
    }

    /// <summary>
    /// JwtBearer options of <see cref="AuthSchemes.McpAccess"/>. The audience is checked per request (it must be the
    /// resource being called) and the grant against the database, so a token never works on another endpoint, on the
    /// REST API, or after its grant was revoked.
    /// </summary>
    internal static void Configure(JwtBearerOptions o, StoreSigningKey key, AuthOptions auth)
    {
        o.MapInboundClaims = false;
        o.RequireHttpsMetadata = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = key.Issuer,
            IssuerSigningKey = key.Key,
            ValidTypes = [TokenType],
            ValidateIssuer = true,
            ValidateAudience = false,
            ValidateLifetime = true,
            RequireExpirationTime = true,
            ClockSkew = TimeSpan.FromSeconds(auth.ClockSkewSeconds),
            NameClaimType = "preferred_username",
            RoleClaimType = StoreClaims.Role,
        };
        o.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var http = context.HttpContext;
                var store = http.RequestServices.GetRequiredService<IOptions<StoreOptions>>().Value;
                var claims = context.Principal!.Claims.ToList();
                var expected = McpResources.ForPath(store.PublicBase, http.Request.Path.Value);
                if (expected is null || !claims.Any(c => c.Type == "aud" && c.Value == expected))
                {
                    context.Fail("The access token was issued for another resource");
                    return;
                }

                if (!Guid.TryParse(claims.FirstOrDefault(c => c.Type == GrantClaim)?.Value, out var grantId)
                    || !Guid.TryParse(claims.FirstOrDefault(c => c.Type == "sub")?.Value, out var userId))
                {
                    context.Fail("The access token has no grant");
                    return;
                }

                var tokens = http.RequestServices.GetRequiredService<IOAuthTokenService>();
                var user = await tokens.FindActiveGrantUserAsync(grantId, userId, http.RequestAborted);
                if (user is null)
                {
                    context.Fail("The sign-in was revoked or the application blocked");
                    return;
                }

                var principal = new IdentityPrincipal
                {
                    Issuer = user.Issuer,
                    Subject = user.Subject,
                    Username = user.Username,
                    DisplayName = user.DisplayName,
                    Email = user.Email,
                    Roles = claims.Where(c => c.Type == "roles").Select(c => c.Value).Distinct(StringComparer.Ordinal).ToList(),
                    Scopes = (claims.FirstOrDefault(c => c.Type == "scope")?.Value ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries),
                    IsAdmin = user.IsAdmin,
                    ClientId = claims.FirstOrDefault(c => c.Type == "client_id")?.Value,
                    TokenKind = TokenKinds.OAuth,
                };
                context.Principal = new ClaimsPrincipal(PrincipalFactory.StoreIdentity(user, principal, AuthSchemes.McpAccess));
            },
            OnChallenge = async context =>
            {
                context.HandleResponse();
                await AuthChallenge.WriteUnauthorizedAsync(context.HttpContext, context.AuthenticateFailure switch
                {
                    null => null,
                    SecurityTokenExpiredException => "Token has expired",
                    SecurityTokenException => "The access token is invalid",
                    var failure => failure.Message, // our own checks above (resource, grant)
                });
            },
            OnForbidden = context => AuthChallenge.WriteForbiddenAsync(context.HttpContext),
        };
    }

    /// <summary>Whether a JWT is a store access token (vs. a store session token): decided by its <c>typ</c> header.</summary>
    internal static bool IsAccessToken(JsonWebToken token) => string.Equals(token.Typ, TokenType, StringComparison.OrdinalIgnoreCase);
}
