using System.Text.Json.Nodes;
using McpStore.Application.Options;
using McpStore.Domain.Entities;
using McpStore.Domain.Enums;

namespace McpStore.Application.Registry;

/// <summary>Command line used to start a stdio distribution.</summary>
public sealed record StdioLaunch(string Command, IReadOnlyList<string> Args, IReadOnlyList<string> EnvNames);

/// <summary>Streamable HTTP / SSE endpoint a client connects to without installing anything.</summary>
public sealed record RemoteEndpoint(string Url, string Transport);

/// <summary>
/// Exports a server as an official MCP Registry <c>server.json</c> and builds ready-to-paste client configs.
/// Remote-first: when the server is reachable over HTTP (remote server or store gateway) every config points at that
/// URL; the stdio launch line stays available as <c>local_stdio</c>.
/// </summary>
public static class RegistryExport
{
    public const string ServerSchema = "https://static.modelcontextprotocol.io/schemas/2025-10-17/server.schema.json";

    public static string RuntimeFor(ServerVersionEntity version)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (!string.IsNullOrWhiteSpace(version.RuntimeHint))
        {
            return version.RuntimeHint;
        }

        return version.RegistryType switch
        {
            PackageRegistry.Npm => "npx",
            PackageRegistry.Pypi => "uvx",
            PackageRegistry.Oci => "docker",
            PackageRegistry.Nuget => "dnx",
            _ => string.Empty,
        };
    }

    public static StdioLaunch? StdioLaunchFor(ServerVersionEntity version)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (version.IsRemote)
        {
            return null;
        }

        var env = version.EnvVars.Select(e => e.Name).ToList();
        var ident = version.PackageIdentifier ?? string.Empty;
        var runtime = RuntimeFor(version);
        return runtime switch
        {
            "npx" => new StdioLaunch("npx", ["-y", ident, .. version.RunArgs], env),
            "uvx" => new StdioLaunch("uvx", [ident, .. version.RunArgs], env),
            "docker" => new StdioLaunch("docker", ["run", "-i", "--rm", .. env.Select(e => $"-e{e}"), ident, .. version.RunArgs], env),
            "" => new StdioLaunch(ident, [.. version.RunArgs], env),
            _ => new StdioLaunch(runtime, [ident, .. version.RunArgs], env),
        };
    }

    public static RemoteEndpoint? RemoteEndpointFor(ServerEntity server, ServerVersionEntity version, StoreOptions store)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(store);
        if (server.GatewayEnabled)
        {
            return new RemoteEndpoint(store.GatewayUrl(server.Slug), "http");
        }

        return version.IsRemote && !string.IsNullOrEmpty(version.RemoteUrl)
            ? new RemoteEndpoint(version.RemoteUrl, version.Transport == TransportType.Sse ? "sse" : "http")
            : null;
    }

    public static JsonObject ServerJson(ServerEntity server, ServerVersionEntity version, StoreOptions store)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(version);
        var doc = new JsonObject
        {
            ["$schema"] = ServerSchema,
            ["name"] = server.Name,
            ["description"] = server.Summary,
            ["title"] = server.Title,
            ["version"] = version.Version,
        };
        if (!string.IsNullOrEmpty(server.RepositoryUrl))
        {
            doc["repository"] = new JsonObject
            {
                ["url"] = server.RepositoryUrl,
                ["source"] = server.RepositoryUrl.Contains("github.com", StringComparison.OrdinalIgnoreCase) ? "github" : "other",
            };
        }

        if (!string.IsNullOrEmpty(server.Homepage))
        {
            doc["websiteUrl"] = server.Homepage;
        }

        var icon = server.IconId is { } iconId ? store.IconUrl(iconId) : server.IconUrl;
        if (!string.IsNullOrEmpty(icon))
        {
            doc["icons"] = new JsonArray(new JsonObject { ["src"] = icon });
        }

        var gateway = new JsonArray(new JsonObject { ["type"] = "streamable-http", ["url"] = store.GatewayUrl(server.Slug) });
        if (!version.IsRemote)
        {
            var package = new JsonObject
            {
                ["registryType"] = EnumValue(version.RegistryType),
                ["identifier"] = version.PackageIdentifier,
                ["version"] = version.Version,
                ["transport"] = new JsonObject { ["type"] = "stdio" },
            };
            if (!string.IsNullOrEmpty(version.RuntimeHint) || version.RegistryType is PackageRegistry.Npm or PackageRegistry.Pypi)
            {
                package["runtimeHint"] = RuntimeFor(version);
            }

            if (version.RunArgs.Count > 0)
            {
                package["runtimeArguments"] = new JsonArray(version.RunArgs.Select(a => (JsonNode)new JsonObject { ["type"] = "positional", ["value"] = a }).ToArray());
            }

            if (version.EnvVars.Count > 0)
            {
                package["environmentVariables"] = new JsonArray(version.EnvVars.Select(e =>
                {
                    var o = new JsonObject
                    {
                        ["name"] = e.Name,
                        ["description"] = e.Description,
                        ["isRequired"] = e.Required,
                        ["isSecret"] = e.Secret,
                    };
                    if (!string.IsNullOrEmpty(e.Default))
                    {
                        o["default"] = e.Default;
                    }

                    return (JsonNode)o;
                }).ToArray());
            }

            doc["packages"] = new JsonArray(package);
            if (server.GatewayEnabled)
            {
                doc["remotes"] = gateway;
            }
        }
        else if (server.GatewayEnabled)
        {
            doc["remotes"] = gateway;
        }
        else
        {
            var remote = new JsonObject { ["type"] = EnumValue(version.Transport), ["url"] = version.RemoteUrl };
            if (version.Headers.Count > 0)
            {
                remote["headers"] = new JsonArray(version.Headers.Select(h => (JsonNode)new JsonObject
                {
                    ["name"] = h.Name,
                    ["value"] = h.Value,
                    ["description"] = h.Description,
                    ["isSecret"] = h.Secret,
                }).ToArray());
            }

            doc["remotes"] = new JsonArray(remote);
        }

        doc["_meta"] = new JsonObject
        {
            ["io.mcp-store"] = new JsonObject
            {
                ["authType"] = EnumValue(server.AuthType),
                ["oauth"] = server.OAuthMetadata is null ? null : System.Text.Json.JsonSerializer.SerializeToNode(server.OAuthMetadata, Json.Web),
                ["tools"] = new JsonArray(version.Tools.Select(t => (JsonNode)t.Name).ToArray()),
                ["bundledSkills"] = new JsonArray(version.BundledSkills.Select(s => (JsonNode)s).ToArray()),
                ["gateway"] = server.GatewayEnabled,
            },
        };
        return doc;
    }

    /// <summary>Ready-to-paste configs; <c>mode</c> is <c>remote</c>, <c>gateway</c> or <c>local</c>.</summary>
    /// <param name="server">The server.</param>
    /// <param name="version">The version to configure.</param>
    /// <param name="store">Store options (gateway URL).</param>
    /// <param name="clientHeaders">Behind the gateway: headers each user sets in their client (see <see cref="ClientHeaders"/>).</param>
    public static JsonObject ClientConfigs(ServerEntity server, ServerVersionEntity version, StoreOptions store, IReadOnlyList<string>? clientHeaders = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(version);
        var key = server.Slug;
        var result = new JsonObject { ["mode"] = "local" };
        var endpoint = RemoteEndpointFor(server, version, store);
        if (endpoint is not null)
        {
            IReadOnlyList<string> forwarded = server.GatewayEnabled ? clientHeaders ?? [] : [];
            JsonObject Base()
            {
                var b = new JsonObject { ["type"] = endpoint.Transport, ["url"] = endpoint.Url };
                if (version.Headers.Count > 0 && version.IsRemote && !server.GatewayEnabled)
                {
                    b["headers"] = new JsonObject(version.Headers.Select(h => new KeyValuePair<string, JsonNode?>(h.Name, h.Value ?? "<value>")));
                }
                else if (forwarded.Count > 0)
                {
                    b["headers"] = new JsonObject(forwarded.Select(n => new KeyValuePair<string, JsonNode?>(ClientHeaders.ClientName(n), $"<{n}>")));
                }

                return b;
            }

            result["mode"] = server.GatewayEnabled ? "gateway" : "remote";
            result["url"] = endpoint.Url;
            result["client_headers"] = new JsonArray(forwarded.Select(n => (JsonNode)new JsonObject { ["name"] = n, ["client_name"] = ClientHeaders.ClientName(n) }).ToArray());
            var remoteArgs = new JsonArray("-y", "mcp-remote", endpoint.Url);
            foreach (var n in forwarded)
            {
                remoteArgs.Add("--header");
                remoteArgs.Add($"{ClientHeaders.ClientName(n)}:<{n}>");
            }

            result["claude_desktop"] = Wrap("mcpServers", key, new JsonObject { ["command"] = "npx", ["args"] = remoteArgs });
            result["claude_code_plugin"] = Wrap("mcpServers", key, Base());
            var cursor = new JsonObject { ["url"] = endpoint.Url };
            if (forwarded.Count > 0)
            {
                cursor["headers"] = Base()["headers"]!.DeepClone();
            }

            result["cursor"] = Wrap("mcpServers", key, cursor);
            result["vscode"] = VsCodeWithInputs(Wrap("servers", key, Base()), key, forwarded);
            result["cli"] = $"claude mcp add --transport {endpoint.Transport} {key} {endpoint.Url}"
                + string.Concat(forwarded.Select(n => $" --header \"{ClientHeaders.ClientName(n)}: <{n}>\""));
        }

        var launch = StdioLaunchFor(version);
        if (launch is not null)
        {
            JsonObject Stdio()
            {
                var o = new JsonObject
                {
                    ["command"] = launch.Command,
                    ["args"] = new JsonArray(launch.Args.Select(a => (JsonNode)a).ToArray()),
                };
                if (launch.EnvNames.Count > 0)
                {
                    o["env"] = new JsonObject(launch.EnvNames.Select(n => new KeyValuePair<string, JsonNode?>(n, $"<{n}>")));
                }

                return o;
            }

            var vscode = Stdio();
            vscode.Insert(0, "type", "stdio");
            var local = new JsonObject
            {
                ["claude_desktop"] = Wrap("mcpServers", key, Stdio()),
                ["cursor"] = Wrap("mcpServers", key, Stdio()),
                ["vscode"] = Wrap("servers", key, vscode),
                ["cli"] = $"claude mcp add {key} -- {launch.Command} {string.Join(' ', launch.Args)}".Trim(),
            };
            if (endpoint is not null)
            {
                result["local_stdio"] = local;
            }
            else
            {
                foreach (var (k, v) in local.ToList())
                {
                    local.Remove(k);
                    result[k] = v;
                }
            }
        }

        return result;
    }

    /// <summary>The JSON wire value of an enum (e.g. <c>streamable-http</c>).</summary>
    public static string EnumValue<TEnum>(TEnum value)
        where TEnum : struct, Enum =>
        System.Text.Json.JsonSerializer.Serialize(value).Trim('"');

    private static JsonObject Wrap(string container, string key, JsonObject value) =>
        new() { [container] = new JsonObject { [key] = value } };

    /// <summary>VS Code prompts for each client header once (<c>inputs</c>, hidden like a password) instead of a literal in mcp.json.</summary>
    private static JsonObject VsCodeWithInputs(JsonObject config, string key, IReadOnlyList<string> forwarded)
    {
        if (forwarded.Count == 0 || config["servers"]?[key]?["headers"] is not JsonObject headers)
        {
            return config;
        }

        var inputs = new JsonArray();
        foreach (var name in forwarded)
        {
            var id = $"{key}-{name}".ToLowerInvariant();
            headers[ClientHeaders.ClientName(name)] = $"${{input:{id}}}";
            inputs.Add(new JsonObject { ["type"] = "promptString", ["id"] = id, ["description"] = $"{name} for {key}", ["password"] = true });
        }

        config["inputs"] = inputs;
        return config;
    }
}

internal static class Json
{
    public static readonly System.Text.Json.JsonSerializerOptions Web = new(System.Text.Json.JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
    };
}
