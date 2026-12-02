using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace McpStore.Application.OAuth;

/// <summary>PKCE (RFC 7636), S256 only.</summary>
public static partial class Pkce
{
    public const string Method = "S256";

    /// <summary>A base64url SHA-256 challenge: 43 characters.</summary>
    public static bool IsValidChallenge(string? challenge) => challenge is not null && ChallengeFormat().IsMatch(challenge);

    public static bool IsValidVerifier(string? verifier) => verifier is not null && VerifierFormat().IsMatch(verifier);

    public static string Challenge(string verifier) => Base64Url.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

    public static bool Verify(string? verifier, string challenge) =>
        IsValidVerifier(verifier)
        && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Challenge(verifier!)), Encoding.ASCII.GetBytes(challenge));

    public static string NewVerifier() => SecureTokens.Create();

    [GeneratedRegex("^[A-Za-z0-9_-]{43}$")]
    private static partial Regex ChallengeFormat();

    [GeneratedRegex("^[A-Za-z0-9._~-]{43,128}$")]
    private static partial Regex VerifierFormat();
}

/// <summary>Random bearer values (codes, refresh tokens, secrets, nonces) and the hashes stored instead of them.</summary>
public static class SecureTokens
{
    /// <summary>256 bits of randomness, base64url.</summary>
    public static string Create(string prefix = "") => prefix + Base64Url.Encode(RandomNumberGenerator.GetBytes(32));

    /// <summary>SHA-256 hex: enough for high-entropy values (no salt or slow hash needed).</summary>
    public static string Hash(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public static bool HashEquals(string value, string expectedHash) =>
        CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Hash(value)), Encoding.ASCII.GetBytes(expectedHash));
}

/// <summary>Base64url without padding.</summary>
public static class Base64Url
{
    public static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>Scopes of MCP access tokens.</summary>
public static class OAuthScopes
{
    /// <summary>Use the MCP endpoints on behalf of the user (always granted).</summary>
    public const string Mcp = "mcp";

    /// <summary>Accepted for compatibility: refresh tokens are always issued, with rotation.</summary>
    public const string OfflineAccess = "offline_access";

    public static readonly IReadOnlyList<string> Supported = [Mcp, OfflineAccess];

    /// <summary>
    /// The granted scope string: supported scopes the client asked for, plus <see cref="Mcp"/>. Unknown scopes are
    /// dropped rather than refused (clients often echo the provider's scopes), as RFC 6749 §3.3 allows.
    /// </summary>
    public static string Grant(string? requested)
    {
        var asked = (requested ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join(' ', Supported.Where(s => s == Mcp || asked.Contains(s, StringComparer.Ordinal)));
    }

    /// <summary>A refresh request may narrow the scopes, never widen them.</summary>
    public static bool IsSubset(string? requested, string granted)
    {
        var have = granted.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return (requested ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(s => have.Contains(s, StringComparer.Ordinal));
    }
}

/// <summary>
/// The protected resources of the store (RFC 8707 resource indicators / access token audiences): the store-wide MCP
/// endpoint <c>{public}/mcp</c>, its saved-skills variant <c>{public}/mcp/saved</c> and each gateway endpoint
/// <c>{public}/gateway/{slug}/mcp</c>.
/// </summary>
public static partial class McpResources
{
    /// <summary>The resource identifier for a request path, or <c>null</c> when the path is not an MCP endpoint.</summary>
    public static string? ForPath(string publicBase, string? path)
    {
        var trimmed = (path ?? string.Empty).Trim('/');
        return IsResourcePath(trimmed) ? $"{publicBase}/{trimmed}" : null;
    }

    /// <summary>
    /// Normalises a <c>resource</c> parameter (trailing slash, missing value = the store-wide endpoint) and checks it is
    /// one of the store's resources.
    /// </summary>
    public static bool TryNormalize(string publicBase, string? resource, out string normalized)
    {
        ArgumentNullException.ThrowIfNull(publicBase);
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(resource))
        {
            normalized = $"{publicBase}/mcp";
            return true;
        }

        var value = resource.Trim().TrimEnd('/');
        if (!value.StartsWith(publicBase + "/", StringComparison.OrdinalIgnoreCase) || value.Contains('?', StringComparison.Ordinal) || value.Contains('#', StringComparison.Ordinal))
        {
            return false;
        }

        var path = value[(publicBase.Length + 1)..];
        if (!IsResourcePath(path))
        {
            return false;
        }

        normalized = $"{publicBase}/{path}";
        return true;
    }

    private static bool IsResourcePath(string path) =>
        string.Equals(path, "mcp", StringComparison.OrdinalIgnoreCase)
        || string.Equals(path, "mcp/saved", StringComparison.OrdinalIgnoreCase)
        || GatewayPath().IsMatch(path);

    [GeneratedRegex("^gateway/[a-z0-9][a-z0-9-]{0,199}/mcp$")]
    private static partial Regex GatewayPath();
}
