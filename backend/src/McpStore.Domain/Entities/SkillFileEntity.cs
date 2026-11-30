namespace McpStore.Domain.Entities;

/// <summary>A file of a skill version. Binary content is stored base64-encoded.</summary>
public class SkillFileEntity : EntityBase
{
    public Guid VersionId { get; set; }

    public SkillVersionEntity? Version { get; set; }

    /// <summary>Relative POSIX path, e.g. <c>scripts/run.py</c>.</summary>
    public required string Path { get; set; }

    public required string Content { get; set; }

    public int Size { get; set; }

    public bool IsBinary { get; set; }

    public bool Executable { get; set; }

    /// <summary>Raw bytes of the file.</summary>
    public byte[] GetBytes() =>
        IsBinary ? Convert.FromBase64String(Content) : System.Text.Encoding.UTF8.GetBytes(Content);
}
