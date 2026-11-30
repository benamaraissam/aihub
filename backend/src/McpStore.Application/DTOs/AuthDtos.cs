using System.ComponentModel.DataAnnotations;

namespace McpStore.Application.DTOs;

/// <summary>Everything the SPA needs to start Authorization Code + PKCE against the configured provider.</summary>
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
