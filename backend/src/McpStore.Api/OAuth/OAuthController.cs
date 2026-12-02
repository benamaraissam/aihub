using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using McpStore.Api.Authentication;
using McpStore.Application.Interfaces;
using McpStore.Application.OAuth;
using McpStore.Application.Options;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace McpStore.Api.OAuth;

/// <summary>
/// OAuth 2.1 authorization server for MCP clients (<c>/oauth/*</c>): dynamic client registration, the authorization
/// endpoint (consent page, then the user signs in at Entra ID / Duende / OIDC), the providers' callback, the token and
/// revocation endpoints, and the store's signing keys. Protocol logic lives in the Application services; this
/// controller only maps HTTP (forms, cookies, redirects, HTML) to them. See <c>docs/mcp-oauth.md</c>.
/// </summary>
[ApiController]
[Route("oauth")]
[AllowAnonymous]
[Tags("oauth")]
public sealed class OAuthController(IOptions<StoreOptions> store) : ControllerBase
{
    /// <summary>Cookie binding a sign-in to the browser that started it (checked at the provider callback).</summary>
    public const string BrowserBindingCookie = "mcp-store.oauth.tx";

    /// <summary>RFC 7591 dynamic client registration (public clients).</summary>
    [HttpPost("register")]
    [EnableCors(PublicCorsPolicy)]
    [EnableRateLimiting("auth")]
    [OAuthJsonErrors]
    [ProducesResponseType<ClientRegistrationResponse>(StatusCodes.Status201Created)]
    public async Task<IActionResult> Register(ClientRegistrationRequest request, [FromServices] IOAuthClientRegistry clients, CancellationToken cancellationToken)
    {
        var registered = await clients.RegisterAsync(request, cancellationToken);
        NoStore();
        return StatusCode(StatusCodes.Status201Created, registered);
    }

    /// <summary>Authorization endpoint: validates the request and shows the consent / sign-in provider page.</summary>
    [HttpGet("authorize")]
    [OAuthBrowserErrors]
    public async Task<IActionResult> Authorize([FromServices] IOAuthAuthorizationService authorization, [FromServices] IAntiforgery antiforgery, CancellationToken cancellationToken)
    {
        var request = ReadAuthorizeRequest(Request.Query.ToDictionary(kv => kv.Key, kv => kv.Value.ToString(), StringComparer.Ordinal));
        var prompt = await authorization.PrepareAsync(request, cancellationToken);
        var tokens = antiforgery.GetAndStoreTokens(HttpContext);
        return Html(OAuthPages.Consent(store.Value.AppName, store.Value.PublicBase, prompt, request.Raw, tokens.FormFieldName, tokens.RequestToken!));
    }

    /// <summary>The user chose a provider on the consent page: off to that provider, the store being its client.</summary>
    [HttpPost("authorize")]
    [Consumes("application/x-www-form-urlencoded")]
    [EnableRateLimiting("auth")]
    [OAuthBrowserErrors]
    public async Task<IActionResult> AuthorizeSubmit([FromServices] IOAuthAuthorizationService authorization, [FromServices] IAntiforgery antiforgery, CancellationToken cancellationToken)
    {
        if (!await antiforgery.IsRequestValidAsync(HttpContext))
        {
            throw new OAuthException(OAuthErrors.AccessDenied, "The consent form expired or was not submitted from this store. Start again from your application.");
        }

        var form = await Request.ReadFormAsync(cancellationToken);
        var fields = form.ToDictionary(kv => kv.Key, kv => kv.Value.ToString(), StringComparer.Ordinal);
        var binding = Base64Url.Encode(RandomNumberGenerator.GetBytes(32));
        var upstream = await authorization.StartAsync(ReadAuthorizeRequest(fields), fields.GetValueOrDefault("provider") ?? string.Empty, binding, cancellationToken);
        Response.Cookies.Append(BrowserBindingCookie, binding, new CookieOptions
        {
            HttpOnly = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Lax, // sent on the provider's top-level redirect back to the callback
            Path = "/oauth",
            MaxAge = TimeSpan.FromMinutes(10),
            IsEssential = true,
        });
        return Redirect(upstream.AbsoluteUri);
    }

    /// <summary>
    /// Redirect URI registered at the sign-in providers (<c>OAuthServer:CallbackUrl</c>): redeems the provider's code
    /// and sends the user back to the MCP client with a store authorization code.
    /// </summary>
    [HttpGet("callback")]
    [OAuthBrowserErrors]
    public async Task<IActionResult> Callback(
        [FromQuery] string? state,
        [FromQuery] string? code,
        [FromQuery] string? error,
        [FromQuery(Name = "error_description")] string? errorDescription,
        [FromServices] IOAuthAuthorizationService authorization,
        CancellationToken cancellationToken)
    {
        var binding = Request.Cookies[BrowserBindingCookie];
        var step = await authorization.CompleteAsync(new UpstreamCallback(state, code, error, errorDescription), binding, cancellationToken);
        if (!step.KeepsBrowserBinding)
        {
            DeleteBrowserBinding();
        }

        return Redirect(step.Target.AbsoluteUri); // AbsoluteUri stays percent-encoded: ToString() decodes non-ASCII into the Location header
    }

    /// <summary>
    /// Redirect URI of the store at the authorization servers of remote MCP servers whose users connect their own account
    /// (<c>{PublicUrl}/oauth/upstream/callback</c>): stores the user's tokens and goes back to the MCP client, or relays
    /// the code to the web app when the connection was started there.
    /// </summary>
    [HttpGet("upstream/callback")]
    [OAuthBrowserErrors]
    public async Task<IActionResult> UpstreamCallback(
        [FromQuery] string? state,
        [FromQuery] string? code,
        [FromQuery] string? error,
        [FromQuery(Name = "error_description")] string? errorDescription,
        [FromServices] IUserConnectionFlow connections,
        CancellationToken cancellationToken)
    {
        var binding = Request.Cookies[BrowserBindingCookie];
        var target = await connections.CallbackAsync(new UpstreamCallback(state, code, error, errorDescription), binding, cancellationToken);
        DeleteBrowserBinding();
        return Redirect(target.AbsoluteUri);
    }

    private void DeleteBrowserBinding() =>
        Response.Cookies.Delete(BrowserBindingCookie, new CookieOptions { Path = "/oauth", Secure = Request.IsHttps, SameSite = SameSiteMode.Lax });

    /// <summary>Token endpoint: <c>authorization_code</c> (PKCE) and <c>refresh_token</c> (rotating) grants.</summary>
    [HttpPost("token")]
    [Consumes("application/x-www-form-urlencoded")]
    [EnableCors(PublicCorsPolicy)]
    [EnableRateLimiting("auth")]
    [OAuthJsonErrors]
    [ProducesResponseType<TokenResponse>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Token([FromServices] IOAuthTokenService tokens, CancellationToken cancellationToken)
    {
        var form = await Request.ReadFormAsync(cancellationToken);
        string? Field(string name) => form.TryGetValue(name, out var v) && !string.IsNullOrEmpty(v) ? v.ToString() : null;
        var response = await tokens.ExchangeAsync(
            new TokenRequest
            {
                GrantType = Field("grant_type"),
                Code = Field("code"),
                RedirectUri = Field("redirect_uri"),
                CodeVerifier = Field("code_verifier"),
                RefreshToken = Field("refresh_token"),
                Resource = Field("resource"),
                Scope = Field("scope"),
            },
            ClientCredentialsFrom(Field("client_id"), Field("client_secret")),
            cancellationToken);
        NoStore();
        return Ok(response);
    }

    /// <summary>RFC 7009 token revocation (refresh tokens; revokes the whole grant).</summary>
    [HttpPost("revoke")]
    [Consumes("application/x-www-form-urlencoded")]
    [EnableCors(PublicCorsPolicy)]
    [EnableRateLimiting("auth")]
    [OAuthJsonErrors]
    public async Task<IActionResult> Revoke([FromServices] IOAuthTokenService tokens, CancellationToken cancellationToken)
    {
        var form = await Request.ReadFormAsync(cancellationToken);
        await tokens.RevokeAsync(form["token"].ToString(), ClientCredentialsFrom(form["client_id"].ToString(), form["client_secret"].ToString()), cancellationToken);
        return Ok();
    }

    /// <summary>Public key of the store's tokens.</summary>
    [HttpGet("jwks")]
    [EnableCors(PublicCorsPolicy)]
    public IActionResult Jwks([FromServices] StoreSigningKey key) => Ok(key.Jwks());

    /// <summary>CORS policy of the endpoints browser-based MCP clients call directly (no cookies involved).</summary>
    public const string PublicCorsPolicy = "OAuthPublic";

    private static AuthorizeRequest ReadAuthorizeRequest(Dictionary<string, string> p) => new()
    {
        ResponseType = p.GetValueOrDefault("response_type"),
        ClientId = p.GetValueOrDefault("client_id"),
        RedirectUri = p.GetValueOrDefault("redirect_uri"),
        Scope = p.GetValueOrDefault("scope"),
        State = p.GetValueOrDefault("state"),
        CodeChallenge = p.GetValueOrDefault("code_challenge"),
        CodeChallengeMethod = p.GetValueOrDefault("code_challenge_method"),
        Resource = p.GetValueOrDefault("resource"),
        Raw = p,
    };

    /// <summary>Client authentication: HTTP Basic (RFC 6749 §2.3.1, form-urlencoded parts) or form fields.</summary>
    private ClientCredentials ClientCredentialsFrom(string? formClientId, string? formSecret)
    {
        if (AuthenticationHeaderValue.TryParse(Request.Headers.Authorization, out var header)
            && string.Equals(header.Scheme, "Basic", StringComparison.OrdinalIgnoreCase) && header.Parameter is { } parameter)
        {
            try
            {
                var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(parameter));
                var colon = decoded.IndexOf(':', StringComparison.Ordinal);
                if (colon > 0)
                {
                    return new ClientCredentials(Uri.UnescapeDataString(decoded[..colon]), Uri.UnescapeDataString(decoded[(colon + 1)..]), UsedBasicAuthentication: true);
                }
            }
            catch (FormatException)
            {
                // fall through: invalid_client below
            }

            throw OAuthException.InvalidClient("Malformed HTTP Basic client authentication");
        }

        return new ClientCredentials(string.IsNullOrEmpty(formClientId) ? null : formClientId, string.IsNullOrEmpty(formSecret) ? null : formSecret);
    }

    private void NoStore()
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";
    }

    private ContentResult Html(string html)
    {
        Response.Headers.ContentSecurityPolicy = OAuthPages.ContentSecurityPolicy;
        Response.Headers.CacheControl = "no-store";
        return Content(html, "text/html; charset=utf-8");
    }
}
