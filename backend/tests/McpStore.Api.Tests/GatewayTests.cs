using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using McpStore.Api.Tests.Infrastructure;

namespace McpStore.Api.Tests;

/// <summary>Port of the reference <c>test_gateway.py</c>: stdio hosting and remote wrapping behind store OAuth.</summary>
public sealed class GatewayTests(StoreApiFactory factory)
{
    private static Task<HttpResponseMessage> Call(HttpClient client, string slug, string method, JsonObject? @params = null, int id = 1) =>
        McpRpc.Post2026Async(client, $"/gateway/{slug}/mcp", method, @params, id);

    [Fact]
    public async Task Gateway_exposes_stdio_server_over_streamable_http()
    {
        using var admin = await factory.As("admin");
        using var bob = await factory.As("bob");
        using var anonymous = factory.Anonymous();

        var payload = new JsonObject
        {
            ["name"] = "io.github.test/echo",
            ["title"] = "Echo",
            ["summary"] = "A tiny stdio server used to exercise the store gateway end to end.",
            ["tags"] = new JsonArray("test"),
            ["auth_type"] = "none",
            ["initial_version"] = new JsonObject
            {
                ["version"] = "1.0.0",
                ["transport"] = "stdio",
                ["registry_type"] = "binary",
                ["package_identifier"] = TestUpstream.Dotnet,
                ["run_args"] = new JsonArray(TestUpstream.Dll, "stdio"),
                ["env_vars"] = new JsonArray(new JsonObject { ["name"] = "GREETING", ["required"] = true }),
                ["tools"] = new JsonArray(new JsonObject { ["name"] = "echo" }),
            },
        };
        using var create = await admin.Post("/api/servers", payload);
        create.StatusCode.Should().Be(HttpStatusCode.Created, await create.Content.ReadAsStringAsync(HttpJson.Ct));
        var server = await create.Json();
        server.GetProperty("status").GetString().Should().Be("approved");
        server.GetProperty("gateway_enabled").GetBoolean().Should().BeFalse();
        var slug = server.GetProperty("slug").GetString()!;
        var id = server.GetProperty("id").GetString();

        var local = await anonymous.GetJson($"/api/servers/{slug}/configs");
        local.GetProperty("mode").GetString().Should().Be("local");
        local.GetProperty("cursor").GetProperty("mcpServers").GetProperty(slug).GetProperty("command").GetString().Should().Be(TestUpstream.Dotnet);
        (await Call(bob, slug, "tools/list")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await bob.PutAsJsonAsync($"/api/admin/servers/{id}/gateway", new { enabled = true }, HttpJson.Ct)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var configure = await admin.PutAsJsonAsync($"/api/admin/servers/{id}/gateway", new { enabled = true, env = new Dictionary<string, string> { ["GREETING"] = "bonjour" } }, HttpJson.Ct);
        configure.StatusCode.Should().Be(HttpStatusCode.OK, await configure.Content.ReadAsStringAsync(HttpJson.Ct));
        var cfg = await configure.Json();
        cfg.GetProperty("enabled").GetBoolean().Should().BeTrue();
        cfg.GetProperty("env_keys").EnumerateArray().Select(k => k.GetString()).Should().Equal("GREETING");
        cfg.GetProperty("url").GetString().Should().EndWith($"/gateway/{slug}/mcp");
        cfg.GetProperty("kind").GetString().Should().Be("stdio");
        cfg.GetRawText().Should().NotContain("bonjour");

        var configs = await anonymous.GetJson($"/api/servers/{slug}/configs");
        configs.GetProperty("mode").GetString().Should().Be("gateway");
        configs.GetProperty("vscode").GetProperty("servers").GetProperty(slug).GetProperty("type").GetString().Should().Be("http");
        configs.GetProperty("url").GetString().Should().EndWith($"/gateway/{slug}/mcp");
        configs.TryGetProperty("local_stdio", out _).Should().BeTrue();
        var detail = await anonymous.GetJson($"/api/servers/{slug}");
        detail.GetProperty("gateway_url").GetString().Should().EndWith($"/gateway/{slug}/mcp");
        var serverJson = await anonymous.GetJson($"/api/servers/{slug}/server.json");
        serverJson.GetProperty("remotes")[0].GetProperty("type").GetString().Should().Be("streamable-http");
        serverJson.GetProperty("packages").GetArrayLength().Should().Be(1);

        using (var unauthorized = await Call(anonymous, slug, "tools/list"))
        {
            unauthorized.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            unauthorized.Headers.WwwAuthenticate.ToString().Should().Contain($"/.well-known/oauth-protected-resource/gateway/{slug}/mcp");
        }

        using var list = await Call(bob, slug, "tools/list");
        list.StatusCode.Should().Be(HttpStatusCode.OK, await list.Content.ReadAsStringAsync(HttpJson.Ct));
        (await McpRpc.ResultAsync(list)).GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).Should().Equal("echo");

        using var call = await Call(bob, slug, "tools/call", new JsonObject { ["name"] = "echo", ["arguments"] = new JsonObject { ["text"] = "world" } }, 2);
        (await McpRpc.ResultAsync(call)).GetProperty("content")[0].GetProperty("text").GetString().Should().Contain("bonjour: world");

        using var read = await Call(bob, slug, "resources/read", new JsonObject { ["uri"] = "echo://info" }, 3);
        (await McpRpc.ResultAsync(read)).GetProperty("contents")[0].GetProperty("text").GetString().Should().Be("echo upstream");

        // The legacy initialize handshake works through the gateway too, and reports the upstream identity.
        using var init = await McpRpc.PostAsync(bob, $"/gateway/{slug}/mcp", McpRpc.Request("initialize", new JsonObject
        {
            ["protocolVersion"] = McpRpc.V2025,
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "t", ["version"] = "1" },
        }));
        var initResult = await McpRpc.ResultAsync(init);
        initResult.GetProperty("serverInfo").GetProperty("name").GetString().Should().Be("echo-upstream");
        initResult.GetProperty("capabilities").TryGetProperty("extensions", out _).Should().BeFalse();

        var status = await admin.GetJson($"/api/admin/servers/{id}/gateway");
        status.GetProperty("running").GetBoolean().Should().BeTrue();
        status.GetProperty("tools").EnumerateArray().Select(t => t.GetString()).Should().Equal("echo");

        // The store endpoint itself is unaffected by the per-request proxy configuration.
        using var storeTools = await McpRpc.PostAsync(bob, "/mcp", McpRpc.Request("tools/list"));
        (await McpRpc.ResultAsync(storeTools)).GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).Should().Contain("get_skill");

        // Changing the environment restarts the upstream with the new value.
        using var reconfigure = await admin.PutAsJsonAsync($"/api/admin/servers/{id}/gateway", new { enabled = true, env = new Dictionary<string, string> { ["GREETING"] = "salut" } }, HttpJson.Ct);
        reconfigure.StatusCode.Should().Be(HttpStatusCode.OK);
        using var call2 = await Call(bob, slug, "tools/call", new JsonObject { ["name"] = "echo", ["arguments"] = new JsonObject { ["text"] = "toi" } }, 4);
        (await McpRpc.ResultAsync(call2)).GetProperty("content")[0].GetProperty("text").GetString().Should().Contain("salut: toi");
    }

    [Fact]
    public async Task Gateway_unknown_or_disabled_returns_404()
    {
        using var bob = await factory.As("bob");
        (await Call(bob, "nope", "tools/list")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Call(bob, "io-github-acme-postgres-analyst", "tools/list")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Call(bob, "io-github-bob-weather-now", "tools/list")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Gateway_wraps_remote_http_server_with_server_side_headers()
    {
        var (process, upstreamUrl) = await TestUpstream.StartHttpAsync("s3cret");
        try
        {
            using var admin = await factory.As("admin");
            using var bob = await factory.As("bob");
            using var anonymous = factory.Anonymous();
            var payload = new JsonObject
            {
                ["name"] = "io.github.test/remote-echo",
                ["title"] = "Remote Echo",
                ["summary"] = "A remote Streamable HTTP server protected by an API key, wrapped by the store gateway.",
                ["auth_type"] = "api_key",
                ["initial_version"] = new JsonObject
                {
                    ["version"] = "1.0.0",
                    ["transport"] = "streamable-http",
                    ["registry_type"] = "remote",
                    ["remote_url"] = upstreamUrl,
                    ["headers"] = new JsonArray(new JsonObject { ["name"] = "X-API-Key", ["value"] = "<your key>" }),
                },
            };
            using var create = await admin.Post("/api/servers", payload);
            create.StatusCode.Should().Be(HttpStatusCode.Created, await create.Content.ReadAsStringAsync(HttpJson.Ct));
            var server = await create.Json();
            var slug = server.GetProperty("slug").GetString()!;
            var id = server.GetProperty("id").GetString();

            var before = await anonymous.GetJson($"/api/servers/{slug}/configs");
            before.GetProperty("mode").GetString().Should().Be("remote");
            before.GetProperty("url").GetString().Should().Be(upstreamUrl);

            using (var configure = await admin.PutAsJsonAsync($"/api/admin/servers/{id}/gateway", new { enabled = true, env = new Dictionary<string, string> { ["X-API-Key"] = "s3cret" } }, HttpJson.Ct))
            {
                configure.StatusCode.Should().Be(HttpStatusCode.OK);
                (await configure.Json()).GetProperty("kind").GetString().Should().Be("remote");
            }

            var configs = await anonymous.GetJson($"/api/servers/{slug}/configs");
            configs.GetProperty("mode").GetString().Should().Be("gateway");
            configs.GetProperty("url").GetString().Should().EndWith($"/gateway/{slug}/mcp");
            configs.GetProperty("vscode").GetProperty("servers").GetProperty(slug).TryGetProperty("headers", out _).Should().BeFalse();
            var serverJson = await anonymous.GetJson($"/api/servers/{slug}/server.json");
            serverJson.GetProperty("remotes").GetRawText().Should().Be(new JsonArray(new JsonObject { ["type"] = "streamable-http", ["url"] = configs.GetProperty("url").GetString() }).ToJsonString());

            (await Call(anonymous, slug, "tools/list")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            using var list = await Call(bob, slug, "tools/list");
            list.StatusCode.Should().Be(HttpStatusCode.OK, await list.Content.ReadAsStringAsync(HttpJson.Ct));
            (await McpRpc.ResultAsync(list)).GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).Should().Equal("remote_echo");
            using var call = await Call(bob, slug, "tools/call", new JsonObject { ["name"] = "remote_echo", ["arguments"] = new JsonObject { ["text"] = "hi" } }, 2);
            (await call.Content.ReadAsStringAsync(HttpJson.Ct)).Should().Contain("remote: hi");

            // wrong key: the upstream refuses the handshake, the gateway reports 502 and the admin sees the error
            using (await admin.PutAsJsonAsync($"/api/admin/servers/{id}/gateway", new { enabled = true, env = new Dictionary<string, string> { ["X-API-Key"] = "wrong" } }, HttpJson.Ct))
            {
            }

            using var failed = await Call(bob, slug, "tools/list", id: 3);
            failed.StatusCode.Should().Be(HttpStatusCode.BadGateway, await failed.Content.ReadAsStringAsync(HttpJson.Ct));
            var status = await admin.GetJson($"/api/admin/servers/{id}/gateway");
            status.GetProperty("running").GetBoolean().Should().BeFalse();
            status.GetProperty("error").GetString().Should().NotBeNullOrEmpty();
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(HttpJson.Ct);
            process.Dispose();
        }
    }

    [Fact]
    public async Task Gateway_forwards_each_users_custom_key_header_declared_by_the_version()
    {
        var (process, upstreamUrl) = await TestUpstream.StartHttpAsync("pat-of-bob");
        try
        {
            using var admin = await factory.As("admin");
            using var bob = await factory.As("bob");
            using var alice = await factory.As("alice");
            var payload = new JsonObject
            {
                ["name"] = "io.github.test/remote-echo-client-key",
                ["title"] = "Remote Echo (client key)",
                ["summary"] = "A remote server protected by a key each user sends from their MCP client through the gateway.",
                ["auth_type"] = "api_key",
                ["initial_version"] = new JsonObject
                {
                    ["version"] = "1.0.0",
                    ["transport"] = "streamable-http",
                    ["registry_type"] = "remote",
                    ["remote_url"] = upstreamUrl,
                    ["headers"] = new JsonArray(new JsonObject { ["name"] = "X-API-Key", ["value"] = "<your personal access token>" }),
                },
            };
            using var create = await admin.Post("/api/servers", payload);
            create.StatusCode.Should().Be(HttpStatusCode.Created, await create.Content.ReadAsStringAsync(HttpJson.Ct));
            var server = await create.Json();
            var slug = server.GetProperty("slug").GetString()!;
            var id = server.GetProperty("id").GetString();
            using (var configure = await admin.PutAsJsonAsync($"/api/admin/servers/{id}/gateway", new { enabled = true }, HttpJson.Ct))
            {
                configure.StatusCode.Should().Be(HttpStatusCode.OK, await configure.Content.ReadAsStringAsync(HttpJson.Ct));
            }

            // The VS Code config asks each user for the header.
            var configs = await bob.GetJson($"/api/servers/{slug}/configs");
            configs.GetProperty("vscode").GetProperty("servers").GetProperty(slug).GetProperty("headers").TryGetProperty("X-API-Key", out _).Should().BeTrue(configs.GetRawText());

            // 2026 stateless requests.
            var key = new Dictionary<string, string> { ["X-API-Key"] = "pat-of-bob" };
            using var call = await McpRpc.Post2026Async(bob, $"/gateway/{slug}/mcp", "tools/call", new JsonObject { ["name"] = "remote_echo", ["arguments"] = new JsonObject { ["text"] = "hi" } }, 1, key);
            (await call.Content.ReadAsStringAsync(HttpJson.Ct)).Should().Contain("remote: hi");

            // 2025 session, as VS Code does: initialize, then requests on the session, the header on each.
            var init = McpRpc.Request("initialize", new JsonObject
            {
                ["protocolVersion"] = "2025-06-18",
                ["capabilities"] = new JsonObject(),
                ["clientInfo"] = new JsonObject { ["name"] = "Visual Studio Code", ["version"] = "1" },
            });
            using var initialized = await McpRpc.PostAsync(bob, $"/gateway/{slug}/mcp", init, headers: key);
            initialized.StatusCode.Should().Be(HttpStatusCode.OK, await initialized.Content.ReadAsStringAsync(HttpJson.Ct));
            var session = new Dictionary<string, string>(key);
            if (initialized.Headers.TryGetValues("Mcp-Session-Id", out var ids))
            {
                session["Mcp-Session-Id"] = ids.First();
            }

            using var listed = await McpRpc.PostAsync(bob, $"/gateway/{slug}/mcp", McpRpc.Request("tools/list", id: 2), headers: session);
            (await McpRpc.ResultAsync(listed)).GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).Should().Equal("remote_echo");

            // Without the header the upstream refuses it, and the log names the missing header (never a value).
            using var missing = await McpRpc.Post2026Async(alice, $"/gateway/{slug}/mcp", "tools/list", id: 3);
            ((int)missing.StatusCode).Should().BeGreaterThanOrEqualTo(400);
            factory.Logs.Messages.Should().Contain(m => m.Contains($"Gateway {slug}:", StringComparison.Ordinal) && m.Contains("did not send the declared header(s) X-API-Key", StringComparison.Ordinal));
            factory.Logs.Messages.Should().NotContain(m => m.Contains("pat-of-bob", StringComparison.Ordinal));

            // Marketplace plugins (VS Code chat.plugins.marketplaces, Claude Code /plugin) send it too, from an environment variable.
            using var anonymous = factory.Anonymous();
            var marketplace = await anonymous.GetJson("/marketplace.json");
            var plugin = marketplace.GetProperty("plugins").EnumerateArray().Single(p => p.GetProperty("metadata").TryGetProperty("registryName", out var n) && n.GetString() == "io.github.test/remote-echo-client-key");
            var block = plugin.GetProperty("mcpServers").GetProperty(slug);
            block.GetProperty("url").GetString().Should().EndWith($"/gateway/{slug}/mcp");
            block.GetProperty("headers").GetProperty("X-API-Key").GetString().Should().Be("${X_API_KEY}");
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(HttpJson.Ct);
            process.Dispose();
        }
    }
}
