using McpStore.Application.Abstractions;
using McpStore.Application.DTOs;
using McpStore.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace McpStore.Api.Controllers;

/// <summary>The caller's publications and installs.</summary>
[ApiController]
[Route("api/me")]
[Tags("me")]
[Authorize]
public sealed class MeController(ICurrentUser currentUser, IServerService servers, ISkillService skills, IAdminService admin) : ControllerBase
{
    /// <summary>Servers the caller published (any status).</summary>
    [HttpGet("servers")]
    public Task<IReadOnlyList<ServerSummaryDto>> Servers(CancellationToken cancellationToken) => servers.MineAsync(cancellationToken);

    /// <summary>Skills the caller published (any status).</summary>
    [HttpGet("skills")]
    public Task<IReadOnlyList<SkillSummaryDto>> Skills(CancellationToken cancellationToken) => skills.MineAsync(cancellationToken);

    /// <summary>Servers and skills the caller installed.</summary>
    [HttpGet("installs")]
    public Task<MyInstallsDto> Installs(CancellationToken cancellationToken) =>
        admin.InstallsForAsync(currentUser.RequireUserId(), cancellationToken);
}
