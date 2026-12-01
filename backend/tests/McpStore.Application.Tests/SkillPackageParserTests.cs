using System.IO.Compression;
using System.Text;
using McpStore.Application.Skills;

namespace McpStore.Application.Tests;

/// <summary>Port of the parser part of the reference <c>test_skills.py</c>.</summary>
public sealed class SkillPackageParserTests
{
    private const string GoodSkill = """
        ---
        name: code-formatter
        description: Format source files consistently using the project's configured formatter. Use when asked to format or lint code.
        license: MIT
        allowed-tools: Bash Read
        metadata:
          author: tests
          version: 2
        ---
        # Code formatter

        Run `scripts/format.sh`.

        """;

    private static ParsedSkill Parse(params (string Path, string Content)[] files) =>
        SkillPackageParser.Parse(files.ToDictionary(f => f.Path, f => Encoding.UTF8.GetBytes(f.Content)), 100_000, 1_000_000);

    [Fact]
    public void Accepts_valid_skill()
    {
        var parsed = Parse(("SKILL.md", GoodSkill), ("scripts/format.sh", "#!/bin/sh\nprettier -w .\n"));
        parsed.Name.Should().Be("code-formatter");
        parsed.AllowedTools.Should().Equal("Bash", "Read");
        parsed.License.Should().Be("MIT");
        parsed.BodyMarkdown.Should().StartWith("# Code formatter");
        parsed.Files.Select(f => f.Path).Should().Equal("SKILL.md", "scripts/format.sh");
        parsed.Files[1].Executable.Should().BeTrue();
        parsed.Frontmatter["metadata"]!["author"]!.GetValue<string>().Should().Be("tests");
        parsed.Frontmatter["metadata"]!["version"]!.GetValue<long>().Should().Be(2);
        parsed.TotalBytes.Should().Be(parsed.Files.Sum(f => f.Size));
    }

    [Fact]
    public void Handles_zip_root_folder()
    {
        var parsed = Parse(("code-formatter/SKILL.md", GoodSkill), ("code-formatter/references/a.md", "x"));
        parsed.Files.Select(f => f.Path).Should().Equal("SKILL.md", "references/a.md");
    }

    [Theory]
    [InlineData("README.md", "hi", "SKILL.md not found")]
    [InlineData("SKILL.md", "no frontmatter", "frontmatter")]
    [InlineData("SKILL.md", "---\nname: Bad_Name\ndescription: x\n---\n", "`name`")]
    [InlineData("SKILL.md", "---\nname: ok-name\n---\n", "`description`")]
    [InlineData("SKILL.md", "---\nname: ok-name\ndescription: d\nfoo: bar\n---\n", "Unknown frontmatter")]
    public void Rejects_invalid_single_file(string path, string content, string message)
    {
        var act = () => Parse((path, content));
        act.Should().Throw<SkillValidationException>().WithMessage($"*{message}*");
    }

    [Theory]
    [InlineData("other-folder/SKILL.md", null, "must match")]
    [InlineData("SKILL.md", "../evil", "Illegal path")]
    public void Rejects_invalid_layout(string skillPath, string? extra, string message)
    {
        var files = new List<(string, string)> { (skillPath, GoodSkill) };
        if (extra is not null)
        {
            files.Add((extra, "x"));
        }

        var act = () => Parse([.. files]);
        act.Should().Throw<SkillValidationException>().WithMessage($"*{message}*");
    }

    [Fact]
    public void Accepts_any_sub_folder_and_skips_hidden_folders()
    {
        var parsed = Parse(
            ("SKILL.md", GoodSkill),
            ("canvas-fonts/WorkSans-OFL.txt", "license"),
            ("ooxml/schemas/sml.xsd", "<xs:schema/>"),
            (".vscode/settings.json", "{}"),
            ("scripts/.cache/x.txt", "x"));

        parsed.Files.Select(f => f.Path).Should().BeEquivalentTo("SKILL.md", "canvas-fonts/WorkSans-OFL.txt", "ooxml/schemas/sml.xsd");
    }

    [Fact]
    public void Enforces_size_limits()
    {
        var act = () => SkillPackageParser.Parse(
            new Dictionary<string, byte[]> { ["SKILL.md"] = Encoding.UTF8.GetBytes(GoodSkill), ["assets/big.bin"] = new byte[2048] },
            1024,
            1_000_000);
        act.Should().Throw<SkillValidationException>();
    }

    [Fact]
    public void Zip_round_trip_skips_macos_metadata_and_keeps_binary_files()
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(zip, "code-formatter/SKILL.md", Encoding.UTF8.GetBytes(GoodSkill));
            Write(zip, "code-formatter/assets/logo.png", [0x89, 0x50, 0x4E, 0x47, 0x00, 0xFF]);
            Write(zip, "__MACOSX/._junk", [1, 2, 3]);
        }

        buffer.Position = 0;
        var raw = SkillPackageParser.FilesFromZip(buffer, 1_000_000);
        raw.Keys.Should().NotContain(k => k.StartsWith("__MACOSX", StringComparison.Ordinal));
        var parsed = SkillPackageParser.Parse(raw, 100_000, 1_000_000);
        var logo = parsed.Files.Single(f => f.Path == "assets/logo.png");
        logo.IsBinary.Should().BeTrue();
        Convert.FromBase64String(logo.Content).Should().Equal(0x89, 0x50, 0x4E, 0x47, 0x00, 0xFF);

        var rebuilt = SkillPackageParser.BuildZip("code-formatter", parsed.Files.Select(f => (f.Path, f.IsBinary ? Convert.FromBase64String(f.Content) : Encoding.UTF8.GetBytes(f.Content), f.Executable)));
        using var reread = new ZipArchive(new MemoryStream(rebuilt));
        reread.Entries.Select(e => e.FullName).Should().BeEquivalentTo("code-formatter/SKILL.md", "code-formatter/assets/logo.png");
    }

    [Fact]
    public void Rejects_non_zip_upload()
    {
        var act = () => SkillPackageParser.FilesFromZip(new MemoryStream("notazip"u8.ToArray()), 1_000_000);
        act.Should().Throw<SkillValidationException>().WithMessage("*not a valid zip*");
    }

    private static void Write(ZipArchive zip, string path, byte[] data)
    {
        using var s = zip.CreateEntry(path).Open();
        s.Write(data);
    }
}
