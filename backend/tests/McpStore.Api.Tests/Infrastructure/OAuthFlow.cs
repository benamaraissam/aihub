using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Web;

namespace McpStore.Api.Tests.Infrastructure;

/// <summary>
/// Drives the store's authorization server like an MCP client plus the user's browser: registration, consent page,
/// sign-in at the development provider, callback, token endpoint. One instance = one browser (its own cookies).
/// </summary>
public sealed partial class OAuthFlow(StoreApiFactory factory) : IDisposable
{
    public const string Mcp = StoreApiFactory.PublicUrl + "/mcp";

    public HttpClient Browser { get; } = factory.Anonymous();

    public static string Redirect(int port = 33418) => $"http://127.0.0.1:{port}/callback";

    public async Task<JsonElement> RegisterAsync(string name, params string[] redirectUris)
    {
        using var response = await PostJsonAsync("/oauth/register", new JsonObject
        {
            ["client_name"] = name,
            ["redirect_uris"] = new JsonArray(redirectUris.Select(u => (JsonNode)u).ToArray()),
        });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(HttpJson.Ct));
        return await response.Json();
    }

    public async Task<HttpResponseMessage> PostJsonAsync(string path, JsonObject body) =>
        await Browser.PostAsync(new Uri(path, UriKind.Relative), new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json"), HttpJson.Ct);

    public static string AuthorizeQuery(string clientId, string redirectUri, string challenge, string? resource = Mcp, string state = "client-state", string scope = "mcp offline_access") =>
        string.Join('&', new Dictionary<string, string?>
        {
            ["response_type"] = "code",
            ["client_id"] = clientId,
            ["redirect_uri"] = redirectUri,
            ["code_challenge"] = challenge,
            ["code_challenge_method"] = "S256",
            ["state"] = state,
            ["scope"] = scope,
            ["resource"] = resource,
        }.Where(kv => kv.Value is not null).Select(kv => $"{kv.Key}={Uri.EscapeDataString(kv.Value!)}"));

    /// <summary>The consent page and its hidden fields.</summary>
    public async Task<(string Html, Dictionary<string, string> Fields)> ConsentAsync(string query)
    {
        using var page = await Browser.Get($"/oauth/authorize?{query}");
        var html = await page.Content.ReadAsStringAsync(HttpJson.Ct);
        page.StatusCode.Should().Be(HttpStatusCode.OK, html);
        var fields = HiddenInput().Matches(html).ToDictionary(m => HttpUtility.HtmlDecode(m.Groups[1].Value), m => HttpUtility.HtmlDecode(m.Groups[2].Value));
        return (html, fields);
    }

    /// <summary>Submits the consent form; returns the provider authorization URL.</summary>
    public async Task<Uri> ChooseProviderAsync(Dictionary<string, string> fields, string provider = "dev", HttpClient? browser = null)
    {
        var form = new Dictionary<string, string>(fields) { ["provider"] = provider };
        using var response = await (browser ?? Browser).PostAsync(new Uri("/oauth/authorize", UriKind.Relative), new FormUrlEncodedContent(form), HttpJson.Ct);
        response.StatusCode.Should().Be(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync(HttpJson.Ct));
        return response.Headers.Location!;
    }

    /// <summary>Signs in at the development provider; returns the store callback URL it redirects to.</summary>
    public async Task<Uri> SignInUpstreamAsync(Uri providerAuthorize, string username)
    {
        var form = HttpUtility.ParseQueryString(providerAuthorize.Query).AllKeys.ToDictionary(k => k!, k => HttpUtility.ParseQueryString(providerAuthorize.Query)[k]!);
        form["username"] = username;
        form["password"] = username;
        using var response = await Browser.PostAsync(new Uri(providerAuthorize.AbsolutePath, UriKind.Relative), new FormUrlEncodedContent(form), HttpJson.Ct);
        response.StatusCode.Should().Be(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync(HttpJson.Ct));
        return response.Headers.Location!;
    }

    /// <summary>Follows the provider's redirect to the store callback.</summary>
    public async Task<HttpResponseMessage> CallbackAsync(Uri callback, HttpClient? browser = null) =>
        await (browser ?? Browser).Get(callback.PathAndQuery);

    /// <summary>The whole browser part; returns the client redirect (with <c>code</c> or <c>error</c>).</summary>
    public async Task<Uri> AuthorizeAsync(string clientId, string redirectUri, string challenge, string username = "alice", string? resource = Mcp)
    {
        var (_, fields) = await ConsentAsync(AuthorizeQuery(clientId, redirectUri, challenge, resource));
        var callback = await SignInUpstreamAsync(await ChooseProviderAsync(fields), username);
        using var response = await CallbackAsync(callback);
        response.StatusCode.Should().Be(HttpStatusCode.Redirect, await response.Content.ReadAsStringAsync(HttpJson.Ct));
        return response.Headers.Location!;
    }

    public static string? Query(Uri uri, string name) => HttpUtility.ParseQueryString(uri.Query)[name];

    public async Task<HttpResponseMessage> TokenAsync(Dictionary<string, string> form, (string Id, string Secret)? basic = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/oauth/token", UriKind.Relative)) { Content = new FormUrlEncodedContent(form) };
        if (basic is { } b)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Uri.EscapeDataString(b.Id)}:{Uri.EscapeDataString(b.Secret)}")));
        }

        return await Browser.SendAsync(request, HttpJson.Ct);
    }

    /// <summary>Registration + authorization + code redemption: a signed-in MCP client.</summary>
    public async Task<SignedInClient> SignInAsync(string name, string username = "alice", string? resource = Mcp)
    {
        var redirect = Redirect();
        var clientId = (await RegisterAsync(name, redirect)).GetProperty("client_id").GetString()!;
        var (verifier, challenge) = Pkce.Create();
        var code = Query(await AuthorizeAsync(clientId, redirect, challenge, username, resource), "code")!;
        using var token = await TokenAsync(new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = redirect,
            ["client_id"] = clientId,
            ["code_verifier"] = verifier,
            ["resource"] = resource ?? Mcp,
        });
        token.StatusCode.Should().Be(HttpStatusCode.OK, await token.Content.ReadAsStringAsync(HttpJson.Ct));
        var json = await token.Json();
        return new SignedInClient(clientId, json.GetProperty("access_token").GetString()!, json.GetProperty("refresh_token").GetString()!);
    }

    public async Task<HttpResponseMessage> RefreshAsync(string clientId, string refreshToken) =>
        await TokenAsync(new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refreshToken, ["client_id"] = clientId });

    /// <summary>An MCP <c>initialize</c> with an access token.</summary>
    public async Task<HttpResponseMessage> CallMcpAsync(string accessToken, string path = "/mcp")
    {
        using var client = factory.Anonymous();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await McpRpc.PostAsync(client, path, McpRpc.Request("initialize", new JsonObject
        {
            ["protocolVersion"] = McpRpc.V2025,
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "oauth-test", ["version"] = "1" },
        }));
    }

    public void Dispose() => Browser.Dispose();

    [GeneratedRegex("<input type=\"hidden\" name=\"([^\"]+)\" value=\"([^\"]*)\">")]
    private static partial Regex HiddenInput();
}

public sealed record SignedInClient(string ClientId, string AccessToken, string RefreshToken);
