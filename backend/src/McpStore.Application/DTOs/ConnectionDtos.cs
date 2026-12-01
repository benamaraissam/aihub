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

    public string? AuthorizationEndpoint { get; init; }

    public string? TokenEndpoint { get; init; }

    public string? RegistrationEndpoint { get; init; }

    public string? ClientId { get; init; }

    public string? Scopes { get; init; }

    public string? Resource { get; init; }

    public bool HasApiKey { get; init; }

    public bool HasClientSecret { get; init; }

    /// <summary>The store proxies the server at <see cref="ProxyUrl"/> and adds the credentials.</summary>
    public bool ProxyEnabled { get; init; }

    public string? ProxyUrl { get; init; }

    /// <summary>OAuth redirect URI to register at the authorization server.</summary>
    public required string RedirectUri { get; init; }

    /// <summary>The caller may change these settings (manager, owner, admin).</summary>
    public bool CanConfigure { get; init; }

    public required UserCredentialDto Credential { get; init; }
}

/// <summary>The caller's own credential for the server.</summary>
public sealed record UserCredentialDto(bool Required, bool Connected, DateTimeOffset? ExpiresAt);

/// <summary>
/// Partial update of the connection. Secrets are write-only: <c>null</c> keeps the stored value, an empty string clears it.
/// </summary>
public sealed record ConnectionUpdateRequest
{
    public ConnectionMode Mode { get; init; }

    public string? HeaderName { get; init; }

    public string? HeaderPrefix { get; init; }

    public bool PerUser { get; init; }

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

    /// <summary>A client was registered dynamically (RFC 7591) and saved.</summary>
    public string? RegisteredClientId { get; init; }

    public string? Message { get; init; }
}

/// <summary>Result of connecting to the remote server with the caller's credentials.</summary>
public sealed record ConnectionTestDto(bool Ok, string? ServerName, IReadOnlyList<string> Tools, string? Error);

public sealed record UserApiKeyRequest
{
    public string ApiKey { get; init; } = string.Empty;
}

public sealed record AuthorizeUrlDto(string AuthorizationUrl);

public sealed record OAuthCallbackRequest
{
    public string Code { get; init; } = string.Empty;

    public string State { get; init; } = string.Empty;
}

/// <summary>Where the SPA goes back to after connecting.</summary>
public sealed record OAuthCallbackResultDto(string ReturnPath);
