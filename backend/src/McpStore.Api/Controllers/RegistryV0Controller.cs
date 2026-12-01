using System.Text.Json.Nodes;
using McpStore.Application.Exceptions;
using McpStore.Application.Registry;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;

namespace McpStore.Api.Controllers;

/// <summary>Official MCP Registry REST API (v0) over the approved catalogue.</summary>
[ApiController]
[Route("v0/servers")]
[AllowAnonymous]
[EnableCors(CorsPolicy)]
[Tags("registry-v0")]
public sealed class RegistryV0Controller(IRegistryV0Service registry) : RegistryControllerBase(registry, remoteOnly: false);

/// <summary>
/// VS Code MCP gallery feed (<c>chat.mcp.gallery.serviceUrl</c> = <c>{PublicUrl}/vscode</c>): the registry v0.1 API
/// restricted to servers reachable over HTTP, without stdio packages, so VS Code lists them as "MCP server".
/// </summary>
[ApiController]
[Route("vscode/v0.1/servers")]
[AllowAnonymous]
[EnableCors(CorsPolicy)]
[Tags("registry-v0")]
public sealed class VsCodeGalleryController(IRegistryV0Service registry) : RegistryControllerBase(registry, remoteOnly: true);

public abstract class RegistryControllerBase(IRegistryV0Service registry, bool remoteOnly) : ControllerBase
{
    /// <summary>CORS policy of the public registry feeds: any origin, GET only, without credentials.</summary>
    public const string CorsPolicy = "PublicRegistry";

    /// <summary>Lists servers ordered by name; <c>cursor</c> is the last name of the previous page.</summary>
    [HttpGet]
    public Task<JsonObject> List(string? search, string? cursor, int limit = 30, string? version = "latest", CancellationToken cancellationToken = default) =>
        registry.ListAsync(search, limit, cursor, version, remoteOnly, cancellationToken);

    /// <summary><c>…/servers/{serverName}/versions</c> and <c>…/servers/{serverName}/versions/{version|latest}</c> (names contain '/').</summary>
    [HttpGet("{**rest}")]
    public Task<JsonObject> Get(string rest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rest);
        rest = Uri.UnescapeDataString(rest).TrimEnd('/');
        if (rest.EndsWith("/versions", StringComparison.Ordinal))
        {
            return registry.VersionsAsync(rest[..^"/versions".Length], remoteOnly, cancellationToken);
        }

        var marker = rest.LastIndexOf("/versions/", StringComparison.Ordinal);
        if (marker > 0)
        {
            return registry.VersionAsync(rest[..marker], rest[(marker + "/versions/".Length)..], remoteOnly, cancellationToken);
        }

        throw new NotFoundException("Use …/servers/{serverName}/versions[/{version}]");
    }
}
