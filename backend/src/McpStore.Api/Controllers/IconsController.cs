using McpStore.Application.DTOs;
using McpStore.Application.Interfaces;
using McpStore.Domain.Rules;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace McpStore.Api.Controllers;

/// <summary>Icons of servers and skills: PNG, JPEG, WebP or SVG up to 256 KB.</summary>
[ApiController]
[Tags("icons")]
public sealed class IconsController(ICatalogIconService icons) : ControllerBase
{
    private const long MaxRequestBytes = IconRules.MaxBytes + (64 * 1024);

    /// <summary>
    /// Icon bytes. The id is random and changes on every upload, so the URL is only known to callers who could see
    /// the server or skill (catalogue DTOs are access-filtered) and the response is cacheable forever.
    /// </summary>
    [HttpGet("api/icons/{iconId:guid}")]
    [AllowAnonymous]
    public async Task<IActionResult> Get(Guid iconId, CancellationToken cancellationToken)
    {
        var icon = await icons.GetAsync(iconId, cancellationToken);
        Response.Headers[HeaderNames.CacheControl] = "public, max-age=31536000, immutable";
        Response.Headers[HeaderNames.XContentTypeOptions] = "nosniff";
        Response.Headers[HeaderNames.ContentSecurityPolicy] = "default-src 'none'; style-src 'unsafe-inline'; sandbox";
        Response.Headers["Cross-Origin-Resource-Policy"] = "cross-origin";
        return File(icon.Data, icon.ContentType);
    }

    /// <summary>Uploads the server icon (owner, managers, admins).</summary>
    [HttpPut("api/servers/{slug}/icon")]
    [Authorize]
    [RequestSizeLimit(MaxRequestBytes)]
    [Consumes("multipart/form-data")]
    public async Task<IconDto> SetServerIcon(string slug, [FromForm] IconUploadForm form, CancellationToken cancellationToken) =>
        await icons.SetServerIconAsync(slug, await ReadAsync(form, cancellationToken), cancellationToken);

    /// <summary>Removes the uploaded server icon (the icon URL, if any, applies again).</summary>
    [HttpDelete("api/servers/{slug}/icon")]
    [Authorize]
    public Task<IconDto> DeleteServerIcon(string slug, CancellationToken cancellationToken) =>
        icons.DeleteServerIconAsync(slug, cancellationToken);

    /// <summary>Uploads the skill icon (owner, managers, admins).</summary>
    [HttpPut("api/skills/{name}/icon")]
    [Authorize]
    [RequestSizeLimit(MaxRequestBytes)]
    [Consumes("multipart/form-data")]
    public async Task<IconDto> SetSkillIcon(string name, [FromForm] IconUploadForm form, CancellationToken cancellationToken) =>
        await icons.SetSkillIconAsync(name, await ReadAsync(form, cancellationToken), cancellationToken);

    /// <summary>Removes the skill icon.</summary>
    [HttpDelete("api/skills/{name}/icon")]
    [Authorize]
    public Task<IconDto> DeleteSkillIcon(string name, CancellationToken cancellationToken) =>
        icons.DeleteSkillIconAsync(name, cancellationToken);

    private static async Task<byte[]> ReadAsync(IconUploadForm form, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(form);
        using var buffer = new MemoryStream();
        await using var stream = form.File.OpenReadStream();
        await stream.CopyToAsync(buffer, ct);
        return buffer.ToArray();
    }
}

/// <summary>Multipart form of the icon upload endpoints.</summary>
public sealed class IconUploadForm
{
    /// <summary>PNG, JPEG, WebP or SVG image, 256 KB max.</summary>
    public required IFormFile File { get; init; }
}
