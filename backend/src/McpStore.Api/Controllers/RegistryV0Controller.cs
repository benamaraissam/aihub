using System.Text.Json.Nodes;
using McpStore.Application.Exceptions;
using McpStore.Application.Registry;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace McpStore.Api.Controllers;

/// <summary>Official MCP Registry REST API (v0) over the approved catalogue.</summary>
[ApiController]
[Route("v0/servers")]
[AllowAnonymous]
[Tags("registry-v0")]
public sealed class RegistryV0Controller(IRegistryV0Service registry) : ControllerBase
{
    /// <summary>Lists servers ordered by name; <c>cursor</c> is the last name of the previous page.</summary>
    [HttpGet]
    public Task<JsonObject> List(string? search, string? cursor, int limit = 30, string? version = "latest", CancellationToken cancellationToken = default) =>
        registry.ListAsync(search, limit, cursor, version, cancellationToken);

    /// <summary><c>/v0/servers/{serverName}/versions</c> and <c>/v0/servers/{serverName}/versions/{version|latest}</c> (names contain '/').</summary>
    [HttpGet("{**rest}")]
    public Task<JsonObject> Get(string rest, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rest);
        rest = Uri.UnescapeDataString(rest).TrimEnd('/');
        if (rest.EndsWith("/versions", StringComparison.Ordinal))
        {
            return registry.VersionsAsync(rest[..^"/versions".Length], cancellationToken);
        }

        var marker = rest.LastIndexOf("/versions/", StringComparison.Ordinal);
        if (marker > 0)
        {
            return registry.VersionAsync(rest[..marker], rest[(marker + "/versions/".Length)..], cancellationToken);
        }

        throw new NotFoundException("Use /v0/servers/{serverName}/versions[/{version}]");
    }
}
