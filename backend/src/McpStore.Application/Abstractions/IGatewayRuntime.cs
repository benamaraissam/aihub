namespace McpStore.Application.Abstractions;

/// <summary>Runtime state of one gateway upstream.</summary>
public sealed record GatewayRuntimeStatus(bool Running, string? Error, IReadOnlyList<string> Tools);

/// <summary>The store gateway's process/connection manager, as seen by application services.</summary>
public interface IGatewayRuntime
{
    /// <summary>Current state of the upstream behind <c>/gateway/{slug}/mcp</c>.</summary>
    GatewayRuntimeStatus Status(string slug);

    /// <summary>Stops the upstream; the next request restarts it with the current configuration.</summary>
    Task EvictAsync(string slug);
}
