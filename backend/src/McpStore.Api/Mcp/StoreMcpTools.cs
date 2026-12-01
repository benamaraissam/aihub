using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Nodes;
using McpStore.Application.Abstractions;
using McpStore.Application.Access;
using McpStore.Application.Options;
using McpStore.Application.Registry;
using McpStore.Domain.Entities;
using McpStore.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace McpStore.Api.Mcp;

/// <summary>Convenience tools of the store MCP server (for hosts without skills-extension support).</summary>
[McpServerToolType]
public sealed class StoreMcpTools
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    /// <summary>Full-text search over published MCP servers.</summary>
    [McpServerTool(Name = "search_servers", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Full-text search over published MCP servers (title, summary, reverse-DNS name, tags).")]
    public static async Task<JsonArray> SearchServers(
        IStoreDbContext db,
        ICurrentUser user,
        [Description("Search text; empty lists the most installed servers.")] string query = "",
        [Description("Maximum number of results (1-50).")] int limit = 10,
        CancellationToken cancellationToken = default)
    {
        var viewer = await db.ViewerAsync(user, cancellationToken);
        var q = db.Servers.AsNoTracking().Include(s => s.Versions).VisibleTo(db, viewer);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var like = $"%{query.Trim().ToLowerInvariant()}%";
            q = q.Where(s => EF.Functions.Like(s.Title.ToLower(), like) || EF.Functions.Like(s.Summary.ToLower(), like)
                || EF.Functions.Like(s.Name.ToLower(), like) || EF.Functions.Like(s.TagIndex, like));
        }

        var rows = await q.OrderByDescending(s => s.InstallCount).Take(Math.Clamp(limit, 1, 50)).ToListAsync(cancellationToken);
        return new JsonArray(rows.Select(s => (JsonNode)Summary(s)).ToArray());
    }

    /// <summary>A server's manifest, README and client configs.</summary>
    [McpServerTool(Name = "get_server", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Get a server's full manifest (server.json), README and ready-to-use client configs (remote-first).")]
    public static async Task<JsonObject> GetServer(
        IStoreDbContext db,
        ICurrentUser user,
        IOptions<StoreOptions> store,
        [Description("Reverse-DNS name (io.github.acme/weather) or slug.")] string name,
        CancellationToken cancellationToken = default)
    {
        var viewer = await db.ViewerAsync(user, cancellationToken);
        var server = await db.Servers.AsNoTracking().Include(s => s.Versions).VisibleTo(db, viewer)
            .FirstOrDefaultAsync(s => s.Name == name || s.Slug == name, cancellationToken)
            ?? throw new McpException($"Unknown server '{name}'");
        var latest = server.LatestVersion ?? throw new McpException($"Server '{name}' has no version");
        var result = Summary(server);
        result["readme"] = server.Readme;
        result["server_json"] = RegistryExport.ServerJson(server, latest, store.Value);
        result["client_configs"] = RegistryExport.ClientConfigs(server, latest, store.Value);
        result["oauth"] = server.OAuthMetadata is null ? null : JsonSerializer.SerializeToNode(server.OAuthMetadata, Json);
        return result;
    }

    /// <summary>Search skills.</summary>
    [McpServerTool(Name = "search_skills", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Search published Agent Skills by name, description or tag.")]
    public static async Task<JsonArray> SearchSkills(
        IStoreDbContext db,
        ICurrentUser user,
        [Description("Search text; empty lists the most installed skills.")] string query = "",
        [Description("Maximum number of results (1-50).")] int limit = 10,
        CancellationToken cancellationToken = default)
    {
        var viewer = await db.ViewerAsync(user, cancellationToken);
        var q = db.Skills.AsNoTracking().VisibleTo(db, viewer);
        if (!string.IsNullOrWhiteSpace(query))
        {
            var like = $"%{query.Trim().ToLowerInvariant()}%";
            q = q.Where(s => EF.Functions.Like(s.Name.ToLower(), like) || EF.Functions.Like(s.Description.ToLower(), like) || EF.Functions.Like(s.TagIndex, like));
        }

        var rows = await q.OrderByDescending(s => s.InstallCount).Take(Math.Clamp(limit, 1, 50)).ToListAsync(cancellationToken);
        return new JsonArray(rows.Select(s => (JsonNode)new JsonObject
        {
            ["name"] = s.Name,
            ["description"] = s.Description,
            ["tags"] = new JsonArray(s.Tags.Select(t => (JsonNode)t).ToArray()),
            ["installs"] = s.InstallCount,
            ["uri"] = SkillUris.For(s.Name, "SKILL.md"),
        }).ToArray());
    }

    /// <summary>Load a skill.</summary>
    [McpServerTool(Name = "get_skill", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Load a skill: frontmatter metadata, SKILL.md instructions and the list of bundled files.")]
    public static async Task<JsonObject> GetSkill(
        IStoreDbContext db,
        ICurrentUser user,
        IOptions<StoreOptions> store,
        [Description("Skill name, e.g. pdf-processing.")] string name,
        [Description("Version; latest when omitted.")] string? version = null,
        CancellationToken cancellationToken = default)
    {
        var (skill, v) = await SkillVersionAsync(db, user, name, version, cancellationToken);
        return new JsonObject
        {
            ["name"] = skill.Name,
            ["description"] = skill.Description,
            ["version"] = v.Version,
            ["license"] = skill.License,
            ["allowed_tools"] = new JsonArray(v.AllowedTools.Select(t => (JsonNode)t).ToArray()),
            ["compatibility"] = v.Compatibility,
            ["metadata"] = v.Frontmatter["metadata"]?.DeepClone() ?? new JsonObject(),
            ["instructions"] = v.BodyMarkdown,
            ["files"] = new JsonArray(v.Files.OrderBy(f => f.Path, StringComparer.Ordinal).Select(f => (JsonNode)new JsonObject
            {
                ["path"] = f.Path,
                ["size"] = f.Size,
                ["binary"] = f.IsBinary,
                ["uri"] = SkillUris.For(skill.Name, f.Path),
            }).ToArray()),
            ["download_url"] = $"{store.Value.PublicBase}/api/skills/{skill.Name}/download?version={Uri.EscapeDataString(v.Version)}",
        };
    }

    /// <summary>Read one file of a skill.</summary>
    [McpServerTool(Name = "read_skill_file", ReadOnly = true, Idempotent = true, OpenWorld = false)]
    [Description("Read one file of a skill (SKILL.md, scripts/, references/, assets/). Binary files return base64.")]
    public static async Task<JsonObject> ReadSkillFile(
        IStoreDbContext db,
        ICurrentUser user,
        [Description("Skill name.")] string name,
        [Description("Relative path, e.g. scripts/extract_text.py.")] string path,
        [Description("Version; latest when omitted.")] string? version = null,
        CancellationToken cancellationToken = default)
    {
        var (_, v) = await SkillVersionAsync(db, user, name, version, cancellationToken);
        var file = v.Files.FirstOrDefault(f => f.Path == path) ?? throw new McpException($"File '{path}' not found in skill '{name}'");
        return new JsonObject { ["path"] = file.Path, ["binary"] = file.IsBinary, ["content"] = file.Content };
    }

    private static JsonObject Summary(ServerEntity s)
    {
        var latest = s.LatestVersion;
        return new JsonObject
        {
            ["name"] = s.Name,
            ["slug"] = s.Slug,
            ["title"] = s.Title,
            ["summary"] = s.Summary,
            ["auth_type"] = RegistryExport.EnumValue(s.AuthType),
            ["tags"] = new JsonArray(s.Tags.Select(t => (JsonNode)t).ToArray()),
            ["installs"] = s.InstallCount,
            ["rating"] = s.RatingAvg,
            ["latest_version"] = latest?.Version,
            ["transport"] = latest is null ? null : RegistryExport.EnumValue(latest.Transport),
            ["gateway"] = s.GatewayEnabled,
            ["tools"] = new JsonArray((latest?.Tools ?? []).Select(t => (JsonNode)t.Name).ToArray()),
        };
    }

    private static async Task<(SkillEntity Skill, SkillVersionEntity Version)> SkillVersionAsync(IStoreDbContext db, ICurrentUser user, string name, string? version, CancellationToken ct)
    {
        var viewer = await db.ViewerAsync(user, ct);
        var skill = await db.Skills.AsNoTracking().Include(s => s.Versions).ThenInclude(v => v.Files).VisibleTo(db, viewer)
            .FirstOrDefaultAsync(s => s.Name == name, ct)
            ?? throw new McpException($"Unknown skill '{name}'");
        var v = (string.IsNullOrEmpty(version) ? skill.LatestVersion : skill.Versions.FirstOrDefault(x => x.Version == version))
            ?? throw new McpException($"Unknown version '{version}' for skill '{name}'");
        return (skill, v);
    }
}
