using System.Text.Json.Nodes;
using McpStore.Application.Abstractions;
using McpStore.Application.Marketplace;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace McpStore.Api.Controllers;

/// <summary>Claude Code / VS Code plugin marketplace: git repository, JSON document and plugin archives.</summary>
[ApiController]
[AllowAnonymous]
[Tags("marketplace")]
public sealed class MarketplaceController(IMarketplaceService marketplace) : ControllerBase
{
    private const int MaxGitRequestBytes = 10 * 1024 * 1024;

    /// <summary>Marketplace document with archive sources (<c>/plugin marketplace add {PublicUrl}/marketplace.json</c>).</summary>
    [HttpGet("/marketplace.json")]
    [HttpGet("/.claude-plugin/marketplace.json")]
    [ResponseCache(Duration = 60, Location = ResponseCacheLocation.Any)]
    public Task<JsonObject> Document(CancellationToken cancellationToken) => marketplace.DocumentAsync(cancellationToken);

    /// <summary>Deterministic plugin archive of a server (sha256 advertised in marketplace.json).</summary>
    [HttpGet("/api/plugins/servers/{slug}.zip")]
    public async Task<IActionResult> ServerPlugin(string slug, CancellationToken cancellationToken)
    {
        var file = await marketplace.ServerArchiveAsync(slug, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>Deterministic plugin archive of a skill.</summary>
    [HttpGet("/api/plugins/skills/{name}.zip")]
    public async Task<IActionResult> SkillPlugin(string name, CancellationToken cancellationToken)
    {
        var file = await marketplace.SkillArchiveAsync(name, cancellationToken);
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>Every way to add this store as a plugin marketplace.</summary>
    [HttpGet("/api/marketplace/info")]
    public Task<MarketplaceInfoDto> Info(CancellationToken cancellationToken) => marketplace.InfoAsync(cancellationToken);

    /// <summary>Git smart HTTP (read-only): <c>git clone {PublicUrl}/marketplace.git</c>.</summary>
    [HttpGet("/marketplace.git/{**path}")]
    [HttpPost("/marketplace.git/{**path}")]
    [ApiExplorerSettings(IgnoreApi = true)]
    [RequestSizeLimit(MaxGitRequestBytes)]
    public async Task Git(string? path, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await Request.Body.CopyToAsync(buffer, cancellationToken);
        var response = await marketplace.GitAsync(
            new GitHttpRequest(
                Request.Method,
                path ?? string.Empty,
                Request.QueryString.Value ?? string.Empty,
                Request.ContentType,
                Request.Headers.ContentEncoding.ToString(),
                Request.Headers["Git-Protocol"].ToString(),
                buffer.ToArray()),
            cancellationToken);
        Response.StatusCode = response.StatusCode;
        foreach (var (name, value) in response.Headers)
        {
            Response.Headers[name] = value;
        }

        await Response.Body.WriteAsync(response.Body, cancellationToken);
    }
}
