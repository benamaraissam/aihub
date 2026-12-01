using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using McpStore.Application.Abstractions;
using McpStore.Application.DTOs;
using McpStore.Application.Exceptions;
using McpStore.Application.Interfaces;
using McpStore.Application.Options;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace McpStore.Api.Controllers;

/// <summary>Azure DevOps: the caller's connection (Entra OAuth or PAT), repository browsing and skill import / sync.</summary>
[ApiController]
[Authorize]
[Tags("azure-devops")]
public sealed class DevOpsController(IDevOpsService devOps, IConfiguration configuration, IOptions<StoreOptions> store) : ControllerBase
{
    [HttpGet("api/devops/status")]
    public Task<DevOpsStatusDto> Status(CancellationToken cancellationToken) => devOps.StatusAsync(cancellationToken);

    /// <summary>Microsoft Entra consent URL for Azure DevOps.</summary>
    [HttpGet("api/devops/authorize")]
    public Task<AuthorizeUrlDto> Authorize([FromQuery] string? origin, [FromQuery(Name = "return_path")] string? returnPath, CancellationToken cancellationToken)
    {
        var origins = (configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? []).Prepend(store.Value.FrontendBase).Select(o => o.TrimEnd('/'));
        var allowed = origins.FirstOrDefault(o => string.Equals(o, (origin ?? store.Value.FrontendBase).TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
            ?? throw new ValidationException("Unknown web origin", new Dictionary<string, string[]> { ["origin"] = ["Not an allowed web origin"] });
        return devOps.AuthorizeAsync(allowed, returnPath, cancellationToken);
    }

    /// <summary>Entra redirect URI (register it as a Web platform redirect URI): redeems the code and returns to the SPA.</summary>
    [HttpGet("api/devops/oauth/callback")]
    [AllowAnonymous]
    public async Task<IActionResult> Callback([FromQuery] string? code, [FromQuery] string? state, [FromQuery] string? error, [FromQuery(Name = "error_description")] string? errorDescription, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(state))
        {
            throw new ValidationException("Missing state", new Dictionary<string, string[]> { ["state"] = ["Required"] });
        }

        var target = await devOps.CompleteAuthorizationAsync(code, state, error is null ? null : errorDescription ?? error, cancellationToken);
        return Redirect(target);
    }

    /// <summary>Connects with a personal access token (Code: Read) for one organization.</summary>
    [HttpPut("api/devops/pat")]
    public Task<DevOpsStatusDto> Pat(DevOpsPatRequest request, CancellationToken cancellationToken) => devOps.SavePatAsync(request, cancellationToken);

    [HttpDelete("api/devops/connection")]
    public async Task<IActionResult> Disconnect(CancellationToken cancellationToken)
    {
        await devOps.DisconnectAsync(cancellationToken);
        return NoContent();
    }

    [HttpGet("api/devops/organizations")]
    public Task<IReadOnlyList<string>> Organizations(CancellationToken cancellationToken) => devOps.OrganizationsAsync(cancellationToken);

    [HttpGet("api/devops/organizations/{organization}/projects")]
    public Task<IReadOnlyList<DevOpsProject>> Projects(string organization, CancellationToken cancellationToken) => devOps.ProjectsAsync(organization, cancellationToken);

    [HttpGet("api/devops/organizations/{organization}/projects/{project}/repositories")]
    public Task<IReadOnlyList<DevOpsRepository>> Repositories(string organization, string project, CancellationToken cancellationToken) =>
        devOps.RepositoriesAsync(organization, project, cancellationToken);

    [HttpGet("api/devops/organizations/{organization}/projects/{project}/repositories/{repositoryId}/branches")]
    public Task<IReadOnlyList<string>> Branches(string organization, string project, string repositoryId, CancellationToken cancellationToken) =>
        devOps.BranchesAsync(organization, project, repositoryId, cancellationToken);

    /// <summary>Folders of a branch that contain a SKILL.md.</summary>
    [HttpGet("api/devops/organizations/{organization}/projects/{project}/repositories/{repositoryId}/skills")]
    public Task<IReadOnlyList<DevOpsSkillCandidateDto>> Scan(string organization, string project, string repositoryId, [FromQuery] string branch, CancellationToken cancellationToken) =>
        devOps.ScanAsync(organization, project, repositoryId, branch, cancellationToken);

    /// <summary>Publishes a skill from a repository folder (new skill, or a new version of one you manage).</summary>
    [HttpPost("api/devops/import")]
    public async Task<IActionResult> Import(DevOpsImportRequest request, CancellationToken cancellationToken)
    {
        var skill = await devOps.ImportAsync(request, cancellationToken);
        return Created($"/api/skills/{skill.Name}", skill);
    }

    /// <summary>Checks the repository now and publishes a new version if the folder changed.</summary>
    [HttpPost("api/skills/{name}/sync")]
    public Task<SkillSyncResultDto> Sync(string name, CancellationToken cancellationToken) => devOps.SyncAsync(name, cancellationToken);

    [HttpPut("api/skills/{name}/source")]
    public Task<SkillDetailDto> UpdateSource(string name, SkillSourceUpdateRequest request, CancellationToken cancellationToken) =>
        devOps.UpdateSourceAsync(name, request, cancellationToken);

    /// <summary>
    /// Azure DevOps service hook (Code pushed, JSON) at <c>/api/devops/hooks/{AzureDevOps:WebhookSecret}</c>: synchronises
    /// the auto-updated skills of the pushed repository right away.
    /// </summary>
    [HttpPost("api/devops/hooks/{secret}")]
    [AllowAnonymous]
    public async Task<IActionResult> Hook(string secret, [FromBody] JsonElement payload, [FromServices] IDevOpsSync sync, [FromServices] IOptions<AzureDevOpsOptions> options, CancellationToken cancellationToken)
    {
        var expected = options.Value.WebhookSecret;
        if (string.IsNullOrEmpty(expected) || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes(expected)))
        {
            return NotFound();
        }

        var repositoryId = payload.TryGetProperty("resource", out var resource) && resource.TryGetProperty("repository", out var repo) && repo.TryGetProperty("id", out var id)
            ? id.GetString()
            : null;
        if (string.IsNullOrEmpty(repositoryId))
        {
            return Accepted(new { updated = 0 });
        }

        return Ok(new { updated = await sync.SyncAutoUpdatedAsync(repositoryId, cancellationToken) });
    }
}
