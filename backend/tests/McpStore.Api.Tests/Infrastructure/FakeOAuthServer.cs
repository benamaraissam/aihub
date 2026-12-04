using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace McpStore.Api.Tests.Infrastructure;

/// <summary>
/// A remote MCP server with its own OAuth authorization server, on 127.0.0.1 (never a real provider): RFC 9728 /
/// RFC 8414 metadata, an authorization endpoint that approves at once as <see cref="NextUser"/>, a token endpoint
/// (authorization code + PKCE, rotating refresh tokens, RFC 8693 token exchange), RFC 7591 registration, and an
/// <c>/mcp</c> endpoint that answers 401 without a token it issued.
/// </summary>
public sealed class FakeOAuthServer : IAsyncDisposable
{
    public const string RegisteredClientId = "registered-client";
    public const string ExchangeClientId = "exchange-client";
    public const string ExchangeClientSecret = "exchange-secret";

    private readonly WebApplication _app;
    private readonly ConcurrentDictionary<string, (string Challenge, string User, string? ClientId, string RedirectUri)> _codes = new();
    private readonly ConcurrentDictionary<string, string> _refreshTokens = new();
    private readonly ConcurrentDictionary<string, string> _accessTokens = new();

    private FakeOAuthServer(WebApplication app) => _app = app;

    public string Base { get; private set; } = string.Empty;

    public string McpUrl => Base + "/mcp";

    /// <summary>Who approves at the authorization endpoint.</summary>
    public string NextUser { get; set; } = "upstream-user";

    /// <summary>Lifetime of issued access tokens (seconds).</summary>
    public int ExpiresIn { get; set; } = 3600;

    public bool AdvertiseTokenExchange { get; set; }

    /// <summary>Refuse every refresh token (the user revoked the store's access at this server).</summary>
    public bool RejectRefresh { get; set; }

    public int RefreshCount { get; private set; }

    public int ExchangeCount { get; private set; }

    public string? LastResource { get; private set; }

    public string? LastSubjectToken { get; private set; }

    /// <summary>The bearer token of the last request to <c>/mcp</c> (what the gateway sent upstream).</summary>
    public string? LastMcpToken { get; private set; }

    /// <summary>Whether <paramref name="token"/> is a live access token issued here, and for whom.</summary>
    public string? UserOf(string token) => _accessTokens.GetValueOrDefault(token);

    public static async Task<FakeOAuthServer> StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();
        var fake = new FakeOAuthServer(app);
        fake.Map(app);
        await app.StartAsync(HttpJson.Ct);
        fake.Base = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First().TrimEnd('/');
        return fake;
    }

    private void Map(WebApplication app)
    {
        app.MapGet("/.well-known/oauth-protected-resource/mcp", () => Results.Json(new JsonObject
        {
            ["resource"] = McpUrl,
            ["authorization_servers"] = new JsonArray(Base),
            ["scopes_supported"] = new JsonArray("mcp:tools"),
        }));
        app.MapGet("/.well-known/oauth-authorization-server", () =>
        {
            var grants = new JsonArray("authorization_code", "refresh_token");
            if (AdvertiseTokenExchange)
            {
                grants.Add("urn:ietf:params:oauth:grant-type:token-exchange");
            }

            return Results.Json(new JsonObject
            {
                ["issuer"] = Base,
                ["authorization_endpoint"] = Base + "/authorize",
                ["token_endpoint"] = Base + "/token",
                ["registration_endpoint"] = Base + "/register",
                ["grant_types_supported"] = grants,
                ["scopes_supported"] = new JsonArray("mcp:tools"),
            });
        });
        app.MapPost("/register", () => Results.Json(new JsonObject { ["client_id"] = RegisteredClientId }, statusCode: 201));
        app.MapGet("/authorize", (HttpRequest request) =>
        {
            var q = request.Query;
            if (q["response_type"] != "code" || q["code_challenge_method"] != "S256" || string.IsNullOrEmpty(q["code_challenge"]) || string.IsNullOrEmpty(q["redirect_uri"]))
            {
                return Results.BadRequest();
            }

            LastResource = q["resource"];
            var code = Guid.NewGuid().ToString("N");
            _codes[code] = (q["code_challenge"]!, NextUser, q["client_id"], q["redirect_uri"]!);
            return Results.Redirect($"{q["redirect_uri"]}?code={code}&state={Uri.EscapeDataString(q["state"].ToString())}");
        });
        app.MapPost("/token", async (HttpRequest request) =>
        {
            var form = await request.ReadFormAsync();
            switch (form["grant_type"].ToString())
            {
                case "authorization_code":
                    if (!_codes.TryRemove(form["code"].ToString(), out var issued)
                        || issued.RedirectUri != form["redirect_uri"]
                        || issued.ClientId != (form["client_id"].ToString() is { Length: > 0 } id ? id : BasicClientId(request))
                        || Challenge(form["code_verifier"].ToString()) != issued.Challenge)
                    {
                        return Error("invalid_grant");
                    }

                    LastResource = form["resource"];
                    return Issue(issued.User);
                case "refresh_token":
                    if (!_refreshTokens.TryRemove(form["refresh_token"].ToString(), out var user) || RejectRefresh)
                    {
                        return Error("invalid_grant");
                    }

                    RefreshCount++;
                    return Issue(user);
                case "urn:ietf:params:oauth:grant-type:token-exchange":
                    if (BasicClientId(request, ExchangeClientSecret) != ExchangeClientId || string.IsNullOrEmpty(form["subject_token"])
                        || form["subject_token_type"] != "urn:ietf:params:oauth:token-type:access_token")
                    {
                        return Error("invalid_request");
                    }

                    ExchangeCount++;
                    LastSubjectToken = form["subject_token"];
                    return Issue("exchanged-user", refresh: false);
                default:
                    return Error("unsupported_grant_type");
            }
        });
        app.MapPost("/mcp", (HttpRequest request) =>
        {
            var header = request.Headers.Authorization.ToString();
            LastMcpToken = header.StartsWith("Bearer ", StringComparison.Ordinal) ? header[7..] : null;
            return header.Length > 7 && UserOf(header[7..]) is not null
                ? (IResult)Results.Json(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "not an MCP server" } })
                : Unauthorized();
        });
    }

    private ChallengeResult Unauthorized() => new(Base);

    private IResult Issue(string user, bool refresh = true)
    {
        var token = Jwt(user);
        _accessTokens[token] = user;
        var body = new JsonObject { ["access_token"] = token, ["token_type"] = "Bearer", ["expires_in"] = ExpiresIn };
        if (refresh)
        {
            var refreshToken = Guid.NewGuid().ToString("N");
            _refreshTokens[refreshToken] = user;
            body["refresh_token"] = refreshToken;
        }

        return Results.Json(body);
    }

    private static IResult Error(string error) => Results.Json(new JsonObject { ["error"] = error }, statusCode: 400);

    private static string Jwt(string user)
    {
        static string Part(JsonObject o) => Convert.ToBase64String(Encoding.UTF8.GetBytes(o.ToJsonString())).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        return $"{Part(new JsonObject { ["alg"] = "none" })}.{Part(new JsonObject { ["sub"] = user, ["preferred_username"] = user, ["jti"] = Guid.NewGuid().ToString("N") })}.sig";
    }

    private static string Challenge(string verifier) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string? BasicClientId(HttpRequest request, string? expectedSecret = null)
    {
        var header = request.Headers.Authorization.ToString();
        if (!header.StartsWith("Basic ", StringComparison.Ordinal))
        {
            return null;
        }

        var parts = Encoding.UTF8.GetString(Convert.FromBase64String(header[6..])).Split(':', 2);
        return expectedSecret is null || Uri.UnescapeDataString(parts[1]) == expectedSecret ? Uri.UnescapeDataString(parts[0]) : null;
    }

    public async ValueTask DisposeAsync() => await _app.DisposeAsync();

    /// <summary>401 with the RFC 9728 pointer, like a protected MCP server.</summary>
    private sealed class ChallengeResult(string baseUrl) : IResult
    {
        public Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.StatusCode = 401;
            httpContext.Response.Headers.WWWAuthenticate = $"Bearer resource_metadata=\"{baseUrl}/.well-known/oauth-protected-resource/mcp\"";
            return Task.CompletedTask;
        }
    }
}
