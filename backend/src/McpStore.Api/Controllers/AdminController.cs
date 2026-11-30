using McpStore.Api.Authentication;
using McpStore.Application.Common;
using McpStore.Application.DTOs;
using McpStore.Application.Interfaces;
using McpStore.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace McpStore.Api.Controllers;

/// <summary>Moderation and store administration (admin role required).</summary>
[ApiController]
[Route("api/admin")]
[Tags("admin")]
[Authorize(Policy = AuthSchemes.AdminPolicy)]
public sealed class AdminController(IAdminService admin) : ControllerBase
{
    /// <summary>Store counters.</summary>
    [HttpGet("stats")]
    public Task<StatsDto> Stats(CancellationToken cancellationToken) => admin.StatsAsync(cancellationToken);

    /// <summary>Publications in a given status (default <c>pending</c>).</summary>
    [HttpGet("queue")]
    public Task<ModerationQueueDto> Queue(string? status, CancellationToken cancellationToken) =>
        admin.QueueAsync(EnumWire.ParseOptional<PublicationStatus>(status, "status") ?? PublicationStatus.Pending, cancellationToken);

    /// <summary>Approves, rejects, features or verifies a server.</summary>
    [HttpPost("servers/{serverId:guid}/moderate")]
    public Task<ServerSummaryDto> ModerateServer(Guid serverId, ModerationRequest request, CancellationToken cancellationToken) =>
        admin.ModerateServerAsync(serverId, request, cancellationToken);

    /// <summary>Approves, rejects or features a skill.</summary>
    [HttpPost("skills/{skillId:guid}/moderate")]
    public Task<SkillSummaryDto> ModerateSkill(Guid skillId, ModerationRequest request, CancellationToken cancellationToken) =>
        admin.ModerateSkillAsync(skillId, request, cancellationToken);

    /// <summary>Most recent users (200).</summary>
    [HttpGet("users")]
    public Task<IReadOnlyList<UserDto>> Users(CancellationToken cancellationToken) => admin.UsersAsync(cancellationToken);

    /// <summary>Gateway state of a server (environment/header names only, never values).</summary>
    [HttpGet("servers/{serverId:guid}/gateway")]
    public Task<GatewayConfigDto> Gateway(Guid serverId, CancellationToken cancellationToken) =>
        admin.GetGatewayAsync(serverId, cancellationToken);

    /// <summary>Enables/disables the store-hosted Streamable HTTP endpoint and sets its secrets (stdio environment or remote HTTP headers).</summary>
    [HttpPut("servers/{serverId:guid}/gateway")]
    public Task<GatewayConfigDto> ConfigureGateway(Guid serverId, GatewayConfigRequest request, CancellationToken cancellationToken) =>
        admin.ConfigureGatewayAsync(serverId, request, cancellationToken);
}
