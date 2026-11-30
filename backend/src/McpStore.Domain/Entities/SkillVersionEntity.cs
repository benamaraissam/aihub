using System.Text.Json.Nodes;

namespace McpStore.Domain.Entities;

/// <summary>An immutable version of a skill with its files.</summary>
public class SkillVersionEntity : EntityBase
{
    public Guid SkillId { get; set; }

    public SkillEntity? Skill { get; set; }

    public required string Version { get; set; }

    public bool IsLatest { get; set; } = true;

    public string? Changelog { get; set; }

    /// <summary>Parsed YAML frontmatter, kept verbatim for the skills extension.</summary>
    public JsonObject Frontmatter { get; set; } = [];

    public List<string> AllowedTools { get; set; } = [];

    public string? Compatibility { get; set; }

    /// <summary>SKILL.md body without the frontmatter.</summary>
    public string BodyMarkdown { get; set; } = string.Empty;

    public int TotalBytes { get; set; }

    public ICollection<SkillFileEntity> Files { get; } = new List<SkillFileEntity>();
}
