using McpStore.Application.DTOs;
using McpStore.Domain.Enums;

namespace McpStore.Application.Interfaces;

/// <summary>Who a server or skill is shared with (managers, owners and admins only).</summary>
public interface IShareService
{
    Task<IReadOnlyList<ShareDto>> ListAsync(InstallTarget kind, string idOrName, CancellationToken cancellationToken = default);

    Task<ShareDto> UpsertAsync(InstallTarget kind, string idOrName, ShareRequest request, CancellationToken cancellationToken = default);

    Task RemoveAsync(InstallTarget kind, string idOrName, Guid shareId, CancellationToken cancellationToken = default);
}

/// <summary>Store-managed teams (admins edit, everyone signed in can pick them when sharing) and the user directory.</summary>
public interface ITeamService
{
    Task<IReadOnlyList<TeamDto>> ListAsync(CancellationToken cancellationToken = default);

    Task<TeamDetailDto> GetAsync(Guid id, CancellationToken cancellationToken = default);

    Task<TeamDetailDto> CreateAsync(TeamRequest request, CancellationToken cancellationToken = default);

    Task<TeamDetailDto> UpdateAsync(Guid id, TeamRequest request, CancellationToken cancellationToken = default);

    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    Task<TeamDetailDto> AddMemberAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);

    Task<TeamDetailDto> RemoveMemberAsync(Guid id, Guid userId, CancellationToken cancellationToken = default);

    /// <summary>Users matching a name, username or email (max 20), to pick share recipients and team members.</summary>
    Task<IReadOnlyList<UserDto>> SearchUsersAsync(string? query, CancellationToken cancellationToken = default);
}
