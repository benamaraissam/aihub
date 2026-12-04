using McpStore.Api.Authentication;
using McpStore.Application.Abstractions;
using McpStore.Application.Access;
using McpStore.Application.Auth;
using McpStore.Application.Exceptions;
using McpStore.Application.Registry;
using McpStore.Domain.Enums;
using McpStore.Infrastructure.Gateway;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpStore.Api.Mcp;

/// <summary>
/// Turns the per-request MCP server options into a proxy for a gateway upstream: the front side is the SDK's
/// Streamable HTTP server (any protocol revision, behind store OAuth); every request is forwarded to the upstream
/// client session with plain parameters (the 2026 per-request <c>_meta</c> envelope never leaks upstream).
/// </summary>
internal static partial class GatewayProxy
{
    public const string UpstreamItem = "mcp-store.gateway.upstream";

    /// <summary>Names of the Agent Skills bundled with the server (its latest version), served next to its tools.</summary>
    public const string SkillsItem = "mcp-store.gateway.skills";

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
        var server = await db.Servers.AsNoTracking().Include(s => s.Versions).FirstOrDefaultAsync(s => s.Slug == slug, context.RequestAborted)
            ?? throw new NotFoundException("Unknown server");
        var access = await db.AccessAsync(await db.ViewerAsync(user, context.RequestAborted), server, context.RequestAborted);
        access.Ensure(AccessLevel.Viewer, "Unknown server");
        // Headers the server expects from each user's client are forwarded, never stored; a session then belongs to one user.
        var secrets = context.RequestServices.GetRequiredService<ISecretProtector>();
        var forwarded = ClientHeaders.For(server, server.LatestVersion, secrets.Unprotect(server.GatewaySecretsProtected).Keys);
        GatewayClientHeaders.Current = forwarded.Count == 0 ? null : CollectClientHeaders(context.Request.Headers, forwarded);
        GatewayCaller.Current = ProviderToken(context, user);
        var log = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("McpStore.Api.Mcp.Gateway");
        if (forwarded.Count > 0)
        {
            // Names only: the values are the user's credentials.
            var received = GatewayClientHeaders.Current!;
            var missing = forwarded.Where(n => !received.ContainsKey(n)).Select(ClientHeaders.ClientName).ToList();
            if (missing.Count > 0)
            {
                LogClientHeadersMissing(log, server.Slug, user.UserId, string.Join(", ", missing), received.Count == 0 ? "none" : string.Join(", ", received.Keys.Select(ClientHeaders.ClientName)));
            }
            else
            {
                LogClientHeadersForwarded(log, server.Slug, user.UserId, string.Join(", ", received.Keys.Select(ClientHeaders.ClientName)));
            }
        }

        LogCaller(
            log,
            server.Slug,
            user.UserId,
            user.TokenKind,
            GatewayCaller.Current is { } caller ? $"{caller.Provider}, expires {caller.ExpiresAt:O}" : "none",
            server.Connection?.Mode.ToString() ?? "None");
        var perUser = server.Connection?.PerUserSession == true || forwarded.Count > 0;
        var manager = context.RequestServices.GetRequiredService<GatewayManager>();
        try
        {
            context.Items[UpstreamItem] = await manager.GetAsync(server.Slug, perUser ? user.UserId : null, context.RequestAborted);
        }
        catch (AccountNotConnectedException ex) when (user.TokenKind == TokenKinds.OAuth)
        {
            // A 401 challenge makes the MCP client sign in again (its refresh is refused too): the store chains the
            // server's authorization into that sign-in. Personal access tokens keep the 409 with the link.
            throw new UnauthorizedException(ex.Message);
        }

        context.Items[SkillsItem] = (IReadOnlyList<string>)(server.LatestVersion?.BundledSkills ?? []);
        await next();
    }

    /// <summary>
    /// The caller's own provider token (a client app that signed the user in with its own registration and a permission
    /// on the store's API): On-Behalf-Of exchanges it directly. Only tokens the provider schemes validated (kind
    /// <c>jwt</c>); store sessions, store OAuth tokens and personal access tokens are not provider tokens.
    /// </summary>
    private static CallerProviderToken? ProviderToken(HttpContext context, ICurrentUser user)
    {
        var header = context.Request.Headers.Authorization.ToString();
        if (user.TokenKind != TokenKinds.Jwt || user.UserId is not { } userId || !header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var token = header["Bearer ".Length..].Trim();
        try
        {
            var jwt = new JsonWebToken(token);
            var provider = context.RequestServices.GetRequiredService<AuthProviderRegistry>().ForIssuer(jwt.Issuer);
            return provider is null ? null : new CallerProviderToken(userId, provider.Name, token, new DateTimeOffset(jwt.ValidTo, TimeSpan.Zero));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    /// <summary>The declared headers present on the client's request (upstream <c>Authorization</c> from <c>X-Upstream-Authorization</c>).</summary>
    internal static IReadOnlyDictionary<string, string> CollectClientHeaders(IHeaderDictionary request, IReadOnlyList<string> names)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            var value = request[ClientHeaders.ClientName(name)].ToString();
            if (value.Length > 0 && !value.Contains('\r', StringComparison.Ordinal) && !value.Contains('\n', StringComparison.Ordinal))
            {
                values[name] = value;
            }
        }

        return values;
    }

    public static void Configure(McpServerOptions options, GatewayUpstream upstream, GatewayManager manager, IReadOnlyList<string>? skills = null)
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

        if (skills is { Count: > 0 })
        {
            AddSkills(options, skills);
        }
    }

    /// <summary>
    /// Serves the server's bundled Agent Skills on its gateway endpoint (Skills extension and <c>skill://</c> resources),
    /// next to the upstream's own resources: one URL gives the agent the tools and the instructions to use them.
    /// </summary>
    private static void AddSkills(McpServerOptions options, IReadOnlyList<string> skills)
    {
        var h = options.Handlers;
        var upstreamList = h.ListResourcesHandler;
        var upstreamTemplates = h.ListResourceTemplatesHandler;
        var upstreamRead = h.ReadResourceHandler;
        SkillsExtension.Register(options, skills);
        var skillList = h.ListResourcesHandler!;
        var skillRead = h.ReadResourceHandler!;

        // First page: the skills, then the upstream's first page; later pages (upstream cursors) go upstream only.
        h.ListResourcesHandler = async (ctx, ct) =>
        {
            if (ctx.Params?.Cursor is { Length: > 0 } && upstreamList is not null)
            {
                return await upstreamList(ctx, ct);
            }

            var own = await skillList(ctx, ct);
            if (upstreamList is null)
            {
                return own;
            }

            var theirs = await upstreamList(ctx, ct);
            return new ListResourcesResult { Resources = [.. own.Resources, .. theirs.Resources], NextCursor = theirs.NextCursor };
        };
        h.ListResourceTemplatesHandler = async (ctx, ct) =>
        {
            if (upstreamTemplates is null)
            {
                return new ListResourceTemplatesResult { ResourceTemplates = [SkillsExtension.Template] };
            }

            var theirs = await upstreamTemplates(ctx, ct);
            return ctx.Params?.Cursor is { Length: > 0 }
                ? theirs
                : new ListResourceTemplatesResult { ResourceTemplates = [SkillsExtension.Template, .. theirs.ResourceTemplates], NextCursor = theirs.NextCursor };
        };
        h.ReadResourceHandler = (ctx, ct) => SkillsExtension.IsSkillUri(ctx.Params?.Uri) || upstreamRead is null ? skillRead(ctx, ct) : upstreamRead(ctx, ct);

        var list = string.Join(", ", skills.Select(n => $"{n} (skill://{n}/SKILL.md)"));
        var note = $"Agent Skills for this server: {list}. Read a skill's SKILL.md with resources/read (or skills/get) before using the related tools.";
        options.ServerInstructions = string.IsNullOrWhiteSpace(options.ServerInstructions) ? note : options.ServerInstructions + "\n\n" + note;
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "Gateway {Slug}: caller {UserId} did not send the declared header(s) {Missing} (received: {Received}). Set them in the MCP client config; a proxy in front of the store may also drop them (nginx drops headers with underscores unless underscores_in_headers is on)")]
    private static partial void LogClientHeadersMissing(ILogger logger, string slug, Guid? userId, string missing, string received);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Gateway {Slug}: forwarding the header(s) {Headers} of caller {UserId} to the server")]
    private static partial void LogClientHeadersForwarded(ILogger logger, string slug, Guid? userId, string headers);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Gateway {Slug}: caller {UserId} signed in with a {TokenKind} token; provider token for On-Behalf-Of: {ProviderToken}; connection {Mode}")]
    private static partial void LogCaller(ILogger logger, string slug, Guid? userId, string tokenKind, string providerToken, string mode);
}
