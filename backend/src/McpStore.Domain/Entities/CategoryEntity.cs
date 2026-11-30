namespace McpStore.Domain.Entities;

/// <summary>Catalogue category shared by servers and skills.</summary>
public class CategoryEntity : EntityBase
{
    public required string Slug { get; set; }

    public required string Name { get; set; }

    public string? Description { get; set; }

    public string? Icon { get; set; }
}
