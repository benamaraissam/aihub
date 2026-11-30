using McpStore.Domain.Entities;
using McpStore.Domain.Rules;

namespace McpStore.Domain.Tests;

public sealed class NamingTests
{
    [Theory]
    [InlineData("io.github.acme/weather", true)]
    [InlineData("com.example.tools/my-server_v2", true)]
    [InlineData("NotReverseDns", false)]
    [InlineData("io.github/UPPER", false)]
    [InlineData("io/x", false)]
    public void Server_names_must_be_reverse_dns(string name, bool valid) =>
        Naming.ServerNameRegex().IsMatch(name).Should().Be(valid);

    [Theory]
    [InlineData("pdf-processing", true)]
    [InlineData("a", true)]
    [InlineData("Bad_Name", false)]
    [InlineData("double--hyphen", false)]
    [InlineData("-leading", false)]
    public void Skill_names_follow_agent_skills_rules(string name, bool valid) =>
        Naming.SkillNameRegex().IsMatch(name).Should().Be(valid);

    [Fact]
    public void Slugs_and_tags_are_normalised()
    {
        Naming.ServerSlug("io.github.alice/notes").Should().Be("io-github-alice-notes");
        Naming.CleanTags(["Notes", "notes", " Markdown ", "", "C#"]).Should().Equal("notes", "markdown", "c");
        Naming.CleanTags(Enumerable.Range(0, 30).Select(i => $"t{i}")).Should().HaveCount(Naming.MaxTags);
        Naming.TagIndex(["a", "b"]).Should().Be("|a|b|");
    }

    [Theory]
    [InlineData("1.10.0", "1.9.0", 1)]
    [InlineData("1.0.0", "1.0.0", 0)]
    [InlineData("1.0", "1.0.1", -1)]
    [InlineData("2.0.0-beta", "2.0.0", 1)]
    public void Versions_compare_numerically(string left, string right, int sign) =>
        Math.Sign(Naming.CompareVersions(left, right)).Should().Be(sign);

    [Fact]
    public void Adding_a_version_moves_the_latest_flag()
    {
        var server = new ServerEntity { Name = "io.x/y", Slug = "io-x-y", Title = "Y", Summary = "summary text" };
        server.AddVersion(new ServerVersionEntity { Version = "1.0.0" });
        server.AddVersion(new ServerVersionEntity { Version = "1.1.0" });
        server.Versions.Count(v => v.IsLatest).Should().Be(1);
        server.LatestVersion!.Version.Should().Be("1.1.0");
        server.ApplyRatings([5, 3, 4]);
        server.RatingAvg.Should().Be(4);
        server.RatingCount.Should().Be(3);
    }
}
