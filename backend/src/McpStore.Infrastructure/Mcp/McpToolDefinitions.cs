using System.Text.Json.Nodes;
using McpStore.Domain.ValueObjects;
using ModelContextProtocol.Client;

namespace McpStore.Infrastructure.Mcp;

/// <summary>Lists a connected MCP server's tools as the store's <see cref="ToolDefinition"/> manifest entries.</summary>
internal static class McpToolDefinitions
{
    /// <summary>Upper bound kept in a version manifest (a misbehaving server cannot flood the catalogue).</summary>
    public const int MaxTools = 500;

    private const int MaxDescriptionLength = 4000;

    /// <summary>All pages of <c>tools/list</c>, or nothing when the server has no tools capability.</summary>
    public static async Task<IReadOnlyList<ToolDefinition>> ListAsync(McpClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        if (client.ServerCapabilities.Tools is null)
        {
            return [];
        }

        var tools = await client.ListToolsAsync(cancellationToken: cancellationToken);
        return tools.Take(MaxTools).Select(t => From(t.ProtocolTool)).ToList();
    }

    private static ToolDefinition From(ModelContextProtocol.Protocol.Tool tool) => new()
    {
        Name = tool.Name,
        Description = tool.Description is { Length: > MaxDescriptionLength } d ? d[..MaxDescriptionLength] : tool.Description,
        InputSchema = JsonNode.Parse(tool.InputSchema.GetRawText()) as JsonObject,
    };
}
