using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using McpStore.Application.Options;
using McpStore.Application.Registry;
using McpStore.Domain.Entities;

namespace McpStore.Application.Marketplace;

/// <summary>
/// Claude Code / VS Code plugin marketplace generation. Every approved skill and every server reachable over HTTP
/// (its own Streamable HTTP endpoint or the store gateway) becomes a plugin; stdio-only servers are not offered since
/// clients never install packages locally. MCP plugins are remote-only (<c>type: "http"</c>).
/// </summary>
public static partial class MarketplaceBuilder
{
    public const string RepositoryName = "marketplace.git";
    public const string Schema = "https://anthropic.com/claude-code/marketplace.schema.json";

    /// <summary>Kind marker (first tag / keyword, <c>metadata.kind</c>) so clients can tell MCP servers from skills.</summary>
    public const string McpServerKind = "mcp-server";

    public const string SkillKind = "skill";

    private static readonly DateTimeOffset ZipEpoch = new(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly string[] ReservedPrefixes = ["claude-", "anthropic-", "anthropics-", "cc-plugin-"];

    private static readonly JsonSerializerOptions Pretty = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [GeneratedRegex("[^A-Za-z0-9._-]+")]
    private static partial Regex UnsafeChars();

    public static string PluginName(string raw)
    {
        var name = UnsafeChars().Replace(raw, "-").Trim('-');
        return ReservedPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase)) ? "store-" + name : name;
    }

    public static string ServerPluginName(ServerEntity server)
    {
        ArgumentNullException.ThrowIfNull(server);
        return PluginName(server.Slug);
    }

    public static string SkillPluginName(SkillEntity skill)
    {
        ArgumentNullException.ThrowIfNull(skill);
        return PluginName($"skill-{skill.Name}");
    }

    /// <summary>
    /// <c>mcpServers</c> block (remote-only) or <c>null</c> when the server has no HTTP endpoint. Behind the gateway,
    /// <paramref name="clientHeaders"/> are the headers each user sends (see <see cref="ClientHeaders"/>): the plugin reads
    /// them from environment variables (<see cref="HeaderVariable"/>), since a plugin cannot prompt for them.
    /// </summary>
    public static JsonObject? McpServersBlock(ServerEntity server, ServerVersionEntity version, StoreOptions store, IReadOnlyList<string>? clientHeaders = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(version);
        var endpoint = RegistryExport.RemoteEndpointFor(server, version, store);
        if (endpoint is null)
        {
            return null;
        }

        var block = new JsonObject { ["type"] = endpoint.Transport, ["url"] = endpoint.Url };
        if (version.Headers.Count > 0 && !string.IsNullOrEmpty(version.RemoteUrl) && !server.GatewayEnabled)
        {
            block["headers"] = new JsonObject(version.Headers.Select(h =>
                new KeyValuePair<string, JsonNode?>(h.Name, h.Value ?? "${" + h.Name + "}")));
        }
        else if (server.GatewayEnabled && clientHeaders is { Count: > 0 })
        {
            block["headers"] = new JsonObject(clientHeaders.Select(n =>
                new KeyValuePair<string, JsonNode?>(ClientHeaders.ClientName(n), "${" + HeaderVariable(n) + "}")));
        }

        return new JsonObject { [server.Slug] = block };
    }

    /// <summary>Environment variable a plugin reads a client header from: <c>X-PAT</c> → <c>X_PAT</c>.</summary>
    public static string HeaderVariable(string header)
    {
        ArgumentNullException.ThrowIfNull(header);
        return string.Concat(header.Trim().Select(c => char.IsAsciiLetterOrDigit(c) ? char.ToUpperInvariant(c) : '_'));
    }

    public static byte[] ServerPluginArchive(ServerEntity server, ServerVersionEntity version, StoreOptions store, IReadOnlyList<string>? clientHeaders = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(store);
        var manifest = Manifest(ServerPluginName(server), ServerDescription(server), version.Version, Author(server.Owner));
        manifest["homepage"] = server.Homepage ?? server.RepositoryUrl ?? store.PublicBase;
        if (server.License is not null)
        {
            manifest["license"] = server.License;
        }

        manifest["keywords"] = KindTags(McpServerKind, server.Tags);
        manifest["mcpServers"] = McpServersBlock(server, version, store, clientHeaders) ?? new JsonObject();
        return DeterministicZip(new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            [".claude-plugin/plugin.json"] = Json(manifest),
            ["README.md"] = Encoding.UTF8.GetBytes(string.IsNullOrEmpty(server.Readme) ? $"# {server.Title}\n\n{server.Summary}\n" : server.Readme),
        });
    }

    public static byte[] SkillPluginArchive(SkillEntity skill, SkillVersionEntity version)
    {
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(version);
        var manifest = Manifest(SkillPluginName(skill), SkillDescription(skill), version.Version, Author(skill.Owner));
        if (skill.License is not null)
        {
            manifest["license"] = skill.License;
        }

        manifest["keywords"] = KindTags(SkillKind, skill.Tags);
        manifest["skills"] = new JsonArray($"./skills/{skill.Name}");
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal) { [".claude-plugin/plugin.json"] = Json(manifest) };
        var executable = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in version.Files)
        {
            var path = $"skills/{skill.Name}/{f.Path}";
            files[path] = f.GetBytes();
            if (f.Executable)
            {
                executable.Add(path);
            }
        }

        return DeterministicZip(files, executable);
    }

    /// <summary>
    /// The marketplace document. With <paramref name="relativeSources"/> (git repository) plugin sources are
    /// <c>./plugins/&lt;name&gt;</c>; otherwise they are archives served by the store with their sha256.
    /// <paramref name="clientHeaders"/> gives the headers each user sends to a server behind the gateway.
    /// </summary>
    public static JsonObject Document(
        IEnumerable<(ServerEntity Server, ServerVersionEntity Version)> servers,
        IEnumerable<(SkillEntity Skill, SkillVersionEntity Version)> skills,
        StoreOptions store,
        bool relativeSources,
        Func<ServerEntity, ServerVersionEntity, IReadOnlyList<string>>? clientHeaders = null)
    {
        ArgumentNullException.ThrowIfNull(servers);
        ArgumentNullException.ThrowIfNull(skills);
        ArgumentNullException.ThrowIfNull(store);
        var plugins = new JsonArray();
        foreach (var (server, version) in servers)
        {
            var headers = clientHeaders?.Invoke(server, version);
            var block = McpServersBlock(server, version, store, headers);
            if (block is null)
            {
                continue;
            }

            var name = ServerPluginName(server);
            plugins.Add(new JsonObject
            {
                ["name"] = name,
                ["displayName"] = $"MCP · {server.Title}",
                ["description"] = ServerDescription(server),
                ["version"] = version.Version,
                ["category"] = server.Category?.Slug ?? "mcp-servers",
                ["tags"] = KindTags(McpServerKind, server.Tags),
                ["source"] = relativeSources
                    ? $"./plugins/{name}"
                    : new JsonObject
                    {
                        ["source"] = "archive",
                        ["url"] = $"{store.PublicBase}/api/plugins/servers/{server.Slug}.zip",
                        ["sha256"] = Sha256(ServerPluginArchive(server, version, store, headers)),
                    },
                ["mcpServers"] = block,
                ["metadata"] = new JsonObject
                {
                    ["kind"] = McpServerKind,
                    ["registryName"] = server.Name,
                    ["authType"] = RegistryExport.EnumValue(server.AuthType),
                    ["transport"] = "streamable-http",
                    ["hostedByStore"] = server.GatewayEnabled,
                    ["homepage"] = $"{store.FrontendBase}/servers/{server.Slug}",
                },
            });
        }

        foreach (var (skill, version) in skills)
        {
            var name = SkillPluginName(skill);
            plugins.Add(new JsonObject
            {
                ["name"] = name,
                ["displayName"] = $"Skill · {skill.Name}",
                ["description"] = SkillDescription(skill),
                ["version"] = version.Version,
                ["category"] = "skills",
                ["tags"] = KindTags(SkillKind, skill.Tags),
                ["source"] = relativeSources
                    ? $"./plugins/{name}"
                    : new JsonObject
                    {
                        ["source"] = "archive",
                        ["url"] = $"{store.PublicBase}/api/plugins/skills/{skill.Name}.zip",
                        ["sha256"] = Sha256(SkillPluginArchive(skill, version)),
                    },
                ["metadata"] = new JsonObject { ["kind"] = SkillKind, ["homepage"] = $"{store.FrontendBase}/skills/{skill.Name}" },
            });
        }

        return new JsonObject
        {
            ["$schema"] = Schema,
            ["name"] = store.MarketplaceName,
            ["description"] = $"{store.AppName}: MCP servers and Agent Skills published on {store.PublicBase}",
            ["owner"] = new JsonObject { ["name"] = store.AppName, ["url"] = store.FrontendBase },
            ["metadata"] = new JsonObject { ["version"] = "1", ["description"] = "Generated dynamically from approved publications" },
            ["plugins"] = plugins,
        };
    }

    /// <summary>Content of the git marketplace repository (path → bytes).</summary>
    public static SortedDictionary<string, byte[]> RepositoryTree(
        IReadOnlyList<(ServerEntity Server, ServerVersionEntity Version)> servers,
        IReadOnlyList<(SkillEntity Skill, SkillVersionEntity Version)> skills,
        StoreOptions store,
        Func<ServerEntity, ServerVersionEntity, IReadOnlyList<string>>? clientHeaders = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        var doc = Document(servers, skills, store, relativeSources: true, clientHeaders);
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        var serverByName = servers.ToDictionary(s => ServerPluginName(s.Server), StringComparer.Ordinal);
        var skillByName = skills.ToDictionary(s => SkillPluginName(s.Skill), StringComparer.Ordinal);
        var gitUrl = $"{store.PublicBase}/{RepositoryName}";
        foreach (var plugin in doc["plugins"]!.AsArray().Select(p => p!.AsObject()))
        {
            var name = plugin["name"]!.GetValue<string>();
            var folder = plugin["source"]!.GetValue<string>()[2..];
            var manifest = new JsonObject
            {
                ["name"] = name,
                ["description"] = plugin["description"]!.GetValue<string>(),
                ["version"] = plugin["version"]!.GetValue<string>(),
                ["author"] = doc["owner"]!.DeepClone(),
                ["keywords"] = plugin["tags"]!.DeepClone(),
                ["homepage"] = plugin["metadata"]!["homepage"]!.GetValue<string>(),
            };
            string readme;
            if (plugin["mcpServers"] is JsonObject block)
            {
                manifest["mcpServers"] = block.DeepClone();
                files[$"{folder}/.mcp.json"] = Json(new JsonObject { ["mcpServers"] = block.DeepClone() });
                var (server, version) = serverByName[name];
                if (server.License is not null)
                {
                    manifest["license"] = server.License;
                }

                readme = string.IsNullOrEmpty(server.Readme) ? $"# {server.Title}\n\n{server.Summary}\n" : server.Readme;
                readme += "\n\n## Usage\n\nThis plugin connects your agent to a remote MCP server over Streamable HTTP; nothing is installed or run " +
                    "on your machine. When the server is hosted or wrapped by the store gateway, sign in with your store account " +
                    "the first time the client connects (OAuth), and the store adds any required API keys on the server side.\n";
                if (clientHeaders?.Invoke(server, version) is { Count: > 0 } personal)
                {
                    readme += "\nThe server also needs your own credentials, sent through the gateway in these headers. Set the " +
                        "environment variables before starting your agent:\n\n" +
                        string.Concat(personal.Select(n => $"- `{ClientHeaders.ClientName(n)}` from `{HeaderVariable(n)}`\n"));
                }
            }
            else
            {
                var (skill, version) = skillByName[name];
                manifest["skills"] = new JsonArray($"./skills/{skill.Name}");
                foreach (var f in version.Files)
                {
                    files[$"{folder}/skills/{skill.Name}/{f.Path}"] = f.GetBytes();
                }

                if (skill.License is not null)
                {
                    manifest["license"] = skill.License;
                }

                readme = $"# {skill.Name}\n\n{skill.Description}\n\n## Usage\n\nThis plugin installs the `{skill.Name}` Agent Skill " +
                    $"(`skills/{skill.Name}/SKILL.md` and its supporting files). The agent loads the skill on demand when a task matches " +
                    "its description; no MCP server or local service is required.\n";
            }

            files[$"{folder}/.claude-plugin/plugin.json"] = Json(manifest);
            readme += $"\n\n## Install\n\n```\n/plugin install {name}@{store.MarketplaceName}\n```\n\nMarketplace: `{gitUrl}`\n";
            files[$"{folder}/README.md"] = Encoding.UTF8.GetBytes(readme);
        }

        files[".claude-plugin/marketplace.json"] = Json(doc);
        files["README.md"] = Encoding.UTF8.GetBytes(
            $"# {store.MarketplaceName}\n\n{doc["description"]!.GetValue<string>()}\n\nGenerated by MCP Store. Add it with:\n\n" +
            $"- VS Code: setting `chat.plugins.marketplaces` → `{gitUrl}`\n" +
            $"- Claude Code: `/plugin marketplace add {gitUrl}`\n");
        return files;
    }

    /// <summary>Stable hash of a repository tree (paths + contents).</summary>
    public static string Fingerprint(IReadOnlyDictionary<string, byte[]> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var path in files.Keys.Order(StringComparer.Ordinal))
        {
            hash.AppendData(Encoding.UTF8.GetBytes(path));
            hash.AppendData([0]);
            hash.AppendData(files[path]);
            hash.AppendData([0]);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    public static string Sha256(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    /// <summary>Zip with fixed timestamps and sorted entries, so its sha256 is stable across requests.</summary>
    public static byte[] DeterministicZip(IReadOnlyDictionary<string, byte[]> files, IReadOnlySet<string>? executable = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var path in files.Keys.Order(StringComparer.Ordinal))
            {
                var entry = zip.CreateEntry(path, CompressionLevel.Optimal);
                entry.LastWriteTime = ZipEpoch;
                var mode = executable?.Contains(path) == true ? 0b111_101_101 : 0b110_100_100;
                entry.ExternalAttributes = (0x8000 | mode) << 16;
                using var stream = entry.Open();
                stream.Write(files[path]);
            }
        }

        return buffer.ToArray();
    }

    private static JsonObject Manifest(string name, string description, string version, string author) => new()
    {
        ["name"] = name,
        ["description"] = description,
        ["version"] = version,
        ["author"] = new JsonObject { ["name"] = author },
    };

    private static string Author(UserEntity? user) => user?.DisplayName ?? user?.Username ?? "MCP Store";

    /// <summary>Plugin descriptions start with the kind, since clients list every entry as a "plugin".</summary>
    private static string ServerDescription(ServerEntity server) => $"MCP server · {server.Summary}";

    private static string SkillDescription(SkillEntity skill) => $"Skill · {skill.Description}";

    private static JsonArray KindTags(string kind, IEnumerable<string> tags) =>
        new(tags.Where(t => !string.Equals(t, kind, StringComparison.OrdinalIgnoreCase)).Prepend(kind).Select(t => (JsonNode)t).ToArray());

    private static byte[] Json(JsonNode node) => Encoding.UTF8.GetBytes(node.ToJsonString(Pretty) + "\n");
}
