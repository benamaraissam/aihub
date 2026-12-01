using McpStore.Api.Authentication;
using McpStore.Application.DTOs;
using McpStore.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace McpStore.Api.Controllers;

/// <summary>Store-managed teams: everyone signed in can list them (to share with them); admins manage them.</summary>
[ApiController]
[Route("api/teams")]
[Tags("teams")]
[Authorize]
public sealed class TeamsController(ITeamService teams) : ControllerBase
{
    [HttpGet]
    public Task<IReadOnlyList<TeamDto>> List(CancellationToken cancellationToken) => teams.ListAsync(cancellationToken);

    [HttpGet("{id:guid}")]
    public Task<TeamDetailDto> Get(Guid id, CancellationToken cancellationToken) => teams.GetAsync(id, cancellationToken);

    [HttpPost]
    [Authorize(Policy = AuthSchemes.AdminPolicy)]
    public async Task<ActionResult<TeamDetailDto>> Create(TeamRequest request, CancellationToken cancellationToken) =>
        StatusCode(StatusCodes.Status201Created, await teams.CreateAsync(request, cancellationToken));

    [HttpPut("{id:guid}")]
    [Authorize(Policy = AuthSchemes.AdminPolicy)]
    public Task<TeamDetailDto> Update(Guid id, TeamRequest request, CancellationToken cancellationToken) =>
        teams.UpdateAsync(id, request, cancellationToken);

    [HttpDelete("{id:guid}")]
    [Authorize(Policy = AuthSchemes.AdminPolicy)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        await teams.DeleteAsync(id, cancellationToken);
        return NoContent();
    }

    [HttpPost("{id:guid}/members")]
    [Authorize(Policy = AuthSchemes.AdminPolicy)]
    public Task<TeamDetailDto> AddMember(Guid id, TeamMemberRequest request, CancellationToken cancellationToken) =>
        teams.AddMemberAsync(id, request?.UserId ?? Guid.Empty, cancellationToken);

    [HttpDelete("{id:guid}/members/{userId:guid}")]
    [Authorize(Policy = AuthSchemes.AdminPolicy)]
    public Task<TeamDetailDto> RemoveMember(Guid id, Guid userId, CancellationToken cancellationToken) =>
        teams.RemoveMemberAsync(id, userId, cancellationToken);
}

/// <summary>User directory, to pick share recipients and team members.</summary>
[ApiController]
[Route("api/users")]
[Tags("teams")]
[Authorize]
public sealed class UsersController(ITeamService teams) : ControllerBase
{
    /// <summary>Users matching a name, username or email (max 20).</summary>
    [HttpGet]
    public Task<IReadOnlyList<UserDto>> Search(string? q, CancellationToken cancellationToken) => teams.SearchUsersAsync(q, cancellationToken);
}
