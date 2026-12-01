using McpStore.Application.Abstractions;
using McpStore.Application.DTOs;

namespace McpStore.Application.Interfaces;

/// <summary>Azure DevOps connection of the signed-in user, repository browsing and skill import / synchronisation.</summary>
public interface IDevOpsService
{
    Task<DevOpsStatusDto> StatusAsync(CancellationToken cancellationToken = default);

    /// <summary>Microsoft Entra consent URL; the API callback sends the browser back to <c>{origin}{returnPath}</c>.</summary>
    Task<AuthorizeUrlDto> AuthorizeAsync(string origin, string? returnPath, CancellationToken cancellationToken = default);

    /// <summary>Redeems the code for the user who started the flow (from the protected state); returns the SPA URL to go back to.</summary>
    Task<string> CompleteAuthorizationAsync(string? code, string state, string? error, CancellationToken cancellationToken = default);

    Task<DevOpsStatusDto> SavePatAsync(DevOpsPatRequest request, CancellationToken cancellationToken = default);

    Task DisconnectAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> OrganizationsAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DevOpsProject>> ProjectsAsync(string organization, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<DevOpsRepository>> RepositoriesAsync(string organization, string project, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<string>> BranchesAsync(string organization, string project, string repositoryId, CancellationToken cancellationToken = default);

    /// <summary>Folders of the branch that contain a SKILL.md.</summary>
    Task<IReadOnlyList<DevOpsSkillCandidateDto>> ScanAsync(string organization, string project, string repositoryId, string branch, CancellationToken cancellationToken = default);

    Task<SkillDetailDto> ImportAsync(DevOpsImportRequest request, CancellationToken cancellationToken = default);

    Task<SkillSyncResultDto> SyncAsync(string skillName, CancellationToken cancellationToken = default);

    Task<SkillDetailDto> UpdateSourceAsync(string skillName, SkillSourceUpdateRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Unattended synchronisation (background worker, service hooks).</summary>
public interface IDevOpsSync
{
    /// <summary>Checks every auto-updated skill (optionally only those of one repository); returns how many got a new version.</summary>
    Task<int> SyncAutoUpdatedAsync(string? repositoryId, CancellationToken cancellationToken = default);
}
