using McpStore.Application.Abstractions;
using McpStore.Application.Exceptions;
using McpStore.Domain.Entities;

namespace McpStore.Application.Services;

/// <summary>
/// Opens an MCP session with a remote server exactly as the gateway would: the store's connection credentials
/// (shared, or the given user's own) plus the headers an administrator configured. Never throws for an unreachable
/// server or a missing personal credential: the outcome says why.
/// </summary>
internal sealed class RemoteServerProbe(IRemoteConnector connector, IConnectionCredentials credentials, ISecretProtector secrets)
{
    /// <exception cref="ConflictException">The latest version of <paramref name="server"/> has no remote URL.</exception>
    public async Task<McpProbe> ProbeAsync(ServerEntity server, Guid? userId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (server.LatestVersion is not { IsRemote: true, RemoteUrl: { Length: > 0 } url } version || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            throw new ConflictException("The server has no remote URL");
        }

        IReadOnlyDictionary<string, string> connection;
        try
        {
            connection = await credentials.HeadersAsync(server.Id, userId, cancellationToken);
        }
        catch (ConflictException ex)
        {
            return McpProbe.Failed(ex.Message);
        }

        var headers = new Dictionary<string, string>(secrets.Unprotect(server.GatewaySecretsProtected), StringComparer.OrdinalIgnoreCase);
        foreach (var (name, value) in connection)
        {
            headers[name] = value;
        }

        return await connector.ProbeAsync(uri, version.Transport, headers, cancellationToken);
    }
}
