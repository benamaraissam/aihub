using McpStore.Application.DTOs;
using McpStore.Application.Exceptions;
using McpStore.Application.Interfaces;
using McpStore.Application.Options;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace McpStore.Api.Controllers;

/// <summary>
/// How the store authenticates to a remote MCP server (API key, OAuth client credentials, per-user OAuth) and each
/// user's own credential. Owners and managers configure; anyone who can see the server connects their account.
/// </summary>
[ApiController]
[Authorize]
[Tags("connections")]
public sealed class ConnectionsController(IConnectionService connections, IConfiguration configuration, IOptions<StoreOptions> store) : ControllerBase
{
    [HttpGet("api/servers/{slug}/connection")]
    public Task<ConnectionDto> Get(string slug, CancellationToken cancellationToken) => connections.GetAsync(slug, cancellationToken);

    /// <summary>Changes the connection; secrets are write-only (<c>null</c> keeps, empty string clears).</summary>
    [HttpPut("api/servers/{slug}/connection")]
    public Task<ConnectionDto> Update(string slug, ConnectionUpdateRequest request, CancellationToken cancellationToken) =>
        connections.UpdateAsync(slug, request, cancellationToken);

    /// <summary>Reads the server's OAuth metadata (RFC 9728 / 8414); <c>register=true</c> also registers a client (RFC 7591) and saves per-user OAuth.</summary>
    [HttpPost("api/servers/{slug}/connection/discover")]
    public Task<ConnectionDiscoveryDto> Discover(string slug, [FromQuery] bool register, [FromQuery] string? origin, CancellationToken cancellationToken)
    {
        var origins = SpaOrigins();
        var from = register ? Allowed(origin ?? store.Value.FrontendBase, origins) : null;
        return connections.DiscoverAsync(slug, from, origins, cancellationToken);
    }

    /// <summary>Opens an MCP session with the caller's credentials and lists the tools.</summary>
    [HttpPost("api/servers/{slug}/connection/test")]
    public Task<ConnectionTestDto> Test(string slug, CancellationToken cancellationToken) => connections.TestAsync(slug, cancellationToken);

    /// <summary>Saves the caller's personal API key.</summary>
    [HttpPut("api/servers/{slug}/connection/credential")]
    public Task<ConnectionDto> SetCredential(string slug, UserApiKeyRequest request, CancellationToken cancellationToken) =>
        connections.SetUserApiKeyAsync(slug, request, cancellationToken);

    /// <summary>Forgets the caller's personal API key or OAuth tokens.</summary>
    [HttpDelete("api/servers/{slug}/connection/credential")]
    public Task<ConnectionDto> Disconnect(string slug, CancellationToken cancellationToken) => connections.DisconnectAsync(slug, cancellationToken);

    /// <summary>URL that starts per-user OAuth; the provider comes back to <c>{origin}/connections/callback</c>.</summary>
    [HttpGet("api/servers/{slug}/connection/authorize")]
    public Task<AuthorizeUrlDto> Authorize(string slug, [FromQuery] string? origin, [FromQuery(Name = "return_path")] string? returnPath, CancellationToken cancellationToken) =>
        connections.AuthorizeAsync(slug, Allowed(origin ?? store.Value.FrontendBase, SpaOrigins()), returnPath, cancellationToken);

    /// <summary>Completes per-user OAuth (called by the SPA callback page with the code and state).</summary>
    [HttpPost("api/connections/oauth/callback")]
    public async Task<OAuthCallbackResultDto> Callback(OAuthCallbackRequest request, CancellationToken cancellationToken) =>
        new(await connections.CompleteAuthorizationAsync(request.Code, request.State, cancellationToken));

    private List<string> SpaOrigins() =>
        (configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [])
            .Prepend(store.Value.FrontendBase)
            .Select(o => o.TrimEnd('/'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static string Allowed(string origin, List<string> origins) =>
        origins.FirstOrDefault(o => string.Equals(o, origin.TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
            ?? throw new ValidationException("Unknown web origin", new Dictionary<string, string[]> { ["origin"] = ["Not an allowed web origin"] });
}
