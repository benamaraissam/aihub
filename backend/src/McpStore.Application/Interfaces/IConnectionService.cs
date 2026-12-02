using McpStore.Application.DTOs;
using McpStore.Application.OAuth;
using McpStore.Domain.Entities;

namespace McpStore.Application.Interfaces;

/// <summary>Reads a server's tools from the running server into the manifest of its latest version (owner, managers, admins).</summary>
public interface IServerToolsService
{
    /// <exception cref="Exceptions.ConflictException">A package server whose gateway is not enabled, or no version.</exception>
    /// <exception cref="Exceptions.UpstreamException">The server could not be reached or did not list its tools.</exception>
    Task<ServerToolsDto> DiscoverAsync(string slug, CancellationToken cancellationToken = default);
}

/// <summary>How the store connects to a remote MCP server: open, API key, OAuth service account or acting as each user.</summary>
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

/// <summary>
/// One-time authorization of each user at a server's own authorization server (act as each user, method
/// <c>authorization</c>): chained into the store sign-in of MCP clients, or started from the web app.
/// </summary>
public interface IUserConnectionFlow
{
    /// <summary>
    /// After a store sign-in for <paramref name="resource"/>: the server's authorization URL when the user still has to
    /// connect their account to that gateway server, else <c>null</c>.
    /// </summary>
    Task<Uri?> ChainAsync(UserEntity user, string resource, string browserBindingHash, Uri clientRedirect, CancellationToken cancellationToken);

    /// <summary>
    /// The user still has to connect their account to the gateway server of <paramref name="resource"/>: the store then
    /// refuses to refresh that resource's tokens, so the client signs in again and the authorization is chained.
    /// </summary>
    Task<bool> NeedsConnectionAsync(UserEntity user, string resource, CancellationToken cancellationToken);

    /// <summary>The server's redirect to <c>/oauth/upstream/callback</c>: where to send the browser next.</summary>
    Task<Uri> CallbackAsync(UpstreamCallback callback, string? browserBinding, CancellationToken cancellationToken);

    /// <summary>"Connect my account" from the web app: the server's authorization URL.</summary>
    Task<AuthorizeUrlDto> StartAsync(string slug, ConnectAccountRequest request, CancellationToken cancellationToken);

    /// <summary>The web app's callback page relays the code; only the user who started may complete.</summary>
    Task<ConnectAccountResult> CompleteAsync(ConnectAccountCallbackRequest request, CancellationToken cancellationToken);
}
