using McpStore.Domain.Enums;

namespace McpStore.Application.DTOs;

/// <summary>Connection of the store to a remote MCP server. Secrets are never returned, only whether they are set.</summary>
public sealed record ConnectionDto
{
    public ConnectionMode Mode { get; init; }

    public bool IsRemote { get; init; }

    public string? RemoteUrl { get; init; }

    public string HeaderName { get; init; } = "Authorization";

    public string HeaderPrefix { get; init; } = "Bearer ";

    public bool PerUser { get; init; }

    /// <summary>Act as each user: how the store gets each user's token.</summary>
    public UserTokenMethod? UserMethod { get; init; }

    public string? AuthorizationEndpoint { get; init; }

    public string? TokenEndpoint { get; init; }

    public string? RegistrationEndpoint { get; init; }

    /// <summary>Redirect URI to register for the store at the server's authorization server (per-user authorization).</summary>
    public string? RedirectUri { get; init; }

    /// <summary>The client id was registered automatically (RFC 7591).</summary>
    public bool ClientRegistered { get; init; }

    /// <summary>Own client of the service account or of the per-user authorization; <c>null</c> = the store's application (<see cref="AppClientId"/>).</summary>
    public string? ClientId { get; init; }

    /// <summary>Client id of the store's application (AuthProviders), used by default and for On-Behalf-Of.</summary>
    public string? AppClientId { get; init; }

    public string? Scopes { get; init; }

    public string? Resource { get; init; }

    public bool HasApiKey { get; init; }

    public bool HasClientSecret { get; init; }

    /// <summary>The store proxies the server at <see cref="ProxyUrl"/> and adds the credentials.</summary>
    public bool ProxyEnabled { get; init; }

    public string? ProxyUrl { get; init; }

    /// <summary>The caller may change these settings (manager, owner, admin).</summary>
    public bool CanConfigure { get; init; }

    public required UserCredentialDto Credential { get; init; }
}

/// <summary>The caller's own credential for the server; <see cref="Account"/> = who the server sees, when known.</summary>
public sealed record UserCredentialDto(bool Required, bool Connected, DateTimeOffset? ExpiresAt, string? Account = null);

/// <summary>
/// Partial update of the connection. Secrets are write-only: <c>null</c> keeps the stored value, an empty string clears it.
/// </summary>
public sealed record ConnectionUpdateRequest
{
    public ConnectionMode Mode { get; init; }

    public string? HeaderName { get; init; }

    public string? HeaderPrefix { get; init; }

    public bool PerUser { get; init; }

    /// <summary>Act as each user: <c>null</c> picks the method from the endpoints (Entra ID → On-Behalf-Of, else authorization).</summary>
    public UserTokenMethod? UserMethod { get; init; }

    public string? ApiKey { get; init; }

    public string? AuthorizationEndpoint { get; init; }

    public string? TokenEndpoint { get; init; }

    public string? RegistrationEndpoint { get; init; }

    public string? ClientId { get; init; }

    public string? ClientSecret { get; init; }

    public string? Scopes { get; init; }

    public string? Resource { get; init; }

    /// <summary>Expose the server through the store proxy (remote servers only).</summary>
    public bool? ProxyEnabled { get; init; }
}

/// <summary>What the remote server advertises (RFC 9728 protected resource metadata + RFC 8414 / OIDC discovery).</summary>
public sealed record ConnectionDiscoveryDto
{
    public bool RequiresAuth { get; init; }

    public string? Resource { get; init; }

    public IReadOnlyList<string> AuthorizationServers { get; init; } = [];

    public string? AuthorizationEndpoint { get; init; }

    public string? TokenEndpoint { get; init; }

    public string? RegistrationEndpoint { get; init; }

    public IReadOnlyList<string> ScopesSupported { get; init; } = [];

    public IReadOnlyList<string> GrantTypesSupported { get; init; } = [];

    /// <summary>The mode that fits what the server advertises.</summary>
    public ConnectionMode SuggestedMode { get; init; }

    /// <summary>With <see cref="ConnectionMode.OAuthUser"/>: Entra ID of the store → On-Behalf-Of, an authorization server
    /// that exchanges the store's sign-in → token exchange, else a one-time authorization per user.</summary>
    public UserTokenMethod? SuggestedUserMethod { get; init; }

    public string? Message { get; init; }
}

/// <summary>Result of connecting to the remote server with the caller's credentials.</summary>
public sealed record ConnectionTestDto(bool Ok, string? ServerName, IReadOnlyList<string> Tools, string? Error);

public sealed record UserApiKeyRequest
{
    public string ApiKey { get; init; } = string.Empty;
}

/// <summary>URL to send the browser to for an OAuth sign-in (Azure DevOps connection).</summary>
public sealed record AuthorizeUrlDto(string AuthorizationUrl);

/// <summary>Start of a user's one-time authorization at the server, from the store's web app.</summary>
public sealed record ConnectAccountRequest
{
    /// <summary>Path of the web app to come back to (e.g. <c>/servers/weather</c>).</summary>
    public string? ReturnPath { get; init; }
}

/// <summary>The authorization server's redirect, relayed by the web app's callback page.</summary>
public sealed record ConnectAccountCallbackRequest
{
    public string Code { get; init; } = string.Empty;

    public string State { get; init; } = string.Empty;
}

public sealed record ConnectAccountResult(string ReturnPath);
