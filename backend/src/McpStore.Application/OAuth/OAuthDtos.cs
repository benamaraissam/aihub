using System.ComponentModel.DataAnnotations;
using McpStore.Domain.Enums;

namespace McpStore.Application.OAuth;

/// <summary>RFC 7591 client registration request (snake_case on the wire). Only public clients can register.</summary>
public sealed record ClientRegistrationRequest
{
    public IReadOnlyList<string>? RedirectUris { get; init; }

    public string? ClientName { get; init; }

    public string? ClientUri { get; init; }

    public string? LogoUri { get; init; }

    public string? SoftwareId { get; init; }

    public string? SoftwareVersion { get; init; }

    public IReadOnlyList<string>? GrantTypes { get; init; }

    public IReadOnlyList<string>? ResponseTypes { get; init; }

    public string? TokenEndpointAuthMethod { get; init; }

    public string? Scope { get; init; }
}

/// <summary>RFC 7591 client information response.</summary>
public sealed record ClientRegistrationResponse
{
    public required string ClientId { get; init; }

    public required long ClientIdIssuedAt { get; init; }

    public required string ClientName { get; init; }

    public required IReadOnlyList<string> RedirectUris { get; init; }

    public IReadOnlyList<string> GrantTypes { get; init; } = ["authorization_code", "refresh_token"];

    public IReadOnlyList<string> ResponseTypes { get; init; } = ["code"];

    public string TokenEndpointAuthMethod { get; init; } = "none";

    public required string Scope { get; init; }

    /// <summary>Store extension: <c>pending</c> when an administrator must approve the client before it can sign users in.</summary>
    public required OAuthClientStatus Status { get; init; }
}

/// <summary>Parameters of <c>/oauth/authorize</c> (query string, or the consent form).</summary>
public sealed record AuthorizeRequest
{
    public string? ResponseType { get; init; }

    public string? ClientId { get; init; }

    public string? RedirectUri { get; init; }

    public string? Scope { get; init; }

    public string? State { get; init; }

    public string? CodeChallenge { get; init; }

    public string? CodeChallengeMethod { get; init; }

    public string? Resource { get; init; }

    /// <summary>The query string as received, so the consent form can post it back unchanged.</summary>
    public IReadOnlyDictionary<string, string> Raw { get; init; } = new Dictionary<string, string>();
}

/// <summary>A validated authorization request, ready for the consent / provider choice page.</summary>
public sealed record AuthorizationPrompt
{
    public required string ClientName { get; init; }

    public required string ClientId { get; init; }

    public string? ClientUri { get; init; }

    public string? LogoUri { get; init; }

    /// <summary>Host the user is sent back to (shown so phishing redirect targets are visible).</summary>
    public required string RedirectHost { get; init; }

    public required string Resource { get; init; }

    public required string Scope { get; init; }

    public required IReadOnlyList<Abstractions.UpstreamProvider> Providers { get; init; }
}

/// <summary>What the sign-in provider sent to <c>/oauth/callback</c>.</summary>
public sealed record UpstreamCallback(string? State, string? Code, string? Error, string? ErrorDescription);

/// <summary>Form of <c>/oauth/token</c>.</summary>
public sealed record TokenRequest
{
    public string? GrantType { get; init; }

    public string? Code { get; init; }

    public string? RedirectUri { get; init; }

    public string? CodeVerifier { get; init; }

    public string? RefreshToken { get; init; }

    public string? Resource { get; init; }

    public string? Scope { get; init; }
}

/// <summary>Client authentication presented to the token / revocation endpoints (HTTP Basic or form fields).</summary>
public sealed record ClientCredentials(string? ClientId, string? ClientSecret, bool UsedBasicAuthentication = false);

/// <summary>Successful token response (RFC 6749 §5.1).</summary>
public sealed record TokenResponse
{
    public required string AccessToken { get; init; }

    public string TokenType { get; init; } = "Bearer";

    public required int ExpiresIn { get; init; }

    public required string RefreshToken { get; init; }

    public required string Scope { get; init; }
}

/// <summary>An OAuth client application, as administrators see it.</summary>
public sealed record OAuthClientDto
{
    public required Guid Id { get; init; }

    public required string ClientId { get; init; }

    public required string Name { get; init; }

    public required OAuthClientKind Kind { get; init; }

    public required OAuthClientStatus Status { get; init; }

    public required IReadOnlyList<string> RedirectUris { get; init; }

    public required bool Confidential { get; init; }

    public string? ClientUri { get; init; }

    public string? LogoUri { get; init; }

    public string? SoftwareId { get; init; }

    public string? SoftwareVersion { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? LastUsedAt { get; init; }

    /// <summary>Users currently signed in through this client (active grants).</summary>
    public required int ActiveGrants { get; init; }
}

/// <summary>Administrator request to create a client by hand.</summary>
public sealed record OAuthClientCreateRequest
{
    [Required]
    [StringLength(100, MinimumLength = 1)]
    public required string Name { get; init; }

    [Required]
    [MinLength(1)]
    public required IReadOnlyList<string> RedirectUris { get; init; }

    /// <summary>Issue a client secret (server-side apps). Public clients rely on PKCE only.</summary>
    public bool Confidential { get; init; }
}

/// <summary>A created client; <see cref="ClientSecret"/> is only ever returned here.</summary>
public sealed record OAuthClientCreatedDto
{
    public required OAuthClientDto Client { get; init; }

    public string? ClientSecret { get; init; }
}

/// <summary>Administrator status change.</summary>
public sealed record OAuthClientStatusRequest
{
    [Required]
    public required OAuthClientStatus Status { get; init; }
}
