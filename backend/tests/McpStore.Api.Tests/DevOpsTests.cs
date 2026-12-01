using System.Net;
using McpStore.Api.Tests.Infrastructure;

namespace McpStore.Api.Tests;

/// <summary>Azure DevOps connection (PAT), repository browsing, skill import and synchronisation.</summary>
public sealed class DevOpsTests(StoreApiFactory factory)
{
    private const string Org = FakeAzureDevOps.Organization;
    private const string Project = FakeAzureDevOps.Project;

    private static string SkillMd(string name, string description, string? version = null) =>
        $"---\nname: {name}\ndescription: {description}\n{(version is null ? string.Empty : $"version: {version}\n")}---\n# {name}\n\nSteps.\n";

    [Fact]
    public async Task Skills_are_imported_from_a_repository_and_kept_up_to_date()
    {
        var name = $"ado-skill-{Guid.NewGuid().ToString("N")[..8]}";
        var repo = factory.DevOps.CreateRepo($"skills-{name}");
        repo.Set($"/skills/{name}/SKILL.md", SkillMd(name, "Deployment checklist kept in Azure DevOps."));
        repo.Set($"/skills/{name}/scripts/run.sh", "#!/bin/sh\necho deploy\n");
        repo.Set("/broken/SKILL.md", "no frontmatter");
        repo.Set("/README.md", "# repo");

        using var alice = await factory.As("alice");
        using var bob = await factory.As("bob");
        var status = await alice.GetJson("/api/devops/status");
        status.GetProperty("oauth_available").GetBoolean().Should().BeFalse("no client secret in tests");
        (await alice.Get("/api/devops/authorize?origin=http://127.0.0.1:4200")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await alice.Get("/api/devops/organizations")).StatusCode.Should().Be(HttpStatusCode.Conflict, "not connected yet");

        (await alice.Put("/api/devops/pat", new { organization = Org, token = "wrong" })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await alice.Put("/api/devops/pat", new { organization = "bad org!", token = "x" })).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        using var connected = await alice.Put("/api/devops/pat", new { organization = Org, token = FakeAzureDevOps.ValidPat });
        connected.StatusCode.Should().Be(HttpStatusCode.OK, await connected.Content.ReadAsStringAsync(HttpJson.Ct));
        (await connected.Content.ReadAsStringAsync(HttpJson.Ct)).Should().NotContain(FakeAzureDevOps.ValidPat);
        var now = await connected.Json();
        now.GetProperty("connected").GetBoolean().Should().BeTrue();
        now.GetProperty("kind").GetString().Should().Be("pat");

        (await alice.GetJson("/api/devops/organizations")).EnumerateArray().Select(o => o.GetString()).Should().Equal(Org);
        (await alice.GetJson($"/api/devops/organizations/{Org}/projects")).EnumerateArray().Select(p => p.GetProperty("name").GetString()).Should().Contain(Project);
        (await alice.GetJson($"/api/devops/organizations/{Org}/projects/{Project}/repositories")).EnumerateArray()
            .Select(r => r.GetProperty("id").GetString()).Should().Contain(repo.Id);
        (await alice.GetJson($"/api/devops/organizations/{Org}/projects/{Project}/repositories/{repo.Id}/branches")).EnumerateArray()
            .Select(b => b.GetString()).Should().Equal("main");

        var candidates = (await alice.GetJson($"/api/devops/organizations/{Org}/projects/{Project}/repositories/{repo.Id}/skills?branch=main")).EnumerateArray().ToList();
        candidates.Should().HaveCount(2);
        candidates.Should().Contain(c => c.GetProperty("path").GetString() == $"/skills/{name}" && c.GetProperty("name").GetString() == name);
        candidates.Should().Contain(c => c.GetProperty("path").GetString() == "/broken" && c.GetProperty("error").GetString() != null);

        using var imported = await alice.Post("/api/devops/import", new
        {
            organization = Org,
            project = Project,
            repository_id = repo.Id,
            branch = "main",
            path = $"/skills/{name}",
            auto_update = true,
            visibility = "private",
        });
        imported.StatusCode.Should().Be(HttpStatusCode.Created, await imported.Content.ReadAsStringAsync(HttpJson.Ct));
        var skill = await imported.Json();
        skill.GetProperty("visibility").GetString().Should().Be("private");
        skill.GetProperty("latest_version").GetProperty("version").GetString().Should().Be("1.0.0");
        var source = skill.GetProperty("source");
        source.GetProperty("repository").GetString().Should().Be(repo.Name);
        source.GetProperty("last_commit").GetString().Should().Be(repo.Commit);
        source.GetProperty("auto_update").GetBoolean().Should().BeTrue();
        (await alice.Get($"/api/skills/{name}/files/scripts/run.sh")).StatusCode.Should().Be(HttpStatusCode.OK);

        // nothing changed
        (await (await alice.Post($"/api/skills/{name}/sync")).Json()).GetProperty("updated").GetBoolean().Should().BeFalse();
        (await alice.GetJson($"/api/devops/organizations/{Org}/projects/{Project}/repositories/{repo.Id}/skills?branch=main")).EnumerateArray()
            .Should().Contain(c => c.GetProperty("synced_from_here").GetBoolean());

        // a push: manual sync publishes the next patch version
        repo.Set($"/skills/{name}/SKILL.md", SkillMd(name, "Deployment checklist, now with rollback."));
        repo.Push("Add rollback");
        var synced = await (await alice.Post($"/api/skills/{name}/sync")).Json();
        synced.GetProperty("updated").GetBoolean().Should().BeTrue(synced.ToString());
        synced.GetProperty("version").GetString().Should().Be("1.0.1");
        var detail = await alice.GetJson($"/api/skills/{name}");
        detail.GetProperty("description").GetString().Should().Be("Deployment checklist, now with rollback.");
        detail.GetProperty("versions")[0].GetProperty("changelog").GetString().Should().Contain("Add rollback");

        // a service hook triggers auto-update right away; the declared frontmatter version wins
        repo.Set($"/skills/{name}/SKILL.md", SkillMd(name, "Major rewrite.", "2.0.0"));
        repo.Push("Rewrite");
        var hookPayload = new { eventType = "git.push", resource = new { repository = new { id = repo.Id } } };
        (await factory.Anonymous().Post("/api/devops/hooks/wrong", hookPayload)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await factory.Anonymous().Post($"/api/devops/hooks/{StoreApiFactory.DevOpsWebhookSecret}", hookPayload)).Json()).GetProperty("updated").GetInt32().Should().Be(1);
        (await alice.GetJson($"/api/skills/{name}")).GetProperty("latest_version").GetProperty("version").GetString().Should().Be("2.0.0");

        // others cannot drive the sync; turning auto-update off stops hooks
        (await bob.Post($"/api/skills/{name}/sync")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await (await alice.Put($"/api/skills/{name}/source", new { auto_update = false })).Json()).GetProperty("source").GetProperty("auto_update").GetBoolean().Should().BeFalse();
        repo.Set($"/skills/{name}/SKILL.md", SkillMd(name, "Ignored change."));
        repo.Push("Ignored");
        (await (await factory.Anonymous().Post($"/api/devops/hooks/{StoreApiFactory.DevOpsWebhookSecret}", hookPayload)).Json()).GetProperty("updated").GetInt32().Should().Be(0);

        // a broken folder is reported on the skill, not thrown
        repo.Set($"/skills/{name}/SKILL.md", "broken");
        repo.Push("Break it");
        var failed = await (await alice.Post($"/api/skills/{name}/sync")).Json();
        failed.GetProperty("updated").GetBoolean().Should().BeFalse();
        failed.GetProperty("error").GetString().Should().NotBeNullOrEmpty();
        (await alice.GetJson($"/api/skills/{name}")).GetProperty("source").GetProperty("last_error").GetString().Should().NotBeNullOrEmpty();

        (await alice.Delete("/api/devops/connection")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await alice.GetJson("/api/devops/status")).GetProperty("connected").GetBoolean().Should().BeFalse();
    }
}
