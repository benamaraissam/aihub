using McpStore.Application.Common;
using McpStore.Application.DTOs;
using McpStore.Application.Interfaces;
using McpStore.Domain.Enums;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace McpStore.Api.Controllers;

/// <summary>Agent Skills registry.</summary>
[ApiController]
[Route("api/skills")]
[Tags("skills")]
public sealed class SkillsController(ISkillService skills) : ControllerBase
{
    /// <summary>Users and teams this skill is shared with (managers, owner, admins).</summary>
    [HttpGet("{name}/shares")]
    [Authorize]
    public Task<IReadOnlyList<ShareDto>> Shares(string name, [FromServices] IShareService shares, CancellationToken cancellationToken) =>
        shares.ListAsync(InstallTarget.Skill, name, cancellationToken);

    /// <summary>Shares the skill with a user or a team (<c>viewer</c> = read-only, <c>manager</c> = edit and share); updates the role if already shared.</summary>
    [HttpPost("{name}/shares")]
    [Authorize]
    public Task<ShareDto> Share(string name, ShareRequest request, [FromServices] IShareService shares, CancellationToken cancellationToken) =>
        shares.UpsertAsync(InstallTarget.Skill, name, request, cancellationToken);

    /// <summary>Revokes a share.</summary>
    [HttpDelete("{name}/shares/{shareId:guid}")]
    [Authorize]
    public async Task<IActionResult> Unshare(string name, Guid shareId, [FromServices] IShareService shares, CancellationToken cancellationToken)
    {
        await shares.RemoveAsync(InstallTarget.Skill, name, shareId, cancellationToken);
        return NoContent();
    }

    /// <summary>Searches approved skills.</summary>
    /// <param name="q">Free text over name, description and tags.</param>
    /// <param name="category">Category slug.</param>
    /// <param name="tag">Tag.</param>
    /// <param name="sort"><c>popular</c>, <c>recent</c> or <c>name</c>.</param>
    /// <param name="page">1-based page.</param>
    /// <param name="pageSize">Page size (1-100).</param>
    /// <param name="cancellationToken">Cancellation.</param>
    [HttpGet]
    [AllowAnonymous]
    public Task<PageDto<SkillSummaryDto>> List(
        string? q,
        string? category,
        string? tag,
        string sort = "popular",
        int page = 1,
        [FromQuery(Name = "page_size")] int pageSize = 24,
        CancellationToken cancellationToken = default) =>
        skills.ListAsync(new SkillQuery(q, category, tag, sort, page, pageSize), cancellationToken);

    /// <summary>Featured approved skills.</summary>
    [HttpGet("featured")]
    [AllowAnonymous]
    public Task<IReadOnlyList<SkillSummaryDto>> Featured(CancellationToken cancellationToken) => skills.FeaturedAsync(cancellationToken);

    /// <summary>Dry-run validation used by the publish wizard; nothing is stored.</summary>
    [HttpPost("validate")]
    [AllowAnonymous]
    public SkillValidationResultDto Validate(SkillPublishRequest request) => skills.Validate(request);

    /// <summary>Publishes a skill (or a new version of one) from JSON files.</summary>
    [HttpPost]
    [Authorize]
    public async Task<ActionResult<SkillDetailDto>> Publish(SkillPublishRequest request, CancellationToken cancellationToken) =>
        StatusCode(StatusCodes.Status201Created, await skills.PublishAsync(request, cancellationToken));

    /// <summary>Publishes a skill (or a new version of one) from a zip of the skill folder.</summary>
    [HttpPost("upload")]
    [Authorize]
    [RequestSizeLimit(20 * 1024 * 1024)]
    [Consumes("multipart/form-data")]
    public async Task<ActionResult<SkillDetailDto>> Upload([FromForm] SkillUploadForm form, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(form);
        await using var stream = form.File.OpenReadStream();
        var metadata = new SkillPublishRequest
        {
            Version = string.IsNullOrWhiteSpace(form.Version) ? "1.0.0" : form.Version.Trim(),
            Changelog = form.Changelog,
            Tags = (form.Tags ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            CategorySlug = form.CategorySlug,
            RepositoryUrl = form.RepositoryUrl,
            Visibility = EnumWire.ParseOptional<Visibility>(form.Visibility, "visibility"),
        };
        return StatusCode(StatusCodes.Status201Created, await skills.PublishZipAsync(stream, metadata, cancellationToken));
    }

    /// <summary>Skill detail by name or id.</summary>
    [HttpGet("{name}")]
    [AllowAnonymous]
    public Task<SkillDetailDto> Get(string name, CancellationToken cancellationToken) => skills.GetAsync(name, cancellationToken);

    /// <summary>Updates skill metadata (owner or admin).</summary>
    [HttpPatch("{name}")]
    [Authorize]
    public Task<SkillDetailDto> Update(string name, SkillUpdateRequest request, CancellationToken cancellationToken) =>
        skills.UpdateAsync(name, request, cancellationToken);

    /// <summary>Deletes a skill (owner or admin).</summary>
    [HttpDelete("{name}")]
    [Authorize]
    public async Task<IActionResult> Delete(string name, CancellationToken cancellationToken)
    {
        await skills.DeleteAsync(name, cancellationToken);
        return NoContent();
    }

    /// <summary>All versions, newest first.</summary>
    [HttpGet("{name}/versions")]
    [AllowAnonymous]
    public Task<IReadOnlyList<SkillVersionDto>> Versions(string name, CancellationToken cancellationToken) =>
        skills.VersionsAsync(name, cancellationToken);

    /// <summary>Raw SKILL.md.</summary>
    [HttpGet("{name}/SKILL.md")]
    [AllowAnonymous]
    [Produces("text/markdown")]
    public async Task<IActionResult> SkillMarkdown(string name, string? version, CancellationToken cancellationToken) =>
        Content(await skills.SkillMarkdownAsync(name, version, cancellationToken), "text/markdown; charset=utf-8");

    /// <summary>One file of a version (binary content is base64).</summary>
    [HttpGet("{name}/files/{**path}")]
    [AllowAnonymous]
    public Task<SkillFileContentDto> File(string name, string path, string? version, CancellationToken cancellationToken) =>
        skills.FileAsync(name, path, version, cancellationToken);

    /// <summary>Zip of the skill folder (<c>{name}/SKILL.md</c>…).</summary>
    [HttpGet("{name}/download")]
    [AllowAnonymous]
    public async Task<IActionResult> Download(string name, string? version, CancellationToken cancellationToken)
    {
        var zip = await skills.DownloadAsync(name, version, cancellationToken);
        return File(zip.Content, zip.ContentType, zip.FileName);
    }

    /// <summary>Adds the skill to the caller's installs.</summary>
    [HttpPost("{name}/install")]
    [Authorize]
    public async Task<ActionResult<InstallResultDto>> Install(string name, CancellationToken cancellationToken) =>
        StatusCode(StatusCodes.Status201Created, await skills.InstallAsync(name, true, cancellationToken));

    /// <summary>Removes the skill from the caller's installs.</summary>
    [HttpDelete("{name}/install")]
    [Authorize]
    public Task<InstallResultDto> Uninstall(string name, CancellationToken cancellationToken) =>
        skills.InstallAsync(name, false, cancellationToken);
}

/// <summary>Multipart form of <c>POST /api/skills/upload</c>.</summary>
public sealed class SkillUploadForm
{
    /// <summary>Zip archive of the skill folder.</summary>
    public required IFormFile File { get; init; }

    /// <summary>Version (default 1.0.0).</summary>
    public string? Version { get; init; }

    /// <summary>Changelog.</summary>
    public string? Changelog { get; init; }

    /// <summary>Comma separated tags.</summary>
    public string? Tags { get; init; }

    /// <summary>Category slug.</summary>
    [FromForm(Name = "category_slug")]
    public string? CategorySlug { get; init; }

    /// <summary>Repository URL.</summary>
    [FromForm(Name = "repository_url")]
    public string? RepositoryUrl { get; init; }

    /// <summary><c>public</c> (default) or <c>private</c>, for a new skill.</summary>
    public string? Visibility { get; init; }
}
