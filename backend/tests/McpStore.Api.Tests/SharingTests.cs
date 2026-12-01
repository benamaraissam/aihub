using System.Net;
using System.Text.Json.Nodes;
using McpStore.Api.Tests.Infrastructure;

namespace McpStore.Api.Tests;

/// <summary>Visibility (public / private), shares with users and teams, and admin override.</summary>
public sealed class SharingTests(StoreApiFactory factory)
{
    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid().ToString("N")[..8]}";

    private static JsonObject PrivateServer(string name) => new()
    {
        ["name"] = name,
        ["title"] = "Private tool",
        ["summary"] = "An internal MCP server only some teams may use for their daily work.",
        ["visibility"] = "private",
        ["initial_version"] = new JsonObject
        {
            ["version"] = "1.0.0",
            ["transport"] = "streamable-http",
            ["registry_type"] = "remote",
            ["remote_url"] = "https://mcp.example.com/mcp",
        },
    };

    private static async Task<string> IdOf(HttpClient client) =>
        (await client.GetJson("/api/auth/me")).GetProperty("id").GetString()!;

    [Fact]
    public async Task Private_server_is_visible_only_to_owner_shares_and_admins()
    {
        using var anonymous = factory.Anonymous();
        using var alice = await factory.As("alice");
        using var bob = await factory.As("bob");
        using var admin = await factory.As("admin");
        var name = $"io.github.alice/{Unique("private")}";

        using var created = await alice.Post("/api/servers", PrivateServer(name));
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var server = await created.Json();
        server.GetProperty("visibility").GetString().Should().Be("private");
        server.GetProperty("status").GetString().Should().Be("approved", "private entries skip moderation");
        server.GetProperty("access").GetString().Should().Be("owner");
        var slug = server.GetProperty("slug").GetString()!;

        (await anonymous.Get($"/api/servers/{slug}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await bob.Get($"/api/servers/{slug}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await bob.GetJson("/api/servers?page_size=100")).GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("slug").GetString()).Should().NotContain(slug);
        (await admin.GetJson($"/api/servers/{slug}")).GetProperty("access").GetString().Should().Be("admin");

        // read-only share
        var bobId = await IdOf(bob);
        using var shared = await alice.Post($"/api/servers/{slug}/shares", new { user_id = bobId, role = "viewer" });
        shared.StatusCode.Should().Be(HttpStatusCode.OK);
        var shareId = (await shared.Json()).GetProperty("id").GetString();
        (await bob.GetJson($"/api/servers/{slug}")).GetProperty("access").GetString().Should().Be("viewer");
        (await bob.GetJson("/api/servers?page_size=100")).GetProperty("items").EnumerateArray()
            .Select(i => i.GetProperty("slug").GetString()).Should().Contain(slug);
        (await bob.Patch($"/api/servers/{slug}", new { title = "Hijacked" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await bob.Get($"/api/servers/{slug}/shares")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // management share: edit and share, but not delete
        (await alice.Post($"/api/servers/{slug}/shares", new { user_id = bobId, role = "manager" })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await alice.GetJson($"/api/servers/{slug}/shares")).GetArrayLength().Should().Be(1, "re-sharing updates the role");
        (await bob.Patch($"/api/servers/{slug}", new { title = "Edited by Bob" })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bob.GetJson("/api/me/servers")).EnumerateArray().Select(i => i.GetProperty("slug").GetString()).Should().Contain(slug);
        (await bob.Delete($"/api/servers/{slug}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // owner cannot be a share target; exactly one principal
        (await alice.Post($"/api/servers/{slug}/shares", new { user_id = await IdOf(alice), role = "viewer" })).StatusCode
            .Should().Be(HttpStatusCode.UnprocessableEntity);
        (await alice.Post($"/api/servers/{slug}/shares", new { role = "viewer" })).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);

        // revoke
        (await alice.Delete($"/api/servers/{slug}/shares/{shareId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await bob.Get($"/api/servers/{slug}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Skills_can_be_shared_with_a_team()
    {
        using var alice = await factory.As("alice");
        using var bob = await factory.As("bob");
        using var admin = await factory.As("admin");
        var skillName = Unique("team-skill");
        var teamName = Unique("Platform");

        (await alice.Post("/api/teams", new { name = teamName })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var createdTeam = await admin.Post("/api/teams", new { name = teamName, description = "Platform engineering" });
        createdTeam.StatusCode.Should().Be(HttpStatusCode.Created);
        var teamId = (await createdTeam.Json()).GetProperty("id").GetString();
        var bobId = await IdOf(bob);
        var team = await (await admin.Post($"/api/teams/{teamId}/members", new { user_id = bobId })).Json();
        team.GetProperty("member_count").GetInt32().Should().Be(1);
        (await bob.GetJson("/api/teams")).EnumerateArray().Should()
            .Contain(t => t.GetProperty("id").GetString() == teamId && t.GetProperty("is_member").GetBoolean());
        (await alice.GetJson($"/api/users?q=bob")).EnumerateArray().Should().Contain(u => u.GetProperty("id").GetString() == bobId);

        using var published = await alice.Post("/api/skills", new
        {
            version = "1.0.0",
            visibility = "private",
            files = new[] { new { path = "SKILL.md", content = $"---\nname: {skillName}\ndescription: Internal deployment checklist for the platform team.\n---\n# Steps\n" } },
        });
        published.StatusCode.Should().Be(HttpStatusCode.Created);
        (await published.Json()).GetProperty("visibility").GetString().Should().Be("private");
        (await bob.Get($"/api/skills/{skillName}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await alice.Post($"/api/skills/{skillName}/shares", new { team_id = teamId, role = "viewer" })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bob.GetJson($"/api/skills/{skillName}")).GetProperty("access").GetString().Should().Be("viewer");
        (await bob.Get($"/api/skills/{skillName}/download")).StatusCode.Should().Be(HttpStatusCode.OK);

        // a read-only member cannot publish versions
        using var takeover = await bob.Post("/api/skills", new
        {
            version = "2.0.0",
            files = new[] { new { path = "SKILL.md", content = $"---\nname: {skillName}\ndescription: Not mine.\n---\n" } },
        });
        takeover.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await admin.Delete($"/api/teams/{teamId}/members/{bobId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await bob.Get($"/api/skills/{skillName}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // without access, the private name is reported as taken without revealing the skill
        using var hidden = await bob.Post("/api/skills", new
        {
            version = "2.0.0",
            files = new[] { new { path = "SKILL.md", content = $"---\nname: {skillName}\ndescription: Not mine.\n---\n" } },
        });
        hidden.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await admin.Delete($"/api/teams/{teamId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Going_public_sends_an_entry_back_to_moderation()
    {
        using var alice = await factory.As("alice");
        var name = $"io.github.alice/{Unique("vis")}";
        var slug = (await (await alice.Post("/api/servers", PrivateServer(name))).Json()).GetProperty("slug").GetString();

        var updated = await (await alice.Patch($"/api/servers/{slug}", new { visibility = "public" })).Json();
        updated.GetProperty("visibility").GetString().Should().Be("public");
        updated.GetProperty("status").GetString().Should().Be("pending");

        var back = await (await alice.Patch($"/api/servers/{slug}", new { visibility = "private" })).Json();
        back.GetProperty("status").GetString().Should().Be("approved");
    }
}
