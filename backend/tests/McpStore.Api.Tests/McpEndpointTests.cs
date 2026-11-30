using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using McpStore.Api.Tests.Infrastructure;

namespace McpStore.Api.Tests;

/// <summary>Port of the base part of the reference <c>test_mcp.py</c>.</summary>
public sealed class McpEndpointTests(StoreApiFactory factory)
{
    [Fact]
    public async Task Mcp_requires_auth_with_path_scoped_resource_metadata()
    {
        using var client = factory.Anonymous();
        using var response = await McpRpc.PostAsync(client, "/mcp", McpRpc.Request("initialize"));
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().Should()
            .Contain("resource_metadata=\"http://127.0.0.1:5080/.well-known/oauth-protected-resource/mcp\"");
    }

    [Fact]
    public async Task Tools_over_initialize_handshake()
    {
        using var client = await factory.As("bob");
        var init = McpRpc.Request("initialize", new JsonObject
        {
            ["protocolVersion"] = McpRpc.V2025,
            ["capabilities"] = new JsonObject(),
            ["clientInfo"] = new JsonObject { ["name"] = "t", ["version"] = "1" },
        });
        using var initResponse = await McpRpc.PostAsync(client, "/mcp", init);
        initResponse.StatusCode.Should().Be(HttpStatusCode.OK, await initResponse.Content.ReadAsStringAsync(HttpJson.Ct));
        var initResult = await McpRpc.ResultAsync(initResponse);
        initResult.GetProperty("serverInfo").GetProperty("name").GetString().Should().Be("mcp-store");
        initResult.GetProperty("instructions").GetString().Should().Contain("io.modelcontextprotocol/skills");

        using var list = await McpRpc.PostAsync(client, "/mcp", McpRpc.Request("tools/list", id: 2));
        var tools = (await McpRpc.ResultAsync(list)).GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).ToList();
        tools.Should().Contain(["search_servers", "get_server", "search_skills", "get_skill", "read_skill_file"]);

        var payload = await CallToolAsync(client, "get_skill", new JsonObject { ["name"] = "pdf-processing" });
        payload.GetProperty("name").GetString().Should().Be("pdf-processing");
        payload.GetProperty("instructions").GetString().Should().Contain("Quick start");
        payload.GetProperty("download_url").GetString().Should().Be("http://127.0.0.1:5080/api/skills/pdf-processing/download?version=1.2.0");

        var servers = await CallToolAsync(client, "search_servers", new JsonObject { ["query"] = "github" });
        servers.EnumerateArray().Should().Contain(s => s.GetProperty("slug").GetString() == "io-github-github-github-mcp-server");

        var server = await CallToolAsync(client, "get_server", new JsonObject { ["name"] = "io.github.modelcontextprotocol/time" });
        server.GetProperty("client_configs").GetProperty("mode").GetString().Should().Be("gateway");

        var file = await CallToolAsync(client, "read_skill_file", new JsonObject { ["name"] = "pdf-processing", ["path"] = "scripts/extract_text.py" });
        file.GetProperty("content").GetString().Should().Contain("PdfReader");

        using var read = await McpRpc.PostAsync(client, "/mcp", McpRpc.Request("resources/read", new JsonObject { ["uri"] = "skill://sql-query-review/SKILL.md" }, 5));
        (await McpRpc.ResultAsync(read)).GetProperty("contents")[0].GetProperty("text").GetString().Should().Contain("sql-query-review");
    }

    [Fact]
    public async Task Unknown_skill_tool_call_reports_error()
    {
        using var client = await factory.As("bob");
        using var response = await McpRpc.PostAsync(client, "/mcp", McpRpc.Request("tools/call", new JsonObject
        {
            ["name"] = "get_skill",
            ["arguments"] = new JsonObject { ["name"] = "nope" },
        }));
        var body = await McpRpc.ReadAsync(response);
        var isError = body.TryGetProperty("error", out _)
            || (body.GetProperty("result").TryGetProperty("isError", out var e) && e.GetBoolean());
        isError.Should().BeTrue(body.ToString());
    }

    [Fact]
    public async Task Personal_access_token_works_on_mcp()
    {
        using var alice = await factory.As("alice");
        using var created = await alice.Post("/api/auth/tokens", new { name = "mcp-test", expires_in_days = 1 });
        var token = (await created.Json()).GetProperty("token").GetString();
        using var client = factory.Anonymous();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        using var list = await McpRpc.PostAsync(client, "/mcp", McpRpc.Request("tools/list"));
        list.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    internal static async Task<JsonElement> CallToolAsync(HttpClient client, string name, JsonObject arguments)
    {
        using var response = await McpRpc.PostAsync(client, "/mcp", McpRpc.Request("tools/call", new JsonObject { ["name"] = name, ["arguments"] = arguments }, 3));
        var result = await McpRpc.ResultAsync(response);
        if (result.TryGetProperty("isError", out var isError) && isError.GetBoolean())
        {
            throw new InvalidOperationException("Tool error: " + result);
        }

        if (result.TryGetProperty("structuredContent", out var structured) && structured.ValueKind != JsonValueKind.Null)
        {
            return structured;
        }

        return JsonDocument.Parse(result.GetProperty("content")[0].GetProperty("text").GetString()!).RootElement.Clone();
    }
}
