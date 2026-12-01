using McpStore.Application.DTOs;
using McpStore.Domain.Entities;

namespace McpStore.Application.Interfaces;

/// <summary>Uploaded icons of servers and skills (managers change them; anyone holding the URL reads them).</summary>
public interface ICatalogIconService
{
    Task<IconDto> SetServerIconAsync(string idOrSlug, byte[] data, CancellationToken cancellationToken = default);

    Task<IconDto> DeleteServerIconAsync(string idOrSlug, CancellationToken cancellationToken = default);

    Task<IconDto> SetSkillIconAsync(string idOrName, byte[] data, CancellationToken cancellationToken = default);

    Task<IconDto> DeleteSkillIconAsync(string idOrName, CancellationToken cancellationToken = default);

    Task<CatalogIconEntity> GetAsync(Guid iconId, CancellationToken cancellationToken = default);
}
