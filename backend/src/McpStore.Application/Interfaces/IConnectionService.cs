using McpStore.Application.DTOs;

namespace McpStore.Application.Interfaces;

/// <summary>Reads a server's tools from the running server into the manifest of its latest version (owner, managers, admins).</summary>
public interface IServerToolsService
{
    /// <exception cref="Exceptions.ConflictException">A package server whose gateway is not enabled, or no version.</exception>
    /// <exception cref="Exceptions.UpstreamException">The server could not be reached or did not list its tools.</exception>
    Task<ServerToolsDto> DiscoverAsync(string slug, CancellationToken cancellationToken = default);
}

/// <summary>How the store connects to a remote MCP server: open, API key, OAuth service account or Entra On-Behalf-Of.</summary>
public interface IConnectionService
{
    Task<ConnectionDto> GetAsync(string slug, CancellationToken cancellationToken = default);

    Task<ConnectionDto> UpdateAsync(string slug, ConnectionUpdateRequest request, CancellationToken cancellationToken = default);

    /// <summary>Reads what the server advertises (RFC 9728, RFC 8414 / OIDC, <c>WWW-Authenticate</c>) and suggests a mode.</summary>
    Task<ConnectionDiscoveryDto> DiscoverAsync(string slug, CancellationToken cancellationToken = default);

    Task<ConnectionTestDto> TestAsync(string slug, CancellationToken cancellationToken = default);

    Task<ConnectionDto> SetUserApiKeyAsync(string slug, UserApiKeyRequest request, CancellationToken cancellationToken = default);

    Task<ConnectionDto> DisconnectAsync(string slug, CancellationToken cancellationToken = default);
}
