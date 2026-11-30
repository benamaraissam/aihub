using McpStore.Domain.Enums;

namespace McpStore.Domain.Entities;

/// <summary>Records that a user added a server or skill to their workspace.</summary>
public class InstallEntity : EntityBase
{
    public Guid UserId { get; set; }

    public InstallTarget TargetType { get; set; }

    public Guid TargetId { get; set; }
}
