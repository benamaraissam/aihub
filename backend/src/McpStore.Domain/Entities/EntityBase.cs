namespace McpStore.Domain.Entities;

/// <summary>Base class for persisted entities.</summary>
public abstract class EntityBase
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
