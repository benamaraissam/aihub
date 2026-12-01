using McpStore.Application.Abstractions;
using McpStore.Application.Access;
using McpStore.Application.Exceptions;
using McpStore.Domain.Enums;
using McpStore.Infrastructure.Gateway;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpStore.Api.Mcp;

/// <summary>
/// Turns the per-request MCP server options into a proxy for a gateway upstream: the front side is the SDK's
/// Streamable HTTP server (any protocol revision, behind store OAuth); every request is forwarded to the upstream
/// client session with plain parameters (the 2026 per-request <c>_meta</c> envelope never leaks upstream).
/// </summary>
internal static class GatewayProxy
{
    public const string UpstreamItem = "mcp-store.gateway.upstream";

    /// <summary>Marks the <c>/gateway/{slug}/mcp</c> endpoints.</summary>
    public sealed class EndpointMarker;

    /// <summary>
    /// Resolves (and lazily starts) the upstream before the MCP transport handles the request. The caller must be able to
    /// see the server (public, owner, shared with them or their team, admin).
    /// </summary>
    public static async Task ResolveUpstreamAsync(HttpContext context, Func<Task> next)
    {
        if (context.GetEndpoint()?.Metadata.GetMetadata<EndpointMarker>() is null)
        {
            await next();
            return;
        }

        var slug = context.Request.RouteValues["slug"] as string ?? string.Empty;
        var db = context.RequestServices.GetRequiredService<IStoreDbContext>();
        var user = context.RequestServices.GetRequiredService<ICurrentUser>();
        var server = await db.Servers.AsNoTracking().FirstOrDefaultAsync(s => s.Slug == slug, context.RequestAborted)
            ?? throw new NotFoundException("Unknown server");
        var access = await db.AccessAsync(await db.ViewerAsync(user, context.RequestAborted), server, context.RequestAborted);
        access.Ensure(AccessLevel.Viewer, "Unknown server");
        var perUser = server.Connection?.RequiresUserCredential == true;
        var manager = context.RequestServices.GetRequiredService<GatewayManager>();
        context.Items[UpstreamItem] = await manager.GetAsync(server.Slug, perUser ? user.UserId : null, context.RequestAborted);
        await next();
    }

    public static void Configure(McpServerOptions options, GatewayUpstream upstream, GatewayManager manager)
    {
        var client = upstream.Client;
        var caps = client.ServerCapabilities;
        options.ToolCollection?.Clear();
        options.ResourceCollection?.Clear();
        options.PromptCollection?.Clear();
#pragma warning disable MCPEXP002 // removing the store's skills-extension methods
        options.RequestHandlers?.Clear();
#pragma warning restore MCPEXP002
        options.Capabilities = new ServerCapabilities();
        options.ServerInfo = client.ServerInfo is { } info ? new Implementation { Name = info.Name, Title = info.Title, Version = info.Version } : new Implementation { Name = upstream.Slug, Version = "0" };
        options.ServerInstructions = client.ServerInstructions;

        var h = options.Handlers;
        h.ListToolsHandler = null;
        h.CallToolHandler = null;
        h.ListResourcesHandler = null;
        h.ListResourceTemplatesHandler = null;
        h.ReadResourceHandler = null;
        h.ListPromptsHandler = null;
        h.GetPromptHandler = null;
        h.CompleteHandler = null;

        if (caps.Tools is not null)
        {
            options.Capabilities.Tools = new ToolsCapability();
            h.ListToolsHandler = (ctx, ct) => Forward(manager, upstream, () => client.ListToolsAsync(new ListToolsRequestParams { Cursor = ctx.Params?.Cursor }, ct));
            h.CallToolHandler = (ctx, ct) => Forward(manager, upstream, () => client.CallToolAsync(
                new CallToolRequestParams { Name = ctx.Params?.Name ?? string.Empty, Arguments = ctx.Params?.Arguments }, ct));
        }

        if (caps.Resources is not null)
        {
            options.Capabilities.Resources = new ResourcesCapability();
            h.ListResourcesHandler = (ctx, ct) => Forward(manager, upstream, () => client.ListResourcesAsync(new ListResourcesRequestParams { Cursor = ctx.Params?.Cursor }, ct));
            h.ListResourceTemplatesHandler = (ctx, ct) => Forward(manager, upstream, () => client.ListResourceTemplatesAsync(new ListResourceTemplatesRequestParams { Cursor = ctx.Params?.Cursor }, ct));
            h.ReadResourceHandler = (ctx, ct) => Forward(manager, upstream, () => client.ReadResourceAsync(new ReadResourceRequestParams { Uri = ctx.Params?.Uri ?? string.Empty }, ct));
        }

        if (caps.Prompts is not null)
        {
            options.Capabilities.Prompts = new PromptsCapability();
            h.ListPromptsHandler = (ctx, ct) => Forward(manager, upstream, () => client.ListPromptsAsync(new ListPromptsRequestParams { Cursor = ctx.Params?.Cursor }, ct));
            h.GetPromptHandler = (ctx, ct) => Forward(manager, upstream, () => client.GetPromptAsync(
                new GetPromptRequestParams { Name = ctx.Params?.Name ?? string.Empty, Arguments = ctx.Params?.Arguments }, ct));
        }

        if (caps.Completions is not null)
        {
            options.Capabilities.Completions = new CompletionsCapability();
            h.CompleteHandler = (ctx, ct) => Forward(manager, upstream, () => client.CompleteAsync(ctx.Params!, ct));
        }
    }

    private static async ValueTask<T> Forward<T>(GatewayManager manager, GatewayUpstream upstream, Func<ValueTask<T>> call)
    {
        try
        {
            return await call();
        }
        catch (McpProtocolException)
        {
            throw; // upstream JSON-RPC error: relay as-is
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException or McpException)
        {
            await manager.ReportFailureAsync(upstream, ex);
            throw new McpException($"Upstream server '{upstream.Slug}' failed: {ex.Message}", ex);
        }
    }
}
