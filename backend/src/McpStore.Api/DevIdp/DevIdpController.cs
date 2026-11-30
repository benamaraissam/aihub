using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.JsonWebTokens;

namespace McpStore.Api.DevIdp;

/// <summary>
/// Endpoints of the built-in development OpenID Connect provider (<c>/dev-idp</c>). Only mapped when
/// <c>Auth:Mode = Dev</c>.
/// </summary>
[ApiController]
[Route("dev-idp")]
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class DevIdpController(DevIdentityProvider idp) : ControllerBase
{
    /// <summary>OpenID Connect discovery document.</summary>
    [HttpGet(".well-known/openid-configuration")]
    public IActionResult Discovery() => Content(idp.DiscoveryDocument().ToJsonString(), "application/json");

    /// <summary>Signing keys.</summary>
    [HttpGet("jwks")]
    public IActionResult Jwks() => Content(idp.Jwks().ToJsonString(), "application/json");

    /// <summary>Renders the sign-in page for an authorization request.</summary>
    [HttpGet("authorize")]
    public IActionResult Authorize()
    {
        var p = Request.Query.ToDictionary(kv => kv.Key, kv => kv.Value.ToString(), StringComparer.Ordinal);
        p.TryAdd("scope", "openid profile");
        var error = idp.ValidateAuthorizeRequest(p);
        return error is null ? LoginPage(p, null) : OAuthError("invalid_request", error);
    }

    /// <summary>Handles the sign-in form and redirects back with an authorization code.</summary>
    [HttpPost("authorize")]
    [Consumes("application/x-www-form-urlencoded")]
    [EnableRateLimiting("auth")]
    public IActionResult AuthorizeSubmit([FromForm] IFormCollection form)
    {
        ArgumentNullException.ThrowIfNull(form);
        var p = form.Where(kv => kv.Key is not ("username" or "password"))
            .ToDictionary(kv => kv.Key, kv => kv.Value.ToString(), StringComparer.Ordinal);
        var error = idp.ValidateAuthorizeRequest(p);
        if (error is not null)
        {
            return OAuthError("invalid_request", error);
        }

        var user = idp.FindUser(form["username"].ToString());
        if (user is null || user.Password != form["password"].ToString())
        {
            return LoginPage(p, "Invalid username or password");
        }

        var code = idp.CreateAuthorizationCode(p, user);
        var query = new List<string> { $"code={Uri.EscapeDataString(code)}" };
        if (p.TryGetValue("state", out var state) && !string.IsNullOrEmpty(state))
        {
            query.Add($"state={Uri.EscapeDataString(state)}");
        }

        query.Add($"iss={Uri.EscapeDataString(idp.Issuer)}");
        var redirect = p["redirect_uri"];
        var separator = redirect.Contains('?', StringComparison.Ordinal) ? '&' : '?';
        return Redirect($"{redirect}{separator}{string.Join('&', query)}");
    }

    /// <summary>Token endpoint (authorization_code + PKCE, refresh_token).</summary>
    [HttpPost("token")]
    [Consumes("application/x-www-form-urlencoded")]
    [EnableRateLimiting("auth")]
    public IActionResult Token([FromForm] IFormCollection form)
    {
        ArgumentNullException.ThrowIfNull(form);
        var data = form.ToDictionary(kv => kv.Key, kv => kv.Value.ToString(), StringComparer.Ordinal);
        var (tokens, error, description) = idp.ExchangeToken(data);
        Response.Headers.CacheControl = "no-store";
        return tokens is null
            ? OAuthError(error!, description!)
            : Content(tokens.ToJsonString(), "application/json");
    }

    /// <summary>OIDC userinfo.</summary>
    [HttpGet("userinfo")]
    [HttpPost("userinfo")]
    public IActionResult UserInfo()
    {
        var header = Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : string.Empty;
        string? subject = null;
        try
        {
            subject = new JsonWebToken(token).Subject;
        }
        catch (ArgumentException)
        {
            // malformed token
        }

        var info = subject is null ? null : idp.UserInfo(subject);
        return info is null
            ? OAuthError("invalid_token", "Invalid access token", StatusCodes.Status401Unauthorized)
            : Content(info.ToJsonString(), "application/json");
    }

    /// <summary>Dynamic Client Registration (RFC 7591) used by MCP clients.</summary>
    [HttpPost("register")]
    public IActionResult Register([FromBody] JsonObject request)
    {
        var client = idp.RegisterClient(request);
        return new ContentResult { StatusCode = StatusCodes.Status201Created, Content = client.ToJsonString(), ContentType = "application/json" };
    }

    /// <summary>RP-initiated logout.</summary>
    [HttpGet("end_session")]
    public IActionResult EndSession(
        [FromQuery(Name = "post_logout_redirect_uri")] string? postLogoutRedirectUri,
        [FromQuery] string? state,
        [FromServices] Microsoft.Extensions.Options.IOptions<Application.Options.StoreOptions> store)
    {
        var target = postLogoutRedirectUri ?? store.Value.FrontendBase;
        if (!Uri.TryCreate(target, UriKind.Absolute, out _) || !idp.IsRedirectAllowed("post-logout", target))
        {
            target = store.Value.FrontendBase;
        }

        if (!string.IsNullOrEmpty(state))
        {
            target += (target.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "state=" + Uri.EscapeDataString(state);
        }

        return Redirect(target);
    }

    private ContentResult OAuthError(string error, string description, int status = StatusCodes.Status400BadRequest) => new()
    {
        StatusCode = status,
        ContentType = "application/json",
        Content = new JsonObject { ["error"] = error, ["error_description"] = description }.ToJsonString(),
    };

    private ContentResult LoginPage(Dictionary<string, string> p, string? error)
    {
        static string E(string? s) => WebUtility.HtmlEncode(s ?? string.Empty);
        var hidden = new StringBuilder();
        foreach (var (key, value) in p)
        {
            hidden.Append(System.Globalization.CultureInfo.InvariantCulture, $"<input type=\"hidden\" name=\"{E(key)}\" value=\"{E(value)}\">");
        }

        var html = LoginTemplate
            .Replace("{{action}}", E($"{idp.Issuer}/authorize"), StringComparison.Ordinal)
            .Replace("{{client}}", E(p.GetValueOrDefault("client_id")), StringComparison.Ordinal)
            .Replace("{{scope}}", E(p.GetValueOrDefault("scope")), StringComparison.Ordinal)
            .Replace("{{hidden}}", hidden.ToString(), StringComparison.Ordinal)
            .Replace("{{error}}", error is null ? string.Empty : $"<div class=\"err\" role=\"alert\">{E(error)}</div>", StringComparison.Ordinal);
        Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'unsafe-inline'; form-action *; frame-ancestors 'none'";
        return new ContentResult
        {
            StatusCode = error is null ? StatusCodes.Status200OK : StatusCodes.Status401Unauthorized,
            ContentType = "text/html; charset=utf-8",
            Content = html,
        };
    }

    private const string LoginTemplate = """
        <!doctype html><html lang="en"><head><meta charset="utf-8"><title>MCP Store · Development sign-in</title>
        <meta name="viewport" content="width=device-width,initial-scale=1">
        <style>
        :root{color-scheme:light dark;--brand:linear-gradient(135deg,#6366f1 0%,#8b5cf6 50%,#a855f7 100%);--bg:#f8fafc;--card:#fff;--text:#0f172a;--muted:#64748b;--line:#e2e8f0}
        @media (prefers-color-scheme:dark){:root{--bg:#0a0a0f;--card:#12121a;--text:#f8fafc;--muted:#94a3b8;--line:rgba(255,255,255,.1)}}
        *{box-sizing:border-box}body{margin:0;min-height:100vh;display:grid;place-items:center;font-family:-apple-system,BlinkMacSystemFont,'Segoe UI',Inter,Roboto,sans-serif;background:var(--bg);color:var(--text)}
        .card{width:min(420px,92vw);background:var(--card);border:1px solid var(--line);border-radius:1rem;padding:2rem;box-shadow:0 1px 3px rgba(0,0,0,.05),0 10px 40px -10px rgba(0,0,0,.18)}
        .mark{width:2.5rem;height:2.5rem;border-radius:12px;background:var(--brand);display:grid;place-items:center;color:#fff;font-weight:700;margin-bottom:1rem}
        h1{margin:0 0 .25rem;font-size:1.375rem;letter-spacing:-.025em}p{margin:0 0 1.5rem;color:var(--muted);font-size:.875rem}
        label{display:block;font-size:.8125rem;color:var(--muted);margin:.875rem 0 .375rem;font-weight:500}
        input{width:100%;padding:.625rem .75rem;border-radius:.5rem;border:1px solid var(--line);background:transparent;color:var(--text);font-size:.9375rem}
        input:focus{outline:2px solid #6366f1;outline-offset:1px}
        button{margin-top:1.5rem;width:100%;padding:.7rem;border:0;border-radius:.5rem;background:linear-gradient(135deg,#6366f1 0%,#8b5cf6 100%);color:#fff;font-weight:600;font-size:.9375rem;cursor:pointer}
        button:hover{box-shadow:0 4px 12px rgba(99,102,241,.4)}.err{color:#ef4444;font-size:.8125rem;margin-top:.75rem}
        .badge{display:inline-block;font-size:.6875rem;font-weight:600;letter-spacing:.06em;text-transform:uppercase;padding:.2rem .6rem;border-radius:999px;background:rgba(99,102,241,.12);color:#6366f1;margin-bottom:.75rem}
        .users{margin-top:1.25rem;font-size:.75rem;color:var(--muted)}code{font-family:'JetBrains Mono',Consolas,monospace;color:#8b5cf6}
        </style></head><body><form class="card" method="post" action="{{action}}">
        <div class="mark">M</div><span class="badge">Development identity provider</span>
        <h1>Sign in to MCP Store</h1><p>Client <b>{{client}}</b> requests: {{scope}}</p>
        <label for="u">Username</label><input id="u" name="username" autofocus autocomplete="username" required>
        <label for="p">Password</label><input id="p" name="password" type="password" autocomplete="current-password" required>
        {{hidden}}<button type="submit">Continue</button>{{error}}
        <div class="users">Demo accounts: <code>admin/admin</code> (administrator), <code>alice/alice</code> (publisher), <code>bob/bob</code> (user)</div>
        </form></body></html>
        """;
}
