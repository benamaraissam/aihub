using McpStore.Application.DTOs;
using McpStore.Application.Interfaces;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace McpStore.Api.Controllers;

/// <summary>
/// How the store authenticates to a remote MCP server (open, API key, OAuth service account, Entra On-Behalf-Of) and
/// each user's own API key. Owners and managers configure; anyone who can see the server adds their key when needed.
/// </summary>
[ApiController]
[Authorize]
[Tags("connections")]
public sealed class ConnectionsController(IConnectionService connections, IUserConnectionFlow userConnections) : ControllerBase
{
    [HttpGet("api/servers/{slug}/connection")]
    public Task<ConnectionDto> Get(string slug, CancellationToken cancellationToken) => connections.GetAsync(slug, cancellationToken);

    /// <summary>Changes the connection; secrets are write-only (<c>null</c> keeps, empty string clears).</summary>
    [HttpPut("api/servers/{slug}/connection")]
    public Task<ConnectionDto> Update(string slug, ConnectionUpdateRequest request, CancellationToken cancellationToken) =>
        connections.UpdateAsync(slug, request, cancellationToken);

    /// <summary>Reads what the server advertises (RFC 9728 / 8414, <c>WWW-Authenticate</c>) and suggests a mode.</summary>
    [HttpPost("api/servers/{slug}/connection/discover")]
    public Task<ConnectionDiscoveryDto> Discover(string slug, CancellationToken cancellationToken) => connections.DiscoverAsync(slug, cancellationToken);

    /// <summary>Opens an MCP session with the caller's credentials and lists the tools.</summary>
    [HttpPost("api/servers/{slug}/connection/test")]
    public Task<ConnectionTestDto> Test(string slug, CancellationToken cancellationToken) => connections.TestAsync(slug, cancellationToken);

    /// <summary>Saves the caller's personal API key.</summary>
    [HttpPut("api/servers/{slug}/connection/credential")]
    public Task<ConnectionDto> SetCredential(string slug, UserApiKeyRequest request, CancellationToken cancellationToken) =>
        connections.SetUserApiKeyAsync(slug, request, cancellationToken);

    /// <summary>Forgets the caller's personal API key or their connected account (stored tokens).</summary>
    [HttpDelete("api/servers/{slug}/connection/credential")]
    public Task<ConnectionDto> Disconnect(string slug, CancellationToken cancellationToken) => connections.DisconnectAsync(slug, cancellationToken);

    /// <summary>Act as each user (authorization): URL of the server's authorization server for the caller's one-time authorization.</summary>
    [HttpPost("api/servers/{slug}/connection/authorize")]
    public Task<AuthorizeUrlDto> Authorize(string slug, ConnectAccountRequest request, CancellationToken cancellationToken) =>
        userConnections.StartAsync(slug, request, cancellationToken);

    /// <summary>The web app's callback page relays the authorization server's code; stores the caller's tokens.</summary>
    [HttpPost("api/connections/callback")]
    public Task<ConnectAccountResult> Callback(ConnectAccountCallbackRequest request, CancellationToken cancellationToken) =>
        userConnections.CompleteAsync(request, cancellationToken);
}
