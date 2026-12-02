using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using McpStore.Api.Tests.Infrastructure;

namespace McpStore.Api.Tests;

/// <summary>
/// Conformance of the <c>io.modelcontextprotocol/skills</c> extension (SEP-2640) on the 2026-07-28 protocol
/// (stateless envelope in <c>params._meta</c>, <c>server/discover</c>, routing headers) — port of <c>test_mcp.py</c>.
/// </summary>
public sealed class SkillsExtensionConformanceTests(StoreApiFactory factory)
{
    private static Task<HttpResponseMessage> Call(HttpClient client, string method, JsonObject? @params = null, int id = 1) =>
        McpRpc.Post2026Async(client, "/mcp", method, @params, id);

    [Fact]
    public async Task Discover_advertises_extension_with_directory_read()
    {
        using var client = await factory.As("bob");
        using var response = await Call(client, "server/discover");
        var result = await McpRpc.ResultAsync(response);
        var capabilities = result.GetProperty("capabilities");
        capabilities.GetProperty("extensions").GetProperty("io.modelcontextprotocol/skills").ToString()
            .Should().Be("""{"directoryRead":true}""");
        capabilities.TryGetProperty("resources", out _).Should().BeTrue();
    }

    [Fact]
    public async Task Skills_list_get_and_resource_digests()
    {
        using var client = await factory.As("bob");
        using var listResponse = await Call(client, "skills/list", id: 2);
        var list = await McpRpc.ResultAsync(listResponse);
        list.GetProperty("resultType").GetString().Should().Be("complete");
        list.GetProperty("cacheScope").GetString().Should().Be("private");
        list.GetProperty("ttlMs").GetInt64().Should().BePositive();
        var pdf = list.GetProperty("skills").EnumerateArray().Single(s => s.GetProperty("uri").GetString() == "skill://pdf-processing/SKILL.md");
        pdf.GetProperty("frontmatter").GetProperty("name").GetString().Should().Be("pdf-processing");
        pdf.GetProperty("frontmatter").GetProperty("license").GetString().Should().Be("Apache-2.0");
        pdf.GetProperty("frontmatter").GetProperty("metadata").GetProperty("author").GetString().Should().Be("MCP Store Team");
        var resources = pdf.GetProperty("resources").EnumerateArray().ToList();
        resources.Select(r => r.GetProperty("uri").GetString()).Should().Contain(["skill://pdf-processing/SKILL.md", "skill://pdf-processing/scripts/extract_text.py"]);
        foreach (var r in resources)
        {
            r.GetProperty("digest").GetString().Should().MatchRegex("^sha256:[0-9a-f]{64}$");
            r.GetProperty("size").ValueKind.Should().Be(JsonValueKind.Number);
        }

        using var getResponse = await Call(client, "skills/get", new JsonObject { ["uri"] = "skill://pdf-processing/SKILL.md" }, 3);
        var got = (await McpRpc.ResultAsync(getResponse)).GetProperty("skill");
        JsonNode.DeepEquals(JsonNode.Parse(got.GetRawText()), JsonNode.Parse(pdf.GetRawText())).Should().BeTrue();

        using var readResponse = await Call(client, "resources/read", new JsonObject { ["uri"] = "skill://pdf-processing/SKILL.md" }, 4);
        var contents = (await McpRpc.ResultAsync(readResponse)).GetProperty("contents")[0];
        contents.GetProperty("mimeType").GetString().Should().Be("text/markdown");
        var text = contents.GetProperty("text").GetString()!;
        text.Should().StartWith("---\nname: pdf-processing");
        var entry = resources.Single(r => r.GetProperty("uri").GetString() == "skill://pdf-processing/SKILL.md");
        var bytes = Encoding.UTF8.GetBytes(text);
        bytes.Length.Should().Be(entry.GetProperty("size").GetInt32());
        ("sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes))).Should().Be(entry.GetProperty("digest").GetString());

        using var scriptResponse = await Call(client, "resources/read", new JsonObject { ["uri"] = "skill://pdf-processing/scripts/extract_text.py" }, 5);
        var script = (await McpRpc.ResultAsync(scriptResponse)).GetProperty("contents")[0];
        script.GetProperty("mimeType").GetString().Should().Be("text/x-python");
        script.GetProperty("text").GetString().Should().Contain("PdfReader");
    }

    [Fact]
    public async Task Directory_read_and_error_codes()
    {
        using var client = await factory.As("bob");
        using var rootResponse = await Call(client, "resources/directory/read", new JsonObject { ["uri"] = "skill://pdf-processing" }, 6);
        var root = (await McpRpc.ResultAsync(rootResponse)).GetProperty("resources").EnumerateArray()
            .ToDictionary(e => e.GetProperty("name").GetString()!, e => e);
        root["SKILL.md"].GetProperty("mimeType").GetString().Should().Be("text/markdown");
        root["scripts"].GetProperty("mimeType").GetString().Should().Be("inode/directory");
        root["scripts"].GetProperty("uri").GetString().Should().Be("skill://pdf-processing/scripts");

        using var scriptsResponse = await Call(client, "resources/directory/read", new JsonObject { ["uri"] = "skill://pdf-processing/scripts" }, 7);
        (await McpRpc.ResultAsync(scriptsResponse)).GetProperty("resources").EnumerateArray().Select(e => e.GetProperty("uri").GetString())
            .Should().Equal("skill://pdf-processing/scripts/extract_text.py");

        (string Method, JsonObject Params)[] invalid =
        [
            ("skills/get", new JsonObject { ["uri"] = "skill://does-not-exist/SKILL.md" }),
            ("skills/get", new JsonObject { ["uri"] = "file:///etc/passwd" }),
            ("skills/get", new JsonObject { ["uri"] = "skill://pdf-processing/../../etc" }),
            ("resources/directory/read", new JsonObject { ["uri"] = "skill://pdf-processing/nope" }),
            ("skills/list", new JsonObject { ["cursor"] = "not-a-number" }),
        ];
        foreach (var (method, p) in invalid)
        {
            using var response = await Call(client, method, p, 8);
            var body = await McpRpc.ReadAsync(response);
            body.GetProperty("error").GetProperty("code").GetInt32().Should().Be(-32602, $"{method} {p.ToJsonString()} → {body}");
        }

        using var missing = await Call(client, "resources/read", new JsonObject { ["uri"] = "skill://pdf-processing/missing.md" }, 9);
        (await McpRpc.ReadAsync(missing)).TryGetProperty("error", out _).Should().BeTrue();
    }

    [Fact]
    public async Task Saved_endpoint_lists_only_the_callers_saved_skills()
    {
        using var alice = await factory.As("alice");
        using var save = await alice.Post("/api/skills/pdf-processing/install");
        save.IsSuccessStatusCode.Should().BeTrue();

        static async Task<JsonElement> Result(HttpClient client, string path, string method, JsonObject? p = null)
        {
            using var response = await McpRpc.Post2026Async(client, path, method, p);
            return await McpRpc.ResultAsync(response);
        }

        static async Task<List<string>> Names(HttpClient client, string path) =>
            (await Result(client, path, "skills/list")).GetProperty("skills").EnumerateArray()
                .Select(s => s.GetProperty("frontmatter").GetProperty("name").GetString()!).ToList();

        static async Task<List<string>> ResourceNames(HttpClient client, string path) =>
            (await Result(client, path, "resources/list")).GetProperty("resources").EnumerateArray()
                .Select(r => r.GetProperty("name").GetString()!).ToList();

        var saved = (await alice.GetJson("/api/me/installs")).GetProperty("skills").EnumerateArray()
            .Select(s => s.GetProperty("name").GetString()!).ToList();
        var list = await Result(alice, "/mcp/saved", "skills/list");
        list.GetProperty("cacheScope").GetString().Should().Be("private", "the list is personal");
        list.GetProperty("ttlMs").GetInt64().Should().Be(60_000);
        var listed = await Names(alice, "/mcp/saved");
        listed.Should().BeEquivalentTo(saved).And.Contain("pdf-processing");
        (await ResourceNames(alice, "/mcp/saved")).Should().BeEquivalentTo(saved);

        // The saved registration is per request: the store endpoint still lists every visible skill afterwards.
        (await Names(alice, "/mcp")).Count.Should().BeGreaterThan(listed.Count);
        (await ResourceNames(alice, "/mcp")).Count.Should().BeGreaterThan(listed.Count);

        // Saving is about the list, not access: an unsaved skill found by search still loads.
        var unsaved = (await Names(alice, "/mcp")).First(n => !listed.Contains(n));
        (await Result(alice, "/mcp/saved", "skills/get", new JsonObject { ["uri"] = $"skill://{unsaved}/SKILL.md" }))
            .GetProperty("skill").GetProperty("frontmatter").GetProperty("name").GetString().Should().Be(unsaved);

        using var bob = await factory.As("bob");
        (await Names(bob, "/mcp/saved")).Should().NotContain("pdf-processing", "each user lists their own saved skills");

        using var unsave = await alice.Delete("/api/skills/pdf-processing/install");
        unsave.IsSuccessStatusCode.Should().BeTrue();
        (await Names(alice, "/mcp/saved")).Should().NotContain("pdf-processing");
    }

    [Fact]
    public async Task Saved_endpoint_is_its_own_oauth_resource()
    {
        using var anonymous = factory.Anonymous();
        using var response = await McpRpc.Post2026Async(anonymous, "/mcp/saved", "server/discover");
        response.StatusCode.Should().Be(System.Net.HttpStatusCode.Unauthorized);
        response.Headers.WwwAuthenticate.ToString().Should().Contain("/.well-known/oauth-protected-resource/mcp/saved");
        var doc = await anonymous.GetJson("/.well-known/oauth-protected-resource/mcp/saved");
        doc.GetProperty("resource").GetString().Should().Be("http://127.0.0.1:5080/mcp/saved");
    }

    [Fact]
    public async Task Pending_skills_are_not_exposed()
    {
        using var client = await factory.As("admin");
        using var listResponse = await Call(client, "skills/list");
        var names = (await McpRpc.ResultAsync(listResponse)).GetProperty("skills").EnumerateArray()
            .Select(s => s.GetProperty("frontmatter").GetProperty("name").GetString()).ToList();
        names.Should().Contain("sql-query-review").And.OnlyHaveUniqueItems();
    }
}
