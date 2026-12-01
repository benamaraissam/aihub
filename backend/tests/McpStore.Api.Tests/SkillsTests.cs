using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using McpStore.Api.Tests.Infrastructure;

namespace McpStore.Api.Tests;

/// <summary>Port of the API part of the reference <c>test_skills.py</c>.</summary>
public sealed class SkillsTests(StoreApiFactory factory)
{
    internal const string GoodSkill = """
        ---
        name: code-formatter
        description: Format source files consistently using the project's configured formatter. Use when asked to format or lint code.
        license: MIT
        allowed-tools: Bash Read
        metadata:
          author: tests
        ---
        # Code formatter

        Run `scripts/format.sh`.

        """;

    [Fact]
    public async Task List_and_detail()
    {
        using var client = factory.Anonymous();
        (await client.GetJson("/api/skills")).GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(3);
        var body = await client.GetJson("/api/skills/pdf-processing");
        body.GetProperty("latest_version").GetProperty("allowed_tools").EnumerateArray().Select(t => t.GetString()).Should().Equal("Bash", "Read", "Write");
        body.GetProperty("latest_version").GetProperty("version").GetString().Should().Be("1.2.0");
        body.GetProperty("body_markdown").GetString().Should().Contain("Quick start");
        body.GetProperty("latest_version").GetProperty("files").EnumerateArray().Select(f => f.GetProperty("path").GetString())
            .Should().BeEquivalentTo("SKILL.md", "scripts/extract_text.py", "references/ocr.md");

        using var raw = await client.Get("/api/skills/pdf-processing/SKILL.md");
        raw.Content.Headers.ContentType!.MediaType.Should().Be("text/markdown");
        (await raw.Content.ReadAsStringAsync(HttpJson.Ct)).Should().StartWith("---\nname: pdf-processing");
        var file = await client.GetJson("/api/skills/pdf-processing/files/scripts/extract_text.py");
        file.GetProperty("content").GetString().Should().Contain("PdfReader");
        file.GetProperty("executable").GetBoolean().Should().BeTrue();
        (await client.Get("/api/skills/pdf-processing/files/nope.md")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        using var zip = await client.Get("/api/skills/pdf-processing/download");
        zip.StatusCode.Should().Be(HttpStatusCode.OK);
        zip.Content.Headers.ContentDisposition!.FileName!.Trim('"').Should().Be("pdf-processing-1.2.0.zip");
        await using var stream = await zip.Content.ReadAsStreamAsync(HttpJson.Ct);
        using var archive = new ZipArchive(stream);
        archive.Entries.Select(e => e.FullName).Should().Contain("pdf-processing/SKILL.md");

        (await client.GetJson("/api/skills?tag=pdf")).GetProperty("total").GetInt32().Should().Be(1);
        (await client.GetJson("/api/skills?q=sql")).GetProperty("items")[0].GetProperty("name").GetString().Should().Be("sql-query-review");
    }

    [Fact]
    public async Task Publish_json_then_zip_version()
    {
        using var anonymous = factory.Anonymous();
        using var alice = await factory.As("alice");
        using var admin = await factory.As("admin");
        using var bob = await factory.As("bob");
        var payload = new
        {
            version = "1.0.0",
            tags = new[] { "format" },
            category_slug = "developer-tools",
            files = new[]
            {
                new { path = "SKILL.md", content = GoodSkill },
                new { path = "scripts/format.sh", content = "#!/bin/sh\n" },
            },
        };

        using var validate = await anonymous.Post("/api/skills/validate", payload);
        validate.StatusCode.Should().Be(HttpStatusCode.OK);
        (await validate.Json()).GetProperty("name").GetString().Should().Be("code-formatter");

        using var publish = await alice.Post("/api/skills", payload);
        publish.StatusCode.Should().Be(HttpStatusCode.Created, await publish.Content.ReadAsStringAsync(HttpJson.Ct));
        var created = await publish.Json();
        created.GetProperty("status").GetString().Should().Be("pending");
        (await anonymous.Get("/api/skills/code-formatter")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await alice.Post("/api/skills", payload)).StatusCode.Should().Be(HttpStatusCode.Conflict);
        // Bob cannot see the pending skill: its name is reported as taken, without revealing it.
        (await bob.Post("/api/skills", payload)).StatusCode.Should().Be(HttpStatusCode.Conflict);

        using var moderate = await admin.Post($"/api/admin/skills/{created.GetProperty("id").GetString()}/moderate", new { status = "approved" });
        moderate.StatusCode.Should().Be(HttpStatusCode.OK);
        (await anonymous.Get("/api/skills/code-formatter")).StatusCode.Should().Be(HttpStatusCode.OK);

        using var form = new MultipartFormDataContent();
        var zipContent = new ByteArrayContent(Zip(
            ("code-formatter/SKILL.md", GoodSkill.Replace("Run", "Always run", StringComparison.Ordinal)),
            ("code-formatter/scripts/format.sh", "#!/bin/sh\nprettier -w .\n"),
            ("__MACOSX/._x", "junk")));
        zipContent.Headers.ContentType = new MediaTypeHeaderValue("application/zip");
        form.Add(zipContent, "file", "code-formatter.zip");
        form.Add(new StringContent("1.1.0"), "version");
        form.Add(new StringContent("stricter"), "changelog");
        using var upload = await alice.PostAsync(new Uri("/api/skills/upload", UriKind.Relative), form, HttpJson.Ct);
        upload.StatusCode.Should().Be(HttpStatusCode.Created, await upload.Content.ReadAsStringAsync(HttpJson.Ct));
        var body = await upload.Json();
        body.GetProperty("latest_version").GetProperty("version").GetString().Should().Be("1.1.0");
        body.GetProperty("versions").GetArrayLength().Should().Be(2);
        body.GetProperty("body_markdown").GetString().Should().Contain("Always run");
        using var old = await anonymous.Get("/api/skills/code-formatter/SKILL.md?version=1.0.0");
        (await old.Content.ReadAsStringAsync(HttpJson.Ct)).Should().NotContain("Always run");

        using var install = await bob.Post("/api/skills/code-formatter/install");
        (await install.Json()).GetProperty("install_count").GetInt32().Should().Be(1);
        (await alice.GetJson("/api/me/skills")).EnumerateArray().Should().Contain(s => s.GetProperty("name").GetString() == "code-formatter");
        (await bob.GetJson("/api/me/installs")).GetProperty("skills").EnumerateArray().Should().Contain(s => s.GetProperty("name").GetString() == "code-formatter");
    }

    [Fact]
    public async Task Invalid_packages_are_rejected_with_reasons()
    {
        using var alice = await factory.As("alice");
        using var form = new MultipartFormDataContent
        {
            { new ByteArrayContent("notazip"u8.ToArray()), "file", "x.zip" },
            { new StringContent("1.0.0"), "version" },
        };
        using var upload = await alice.PostAsync(new Uri("/api/skills/upload", UriKind.Relative), form, HttpJson.Ct);
        upload.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await upload.Json()).GetProperty("detail").GetString().Should().Contain("not a valid zip");

        using var anonymous = factory.Anonymous();
        using var invalid = await anonymous.Post("/api/skills/validate", new
        {
            files = new[] { new { path = "SKILL.md", content = "---\nname: ok-name\ndescription: d\nfoo: bar\n---\n" } },
        });
        invalid.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await invalid.Json()).GetProperty("detail").GetString().Should().Contain("Unknown frontmatter keys");
    }

    private static byte[] Zip(params (string Path, string Content)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, content) in entries)
            {
                using var writer = zip.CreateEntry(path).Open();
                writer.Write(Encoding.UTF8.GetBytes(content));
            }
        }

        return buffer.ToArray();
    }
}
