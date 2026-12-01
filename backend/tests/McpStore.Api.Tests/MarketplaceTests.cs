using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using McpStore.Api.Tests.Infrastructure;

namespace McpStore.Api.Tests;

/// <summary>Port of the reference <c>test_marketplace.py</c> and the registry v0 part of <c>test_servers.py</c>.</summary>
public sealed class MarketplaceTests(StoreApiFactory factory)
{
    [Fact]
    public async Task Marketplace_json_is_remote_only_with_archive_sources()
    {
        using var client = factory.Anonymous();
        var doc = await client.GetJson("/marketplace.json");
        doc.GetProperty("name").GetString().Should().Be("mcp-store");
        doc.GetProperty("owner").GetProperty("name").GetString().Should().NotBeNullOrEmpty();
        (await client.GetJson("/.claude-plugin/marketplace.json")).GetProperty("name").GetString().Should().Be("mcp-store");
        var plugins = doc.GetProperty("plugins").EnumerateArray().ToList();
        var names = plugins.Select(p => p.GetProperty("name").GetString()).ToList();
        names.Should().Contain(["io-github-github-github-mcp-server", "skill-pdf-processing", "io-github-modelcontextprotocol-time"]);
        names.Should().NotContain("io-github-acme-postgres-analyst"); // stdio only, no gateway: nothing remote to offer
        foreach (var p in plugins)
        {
            p.GetProperty("source").GetProperty("source").GetString().Should().Be("archive");
            p.GetProperty("source").GetProperty("url").GetString().Should().EndWith(".zip");
            p.GetProperty("source").GetProperty("sha256").GetString().Should().HaveLength(64);
            var isServer = p.TryGetProperty("mcpServers", out var servers);
            var kind = isServer ? "mcp-server" : "skill";
            p.GetProperty("metadata").GetProperty("kind").GetString().Should().Be(kind);
            p.GetProperty("tags")[0].GetString().Should().Be(kind);
            p.GetProperty("displayName").GetString().Should().StartWith(isServer ? "MCP · " : "Skill · ");
            p.GetProperty("description").GetString().Should().StartWith(isServer ? "MCP server · " : "Skill · ");
            if (isServer)
            {
                foreach (var block in servers.EnumerateObject())
                {
                    block.Value.TryGetProperty("command", out _).Should().BeFalse();
                    block.Value.GetProperty("type").GetString().Should().BeOneOf("http", "sse");
                }
            }
        }

        var github = plugins.Single(p => p.GetProperty("name").GetString() == "io-github-github-github-mcp-server");
        github.GetProperty("mcpServers").GetProperty("io-github-github-github-mcp-server").GetRawText()
            .Should().Be("""{"type":"http","url":"https://api.githubcopilot.com/mcp/"}""");
        var time = plugins.Single(p => p.GetProperty("name").GetString() == "io-github-modelcontextprotocol-time");
        time.GetProperty("metadata").GetProperty("hostedByStore").GetBoolean().Should().BeTrue();
        time.GetProperty("mcpServers").GetProperty("io-github-modelcontextprotocol-time").GetProperty("url").GetString()
            .Should().Be("http://127.0.0.1:5080/gateway/io-github-modelcontextprotocol-time/mcp");
    }

    [Fact]
    public async Task Plugin_archives_match_advertised_sha256_and_are_deterministic()
    {
        using var client = factory.Anonymous();
        var doc = await client.GetJson("/marketplace.json");
        foreach (var name in new[] { "io-github-github-github-mcp-server", "skill-pdf-processing" })
        {
            var plugin = doc.GetProperty("plugins").EnumerateArray().Single(p => p.GetProperty("name").GetString() == name);
            var url = new Uri(plugin.GetProperty("source").GetProperty("url").GetString()!);
            using var zip = await client.Get(url.PathAndQuery);
            zip.StatusCode.Should().Be(HttpStatusCode.OK);
            zip.Content.Headers.ContentType!.MediaType.Should().Be("application/zip");
            var bytes = await zip.Content.ReadAsByteArrayAsync(HttpJson.Ct);
            Convert.ToHexStringLower(SHA256.HashData(bytes)).Should().Be(plugin.GetProperty("source").GetProperty("sha256").GetString());
            using var archive = new ZipArchive(new MemoryStream(bytes));
            using var manifestStream = archive.GetEntry(".claude-plugin/plugin.json")!.Open();
            var manifest = await JsonDocument.ParseAsync(manifestStream, cancellationToken: HttpJson.Ct);
            manifest.RootElement.GetProperty("name").GetString().Should().Be(name);
            if (name.StartsWith("skill-", StringComparison.Ordinal))
            {
                archive.Entries.Select(e => e.FullName).Should().Contain("skills/pdf-processing/SKILL.md");
                manifest.RootElement.GetProperty("skills")[0].GetString().Should().Be("./skills/pdf-processing");
                ((archive.GetEntry("skills/pdf-processing/scripts/extract_text.py")!.ExternalAttributes >> 16) & 0b001_001_001).Should().NotBe(0);
            }
            else
            {
                manifest.RootElement.TryGetProperty("mcpServers", out _).Should().BeTrue();
            }
        }

        var a = await (await client.Get("/api/plugins/skills/pdf-processing.zip")).Content.ReadAsByteArrayAsync(HttpJson.Ct);
        var b = await (await client.Get("/api/plugins/skills/pdf-processing.zip")).Content.ReadAsByteArrayAsync(HttpJson.Ct);
        a.Should().Equal(b);
        (await client.Get("/api/plugins/skills/nope.zip")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.Get("/api/plugins/servers/io-github-bob-weather-now.zip")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Registry_v0_api()
    {
        using var client = factory.Anonymous();
        var body = await client.GetJson("/v0/servers?limit=2");
        body.GetProperty("metadata").GetProperty("count").GetInt32().Should().Be(2);
        var cursor = body.GetProperty("metadata").GetProperty("nextCursor").GetString()!;
        var first = body.GetProperty("servers")[0];
        first.GetProperty("server").GetProperty("name").GetString().Should().NotBeNullOrEmpty();
        first.GetProperty("_meta").GetProperty("io.modelcontextprotocol.registry/official").GetProperty("isLatest").GetBoolean().Should().BeTrue();

        var next = await client.GetJson($"/v0/servers?cursor={Uri.EscapeDataString(cursor)}&limit=50");
        next.GetProperty("servers").EnumerateArray().Should().OnlyContain(s => string.CompareOrdinal(s.GetProperty("server").GetProperty("name").GetString(), cursor) > 0);
        (await client.GetJson("/v0/servers?search=postgres")).GetProperty("metadata").GetProperty("count").GetInt32().Should().Be(1);

        const string name = "io.github.acme/postgres-analyst";
        using var latest = await client.Get($"/v0/servers/{name}/versions/latest");
        latest.StatusCode.Should().Be(HttpStatusCode.OK);
        (await latest.Json()).GetProperty("server").GetProperty("packages")[0].GetProperty("registryType").GetString().Should().Be("pypi");
        (await client.GetJson($"/v0/servers/{name}/versions")).GetProperty("metadata").GetProperty("count").GetInt32().Should().Be(1);
        (await client.Get($"/v0/servers/{Uri.EscapeDataString(name)}/versions/1.4.2")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.Get($"/v0/servers/{name}/versions/9.9.9")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.Get("/v0/servers/io.github.bob/weather-now/versions/latest")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task VsCode_gallery_feed_is_remote_only()
    {
        using var client = factory.Anonymous();
        var body = await client.GetJson("/vscode/v0.1/servers?limit=100&version=latest");
        var servers = body.GetProperty("servers").EnumerateArray().Select(e => e.GetProperty("server")).ToList();
        var names = servers.Select(s => s.GetProperty("name").GetString()).ToList();
        names.Should().Contain(["io.github.github/github-mcp-server", "io.github.modelcontextprotocol/time"]);
        names.Should().NotContain("io.github.acme/postgres-analyst"); // stdio only, no gateway
        foreach (var s in servers)
        {
            s.TryGetProperty("packages", out _).Should().BeFalse();
            s.GetProperty("remotes").GetArrayLength().Should().BePositive();
        }

        const string hosted = "io.github.modelcontextprotocol/time";
        var latest = await client.GetJson($"/vscode/v0.1/servers/{Uri.EscapeDataString(hosted)}/versions/latest");
        latest.GetProperty("server").GetProperty("remotes")[0].GetProperty("url").GetString()
            .Should().Be("http://127.0.0.1:5080/gateway/io-github-modelcontextprotocol-time/mcp");
        (await client.Get("/vscode/v0.1/servers/io.github.acme/postgres-analyst/versions/latest")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // VS Code fetches the gallery from its renderer, so the feed must allow cross-origin reads
        using var request = new HttpRequestMessage(HttpMethod.Get, "/vscode/v0.1/servers?limit=1");
        request.Headers.Add("Origin", "vscode-file://vscode-app");
        using var cors = await client.SendAsync(request, HttpJson.Ct);
        cors.StatusCode.Should().Be(HttpStatusCode.OK);
        cors.Headers.GetValues("Access-Control-Allow-Origin").Single().Should().Be("*");
        cors.Headers.Contains("Access-Control-Allow-Credentials").Should().BeFalse();
    }

    [Fact]
    public async Task Marketplace_info_lists_git_sources()
    {
        using var client = factory.Anonymous();
        var info = await client.GetJson("/api/marketplace/info");
        info.GetProperty("git_http_url").GetString().Should().Be("http://127.0.0.1:5080/marketplace.git");
        info.GetProperty("git_file_uri").GetString().Should().StartWith("file:///").And.EndWith("/marketplace.git");
        info.GetProperty("json_url").GetString().Should().Be("http://127.0.0.1:5080/marketplace.json");
        info.GetProperty("vscode").GetProperty("setting").GetString().Should().Be("chat.plugins.marketplaces");
        info.GetProperty("plugins").EnumerateArray().Select(p => p.GetString()).Should().Contain("skill-pdf-processing");
    }
}
