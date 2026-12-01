using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using McpStore.Api.Tests.Infrastructure;

namespace McpStore.Api.Tests;

/// <summary>Uploaded icons of servers and skills.</summary>
public sealed class IconTests(StoreApiFactory factory)
{
    private static readonly byte[] Png =
    [
        0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D, 0x49, 0x48, 0x44, 0x52,
        0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x01, 0x08, 0x06, 0x00, 0x00, 0x00, 0x1F, 0x15, 0xC4, 0x89,
    ];

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid().ToString("N")[..8]}";

    private static Task<HttpResponseMessage> Upload(HttpClient client, string url, byte[] data, string fileName)
    {
        var content = new MultipartFormDataContent();
        var file = new ByteArrayContent(data);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        content.Add(file, "file", fileName);
        return client.PutAsync(url, content, HttpJson.Ct);
    }

    private static async Task<string> CreatePrivateServer(HttpClient client)
    {
        using var created = await client.Post("/api/servers", new JsonObject
        {
            ["name"] = $"io.github.alice/{Unique("icon")}",
            ["title"] = "Icon tool",
            ["summary"] = "A remote MCP server used to check that uploaded icons are served.",
            ["visibility"] = "private",
            ["icon_url"] = "https://example.com/logo.png",
            ["initial_version"] = new JsonObject
            {
                ["version"] = "1.0.0",
                ["transport"] = "streamable-http",
                ["registry_type"] = "remote",
                ["remote_url"] = "https://mcp.example.com/mcp",
            },
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await created.Json()).GetProperty("slug").GetString()!;
    }

    [Fact]
    public async Task Server_icon_upload_is_served_and_replaces_the_icon_url()
    {
        using var alice = await factory.As("alice");
        using var bob = await factory.As("bob");
        using var anonymous = factory.Anonymous();
        var slug = await CreatePrivateServer(alice);

        (await Upload(bob, $"/api/servers/{slug}/icon", Png, "logo.png")).StatusCode.Should().Be(HttpStatusCode.NotFound, "bob cannot see the server");

        using var uploaded = await Upload(alice, $"/api/servers/{slug}/icon", Png, "logo.png");
        uploaded.StatusCode.Should().Be(HttpStatusCode.OK);
        var iconUrl = (await uploaded.Json()).GetProperty("icon_url").GetString()!;
        iconUrl.Should().StartWith("http://127.0.0.1:5080/api/icons/");
        (await alice.GetJson($"/api/servers/{slug}")).GetProperty("icon_url").GetString().Should().Be(iconUrl);
        (await alice.GetJson($"/api/servers/{slug}/server.json")).GetProperty("icons")[0].GetProperty("src").GetString().Should().Be(iconUrl);

        using var image = await anonymous.Get(new Uri(iconUrl).PathAndQuery);
        image.StatusCode.Should().Be(HttpStatusCode.OK);
        image.Content.Headers.ContentType!.MediaType.Should().Be("image/png");
        image.Headers.CacheControl!.ToString().Should().Contain("immutable");
        (await image.Content.ReadAsByteArrayAsync(HttpJson.Ct)).Should().Equal(Png);

        // a new upload gets a new URL and the previous one is gone
        using var replaced = await Upload(alice, $"/api/servers/{slug}/icon", Png, "logo.png");
        var newUrl = (await replaced.Json()).GetProperty("icon_url").GetString()!;
        newUrl.Should().NotBe(iconUrl);
        (await anonymous.Get(new Uri(iconUrl).PathAndQuery)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        using var removed = await alice.Delete($"/api/servers/{slug}/icon");
        (await removed.Json()).GetProperty("icon_url").GetString().Should().Be("https://example.com/logo.png");
        (await anonymous.Get(new Uri(newUrl).PathAndQuery)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("notes.txt", "just some text")]
    [InlineData("evil.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>")]
    [InlineData("handler.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\" onload=\"alert(1)\"></svg>")]
    public async Task Rejects_unsupported_or_unsafe_icons(string fileName, string content)
    {
        using var alice = await factory.As("alice");
        var slug = await CreatePrivateServer(alice);
        using var response = await Upload(alice, $"/api/servers/{slug}/icon", Encoding.UTF8.GetBytes(content), fileName);
        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Rejects_icons_over_the_size_limit()
    {
        using var alice = await factory.As("alice");
        var slug = await CreatePrivateServer(alice);
        var big = new byte[(256 * 1024) + 1];
        Png.CopyTo(big, 0);
        (await Upload(alice, $"/api/servers/{slug}/icon", big, "big.png")).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Skill_icon_shows_in_detail_and_list()
    {
        using var alice = await factory.As("alice");
        var name = Unique("iconic-skill");
        using var published = await alice.Post("/api/skills", new
        {
            version = "1.0.0",
            visibility = "private",
            files = new[] { new { path = "SKILL.md", content = $"---\nname: {name}\ndescription: Skill used to check uploaded icons.\n---\n# Icon\n" } },
        });
        published.StatusCode.Should().Be(HttpStatusCode.Created);
        (await published.Json()).GetProperty("icon_url").ValueKind.Should().Be(System.Text.Json.JsonValueKind.Null);

        const string svg = "<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 16 16\"><circle cx=\"8\" cy=\"8\" r=\"7\" fill=\"#0a7\"/></svg>";
        using var uploaded = await Upload(alice, $"/api/skills/{name}/icon", Encoding.UTF8.GetBytes(svg), "icon.svg");
        uploaded.StatusCode.Should().Be(HttpStatusCode.OK);
        var iconUrl = (await uploaded.Json()).GetProperty("icon_url").GetString()!;

        (await alice.GetJson($"/api/skills/{name}")).GetProperty("icon_url").GetString().Should().Be(iconUrl);
        (await alice.GetJson($"/api/skills?q={name}")).GetProperty("items")[0].GetProperty("icon_url").GetString().Should().Be(iconUrl);

        using var image = await factory.Anonymous().Get(new Uri(iconUrl).PathAndQuery);
        image.Content.Headers.ContentType!.MediaType.Should().Be("image/svg+xml");
        image.Headers.GetValues("Content-Security-Policy").Single().Should().Contain("sandbox");

        (await alice.Delete($"/api/skills/{name}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await factory.Anonymous().Get(new Uri(iconUrl).PathAndQuery)).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
}
