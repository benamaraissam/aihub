namespace McpStore.Domain.Entities;

/// <summary>A group of users managed in the store by admins; servers and skills can be shared with it.</summary>
public class TeamEntity : EntityBase
{
    public required string Name { get; set; }

    public required string Slug { get; set; }

    public string? Description { get; set; }

    public ICollection<TeamMemberEntity> Members { get; } = new List<TeamMemberEntity>();
}

/// <summary>Membership of a user in a team.</summary>
public class TeamMemberEntity : EntityBase
{
    public Guid TeamId { get; set; }

    public TeamEntity? Team { get; set; }

    public Guid UserId { get; set; }

    public UserEntity? User { get; set; }
}
