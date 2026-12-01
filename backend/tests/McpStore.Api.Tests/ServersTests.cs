using System.Net;
using System.Text.Json.Nodes;
using McpStore.Api.Tests.Infrastructure;
using McpStore.Application.Catalog;

namespace McpStore.Api.Tests;

/// <summary>Port of the reference <c>test_servers.py</c>.</summary>
public sealed class ServersTests(StoreApiFactory factory)
{
    private static JsonObject Server(string name = "io.github.alice/notes") => new()
    {
        ["name"] = name,
        ["title"] = "Notes",
        ["summary"] = "A note taking MCP server for quick capture and search of markdown notes.",
        ["readme"] = "# Notes",
        ["tags"] = new JsonArray("notes", "Markdown"),
        ["category_slug"] = "productivity",
        ["auth_type"] = "none",
        ["initial_version"] = Version("1.0.0"),
    };

    private static JsonObject Version(string version) => new()
    {
        ["version"] = version,
        ["transport"] = "stdio",
        ["registry_type"] = "npm",
        ["package_identifier"] = "@alice/mcp-notes",
        ["runtime_hint"] = "npx",
        ["env_vars"] = new JsonArray(new JsonObject { ["name"] = "NOTES_DIR", ["required"] = true }),
        ["tools"] = new JsonArray(new JsonObject { ["name"] = "add_note", ["description"] = "Add a note" }),
    };

    [Fact]
    public async Task Public_listing_and_detail()
    {
        using var client = factory.Anonymous();
        var body = await client.GetJson("/api/servers");
        body.GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(6);
        var item = body.GetProperty("items")[0];
        item.GetProperty("latest_version").GetProperty("version").GetString().Should().NotBeNullOrEmpty();
        var slug = item.GetProperty("slug").GetString();

        var detail = await client.GetJson($"/api/servers/{slug}");
        detail.GetProperty("versions").GetArrayLength().Should().BeGreaterThan(0);
        (await client.GetJson($"/api/servers/{slug}/server.json")).GetProperty("name").GetString()
            .Should().Be(detail.GetProperty("name").GetString());
        var configs = await client.GetJson($"/api/servers/{slug}/configs");
        configs.EnumerateObject().Select(p => p.Name).Should().Contain(["claude_desktop", "cursor", "vscode", "cli"]);

        // also resolvable by reverse-DNS name
        (await client.Get($"/api/servers/{detail.GetProperty("name").GetString()}")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Filters()
    {
        using var client = factory.Anonymous();
        var oauth = await client.GetJson("/api/servers?auth=oauth2");
        oauth.GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(3);
        oauth.GetProperty("items").EnumerateArray().Should().OnlyContain(i => i.GetProperty("auth_type").GetString() == "oauth2");
        (await client.GetJson("/api/servers?q=postgres")).GetProperty("total").GetInt32().Should().Be(1);
        (await client.GetJson("/api/servers?category=developer-tools")).GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(2);
        (await client.GetJson("/api/servers?tag=sql")).GetProperty("total").GetInt32().Should().Be(1);
        (await client.GetJson("/api/servers?transport=streamable-http")).GetProperty("items").EnumerateArray()
            .Should().OnlyContain(i => i.GetProperty("latest_version").GetProperty("transport").GetString() == "streamable-http");
        (await client.Get("/api/servers?auth=bogus")).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        var featured = await client.GetJson("/api/servers/featured");
        featured.EnumerateArray().Should().OnlyContain(i => i.GetProperty("is_featured").GetBoolean());
    }

    [Fact]
    public async Task Pending_server_hidden_from_public_but_visible_to_owner()
    {
        using var anonymous = factory.Anonymous();
        (await anonymous.Get("/api/servers/io-github-bob-weather-now")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        using var bob = await factory.As("bob");
        using var own = await bob.Get("/api/servers/io-github-bob-weather-now");
        own.StatusCode.Should().Be(HttpStatusCode.OK);
        (await own.Json()).GetProperty("status").GetString().Should().Be("pending");
    }

    [Fact]
    public async Task Publish_moderate_version_review_install()
    {
        using var anonymous = factory.Anonymous();
        using var alice = await factory.As("alice");
        using var admin = await factory.As("admin");
        using var bob = await factory.As("bob");
        var server = Server();

        (await anonymous.Post("/api/servers", server)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var create = await alice.Post("/api/servers", server);
        create.StatusCode.Should().Be(HttpStatusCode.Created, await create.Content.ReadAsStringAsync(HttpJson.Ct));
        var created = await create.Json();
        created.GetProperty("status").GetString().Should().Be("pending");
        created.GetProperty("tags").EnumerateArray().Select(t => t.GetString()).Should().Equal("notes", "markdown");
        var slug = created.GetProperty("slug").GetString();
        var id = created.GetProperty("id").GetString();
        (await alice.Post("/api/servers", server)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Pending entries are invisible to other users: 404 rather than revealing them with a 403.
        (await bob.Patch($"/api/servers/{slug}", new { title = "Taken over" })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var queue = await admin.GetJson("/api/admin/queue");
        queue.GetProperty("servers").EnumerateArray().Should().Contain(s => s.GetProperty("id").GetString() == id);
        using var moderate = await admin.Post($"/api/admin/servers/{id}/moderate", new { status = "approved", is_featured = true });
        moderate.StatusCode.Should().Be(HttpStatusCode.OK);
        (await moderate.Json()).GetProperty("status").GetString().Should().Be("approved");
        (await anonymous.Get($"/api/servers/{slug}")).StatusCode.Should().Be(HttpStatusCode.OK);

        var v2 = Version("1.1.0").With(("changelog", "search"));
        using var addVersion = await alice.Post($"/api/servers/{slug}/versions", v2);
        addVersion.StatusCode.Should().Be(HttpStatusCode.Created);
        (await addVersion.Json()).GetProperty("is_latest").GetBoolean().Should().BeTrue();
        (await alice.Post($"/api/servers/{slug}/versions", v2)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var detail = await anonymous.GetJson($"/api/servers/{slug}");
        detail.GetProperty("latest_version").GetProperty("version").GetString().Should().Be("1.1.0");
        detail.GetProperty("versions").GetArrayLength().Should().Be(2);

        (await bob.Post($"/api/servers/{slug}/reviews", new { rating = 5, title = "Great" })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await bob.Post($"/api/servers/{slug}/reviews", new { rating = 3 })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await bob.Post($"/api/servers/{slug}/reviews", new { rating = 9 })).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        detail = await anonymous.GetJson($"/api/servers/{slug}");
        detail.GetProperty("rating_count").GetInt32().Should().Be(1);
        detail.GetProperty("rating_avg").GetDouble().Should().Be(3.0);
        (await anonymous.GetJson($"/api/servers/{slug}/reviews"))[0].GetProperty("user").GetProperty("username").GetString().Should().Be("bob");

        using var install = await bob.Post($"/api/servers/{slug}/install");
        (await install.Json()).GetProperty("install_count").GetInt32().Should().Be(1);
        (await bob.GetJson($"/api/servers/{slug}")).GetProperty("installed").GetBoolean().Should().BeTrue();
        var mine = await bob.GetJson("/api/me/installs");
        mine.GetProperty("servers").EnumerateArray().Should().Contain(s => s.GetProperty("slug").GetString() == slug);
        using var uninstall = await bob.Delete($"/api/servers/{slug}/install");
        (await uninstall.Json()).GetProperty("install_count").GetInt32().Should().Be(0);

        (await alice.GetJson("/api/me/servers")).EnumerateArray().Should().Contain(s => s.GetProperty("slug").GetString() == slug);
        (await alice.Delete($"/api/servers/{slug}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await anonymous.Get($"/api/servers/{slug}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Remote_oauth_server_export()
    {
        using var client = factory.Anonymous();
        var doc = await client.GetJson("/api/servers/io-github-github-github-mcp-server/server.json");
        doc.GetProperty("$schema").GetString().Should().Contain("server.schema.json");
        doc.GetProperty("remotes")[0].GetProperty("type").GetString().Should().Be("streamable-http");
        doc.GetProperty("_meta").GetProperty("io.mcp-store").GetProperty("authType").GetString().Should().Be("oauth2");
        var skills = await client.GetJson("/api/servers/io-github-github-github-mcp-server/skills");
        skills[0].GetProperty("name").GetString().Should().Be("release-notes-writer");
    }

    [Fact]
    public async Task Gateway_hosted_stdio_server_is_remote_first()
    {
        using var client = factory.Anonymous();
        var configs = await client.GetJson("/api/servers/io-github-modelcontextprotocol-time/configs");
        configs.GetProperty("mode").GetString().Should().Be("gateway");
        configs.GetProperty("url").GetString().Should().Be("http://127.0.0.1:5080/gateway/io-github-modelcontextprotocol-time/mcp");
        configs.GetProperty("vscode").GetProperty("servers").GetProperty("io-github-modelcontextprotocol-time").GetProperty("type").GetString().Should().Be("http");
        configs.GetProperty("local_stdio").GetProperty("cli").GetString().Should().Be("claude mcp add io-github-modelcontextprotocol-time -- uvx mcp-server-time --local-timezone UTC");

        var doc = await client.GetJson("/api/servers/io-github-modelcontextprotocol-time/server.json");
        doc.GetProperty("packages")[0].GetProperty("registryType").GetString().Should().Be("pypi");
        doc.GetProperty("remotes")[0].GetProperty("url").GetString().Should().EndWith("/gateway/io-github-modelcontextprotocol-time/mcp");

        var local = await client.GetJson("/api/servers/io-github-acme-doc-pdf-tools/configs");
        local.GetProperty("mode").GetString().Should().Be("local");
        local.GetProperty("claude_desktop").GetProperty("mcpServers").GetProperty("io-github-acme-doc-pdf-tools").GetProperty("command").GetString().Should().Be("docker");
    }

    [Fact]
    public async Task Validation_errors()
    {
        using var alice = await factory.As("alice");
        using var badName = await alice.Post("/api/servers", Server("NotReverseDns"));
        badName.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await badName.Json()).GetProperty("errors").TryGetProperty("name", out _).Should().BeTrue();

        var insecure = Server("io.github.alice/other");
        insecure["initial_version"]!["remote_url"] = "http://insecure.example.com";
        (await alice.Post("/api/servers", insecure)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        var unknownCategory = Server("io.github.alice/other2").With(("category_slug", "nope"));
        (await alice.Post("/api/servers", unknownCategory)).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Catalog_categories_and_tags()
    {
        using var client = factory.Anonymous();
        var categories = await client.GetJson("/api/categories");
        categories.GetArrayLength().Should().Be(DefaultCategories.All.Count);
        categories.EnumerateArray().Should().Contain(c => c.GetProperty("slug").GetString() == "architecture");
        categories.EnumerateArray().Single(c => c.GetProperty("slug").GetString() == "developer-tools")
            .GetProperty("server_count").GetInt32().Should().BeGreaterThanOrEqualTo(2);
        var tags = await client.GetJson("/api/tags");
        tags.EnumerateArray().Should().Contain(t => t.GetProperty("tag").GetString() == "official" && t.GetProperty("count").GetInt32() >= 3);
    }

    [Fact]
    public async Task Admin_endpoints_require_admin_role()
    {
        using var bob = await factory.As("bob");
        (await bob.Get("/api/admin/stats")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var admin = await factory.As("admin");
        var stats = await admin.GetJson("/api/admin/stats");
        stats.GetProperty("servers_total").GetInt32().Should().BeGreaterThanOrEqualTo(8);
        stats.GetProperty("users_total").GetInt32().Should().BeGreaterThanOrEqualTo(3);
        (await admin.GetJson("/api/admin/users")).GetArrayLength().Should().BeGreaterThanOrEqualTo(3);
    }
}
