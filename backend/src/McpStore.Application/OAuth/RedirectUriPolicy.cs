namespace McpStore.Application.OAuth;

/// <summary>How much the store trusts a redirect URI a client registers.</summary>
public enum RedirectUriTrust
{
    /// <summary>Not acceptable at all (relative, fragment, <c>http</c> on a public host, dangerous scheme…).</summary>
    Invalid,

    /// <summary><c>http</c> on a loopback address: a native app listening on the user's machine (RFC 8252 §7.3).</summary>
    Loopback,

    /// <summary>Private-use URI scheme such as <c>vscode://</c> or <c>cursor://</c> (RFC 8252 §7.1).</summary>
    Native,

    /// <summary>HTTPS on a host trusted by configuration (or the host of the client's metadata document).</summary>
    TrustedHttps,

    /// <summary>HTTPS on any other host: the client needs an administrator's approval.</summary>
    UntrustedHttps,
}

/// <summary>
/// Redirect URI rules of the authorization server: which URIs a client may register, which need an administrator,
/// and how a presented URI is matched against the registered ones.
/// </summary>
public static class RedirectUriPolicy
{
    private static readonly HashSet<string> ForbiddenSchemes = new(StringComparer.OrdinalIgnoreCase)
    {
        "javascript", "data", "file", "blob", "about", "vbscript", "ftp", "ws", "wss", "mailto",
    };

    /// <param name="redirectUri">The URI to classify.</param>
    /// <param name="trustedHosts">Hosts trusted for HTTPS (exact or <c>*.domain</c>).</param>
    public static RedirectUriTrust Classify(string? redirectUri, IReadOnlyCollection<string> trustedHosts)
    {
        ArgumentNullException.ThrowIfNull(trustedHosts);
        if (string.IsNullOrWhiteSpace(redirectUri)
            || redirectUri.Length > 2048
            || redirectUri.Contains('#', StringComparison.Ordinal)
            || !Uri.TryCreate(redirectUri, UriKind.Absolute, out var uri)
            || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return RedirectUriTrust.Invalid;
        }

        if (uri.Scheme == Uri.UriSchemeHttp)
        {
            return IsLoopback(uri) ? RedirectUriTrust.Loopback : RedirectUriTrust.Invalid;
        }

        if (uri.Scheme == Uri.UriSchemeHttps)
        {
            return IsTrustedHost(uri.Host, trustedHosts) ? RedirectUriTrust.TrustedHttps : RedirectUriTrust.UntrustedHttps;
        }

        return ForbiddenSchemes.Contains(uri.Scheme) ? RedirectUriTrust.Invalid : RedirectUriTrust.Native;
    }

    /// <summary>Whether a client with these redirect URIs can be activated without an administrator.</summary>
    public static bool AllAutoApproved(IEnumerable<string> redirectUris, IReadOnlyCollection<string> trustedHosts) =>
        redirectUris.All(u => Classify(u, trustedHosts) is RedirectUriTrust.Loopback or RedirectUriTrust.Native or RedirectUriTrust.TrustedHttps);

    /// <summary>
    /// Exact string match, except that loopback URIs match on any port (native apps pick a free port at run time,
    /// RFC 8252 §7.3) and <c>localhost</c>, <c>127.0.0.1</c> and <c>[::1]</c> are interchangeable only if registered so.
    /// </summary>
    public static bool Matches(IEnumerable<string> registered, string presented)
    {
        ArgumentNullException.ThrowIfNull(registered);
        if (string.IsNullOrEmpty(presented))
        {
            return false;
        }

        foreach (var candidate in registered)
        {
            if (string.Equals(candidate, presented, StringComparison.Ordinal))
            {
                return true;
            }

            if (Uri.TryCreate(candidate, UriKind.Absolute, out var r)
                && Uri.TryCreate(presented, UriKind.Absolute, out var p)
                && r.Scheme == Uri.UriSchemeHttp && p.Scheme == Uri.UriSchemeHttp
                && IsLoopback(r) && IsLoopback(p)
                && string.Equals(r.Host, p.Host, StringComparison.OrdinalIgnoreCase)
                && string.Equals(r.AbsolutePath, p.AbsolutePath, StringComparison.Ordinal)
                && string.Equals(r.Query, p.Query, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsLoopback(Uri uri) =>
        uri.IsLoopback || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase);

    private static bool IsTrustedHost(string host, IReadOnlyCollection<string> trustedHosts) =>
        trustedHosts.Any(t => t.StartsWith("*.", StringComparison.Ordinal)
            ? host.EndsWith(t[1..], StringComparison.OrdinalIgnoreCase)
            : string.Equals(host, t, StringComparison.OrdinalIgnoreCase));
}
