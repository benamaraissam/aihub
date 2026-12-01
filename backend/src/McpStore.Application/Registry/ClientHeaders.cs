using McpStore.Domain.Entities;
using McpStore.Domain.Enums;

namespace McpStore.Application.Registry;

/// <summary>
/// Headers a remote server behind the gateway expects from each user's MCP client: declared by the publisher (the
/// version's <c>headers</c>), not provided by the store (admin gateway values, the connection's key or OAuth token).
/// The store never stores them; the gateway forwards them per request, in a per-user upstream session.
/// </summary>
public static class ClientHeaders
{
    /// <summary>Client header carrying the upstream <c>Authorization</c>: the store's own sign-in uses <c>Authorization</c>.</summary>
    public const string AuthorizationAlias = "X-Upstream-Authorization";

    /// <summary>Transport, session and hop-by-hop headers, never forwarded.</summary>
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "Accept", "Accept-Encoding", "Connection", "Content-Length", "Content-Type", "Cookie", "Host", "Keep-Alive",
        "Last-Event-ID", "Mcp-Protocol-Version", "Mcp-Session-Id", "Origin", "Proxy-Authorization", "TE", "Trailer",
        "Transfer-Encoding", "Upgrade", AuthorizationAlias,
    };

    /// <summary>Upstream header names the client supplies (empty unless the remote server is behind the gateway).</summary>
    public static IReadOnlyList<string> For(ServerEntity server, ServerVersionEntity? version, IEnumerable<string> storeConfigured)
    {
        ArgumentNullException.ThrowIfNull(server);
        if (version is null || !version.IsRemote || !server.GatewayEnabled || version.Headers.Count == 0)
        {
            return [];
        }

        var provided = new HashSet<string>(storeConfigured, StringComparer.OrdinalIgnoreCase);
        switch (server.Connection?.Mode)
        {
            case ConnectionMode.ApiKey:
                provided.Add(server.Connection.HeaderName);
                break;
            case ConnectionMode.OAuthClientCredentials or ConnectionMode.OAuthOnBehalfOf:
                provided.Add("Authorization");
                break;
        }

        return version.Headers
            .Select(h => h.Name.Trim())
            .Where(n => n.Length > 0 && !Reserved.Contains(n) && !provided.Contains(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>The header the client sends for <paramref name="upstreamName"/>.</summary>
    public static string ClientName(string upstreamName) =>
        upstreamName.Equals("Authorization", StringComparison.OrdinalIgnoreCase) ? AuthorizationAlias : upstreamName;
}
