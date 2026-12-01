namespace McpStore.Application.Abstractions;

/// <summary>What an MCP access token says (RFC 9068 JWT profile).</summary>
public sealed record McpAccessTokenClaims(
    Guid UserId,
    string Username,
    string ClientId,
    Guid GrantId,
    string Resource,
    string Scope,
    IReadOnlyList<string> Roles,
    TimeSpan Lifetime);

/// <summary>A signed access token and its expiry.</summary>
public sealed record IssuedAccessToken(string Token, DateTimeOffset ExpiresAt);

/// <summary>Signs MCP access tokens with the store's key (implemented in the API layer, validated there too).</summary>
public interface IMcpAccessTokenIssuer
{
    /// <summary>The <c>iss</c> of the tokens: the store's public URL.</summary>
    string Issuer { get; }

    IssuedAccessToken Issue(McpAccessTokenClaims claims);
}
