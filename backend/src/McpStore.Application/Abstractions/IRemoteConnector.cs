using McpStore.Domain.Enums;
using McpStore.Domain.ValueObjects;

namespace McpStore.Application.Abstractions;

/// <summary>Authorization server metadata relevant to a remote MCP server.</summary>
public sealed record OAuthDiscovery(
    bool RequiresAuth,
    string? Resource,
    IReadOnlyList<string> AuthorizationServers,
    string? AuthorizationEndpoint,
    string? TokenEndpoint,
    string? RegistrationEndpoint,
    IReadOnlyList<string> ScopesSupported)
{
    /// <summary>The authorization server's <c>issuer</c>.</summary>
    public string? Issuer { get; init; }

    /// <summary>
    /// The authorization server's <c>grant_types_supported</c> (RFC 8414: absent means <c>authorization_code</c> and
    /// <c>implicit</c>).
    /// </summary>
    public IReadOnlyList<string> GrantTypesSupported { get; init; } = [];
}

public sealed record OAuthClientRegistration(string ClientId, string? ClientSecret);

public sealed record OAuthTokens(string AccessToken, string? RefreshToken, DateTimeOffset? ExpiresAt);

/// <summary>Outcome of opening an MCP session with a server: its name and full tool definitions, or why it failed.</summary>
public sealed record McpProbe(bool Ok, string? ServerName, IReadOnlyList<ToolDefinition> Tools, string? Error)
{
    public static McpProbe Failed(string error) => new(false, null, [], error);
}

/// <summary>Outbound HTTP to remote MCP servers and their authorization servers (implemented in Infrastructure).</summary>
public interface IRemoteConnector
{
    /// <summary>RFC 9728 (via the server's 401 <c>WWW-Authenticate</c> or the well-known URL) then RFC 8414 / OIDC discovery.</summary>
    Task<OAuthDiscovery> DiscoverAsync(Uri serverUrl, CancellationToken cancellationToken);

    /// <summary>RFC 7591 dynamic client registration of a public client for <paramref name="redirectUri"/>.</summary>
    Task<OAuthClientRegistration> RegisterClientAsync(Uri registrationEndpoint, string redirectUri, string clientName, CancellationToken cancellationToken);

    /// <summary>Calls a token endpoint with a form (client secret sent with HTTP Basic when present).</summary>
    Task<OAuthTokens> RequestTokenAsync(Uri tokenEndpoint, IReadOnlyDictionary<string, string> form, string? clientId, string? clientSecret, CancellationToken cancellationToken);

    /// <summary>Opens an MCP session with the given headers and lists the tools (never throws for an unreachable server).</summary>
    Task<McpProbe> ProbeAsync(Uri serverUrl, TransportType transport, IReadOnlyDictionary<string, string> headers, CancellationToken cancellationToken);
}

/// <summary>Resolves the HTTP headers that authenticate the store to a remote server (refreshing tokens when needed).</summary>
public interface IConnectionCredentials
{
    /// <exception cref="Exceptions.ConflictException">A per-user credential is required but missing.</exception>
    Task<IReadOnlyDictionary<string, string>> HeadersAsync(Guid serverId, Guid? userId, CancellationToken cancellationToken);
}
