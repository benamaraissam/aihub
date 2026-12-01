using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using McpStore.Api.Tests.Infrastructure;

namespace McpStore.Api.Tests;

/// <summary><c>POST /api/servers/{slug}/tools/discover</c>: the manifest is read from the running server.</summary>
public sealed class ServerToolsTests(StoreApiFactory factory)
{
    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid().ToString("N")[..8]}";

    private static async Task<string> CreateAsync(HttpClient owner, JsonObject version, string visibility = "private")
    {
        using var created = await owner.Post("/api/servers", new JsonObject
        {
            ["name"] = $"io.github.alice/{Unique("tools")}",
            ["title"] = "Tools discovery",
            ["summary"] = "A server whose tool manifest is read from the running server.",
            ["visibility"] = visibility,
            ["initial_version"] = version,
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(HttpJson.Ct));
        return (await created.Json()).GetProperty("slug").GetString()!;
    }

    private static JsonObject Remote(string url) => new()
    {
        ["version"] = "1.0.0",
        ["transport"] = "streamable-http",
        ["registry_type"] = "remote",
        ["remote_url"] = url,
    };

    private static async Task<string> IdOf(HttpClient client) => (await client.GetJson("/api/auth/me")).GetProperty("id").GetString()!;

    [Fact]
    public async Task Remote_server_tools_are_read_with_the_store_credentials_and_saved()
    {
        var (process, url) = await TestUpstream.StartHttpAsync("tools-key");
        try
        {
            using var alice = await factory.As("alice");
            using var bob = await factory.As("bob");
            var slug = await CreateAsync(alice, Remote(url));
            (await alice.GetJson($"/api/servers/{slug}")).GetProperty("latest_version").GetProperty("tools").GetArrayLength().Should().Be(0);

            // without the API key the server refuses the store
            using (var refused = await alice.Post($"/api/servers/{slug}/tools/discover"))
            {
                refused.StatusCode.Should().Be(HttpStatusCode.BadGateway);
            }

            (await alice.Put($"/api/servers/{slug}/connection", new { mode = "api_key", header_name = "X-API-Key", api_key = "tools-key" })).StatusCode.Should().Be(HttpStatusCode.OK);
            using var discovered = await alice.Post($"/api/servers/{slug}/tools/discover");
            discovered.StatusCode.Should().Be(HttpStatusCode.OK, await discovered.Content.ReadAsStringAsync(HttpJson.Ct));
            var result = await discovered.Json();
            result.GetProperty("source").GetString().Should().Be("remote");
            result.GetProperty("version").GetString().Should().Be("1.0.0");
            var tool = result.GetProperty("tools")[0];
            tool.GetProperty("name").GetString().Should().Be("remote_echo");
            tool.GetProperty("description").GetString().Should().Be("Echo back text.");
            tool.GetProperty("inputSchema").GetProperty("type").GetString().Should().Be("object");

            var saved = (await alice.GetJson($"/api/servers/{slug}")).GetProperty("latest_version").GetProperty("tools");
            saved.EnumerateArray().Select(t => t.GetProperty("name").GetString()).Should().Equal("remote_echo");

            // hidden from bob (404), then visible but not his to change (403)
            (await bob.Post($"/api/servers/{slug}/tools/discover")).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await alice.Post($"/api/servers/{slug}/shares", new { user_id = await IdOf(bob), role = "viewer" })).StatusCode.Should().Be(HttpStatusCode.OK);
            (await bob.Post($"/api/servers/{slug}/tools/discover")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(HttpJson.Ct);
            process.Dispose();
        }
    }

    [Fact]
    public async Task Package_tools_are_read_through_the_gateway_once_enabled()
    {
        using var admin = await factory.As("admin");
        var slug = await CreateAsync(admin, new JsonObject
        {
            ["version"] = "1.0.0",
            ["transport"] = "stdio",
            ["registry_type"] = "binary",
            ["package_identifier"] = TestUpstream.Dotnet,
            ["run_args"] = new JsonArray(TestUpstream.Dll, "stdio"),
        }, visibility: "public");

        using (var conflict = await admin.Post($"/api/servers/{slug}/tools/discover"))
        {
            conflict.StatusCode.Should().Be(HttpStatusCode.Conflict, "the store does not run a package outside its gateway");
        }

        var id = (await admin.GetJson($"/api/servers/{slug}")).GetProperty("id").GetString();
        using var configure = await admin.PutAsJsonAsync($"/api/admin/servers/{id}/gateway", new { enabled = true, env = new Dictionary<string, string> { ["GREETING"] = "hi" } }, HttpJson.Ct);
        configure.StatusCode.Should().Be(HttpStatusCode.OK, await configure.Content.ReadAsStringAsync(HttpJson.Ct));

        using var discovered = await admin.Post($"/api/servers/{slug}/tools/discover");
        discovered.StatusCode.Should().Be(HttpStatusCode.OK, await discovered.Content.ReadAsStringAsync(HttpJson.Ct));
        var result = await discovered.Json();
        result.GetProperty("source").GetString().Should().Be("gateway");
        result.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).Should().Contain("echo");
    }
}
