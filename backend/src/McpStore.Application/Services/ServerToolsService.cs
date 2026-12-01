using McpStore.Application.Abstractions;
using McpStore.Application.Access;
using McpStore.Application.DTOs;
using McpStore.Application.Exceptions;
using McpStore.Application.Interfaces;
using McpStore.Domain.Entities;
using McpStore.Domain.Enums;
using McpStore.Domain.ValueObjects;
using Microsoft.Extensions.Logging;

namespace McpStore.Application.Services;

/// <summary>
/// Reads the tools a server really exposes (<c>tools/list</c>) and saves them in the manifest of its latest version, so
/// the catalogue does not depend on the publisher typing them in. Remote servers are called on their URL with the
/// store's connection credentials; packages are asked through the gateway, once an administrator has enabled it.
/// </summary>
internal sealed partial class ServerToolsService(
    IStoreDbContext db,
    ICurrentUser currentUser,
    IGatewayRuntime gateway,
    RemoteServerProbe remote,
    TimeProvider clock,
    ILogger<ServerToolsService> logger) : IServerToolsService
{
    internal const string RemoteSource = "remote";
    internal const string GatewaySource = "gateway";

    public async Task<ServerToolsDto> DiscoverAsync(string slug, CancellationToken cancellationToken = default)
    {
        var server = await db.FindServerAsync(slug, cancellationToken);
        (await db.AccessAsync(await db.ViewerAsync(currentUser, cancellationToken), server, cancellationToken)).Ensure(AccessLevel.Manager, "Server not found");
        var version = server.LatestVersion ?? throw new ConflictException("The server has no version yet");

        var (tools, source) = await ListAsync(server, version, cancellationToken);
        version.Tools = tools.ToList();
        server.UpdatedAt = clock.GetUtcNow();
        await db.SaveChangesAsync(cancellationToken);
        LogDiscovered(logger, server.Slug, version.Version, version.Tools.Count, source);
        return new ServerToolsDto(version.Version, version.Tools, source);
    }

    private async Task<(IReadOnlyList<ToolDefinition> Tools, string Source)> ListAsync(ServerEntity server, ServerVersionEntity version, CancellationToken ct)
    {
        if (version.IsRemote)
        {
            var probe = await remote.ProbeAsync(server, currentUser.UserId, ct);
            return probe.Ok ? (probe.Tools, RemoteSource) : throw new UpstreamException($"The server did not answer: {probe.Error}");
        }

        if (server.GatewayEnabled)
        {
            var userId = server.Connection?.RequiresUserCredential == true ? currentUser.RequireUserId() : (Guid?)null;
            return (await gateway.ListToolsAsync(server.Slug, userId, ct), GatewaySource);
        }

        throw new ConflictException(
            "The store can read the tools of remote servers and of packages running in its gateway. Ask an administrator to enable the gateway for this server, or declare the tools in a new version.");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Discovered {Count} tools of {Slug} {Version} through the {Source}")]
    private static partial void LogDiscovered(ILogger logger, string slug, string version, int count, string source);
}
