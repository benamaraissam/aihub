using System.ComponentModel.DataAnnotations;

namespace McpStore.Application.DTOs;

/// <summary>Everything the SPA needs to start Authorization Code + PKCE against the configured providers.</summary>
public sealed record AuthConfigDto
{
    public required string Mode { get; init; }

    public required string Issuer { get; init; }

    public required string ClientId { get; init; }

    public required string Scopes { get; init; }

    public string? Audience { get; init; }

    public string? AuthorizationEndpoint { get; init; }

    public string? TokenEndpoint { get; init; }

    public string? EndSessionEndpoint { get; init; }

    /// <summary>Enabled sign-in providers, in button order (the first one is described by the fields above).</summary>
    public IReadOnlyList<AuthProviderDto> Providers { get; init; } = [];
}

/// <summary>A sign-in provider the SPA can start Authorization Code + PKCE against.</summary>
public sealed record AuthProviderDto
{
    /// <summary>Stable id, also the SPA's OIDC config id (e.g. <c>azuread</c>, <c>duende</c>, <c>dev</c>).</summary>
    public required string Name { get; init; }

    /// <summary><c>azuread</c>, <c>duende</c>, <c>keycloak</c>, <c>oidc</c> or <c>dev</c>.</summary>
    public required string Type { get; init; }

    public required string DisplayName { get; init; }

    public required string Issuer { get; init; }

    public required string ClientId { get; init; }

    public required string Scopes { get; init; }

    public string? Audience { get; init; }

    /// <summary>Redirect URI registered at the provider (absolute or a path); null = <c>{origin}/auth/callback/{name}</c>.</summary>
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
