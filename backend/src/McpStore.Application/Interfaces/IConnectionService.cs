using McpStore.Application.DTOs;

namespace McpStore.Application.Interfaces;

/// <summary>How the store connects to a remote MCP server: API key, OAuth client credentials or per-user OAuth.</summary>
public interface IConnectionService
{
    Task<ConnectionDto> GetAsync(string slug, CancellationToken cancellationToken = default);

    Task<ConnectionDto> UpdateAsync(string slug, ConnectionUpdateRequest request, CancellationToken cancellationToken = default);

    /// <summary>Reads what the server advertises; with <paramref name="registerFrom"/> also registers a client (RFC 7591) for that SPA origin and saves the OAuth settings.</summary>
    Task<ConnectionDiscoveryDto> DiscoverAsync(string slug, string? registerFrom, IReadOnlyList<string> allowedOrigins, CancellationToken cancellationToken = default);

    Task<ConnectionTestDto> TestAsync(string slug, CancellationToken cancellationToken = default);

    Task<ConnectionDto> SetUserApiKeyAsync(string slug, UserApiKeyRequest request, CancellationToken cancellationToken = default);

    Task<ConnectionDto> DisconnectAsync(string slug, CancellationToken cancellationToken = default);

    /// <summary>Starts per-user OAuth: the provider redirects back to <c>{origin}/connections/callback</c> (an allowed SPA origin).</summary>
    Task<AuthorizeUrlDto> AuthorizeAsync(string slug, string origin, string? returnPath, CancellationToken cancellationToken = default);

    /// <summary>Redeems the code for the signed-in user who started the flow; returns the SPA path to go back to.</summary>
    Task<string> CompleteAuthorizationAsync(string code, string state, CancellationToken cancellationToken = default);
}
