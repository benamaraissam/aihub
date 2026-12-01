using System.Text.Json.Nodes;
using McpStore.Application.Common;
using McpStore.Application.DTOs;
using McpStore.Application.Interfaces;
using McpStore.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace McpStore.Api.Controllers;

/// <summary>MCP server registry.</summary>
[ApiController]
[Route("api/servers")]
[Tags("servers")]
public sealed class ServersController(IServerService servers) : ControllerBase
{
    /// <summary>Users and teams this server is shared with (managers, owner, admins).</summary>
    [HttpGet("{slug}/shares")]
    [Authorize]
    public Task<IReadOnlyList<ShareDto>> Shares(string slug, [FromServices] IShareService shares, CancellationToken cancellationToken) =>
        shares.ListAsync(InstallTarget.Server, slug, cancellationToken);

    /// <summary>Shares the server with a user or a team (<c>viewer</c> = read-only, <c>manager</c> = edit and share); updates the role if already shared.</summary>
    [HttpPost("{slug}/shares")]
    [Authorize]
    public Task<ShareDto> Share(string slug, ShareRequest request, [FromServices] IShareService shares, CancellationToken cancellationToken) =>
        shares.UpsertAsync(InstallTarget.Server, slug, request, cancellationToken);

    /// <summary>Revokes a share.</summary>
    [HttpDelete("{slug}/shares/{shareId:guid}")]
    [Authorize]
    public async Task<IActionResult> Unshare(string slug, Guid shareId, [FromServices] IShareService shares, CancellationToken cancellationToken)
    {
        await shares.RemoveAsync(InstallTarget.Server, slug, shareId, cancellationToken);
        return NoContent();
    }

    /// <summary>
    /// Reads the tools the server exposes now (<c>tools/list</c>) and saves them in its latest version's manifest
    /// (owner, managers, admins). Remote servers are called with the store's connection credentials; packages through
    /// the gateway.
    /// </summary>
    [HttpPost("{slug}/tools/discover")]
    [Authorize]
    public Task<ServerToolsDto> DiscoverTools(string slug, [FromServices] IServerToolsService tools, CancellationToken cancellationToken) =>
        tools.DiscoverAsync(slug, cancellationToken);

    /// <summary>Searches approved servers.</summary>
    /// <param name="q">Free text over title, summary, name and tags.</param>
    /// <param name="category">Category slug.</param>
    /// <param name="tag">Tag.</param>
    /// <param name="auth"><c>none</c>, <c>oauth2</c> or <c>api_key</c>.</param>
    /// <param name="transport"><c>stdio</c>, <c>streamable-http</c> or <c>sse</c> (latest version).</param>
    /// <param name="sort"><c>popular</c>, <c>recent</c>, <c>rating</c> or <c>name</c>.</param>
    /// <param name="page">1-based page.</param>
    /// <param name="pageSize">Page size (1-100).</param>
    /// <param name="gateway"><c>true</c>: only servers behind the store gateway (<c>/gateway/&lt;slug&gt;/mcp</c>).</param>
    /// <param name="cancellationToken">Cancellation.</param>
    [HttpGet]
    [AllowAnonymous]
    public Task<PageDto<ServerSummaryDto>> List(
        string? q,
        string? category,
        string? tag,
        string? auth,
        string? transport,
        string sort = "popular",
        int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 24,
        bool? gateway = null,
        CancellationToken cancellationToken = default) =>
        servers.ListAsync(new ServerQuery(q, category, tag, auth, transport, sort, page, pageSize, gateway), cancellationToken);

    /// <summary>Featured approved servers.</summary>
    [HttpGet("featured")]
    [AllowAnonymous]
    public Task<IReadOnlyList<ServerSummaryDto>> Featured(CancellationToken cancellationToken) => servers.FeaturedAsync(cancellationToken);

    /// <summary>Publishes a server (pending moderation unless the caller is an admin).</summary>
    [HttpPost]
    [Authorize]
    public async Task<ActionResult<ServerDetailDto>> Create(ServerCreateRequest request, CancellationToken cancellationToken)
    {
        var created = await servers.CreateAsync(request, cancellationToken);
        return CreatedAtAction(nameof(Get), new { slug = created.Slug }, created);
    }

    /// <summary>Server detail by slug, reverse-DNS name or id.</summary>
    [HttpGet("{**slug}", Order = 100)]
    [AllowAnonymous]
    public Task<ServerDetailDto> Get(string slug, CancellationToken cancellationToken) => servers.GetAsync(slug, cancellationToken);

    /// <summary>Updates server metadata (owner or admin).</summary>
    [HttpPatch("{slug}")]
    [Authorize]
    public Task<ServerDetailDto> Update(string slug, ServerUpdateRequest request, CancellationToken cancellationToken) =>
        servers.UpdateAsync(slug, request, cancellationToken);

    /// <summary>Deletes a server (owner or admin).</summary>
    [HttpDelete("{slug}")]
    [Authorize]
    public async Task<IActionResult> Delete(string slug, CancellationToken cancellationToken)
    {
        await servers.DeleteAsync(slug, cancellationToken);
        return NoContent();
    }

    /// <summary>Publishes a new version, which becomes the latest.</summary>
    [HttpPost("{slug}/versions")]
    [Authorize]
    public async Task<ActionResult<ServerVersionDto>> AddVersion(string slug, ServerVersionRequest request, CancellationToken cancellationToken) =>
        StatusCode(StatusCodes.Status201Created, await servers.AddVersionAsync(slug, request, cancellationToken));

    /// <summary>Official MCP Registry <c>server.json</c>.</summary>
    [HttpGet("{slug}/server.json")]
    [AllowAnonymous]
    public Task<JsonObject> ServerJson(string slug, string? version, CancellationToken cancellationToken) =>
        servers.ServerJsonAsync(slug, version, cancellationToken);

    /// <summary>Ready-to-paste client configurations (remote-first).</summary>
    [HttpGet("{slug}/configs")]
    [AllowAnonymous]
    public Task<JsonObject> Configs(string slug, string? version, CancellationToken cancellationToken) =>
        servers.ConfigsAsync(slug, version, cancellationToken);

    /// <summary>Skills bundled with the latest version.</summary>
    [HttpGet("{slug}/skills")]
    [AllowAnonymous]
    public Task<IReadOnlyList<SkillSummaryDto>> Skills(string slug, CancellationToken cancellationToken) =>
        servers.BundledSkillsAsync(slug, cancellationToken);

    /// <summary>
    /// Replaces the skills bundled with the latest version, without publishing a new version (owner, managers, admins).
    /// They are served on the server's gateway URL.
    /// </summary>
    [HttpPut("{slug}/skills")]
    [Authorize]
    public Task<IReadOnlyList<SkillSummaryDto>> SetSkills(string slug, BundledSkillsRequest request, CancellationToken cancellationToken) =>
        servers.SetBundledSkillsAsync(slug, request, cancellationToken);

    /// <summary>Adds the server to the caller's installs.</summary>
    [HttpPost("{slug}/install")]
    [Authorize]
    public async Task<ActionResult<InstallResultDto>> Install(string slug, CancellationToken cancellationToken) =>
        StatusCode(StatusCodes.Status201Created, await servers.InstallAsync(slug, true, cancellationToken));

    /// <summary>Removes the server from the caller's installs.</summary>
    [HttpDelete("{slug}/install")]
    [Authorize]
    public Task<InstallResultDto> Uninstall(string slug, CancellationToken cancellationToken) =>
        servers.InstallAsync(slug, false, cancellationToken);

    /// <summary>Reviews, newest first.</summary>
    [HttpGet("{slug}/reviews")]
    [AllowAnonymous]
    public Task<IReadOnlyList<ReviewDto>> Reviews(string slug, CancellationToken cancellationToken) =>
        servers.ReviewsAsync(slug, cancellationToken);

    /// <summary>Creates or replaces the caller's review.</summary>
    [HttpPost("{slug}/reviews")]
    [Authorize]
    public async Task<ActionResult<ReviewDto>> Review(string slug, ReviewRequest request, CancellationToken cancellationToken) =>
        StatusCode(StatusCodes.Status201Created, await servers.UpsertReviewAsync(slug, request, cancellationToken));
}
