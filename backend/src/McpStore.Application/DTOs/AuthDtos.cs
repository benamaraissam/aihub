using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace McpStore.Application.DTOs;

/// <summary>
/// <c>GET /api/auth/config</c>, Agentic's schema (camelCase, unlike the rest of the API): the providers the SPA signs in
/// to with Authorization Code + PKCE. Public values only, never a secret.
/// </summary>
public sealed record AuthConfigDto
{
    [JsonPropertyName("providers")]
    public IReadOnlyList<AuthProviderDto> Providers { get; init; } = [];
}

/// <summary>One sign-in provider of <see cref="AuthConfigDto"/>.</summary>
public sealed record AuthProviderDto
{
    /// <summary>The configured name, e.g. <c>AzureAd</c>: OIDC config id and callback <c>/auth/callback/{name}</c>.</summary>
    [JsonPropertyName("name")]
    public required string Name { get; init; }

    /// <summary>Always <c>FrontendOidc</c> (Agentic).</summary>
    [JsonPropertyName("type")]
    public string Type { get; init; } = "FrontendOidc";

    [JsonPropertyName("authority")]
    public required string Authority { get; init; }

    /// <summary>The SPA's public app (<c>SpaClientId</c>, else <c>ClientId</c>).</summary>
    [JsonPropertyName("clientId")]
    public required string ClientId { get; init; }

    [JsonPropertyName("scopes")]
    public required string Scopes { get; init; }

    [JsonPropertyName("tenantId")]
    public string? TenantId { get; init; }

    /// <summary>Store extra: button label, e.g. "Microsoft".</summary>
    [JsonPropertyName("displayName")]
    public required string DisplayName { get; init; }

    /// <summary>Store extra: <c>azuread</c>, <c>duende</c>, <c>keycloak</c>, <c>oidc</c> or <c>dev</c> (button icon).</summary>
    [JsonPropertyName("kind")]
    public required string Kind { get; init; }

    /// <summary>Store extra: redirect URI registered at the provider (absolute or a path); null = <c>{origin}/auth/callback/{name}</c>.</summary>
    [JsonPropertyName("redirectUri")]
    public string? RedirectUri { get; init; }
}

/// <summary>Body of <c>POST /api/auth/{provider}/token</c>: what the provider returned to the SPA.</summary>
public sealed record ProviderTokenRequest
{
    /// <summary>The provider's ID token (preferred, audience = SPA client id).</summary>
    public string? IdToken { get; init; }

    /// <summary>Fallback when no ID token is available (audience must be the client id or the API audience).</summary>
    public string? AccessToken { get; init; }
}

/// <summary>Store session issued in exchange for a provider token.</summary>
public sealed record SessionTokenDto
{
    public required string Token { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }

    public required string Provider { get; init; }

    public required UserDto User { get; init; }
}

public record UserDto
{
    public Guid Id { get; init; }

    public required string Username { get; init; }

    public string? DisplayName { get; init; }

    public string? Email { get; init; }

    public string? AvatarUrl { get; init; }

    public bool IsAdmin { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

public sealed record MeDto : UserDto
{
    public required string Issuer { get; init; }

    public IReadOnlyList<string> Roles { get; init; } = [];

    public IReadOnlyList<string> Scopes { get; init; } = [];

    public string TokenKind { get; init; } = "jwt";
}

public sealed record ApiTokenCreateRequest
{
    [Required]
    [StringLength(100, MinimumLength = 1)]
    public string Name { get; init; } = string.Empty;

    public IReadOnlyList<string> Scopes { get; init; } = [];

    [Range(1, 3650)]
    public int? ExpiresInDays { get; init; }
}

public record ApiTokenDto
{
    public Guid Id { get; init; }

    public required string Name { get; init; }

    public required string Prefix { get; init; }

    public IReadOnlyList<string> Scopes { get; init; } = [];

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? ExpiresAt { get; init; }

    public DateTimeOffset? LastUsedAt { get; init; }
}

/// <summary>Creation response: the raw token is returned exactly once.</summary>
public sealed record ApiTokenCreatedDto : ApiTokenDto
{
    public required string Token { get; init; }
}
