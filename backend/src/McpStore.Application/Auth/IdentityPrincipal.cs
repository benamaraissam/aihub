namespace McpStore.Application.Auth;

/// <summary>Provider-neutral view of an authenticated caller (normalised from token claims).</summary>
public sealed record IdentityPrincipal
{
    public required string Issuer { get; init; }

    public required string Subject { get; init; }

    public required string Username { get; init; }

    public string? DisplayName { get; init; }

    public string? Email { get; init; }

    public IReadOnlyList<string> Roles { get; init; } = [];

    public IReadOnlyList<string> Scopes { get; init; } = [];

    public bool IsAdmin { get; init; }

    public string? ClientId { get; init; }

    /// <summary><c>jwt</c>, <c>opaque</c>, <c>pat</c>, <c>session</c> or <c>oauth</c>.</summary>
    public string TokenKind { get; init; } = TokenKinds.Jwt;
}

/// <summary>Values of <see cref="IdentityPrincipal.TokenKind"/>.</summary>
public static class TokenKinds
{
    public const string Jwt = "jwt";
    public const string Opaque = "opaque";
    public const string Pat = "pat";

    /// <summary>Store session token issued by <c>POST /api/auth/{provider}/token</c> (Agentic-style exchange).</summary>
    public const string Session = "session";

    /// <summary>MCP access token issued by the store's authorization server (<c>/oauth/token</c>).</summary>
    public const string OAuth = "oauth";
}

/// <summary>Claim types the store adds to authenticated principals.</summary>
public static class StoreClaims
{
    public const string UserId = "mcp_store:user_id";
    public const string IsAdmin = "mcp_store:is_admin";
    public const string Role = "mcp_store:role";
    public const string Scope = "mcp_store:scope";
    public const string TokenKind = "mcp_store:token_kind";
}
