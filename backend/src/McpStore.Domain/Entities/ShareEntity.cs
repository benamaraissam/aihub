using McpStore.Domain.Enums;

namespace McpStore.Domain.Entities;

/// <summary>
/// Grants a user or a team access to one server or skill. Exactly one of <see cref="ServerId"/> /
/// <see cref="SkillId"/> and exactly one of <see cref="UserId"/> / <see cref="TeamId"/> is set.
/// </summary>
public class ShareEntity : EntityBase
{
    public Guid? ServerId { get; set; }

    public ServerEntity? Server { get; set; }

    public Guid? SkillId { get; set; }

    public SkillEntity? Skill { get; set; }

    public Guid? UserId { get; set; }

    public UserEntity? User { get; set; }

    public Guid? TeamId { get; set; }

    public TeamEntity? Team { get; set; }

    public ShareRole Role { get; set; } = ShareRole.Viewer;

    public Guid? CreatedById { get; set; }
}
