// Custom JSON-RPC methods are how the C# SDK supports protocol extensions; the API is flagged experimental (MCPEXP002).
#pragma warning disable MCPEXP002
using System.Text.Json;
using System.Text.Json.Nodes;
using McpStore.Application.Abstractions;
using McpStore.Application.Access;
using McpStore.Domain.Entities;
using McpStore.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McpStore.Api.Mcp;

/// <summary>
/// MCP Skills extension (<c>io.modelcontextprotocol/skills</c>, SEP-2640) over the store's skill registry:
/// <c>skills/list</c>, <c>skills/get</c>, <c>resources/directory/read</c>, and <c>skill://</c> resources readable
/// with <c>resources/read</c>. Only approved skills are exposed; the latest version is served.
/// </summary>
internal static class SkillsExtension
{
    public const string ExtensionId = "io.modelcontextprotocol/skills";
    public const int PageSize = 50;
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(5);

    /// <summary>Freshness of <c>/mcp/saved</c> results: saving or removing a skill shows up within a minute.</summary>
    public static readonly TimeSpan SavedTtl = TimeSpan.FromMinutes(1);
    // Results depend on the caller (visibility, saved skills): clients and shared caches must not reuse them for others.
    private const string CacheScopeValue = "private";

    public static void Register(McpServerOptions options) => Register(options, SkillScope.All);

    /// <summary>Registers the extension limited to these skills (a gateway server's bundled skills).</summary>
    public static void Register(McpServerOptions options, IReadOnlyCollection<string>? only) => Register(options, new SkillScope(only));

    /// <summary>
    /// Registers the extension (replacing an earlier registration on these options) for <paramref name="scope"/>; skills
    /// are always filtered by what the caller may see.
    /// </summary>
    public static void Register(McpServerOptions options, SkillScope scope)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(scope);
        options.Capabilities ??= new ServerCapabilities();
        options.Capabilities.Extensions ??= new Dictionary<string, object>(StringComparer.Ordinal);
        options.Capabilities.Extensions[ExtensionId] = new JsonObject { ["directoryRead"] = true };
        options.Capabilities.Resources ??= new ResourcesCapability();
        // A new list: the per-session options must not change the handlers of the shared registration.
        options.RequestHandlers = [.. (options.RequestHandlers ?? []).Where(h => h.Method is not ("skills/list" or "skills/get" or "resources/directory/read"))];

        options.RequestHandlers.Add(new McpServerRequestHandler { Method = "skills/list", Handler = (c, ct) => ListAsync(c, scope, ct) });
        options.RequestHandlers.Add(new McpServerRequestHandler { Method = "skills/get", Handler = (c, ct) => GetAsync(c, scope, ct) });
        options.RequestHandlers.Add(new McpServerRequestHandler { Method = "resources/directory/read", Handler = (c, ct) => DirectoryReadAsync(c, scope, ct) });

        options.Handlers.ListResourceTemplatesHandler = (_, _) => ValueTask.FromResult(new ListResourceTemplatesResult { ResourceTemplates = [Template] });
        options.Handlers.ListResourcesHandler = (c, ct) => ListResourcesAsync(c, scope, ct);
        options.Handlers.ReadResourceHandler = (c, ct) => ReadResourceAsync(c, scope, ct);
    }

    /// <summary><c>skill://{name}/{+path}</c>: SKILL.md and supporting files.</summary>
    public static ResourceTemplate Template { get; } = new()
    {
        Name = "skill-file",
        Title = "Agent Skill file",
        UriTemplate = "skill://{name}/{+path}",
        Description = "SKILL.md and supporting files of a published Agent Skill (io.modelcontextprotocol/skills)",
        MimeType = "text/markdown",
    };

    public static bool IsSkillUri(string? uri) => uri?.StartsWith("skill://", StringComparison.Ordinal) == true;

    private static async ValueTask<JsonNode?> ListAsync(RequestContext<JsonNode?> context, SkillScope scope, CancellationToken ct)
    {
        var cursor = context.Params?["cursor"]?.GetValue<string>();
        var offset = 0;
        if (!string.IsNullOrEmpty(cursor) && (!int.TryParse(cursor, out offset) || offset < 0))
        {
            throw new McpProtocolException("Invalid cursor", McpErrorCode.InvalidParams);
        }

        var query = (await VisibleAsync(context, scope, ct)).OrderBy(s => s.Name);
        var total = await query.CountAsync(ct);
        var page = await query.Skip(offset).Take(PageSize).ToListAsync(ct);
        var result = Envelope(scope);
        result["skills"] = new JsonArray(page.Where(s => s.Versions.Count > 0).Select(s => (JsonNode)Entry(s, SkillUris.Latest(s))).ToArray());
        if (offset + PageSize < total)
        {
            result["nextCursor"] = (offset + PageSize).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return result;
    }

    private static async ValueTask<JsonNode?> GetAsync(RequestContext<JsonNode?> context, SkillScope scope, CancellationToken ct)
    {
        var uri = context.Params?["uri"]?.GetValue<string>();
        var (name, path) = SkillUris.Parse(uri);
        if (path is not ("" or "SKILL.md"))
        {
            throw new McpProtocolException($"'{uri}' is not a skill root or SKILL.md URI", McpErrorCode.InvalidParams);
        }

        var skill = await FindAsync(context, scope, name, ct);
        var result = Envelope(scope);
        result["skill"] = Entry(skill, SkillUris.Latest(skill));
        return result;
    }

    private static async ValueTask<JsonNode?> DirectoryReadAsync(RequestContext<JsonNode?> context, SkillScope scope, CancellationToken ct)
    {
        var uri = context.Params?["uri"]?.GetValue<string>();
        var (name, directory) = SkillUris.Parse(uri);
        var skill = await FindAsync(context, scope, name, ct);
        var version = SkillUris.Latest(skill);
        var prefix = directory.Length == 0 ? string.Empty : directory + "/";
        if (directory.Length > 0 && !version.Files.Any(f => f.Path.StartsWith(prefix, StringComparison.Ordinal)))
        {
            throw new McpProtocolException($"'{uri}' is not a directory of skill '{name}'", McpErrorCode.InvalidParams);
        }

        var entries = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var file in version.Files.OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            if (!file.Path.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var relative = file.Path[prefix.Length..];
            var slash = relative.IndexOf('/', StringComparison.Ordinal);
            if (slash >= 0)
            {
                var head = relative[..slash];
                entries.TryAdd(head, new JsonObject
                {
                    ["uri"] = SkillUris.For(name, prefix + head),
                    ["name"] = head,
                    ["mimeType"] = "inode/directory",
                });
                continue;
            }

            var entry = new JsonObject
            {
                ["uri"] = SkillUris.For(name, file.Path),
                ["name"] = relative,
                ["mimeType"] = SkillUris.MimeFor(file.Path),
                ["size"] = file.Size,
            };
            if (file.Path == "SKILL.md")
            {
                entry["title"] = skill.Name;
                entry["description"] = skill.Description;
            }

            entries[relative] = entry;
        }

        var result = Envelope(scope);
        result["resources"] = new JsonArray(entries.Values.Select(e => (JsonNode)e).ToArray());
        return result;
    }

    private static async ValueTask<ListResourcesResult> ListResourcesAsync(RequestContext<ListResourcesRequestParams> context, SkillScope scope, CancellationToken ct)
    {
        var skills = await (await VisibleAsync(context, scope, ct)).OrderBy(s => s.Name).Take(500).ToListAsync(ct);
        return new ListResourcesResult
        {
            CacheScope = CacheScope.Private,
            TimeToLive = TtlFor(scope),
            Resources = skills.Select(s => new Resource
            {
                Uri = SkillUris.For(s.Name, "SKILL.md"),
                Name = s.Name,
                Title = s.Name,
                Description = s.Description,
                MimeType = "text/markdown",
            }).ToList(),
        };
    }

    private static async ValueTask<ReadResourceResult> ReadResourceAsync(RequestContext<ReadResourceRequestParams> context, SkillScope scope, CancellationToken ct)
    {
        var uri = context.Params?.Uri;
        var (name, path) = SkillUris.Parse(uri);
        var skill = await FindAsync(context, scope, name, ct);
        var file = SkillUris.Latest(skill).Files.FirstOrDefault(f => f.Path == path)
            ?? throw new McpProtocolException($"File '{path}' not found in skill '{name}'", McpErrorCode.ResourceNotFound);
        var canonical = SkillUris.For(name, file.Path);
        var mime = SkillUris.MimeFor(file.Path);
        ResourceContents contents = file.IsBinary
            ? BlobResourceContents.FromBytes(file.GetBytes(), canonical, mime)
            : new TextResourceContents { Uri = canonical, MimeType = mime, Text = file.Content };
        return new ReadResourceResult { Contents = [contents], CacheScope = CacheScope.Private, TimeToLive = TtlFor(scope) };
    }

    /// <summary>The spec <c>Skill</c> object: uri, verbatim frontmatter and the complete resources list.</summary>
    internal static JsonObject Entry(SkillEntity skill, SkillVersionEntity version)
    {
        var frontmatter = version.Frontmatter.DeepClone().AsObject();
        if (!frontmatter.ContainsKey("name"))
        {
            frontmatter["name"] = skill.Name;
        }

        if (!frontmatter.ContainsKey("description"))
        {
            frontmatter["description"] = skill.Description;
        }

        return new JsonObject
        {
            ["uri"] = SkillUris.For(skill.Name, "SKILL.md"),
            ["frontmatter"] = frontmatter,
            ["resources"] = new JsonArray(version.Files.OrderBy(f => f.Path, StringComparer.Ordinal).Select(f => (JsonNode)new JsonObject
            {
                ["uri"] = SkillUris.For(skill.Name, f.Path),
                ["digest"] = SkillUris.Digest(f.GetBytes()),
                ["size"] = f.Size,
            }).ToArray()),
            ["_meta"] = new JsonObject
            {
                ["io.modelcontextprotocol.skills/version"] = version.Version,
                ["io.modelcontextprotocol.skills/installCount"] = skill.InstallCount,
            },
        };
    }

    private static JsonObject Envelope(SkillScope scope) => new()
    {
        ["resultType"] = "complete",
        ["ttlMs"] = (long)TtlFor(scope).TotalMilliseconds,
        ["cacheScope"] = CacheScopeValue,
    };

    private static TimeSpan TtlFor(SkillScope scope) => scope.SavedOnly ? SavedTtl : Ttl;

    private static IServiceProvider Services(MessageContext context) =>
        context.Services ?? throw new InvalidOperationException("No request services");

    /// <summary>
    /// Skills the caller may see (public approved, owned, shared, or all for admins), limited to the scope's names. With
    /// <see cref="SkillScope.SavedOnly"/>, listings keep only the caller's saved skills (lookups still find any visible one).
    /// </summary>
    private static async Task<IQueryable<SkillEntity>> VisibleAsync(MessageContext context, SkillScope scope, CancellationToken ct)
    {
        var services = Services(context);
        var db = services.GetRequiredService<IStoreDbContext>();
        var viewer = await db.ViewerAsync(services.GetRequiredService<ICurrentUser>(), ct);
        var skills = db.Skills.AsNoTracking().Include(s => s.Versions).ThenInclude(v => v.Files).VisibleTo(db, viewer);
        if (scope.Names is not null)
        {
            var names = scope.Names.ToList();
            skills = skills.Where(s => names.Contains(s.Name));
        }

        if (scope.SavedOnly)
        {
            var userId = viewer.UserId;
            skills = skills.Where(s => db.Installs.Any(i => i.UserId == userId && i.TargetType == InstallTarget.Skill && i.TargetId == s.Id));
        }

        return skills;
    }

    private static async Task<SkillEntity> FindAsync(MessageContext context, SkillScope scope, string name, CancellationToken ct) =>
        await (await VisibleAsync(context, scope with { SavedOnly = false }, ct)).FirstOrDefaultAsync(s => s.Name == name, ct)
        ?? throw new McpProtocolException($"Unknown skill '{name}'", McpErrorCode.InvalidParams);

    internal static string Serialize(JsonNode node) => node.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
}

/// <summary>
/// Which skills the extension serves: <see cref="Names"/> limits them (a gateway server's bundled skills);
/// <see cref="SavedOnly"/> lists only the caller's saved skills (<c>/mcp/saved</c>), which is about what the agent sees
/// in its list, not access: <c>skills/get</c> and reads still find every skill the caller may see.
/// </summary>
public sealed record SkillScope(IReadOnlyCollection<string>? Names = null, bool SavedOnly = false)
{
    public static SkillScope All { get; } = new();
}
