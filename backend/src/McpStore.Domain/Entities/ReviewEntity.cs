namespace McpStore.Domain.Entities;

/// <summary>One user's rating of a server (a user reviews a server at most once).</summary>
public class ReviewEntity : EntityBase
{
    public Guid ServerId { get; set; }

    public ServerEntity? Server { get; set; }

    public Guid UserId { get; set; }

    public UserEntity? User { get; set; }

    public int Rating { get; set; }

    public string? Title { get; set; }

    public string? Body { get; set; }
}
