namespace McpStore.Infrastructure.Gateway;

/// <summary>
/// Headers the caller's MCP client sent for the upstream (declared by the server, see <c>ClientHeaders</c>), for the
/// current gateway request. Set by the gateway endpoint, read by <see cref="ConnectionCredentialHandler"/>; values are
/// never stored or logged. Only used with per-user upstream sessions.
/// </summary>
public static class GatewayClientHeaders
{
    private static readonly AsyncLocal<IReadOnlyDictionary<string, string>?> Value = new();

    public static IReadOnlyDictionary<string, string>? Current
    {
        get => Value.Value;
        set => Value.Value = value;
    }
}
