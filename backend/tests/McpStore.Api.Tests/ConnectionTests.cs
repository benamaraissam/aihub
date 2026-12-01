using System.Net;
using System.Text.Json.Nodes;
using McpStore.Api.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace McpStore.Api.Tests;

/// <summary>Connection to remote MCP servers: shared / personal API keys, OAuth settings, proxy with injected credentials.</summary>
public sealed class ConnectionTests(StoreApiFactory factory)
{
    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid().ToString("N")[..8]}";

    private static Task<HttpResponseMessage> Call(HttpClient client, string slug, string method, int id = 1) =>
        McpRpc.Post2026Async(client, $"/gateway/{slug}/mcp", method, null, id);

    private static async Task<string> CreatePrivateRemoteAsync(HttpClient owner, string url, params string[] bundledSkills)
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
                ["bundled_skills"] = new JsonArray(bundledSkills.Select(n => (JsonNode)n).ToArray()),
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
    public async Task Gateway_endpoint_serves_the_servers_bundled_skills_next_to_its_tools()
    {
        var (process, url) = await TestUpstream.StartHttpAsync("skills-key");
        try
        {
            using var alice = await factory.As("alice");
            var slug = await CreatePrivateRemoteAsync(alice, url, "pdf-processing");
            (await alice.Put($"/api/servers/{slug}/connection", new { mode = "api_key", header_name = "X-API-Key", api_key = "skills-key", proxy_enabled = true }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            var path = $"/gateway/{slug}/mcp";

            var discover = await McpRpc.ResultAsync(await McpRpc.Post2026Async(alice, path, "server/discover"));
            discover.GetProperty("capabilities").GetProperty("extensions").TryGetProperty("io.modelcontextprotocol/skills", out _).Should().BeTrue(discover.ToString());

            var list = await McpRpc.ResultAsync(await McpRpc.Post2026Async(alice, path, "skills/list", null, 2));
            list.GetProperty("skills").EnumerateArray().Select(s => s.GetProperty("uri").GetString()).Should().Equal("skill://pdf-processing/SKILL.md");

            var read = await McpRpc.ResultAsync(await McpRpc.Post2026Async(alice, path, "resources/read", new JsonObject { ["uri"] = "skill://pdf-processing/SKILL.md" }, 3));
            read.GetProperty("contents")[0].GetProperty("text").GetString().Should().StartWith("---\nname: pdf-processing");

            var resources = await McpRpc.ResultAsync(await McpRpc.Post2026Async(alice, path, "resources/list", null, 4));
            resources.GetProperty("resources").EnumerateArray().Select(r => r.GetProperty("uri").GetString()).Should().Contain("skill://pdf-processing/SKILL.md");

            // only the bundled skills: another published skill is unknown here
            using var other = await McpRpc.Post2026Async(alice, path, "skills/get", new JsonObject { ["uri"] = "skill://sql-query-review/SKILL.md" }, 5);
            (await other.Content.ReadAsStringAsync(HttpJson.Ct)).Should().Contain("Unknown skill");

            // the upstream's tools are still proxied
            var tools = await McpRpc.ResultAsync(await McpRpc.Post2026Async(alice, path, "tools/list", null, 6));
            tools.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).Should().Equal("remote_echo");

            // edited in place: the gateway serves the new list on the next request
            (await alice.Put($"/api/servers/{slug}/skills", new { bundled_skills = new[] { "sql-query-review" } })).StatusCode.Should().Be(HttpStatusCode.OK);
            var edited = await McpRpc.ResultAsync(await McpRpc.Post2026Async(alice, path, "skills/list", null, 7));
            edited.GetProperty("skills").EnumerateArray().Select(s => s.GetProperty("uri").GetString()).Should().Equal("skill://sql-query-review/SKILL.md");
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(HttpJson.Ct);
            process.Dispose();
        }
    }

    [Fact]
    public async Task Gateway_forwards_the_headers_each_users_client_sets_without_storing_them()
    {
        var (process, url) = await TestUpstream.StartHttpAsync("client-pat");
        try
        {
            using var alice = await factory.As("alice");
            using var bob = await factory.As("bob");
            using var created = await alice.Post("/api/servers", new JsonObject
            {
                ["name"] = $"io.github.alice/{Unique("fwd")}",
                ["title"] = "Client headers",
                ["summary"] = "A remote server that reads a personal header set in each user's MCP client.",
                ["visibility"] = "private",
                ["initial_version"] = new JsonObject
                {
                    ["version"] = "1.0.0",
                    ["transport"] = "streamable-http",
                    ["registry_type"] = "remote",
                    ["remote_url"] = url,
                    ["headers"] = new JsonArray(new JsonObject { ["name"] = "X-API-Key", ["secret"] = true }),
                },
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(HttpJson.Ct));
            var slug = (await created.Json()).GetProperty("slug").GetString()!;
            (await alice.Put($"/api/servers/{slug}/connection", new { mode = "none", proxy_enabled = true })).StatusCode.Should().Be(HttpStatusCode.OK);
            (await alice.Post($"/api/servers/{slug}/shares", new { user_id = await IdOf(bob), role = "viewer" })).StatusCode.Should().Be(HttpStatusCode.OK);

            var detail = await alice.GetJson($"/api/servers/{slug}");
            detail.GetProperty("client_headers").EnumerateArray().Select(h => h.GetString()).Should().Equal("X-API-Key");
            var configs = await alice.GetJson($"/api/servers/{slug}/configs");
            configs.GetProperty("vscode").GetProperty("servers").GetProperty(slug).GetProperty("headers").GetProperty("X-API-Key").GetString().Should().StartWith("${input:");
            configs.GetProperty("vscode").GetProperty("inputs")[0].GetProperty("password").GetBoolean().Should().BeTrue();
            configs.GetProperty("cli").GetString().Should().Contain("--header \"X-API-Key: <X-API-Key>\"");

            var path = $"/gateway/{slug}/mcp";
            var key = new Dictionary<string, string> { ["X-API-Key"] = "client-pat" };
            var tools = await McpRpc.ResultAsync(await McpRpc.Post2026Async(alice, path, "tools/list", null, 1, key));
            tools.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).Should().Equal("remote_echo");

            // bob's client sends nothing: alice's session (and header) is never reused for him
            using var without = await McpRpc.Post2026Async(bob, path, "tools/list", null, 2);
            (await without.Content.ReadAsStringAsync(HttpJson.Ct)).Should().NotContain("remote_echo");

            var bobTools = await McpRpc.ResultAsync(await McpRpc.Post2026Async(bob, path, "tools/list", null, 3, key));
            bobTools.GetProperty("tools").EnumerateArray().Should().ContainSingle();

            // the store keeps no value: the connection still has no key
            (await alice.GetJson($"/api/servers/{slug}/connection")).GetProperty("has_api_key").GetBoolean().Should().BeFalse();
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(HttpJson.Ct);
            process.Dispose();
        }
    }

    [Fact]
    public async Task Bundled_skills_are_edited_in_place_by_the_servers_managers()
    {
        using var alice = await factory.As("alice");
        using var bob = await factory.As("bob");
        var slug = await CreatePrivateRemoteAsync(alice, "https://mcp.example.com/mcp", "pdf-processing");

        using var saved = await alice.Put($"/api/servers/{slug}/skills", new { bundled_skills = new[] { "sql-query-review", "pdf-processing", "sql-query-review" } });
        saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(HttpJson.Ct));
        (await saved.Json()).EnumerateArray().Select(s => s.GetProperty("name").GetString()).Should().Equal("sql-query-review", "pdf-processing");

        var detail = await alice.GetJson($"/api/servers/{slug}");
        detail.GetProperty("versions").GetArrayLength().Should().Be(1, "no new version is published");
        detail.GetProperty("latest_version").GetProperty("bundled_skills").EnumerateArray().Select(n => n.GetString()).Should().Equal("sql-query-review", "pdf-processing");

        (await alice.Put($"/api/servers/{slug}/skills", new { bundled_skills = Array.Empty<string>() })).StatusCode.Should().Be(HttpStatusCode.OK, "all can be removed");
        (await alice.GetJson($"/api/servers/{slug}/skills")).GetArrayLength().Should().Be(0);

        (await alice.Put($"/api/servers/{slug}/skills", new { bundled_skills = new[] { "Not A Skill" } })).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await bob.Put($"/api/servers/{slug}/skills", new { bundled_skills = new[] { "pdf-processing" } })).StatusCode.Should().Be(HttpStatusCode.NotFound, "hidden from bob");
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
    public async Task On_behalf_of_exchanges_the_users_sign_in_for_a_token_of_the_server_api()
    {
        using var alice = await factory.As("alice");
        var slug = await CreatePrivateRemoteAsync(alice, "https://mcp.example.com/mcp");
        (await alice.Put($"/api/servers/{slug}/connection", new { mode = "oauth_on_behalf_of" })).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, "the API scope is required");
        using var saved = await alice.Put($"/api/servers/{slug}/connection", new
        {
            mode = "oauth_on_behalf_of",
            scopes = "api://mcp-app/.default",
            client_id = "ignored",
            token_endpoint = "https://ignored.example.com/token",
            proxy_enabled = true,
        });
        saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(HttpJson.Ct));
        var connection = await saved.Json();
        connection.GetProperty("client_id").ValueKind.Should().Be(System.Text.Json.JsonValueKind.Null, "the store's own application is the middle tier");
        connection.GetProperty("credential").GetProperty("required").GetBoolean().Should().BeFalse("nothing is stored per user");

        var server = await alice.GetJson($"/api/servers/{slug}");
        var serverId = Guid.Parse(server.GetProperty("id").GetString()!);
        var userId = Guid.Parse(await IdOf(alice));

        // Without an organization sign-in (MCP client OAuth grant) there is nothing to exchange.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var credentials = scope.ServiceProvider.GetRequiredService<McpStore.Application.Abstractions.IConnectionCredentials>();
            var missing = () => credentials.HeadersAsync(serverId, Guid.NewGuid(), HttpJson.Ct);
            (await missing.Should().ThrowAsync<McpStore.Application.Exceptions.ConflictException>()).WithMessage("*organization sign-in*");
        }

        using var flow = new OAuthFlow(factory);
        await flow.SignInAsync("OBO Client", "alice", server.GetProperty("gateway_url").GetString());
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var credentials = scope.ServiceProvider.GetRequiredService<McpStore.Application.Abstractions.IConnectionCredentials>();
            var headers = await credentials.HeadersAsync(serverId, userId, HttpJson.Ct);
            var token = new Microsoft.IdentityModel.JsonWebTokens.JsonWebToken(headers["Authorization"]["Bearer ".Length..]);
            token.Audiences.Should().Equal("api://mcp-app");
            token.Subject.Should().Be("10000000-0000-0000-0000-000000000002");
            token.GetClaim("scope").Value.Should().Be("api://mcp-app/.default");

            // cached until it expires: the same token again, no new exchange
            (await credentials.HeadersAsync(serverId, userId, HttpJson.Ct))["Authorization"].Should().Be(headers["Authorization"]);
        }
    }

    [Fact]
    public async Task Service_account_uses_the_stores_application_unless_a_client_is_given()
    {
        using var alice = await factory.As("alice");
        var slug = await CreatePrivateRemoteAsync(alice, "https://mcp.example.com/mcp");

        // The test host only has the development provider, which has no client secret: no default application.
        using var noApp = await alice.Put($"/api/servers/{slug}/connection", new { mode = "oauth_client_credentials", scopes = "api://mcp-app/.default" });
        noApp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await noApp.Content.ReadAsStringAsync(HttpJson.Ct)).Should().Contain("ClientSecret");
        (await alice.GetJson($"/api/servers/{slug}/connection")).GetProperty("app_client_id").ValueKind.Should().Be(System.Text.Json.JsonValueKind.Null);

        (await alice.Put($"/api/servers/{slug}/connection", new { mode = "oauth_client_credentials", client_id = "own-client", token_endpoint = "https://auth.example.com/token" }))
            .StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, "an own client needs its secret");
        using var own = await alice.Put($"/api/servers/{slug}/connection", new
        {
            mode = "oauth_client_credentials",
            client_id = "own-client",
            client_secret = "own-secret",
            token_endpoint = "https://auth.example.com/token",
            scopes = "mcp.read",
        });
        own.StatusCode.Should().Be(HttpStatusCode.OK, await own.Content.ReadAsStringAsync(HttpJson.Ct));
        var body = await own.Content.ReadAsStringAsync(HttpJson.Ct);
        body.Should().NotContain("own-secret");
        (await own.Json()).GetProperty("has_client_secret").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Server_list_filters_the_servers_behind_the_gateway()
    {
        using var alice = await factory.As("alice");
        var slug = await CreatePrivateRemoteAsync(alice, "https://mcp.example.com/mcp");
        async Task<List<string?>> Slugs(bool gateway) =>
            (await alice.GetJson($"/api/servers?gateway={(gateway ? "true" : "false")}&q={slug[^8..]}&page_size=100")).GetProperty("items").EnumerateArray().Select(s => s.GetProperty("slug").GetString()).ToList();

        (await Slugs(true)).Should().NotContain(slug);
        (await Slugs(false)).Should().Contain(slug);
        (await alice.Put($"/api/servers/{slug}/connection", new { mode = "none", proxy_enabled = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Slugs(true)).Should().Contain(slug);
        (await Slugs(false)).Should().NotContain(slug);
    }

    [Fact]
    public async Task Per_user_oauth_is_no_longer_a_mode()
    {
        using var alice = await factory.As("alice");
        var slug = await CreatePrivateRemoteAsync(alice, "https://mcp.example.com/mcp");
        (await alice.Put($"/api/servers/{slug}/connection", new { mode = "oauth_user" })).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await alice.Get($"/api/servers/{slug}/connection/authorize?origin=http://127.0.0.1:4200")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Connection_settings_set_the_declared_auth_type()
    {
        using var alice = await factory.As("alice");
        var slug = await CreatePrivateRemoteAsync(alice, "https://mcp.example.com/mcp");
        (await alice.GetJson($"/api/servers/{slug}")).GetProperty("auth_type").GetString().Should().Be("none");

        (await alice.Put($"/api/servers/{slug}/connection", new { mode = "api_key", per_user = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await alice.GetJson($"/api/servers/{slug}")).GetProperty("auth_type").GetString().Should().Be("api_key");

        (await alice.Put($"/api/servers/{slug}/connection", new { mode = "oauth_on_behalf_of", scopes = "mcp.read mcp.write" })).StatusCode.Should().Be(HttpStatusCode.OK);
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
