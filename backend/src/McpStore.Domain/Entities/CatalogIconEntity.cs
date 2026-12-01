namespace McpStore.Domain.Entities;

/// <summary>
/// Uploaded icon of a server or skill. Each upload gets a new random <see cref="EntityBase.Id"/>, used as a
/// capability URL (<c>/api/icons/{id}</c>) that is only disclosed through access-filtered catalogue DTOs.
/// </summary>
public class CatalogIconEntity : EntityBase
{
    public required string ContentType { get; set; }

    public required byte[] Data { get; set; }
}
