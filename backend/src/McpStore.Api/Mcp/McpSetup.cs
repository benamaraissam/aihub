using McpStore.Application.Options;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;

namespace McpStore.Api.Mcp;

/// <summary>
/// Registers the store MCP server (stateless Streamable HTTP at <c>/mcp</c>, and <c>/mcp/saved</c>, the same server
/// whose skills are limited to the caller's saved ones).
/// </summary>
internal static class McpSetup
{
    /// <summary>Store endpoint listing only the skills the caller saved (a separate OAuth resource).</summary>
    public const string SavedPath = "/mcp/saved";

    public const string Instructions =
        "Search and retrieve MCP servers and Agent Skills from the store. Skills are exposed through the " +
        "io.modelcontextprotocol/skills extension (`skills/list`, `skills/get`, `resources/directory/read`, `resources/read` on " +
        "skill:// URIs). Convenience tools: `search_servers` / `search_skills` to discover, `get_server` for install " +
        "configuration, `get_skill` and `read_skill_file` for hosts without extension support.";

    private const string SavedInstructions =
        " This endpoint lists only the skills you saved in the store (Save button); `search_skills`, `skills/get` and " +
        "`resources/read` still reach every skill you can see.";

    public static bool IsSavedEndpoint(HttpContext? context) =>
        context?.Request.Path.Equals(SavedPath, StringComparison.OrdinalIgnoreCase) == true;

    public static IServiceCollection AddStoreMcp(this IServiceCollection services)
    {
        services.AddMcpServer()
            .WithHttpTransport(o =>
            {
                o.Stateless = true;
                o.ConfigureSessionOptions = (context, options, _) =>
                {
                    if (context.Items[GatewayProxy.UpstreamItem] is McpStore.Infrastructure.Gateway.GatewayUpstream upstream)
                    {
                        GatewayProxy.Configure(
                            options,
                            upstream,
                            context.RequestServices.GetRequiredService<McpStore.Infrastructure.Gateway.GatewayManager>(),
                            context.Items[GatewayProxy.SkillsItem] as IReadOnlyList<string>);
                        return Task.CompletedTask;
                    }

                    var store = context.RequestServices.GetRequiredService<IOptions<StoreOptions>>().Value;
                    options.ServerInfo = new Implementation { Name = "mcp-store", Title = store.AppName, Version = typeof(McpSetup).Assembly.GetName().Version?.ToString(3) ?? "1.0.0" };
                    if (IsSavedEndpoint(context))
                    {
                        options.ServerInstructions = Instructions + SavedInstructions;
                        SkillsExtension.Register(options, new SkillScope(SavedOnly: true));
                    }
                    else
                    {
                        options.ServerInstructions = Instructions;
                    }

                    return Task.CompletedTask;
                };
            })
            .WithTools<StoreMcpTools>();
        services.Configure<ModelContextProtocol.Server.McpServerOptions>(SkillsExtension.Register);
        return services;
    }
}
