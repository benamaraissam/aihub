using System.Security.Claims;
using System.Text.Encodings.Web;
using McpStore.Application.Auth;
using McpStore.Application.Interfaces;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace McpStore.Api.Authentication;

/// <summary>Authenticates personal access tokens (<c>Authorization: Bearer mcps_…</c>).</summary>
public sealed class PatAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IAccessTokenService tokens) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var raw = BearerToken.From(Request);
        if (raw is null)
        {
            return AuthenticateResult.NoResult();
        }

        var resolved = await tokens.ValidateAsync(raw, Context.RequestAborted);
        if (resolved is not { } match)
        {
            return AuthenticateResult.Fail("Unknown or expired personal access token");
        }

        var principal = new IdentityPrincipal
        {
            Issuer = match.User.Issuer,
            Subject = match.User.Subject,
            Username = match.User.Username,
            DisplayName = match.User.DisplayName,
            Email = match.User.Email,
            Roles = match.User.IsAdmin ? ["admin"] : [],
            Scopes = match.Token.Scopes,
            IsAdmin = match.User.IsAdmin,
            TokenKind = TokenKinds.Pat,
        };
        var identity = PrincipalFactory.StoreIdentity(match.User, principal, Scheme.Name);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties) =>
        AuthChallenge.WriteUnauthorizedAsync(Context, "Unknown or expired personal access token");

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties) =>
        AuthChallenge.WriteForbiddenAsync(Context);
}

/// <summary>Extracts a bearer token from the Authorization header.</summary>
public static class BearerToken
{
    public static string? From(HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var header = request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var token = header[7..].Trim();
        return token.Length == 0 ? null : token;
    }
}
