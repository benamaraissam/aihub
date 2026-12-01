using McpStore.Domain.Enums;
using McpStore.Domain.Rules;
using McpStore.Domain.ValueObjects;

namespace McpStore.Domain.Entities;

/// <summary>An Agent Skill: a folder with a SKILL.md and optional scripts/, references/ and assets/.</summary>
public class SkillEntity : EntityBase
{
    /// <summary>Frontmatter <c>name</c>; also the folder name and the <c>skill://</c> authority.</summary>
    public required string Name { get; set; }

    public required string Description { get; set; }

    public string? License { get; set; }

    public List<string> Tags { get; private set; } = [];

    public string TagIndex { get; private set; } = "|";

    public Guid? CategoryId { get; set; }

    public CategoryEntity? Category { get; set; }

    public Guid OwnerId { get; set; }

    public UserEntity? Owner { get; set; }

    public string? RepositoryUrl { get; set; }

    /// <summary>Uploaded icon (<see cref="CatalogIconEntity"/>).</summary>
    public Guid? IconId { get; set; }

    /// <summary>Public entries are listed for everyone once approved; private ones only for the owner, shares and admins.</summary>
    public Visibility Visibility { get; set; } = Visibility.Public;

    public PublicationStatus Status { get; set; } = PublicationStatus.Pending;

    /// <summary>Git folder the skill is synchronised from (Azure DevOps), if any.</summary>
    public SkillSource? Source { get; set; }

    public string? ModerationNote { get; set; }

    public bool IsFeatured { get; set; }

    public int InstallCount { get; set; }

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public ICollection<SkillVersionEntity> Versions { get; } = new List<SkillVersionEntity>();

    public void SetTags(IEnumerable<string>? tags)
    {
        Tags = Naming.CleanTags(tags);
        TagIndex = Naming.TagIndex(Tags);
    }

    public SkillVersionEntity? LatestVersion =>
        Versions.FirstOrDefault(v => v.IsLatest) ?? Versions.OrderByDescending(v => v.CreatedAt).FirstOrDefault();

    public void AddVersion(SkillVersionEntity version)
    {
        ArgumentNullException.ThrowIfNull(version);
        foreach (var existing in Versions)
        {
            existing.IsLatest = false;
        }

        version.IsLatest = true;
        version.SkillId = Id;
        Versions.Add(version);
        UpdatedAt = DateTimeOffset.UtcNow;
    }
}
