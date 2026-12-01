using System.Net;
using System.Text.Json.Nodes;
using McpStore.Api.Tests.Infrastructure;

namespace McpStore.Api.Tests;

/// <summary>Connection to remote MCP servers: shared / personal API keys, OAuth settings, proxy with injected credentials.</summary>
public sealed class ConnectionTests(StoreApiFactory factory)
{
    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid().ToString("N")[..8]}";

    private static Task<HttpResponseMessage> Call(HttpClient client, string slug, string method, int id = 1) =>
        McpRpc.Post2026Async(client, $"/gateway/{slug}/mcp", method, null, id);

    private static async Task<string> CreatePrivateRemoteAsync(HttpClient owner, string url)
    {
        using var created = await owner.Post("/api/servers", new JsonObject
        {
            ["name"] = $"io.github.alice/{Unique("conn")}",
            ["title"] = "Protected remote",
            ["summary"] = "A remote Streamable HTTP server protected by an API key, for connection tests.",
            ["visibility"] = "private",
            ["initial_version"] = new JsonObject
            {
                ["version"] = "1.0.0",
                ["transport"] = "streamable-http",
                ["registry_type"] = "remote",
                ["remote_url"] = url,
            },
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(HttpJson.Ct));
        return (await created.Json()).GetProperty("slug").GetString()!;
    }

    private static async Task<string> IdOf(HttpClient client) => (await client.GetJson("/api/auth/me")).GetProperty("id").GetString()!;

    [Fact]
    public async Task Shared_api_key_is_injected_by_the_proxy_for_everyone_with_access()
    {
        var (process, url) = await TestUpstream.StartHttpAsync("s3cret");
        try
        {
            using var alice = await factory.As("alice");
            using var bob = await factory.As("bob");
            var slug = await CreatePrivateRemoteAsync(alice, url);

            var initial = await alice.GetJson($"/api/servers/{slug}/connection");
            initial.GetProperty("mode").GetString().Should().Be("none");
            initial.GetProperty("can_configure").GetBoolean().Should().BeTrue();
            (await alice.Put($"/api/servers/{slug}/connection", new { mode = "api_key", header_name = "X-API-Key" })).StatusCode
                .Should().Be(HttpStatusCode.UnprocessableEntity, "a shared key is required");

            using var saved = await alice.Put($"/api/servers/{slug}/connection", new { mode = "api_key", header_name = "X-API-Key", api_key = "s3cret", proxy_enabled = true });
            saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(HttpJson.Ct));
            var body = await saved.Content.ReadAsStringAsync(HttpJson.Ct);
            body.Should().NotContain("s3cret", "secrets are write-only");
            var connection = await saved.Json();
            connection.GetProperty("has_api_key").GetBoolean().Should().BeTrue();
            connection.GetProperty("header_prefix").GetString().Should().BeEmpty();
            connection.GetProperty("proxy_url").GetString().Should().EndWith($"/gateway/{slug}/mcp");

            var test = await (await alice.Post($"/api/servers/{slug}/connection/test")).Json();
            test.GetProperty("ok").GetBoolean().Should().BeTrue(test.ToString());
            test.GetProperty("tools").EnumerateArray().Select(t => t.GetString()).Should().Contain("remote_echo");

            var discovery = await (await alice.Post($"/api/servers/{slug}/connection/discover")).Json();
            discovery.GetProperty("requires_auth").GetBoolean().Should().BeTrue();
            discovery.GetProperty("authorization_endpoint").ValueKind.Should().Be(System.Text.Json.JsonValueKind.Null);

            // a private server: invisible (404) until shared, then usable but not configurable
            (await bob.Get($"/api/servers/{slug}/connection")).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await Call(bob, slug, "tools/list")).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await alice.Post($"/api/servers/{slug}/shares", new { user_id = await IdOf(bob), role = "viewer" })).StatusCode.Should().Be(HttpStatusCode.OK);
            var bobView = await bob.GetJson($"/api/servers/{slug}/connection");
            bobView.GetProperty("can_configure").GetBoolean().Should().BeFalse();
            bobView.GetProperty("credential").GetProperty("required").GetBoolean().Should().BeFalse();
            (await bob.Put($"/api/servers/{slug}/connection", new { mode = "none" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

            using var list = await Call(bob, slug, "tools/list");
            list.StatusCode.Should().Be(HttpStatusCode.OK, await list.Content.ReadAsStringAsync(HttpJson.Ct));
            (await McpRpc.ResultAsync(list)).GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).Should().Equal("remote_echo");
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(HttpJson.Ct);
            process.Dispose();
        }
    }

    [Fact]
    public async Task Personal_api_keys_give_each_user_their_own_upstream_session()
    {
        var (process, url) = await TestUpstream.StartHttpAsync("bob-key");
        try
        {
            using var alice = await factory.As("alice");
            using var bob = await factory.As("bob");
            var slug = await CreatePrivateRemoteAsync(alice, url);
            (await alice.Post($"/api/servers/{slug}/shares", new { user_id = await IdOf(bob), role = "viewer" })).StatusCode.Should().Be(HttpStatusCode.OK);
            using var saved = await alice.Put($"/api/servers/{slug}/connection", new { mode = "api_key", header_name = "X-API-Key", per_user = true, proxy_enabled = true });
            saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(HttpJson.Ct));

            var bobView = await bob.GetJson($"/api/servers/{slug}/connection");
            bobView.GetProperty("credential").GetProperty("required").GetBoolean().Should().BeTrue();
            bobView.GetProperty("credential").GetProperty("connected").GetBoolean().Should().BeFalse();
            (await Call(bob, slug, "tools/list")).StatusCode.Should().Be(HttpStatusCode.Conflict, "bob has not entered his key yet");
            (await (await bob.Post($"/api/servers/{slug}/connection/test")).Json()).GetProperty("ok").GetBoolean().Should().BeFalse();

            (await bob.Put($"/api/servers/{slug}/connection/credential", new { api_key = "bob-key" })).StatusCode.Should().Be(HttpStatusCode.OK);
            (await bob.GetJson($"/api/servers/{slug}/connection")).GetProperty("credential").GetProperty("connected").GetBoolean().Should().BeTrue();
            (await (await bob.Post($"/api/servers/{slug}/connection/test")).Json()).GetProperty("ok").GetBoolean().Should().BeTrue();
            using var list = await Call(bob, slug, "tools/list");
            list.StatusCode.Should().Be(HttpStatusCode.OK, await list.Content.ReadAsStringAsync(HttpJson.Ct));

            // alice's session is separate: she has no key of her own
            (await Call(alice, slug, "tools/list")).StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await alice.GetJson($"/api/servers/{slug}/connection")).GetProperty("credential").GetProperty("connected").GetBoolean().Should().BeFalse();

            (await bob.Delete($"/api/servers/{slug}/connection/credential")).StatusCode.Should().Be(HttpStatusCode.OK);
            (await Call(bob, slug, "tools/list", 2)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(HttpJson.Ct);
            process.Dispose();
        }
    }

    [Fact]
    public async Task Per_user_oauth_builds_a_pkce_authorization_url_and_rejects_forged_state()
    {
        using var alice = await factory.As("alice");
        var slug = await CreatePrivateRemoteAsync(alice, "https://mcp.example.com/mcp");
        (await alice.Put($"/api/servers/{slug}/connection", new { mode = "oauth_user" })).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        using var saved = await alice.Put($"/api/servers/{slug}/connection", new
        {
            mode = "oauth_user",
            authorization_endpoint = "https://auth.example.com/authorize",
            token_endpoint = "https://auth.example.com/token",
            client_id = "store-client",
            scopes = "mcp.read",
        });
        saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(HttpJson.Ct));
        (await saved.Json()).GetProperty("credential").GetProperty("required").GetBoolean().Should().BeTrue();

        var authorize = await alice.GetJson($"/api/servers/{slug}/connection/authorize?origin=http://127.0.0.1:4200");
        var authUrl = new Uri(authorize.GetProperty("authorization_url").GetString()!);
        authUrl.GetLeftPart(UriPartial.Path).Should().Be("https://auth.example.com/authorize");
        var query = Uri.UnescapeDataString(authUrl.Query);
        query.Should().Contain("client_id=store-client").And.Contain("code_challenge_method=S256").And.Contain("redirect_uri=http://127.0.0.1:4200/connections/callback")
            .And.Contain("resource=https://mcp.example.com/mcp").And.Contain("scope=mcp.read");

        (await alice.Get($"/api/servers/{slug}/connection/authorize?origin=https://evil.example.com")).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await alice.Post("/api/connections/oauth/callback", new { code = "x", state = "forged" })).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // the state is bound to the user who started the flow
        using var bob = await factory.As("bob");
        var state = System.Web.HttpUtility.ParseQueryString(authUrl.Query)["state"];
        (await bob.Post("/api/connections/oauth/callback", new { code = "x", state })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
    [Theory]
    [InlineData("", false, null)]
    [InlineData("api://mcp-app", false, "api://mcp-app")]
    [InlineData("", true, "https://mcp.example.com/mcp")]
    public async Task Per_user_oauth_leaves_the_resource_to_the_scopes_for_entra(string resource, bool otherServer, string? expected)
    {
        using var alice = await factory.As("alice");
        var slug = await CreatePrivateRemoteAsync(alice, "https://mcp.example.com/mcp");
        var host = otherServer ? "https://auth.example.com" : "https://login.microsoftonline.com/tenant/oauth2/v2.0";
        using var saved = await alice.Put($"/api/servers/{slug}/connection", new
        {
            mode = "oauth_user",
            authorization_endpoint = $"{host}/authorize",
            token_endpoint = $"{host}/token",
            client_id = "store-client",
            scopes = "api://mcp-app/access_as_user offline_access",
            resource,
        });
        saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(HttpJson.Ct));

        var authorize = await alice.GetJson($"/api/servers/{slug}/connection/authorize?origin=http://127.0.0.1:4200");
        var query = System.Web.HttpUtility.ParseQueryString(new Uri(authorize.GetProperty("authorization_url").GetString()!).Query);
        query["resource"].Should().Be(expected);
        query["scope"].Should().Be("api://mcp-app/access_as_user offline_access");
    }

    [Fact]
    public async Task Connection_settings_set_the_declared_auth_type()
    {
        using var alice = await factory.As("alice");
        var slug = await CreatePrivateRemoteAsync(alice, "https://mcp.example.com/mcp");
        (await alice.GetJson($"/api/servers/{slug}")).GetProperty("auth_type").GetString().Should().Be("none");

        (await alice.Put($"/api/servers/{slug}/connection", new { mode = "api_key", per_user = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await alice.GetJson($"/api/servers/{slug}")).GetProperty("auth_type").GetString().Should().Be("api_key");

        (await alice.Put($"/api/servers/{slug}/connection", new
        {
            mode = "oauth_user",
            authorization_endpoint = "https://auth.example.com/authorize",
            token_endpoint = "https://auth.example.com/token",
            client_id = "store-client",
            scopes = "mcp.read mcp.write",
        })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await alice.GetJson($"/api/servers/{slug}")).GetProperty("auth_type").GetString().Should().Be("oauth2");
        var meta = (await alice.GetJson($"/api/servers/{slug}/server.json")).GetProperty("_meta").GetProperty("io.mcp-store");
        meta.GetProperty("authType").GetString().Should().Be("oauth2");
        meta.GetProperty("oauth").GetProperty("resource").GetString().Should().Be("https://mcp.example.com/mcp");
        meta.GetProperty("oauth").GetProperty("scopes_supported").EnumerateArray().Select(x => x.GetString()).Should().Equal("mcp.read", "mcp.write");

        (await alice.Put($"/api/servers/{slug}/connection", new { mode = "none" })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await alice.GetJson($"/api/servers/{slug}")).GetProperty("auth_type").GetString().Should().Be("none");
    }

    [Theory]
    [InlineData(true, "api_key")]
    [InlineData(false, "none")]
    public async Task Package_auth_type_comes_from_its_secret_variables(bool secret, string expected)
    {
        using var alice = await factory.As("alice");
        using var created = await alice.Post("/api/servers", new JsonObject
        {
            ["name"] = $"io.github.alice/{Unique("pkg")}",
            ["title"] = "Package server",
            ["summary"] = "A stdio package server used to check the derived authentication type.",
            ["visibility"] = "private",
            ["initial_version"] = new JsonObject
            {
                ["version"] = "1.0.0",
                ["registry_type"] = "npm",
                ["package_identifier"] = "@acme/mcp-auth-check",
                ["env_vars"] = new JsonArray(new JsonObject { ["name"] = "ACME_TOKEN", ["secret"] = secret }),
            },
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(HttpJson.Ct));
        (await created.Json()).GetProperty("auth_type").GetString().Should().Be(expected);
    }
}
