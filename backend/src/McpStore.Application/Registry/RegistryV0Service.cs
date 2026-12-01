using System.Globalization;
using System.Text.Json.Nodes;
using McpStore.Application.Abstractions;
using McpStore.Application.Access;
using McpStore.Application.Exceptions;
using McpStore.Application.Options;
using McpStore.Domain.Entities;
using McpStore.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace McpStore.Application.Registry;

/// <summary>
/// Official MCP Registry REST API (v0 / v0.1) compatibility: lets registry clients (VS Code's MCP gallery via
/// <c>chat.mcp.gallery.serviceUrl</c>, registry CLIs, sub-registries) browse the approved catalogue.
/// With <c>remoteOnly</c> (the VS Code gallery feed) only servers reachable over HTTP are listed and stdio
/// <c>packages</c> are dropped, so clients never install or run packages locally.
/// </summary>
public interface IRegistryV0Service
{
    Task<JsonObject> ListAsync(string? search, int limit, string? cursor, string? version, bool remoteOnly = false, CancellationToken cancellationToken = default);

    Task<JsonObject> VersionsAsync(string serverName, bool remoteOnly = false, CancellationToken cancellationToken = default);

    Task<JsonObject> VersionAsync(string serverName, string version, bool remoteOnly = false, CancellationToken cancellationToken = default);
}

internal sealed class RegistryV0Service(IStoreDbContext db, ICurrentUser currentUser, IOptions<StoreOptions> storeOptions) : IRegistryV0Service
{
    public const string OfficialMeta = "io.modelcontextprotocol.registry/official";

    public async Task<JsonObject> ListAsync(string? search, int limit, string? cursor, string? version, bool remoteOnly = false, CancellationToken cancellationToken = default)
    {
        limit = Math.Clamp(limit, 1, 100);
        var viewer = await db.ViewerAsync(currentUser, cancellationToken);
        var q = db.Servers.AsNoTracking().Include(s => s.Versions).VisibleTo(db, viewer);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var like = $"%{search.Trim().ToLowerInvariant()}%";
            q = q.Where(s => EF.Functions.Like(s.Name.ToLower(), like) || EF.Functions.Like(s.Title.ToLower(), like) || EF.Functions.Like(s.Summary.ToLower(), like));
        }

        if (!string.IsNullOrEmpty(cursor))
        {
            q = q.Where(s => string.Compare(s.Name, cursor) > 0);
        }

        var rows = await q.OrderBy(s => s.Name).Take(limit + 1).ToListAsync(cancellationToken);
        var page = rows.Take(limit).ToList();
        var entries = new JsonArray();
        foreach (var server in page.Where(s => s.Versions.Count > 0))
        {
            IReadOnlyList<ServerVersionEntity> versions = string.IsNullOrEmpty(version) || version == "latest"
                ? [server.LatestVersion!]
                : server.Versions.OrderByDescending(v => v.CreatedAt).ToList();
            foreach (var v in versions)
            {
                if (Entry(server, v, remoteOnly) is { } entry)
                {
                    entries.Add(entry);
                }
            }
        }

        var metadata = new JsonObject { ["count"] = entries.Count };
        if (rows.Count > limit)
        {
            metadata["nextCursor"] = page[^1].Name;
        }

        return new JsonObject { ["servers"] = entries, ["metadata"] = metadata };
    }

    public async Task<JsonObject> VersionsAsync(string serverName, bool remoteOnly = false, CancellationToken cancellationToken = default)
    {
        var server = await ByNameAsync(serverName, cancellationToken);
        var entries = new JsonArray(server.Versions.OrderByDescending(v => v.CreatedAt)
            .Select(v => Entry(server, v, remoteOnly)).OfType<JsonObject>().Select(e => (JsonNode)e).ToArray());
        return new JsonObject { ["servers"] = entries, ["metadata"] = new JsonObject { ["count"] = entries.Count } };
    }

    public async Task<JsonObject> VersionAsync(string serverName, string version, bool remoteOnly = false, CancellationToken cancellationToken = default)
    {
        var server = await ByNameAsync(serverName, cancellationToken);
        var v = (version == "latest" ? server.LatestVersion : server.Versions.FirstOrDefault(x => x.Version == version))
            ?? throw new NotFoundException("Version not found");
        return Entry(server, v, remoteOnly) ?? throw new NotFoundException("This version has no remote endpoint");
    }

    private async Task<ServerEntity> ByNameAsync(string name, CancellationToken ct)
    {
        var viewer = await db.ViewerAsync(currentUser, ct);
        var server = await db.Servers.AsNoTracking().Include(s => s.Versions).VisibleTo(db, viewer)
            .FirstOrDefaultAsync(s => s.Name == name, ct);
        return server is { Versions.Count: > 0 } ? server : throw new NotFoundException("Server not found");
    }

    private JsonObject? Entry(ServerEntity server, ServerVersionEntity version, bool remoteOnly)
    {
        var doc = RegistryExport.ServerJson(server, version, storeOptions.Value);
        if (remoteOnly)
        {
            doc.Remove("packages");
            if (doc["remotes"] is not JsonArray { Count: > 0 })
            {
                return null;
            }
        }

        return Entry(server, version, doc);
    }

    private static JsonObject Entry(ServerEntity server, ServerVersionEntity version, JsonObject doc) => new()
    {
        ["server"] = doc,
        ["_meta"] = new JsonObject
        {
            [OfficialMeta] = new JsonObject
            {
                ["status"] = server.Status == PublicationStatus.Approved ? "active" : "deprecated",
                ["publishedAt"] = version.CreatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                ["updatedAt"] = server.UpdatedAt.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                ["isLatest"] = version.IsLatest,
            },
        },
    };
}
