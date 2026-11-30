using System.Security.Cryptography;
using McpStore.Domain.Entities;
using ModelContextProtocol;

namespace McpStore.Api.Mcp;

/// <summary><c>skill://&lt;name&gt;/&lt;path&gt;</c> URIs, digests and MIME types of the skills extension.</summary>
internal static class SkillUris
{
    public const string Scheme = "skill://";

    private static readonly Dictionary<string, string> MimeTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        [".md"] = "text/markdown",
        [".py"] = "text/x-python",
        [".sh"] = "text/x-shellscript",
        [".toml"] = "application/toml",
        [".yaml"] = "application/yaml",
        [".yml"] = "application/yaml",
        [".json"] = "application/json",
        [".js"] = "text/javascript",
        [".mjs"] = "text/javascript",
        [".ts"] = "text/x-typescript",
        [".txt"] = "text/plain",
        [".csv"] = "text/csv",
        [".html"] = "text/html",
        [".css"] = "text/css",
        [".xml"] = "application/xml",
        [".svg"] = "image/svg+xml",
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".pdf"] = "application/pdf",
        [".zip"] = "application/zip",
    };

    public static string For(string name, string path = "") => path.Length == 0 ? $"{Scheme}{name}" : $"{Scheme}{name}/{path}";

    /// <summary>Splits a skill URI into (name, normalised path); throws <c>-32602</c> when malformed.</summary>
    public static (string Name, string Path) Parse(string? uri)
    {
        if (string.IsNullOrEmpty(uri) || !uri.StartsWith(Scheme, StringComparison.Ordinal))
        {
            throw new McpProtocolException($"Unsupported URI scheme in '{uri}'; expected skill://", McpErrorCode.InvalidParams);
        }

        var rest = uri[Scheme.Length..].Trim('/');
        if (rest.Length == 0)
        {
            throw new McpProtocolException("Skill URI must name a skill", McpErrorCode.InvalidParams);
        }

        var slash = rest.IndexOf('/', StringComparison.Ordinal);
        var name = slash < 0 ? rest : rest[..slash];
        var path = slash < 0 ? string.Empty : rest[(slash + 1)..];
        var segments = new List<string>();
        foreach (var segment in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                throw new McpProtocolException($"Illegal path in '{uri}'", McpErrorCode.InvalidParams);
            }

            segments.Add(segment);
        }

        return (name, string.Join('/', segments));
    }

    public static string Digest(byte[] data) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(data));

    public static string MimeFor(string path)
    {
        if (System.IO.Path.GetFileName(path) == "SKILL.md")
        {
            return "text/markdown";
        }

        return MimeTypes.TryGetValue(System.IO.Path.GetExtension(path), out var mime) ? mime : "text/plain";
    }

    public static SkillVersionEntity Latest(SkillEntity skill) =>
        skill.LatestVersion ?? throw new McpProtocolException($"Skill '{skill.Name}' has no version", McpErrorCode.InvalidParams);
}
