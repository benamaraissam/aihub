using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using McpStore.Domain.Rules;
using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace McpStore.Application.Skills;

/// <summary>A validated skill file. Binary content is base64-encoded.</summary>
public sealed record ParsedSkillFile(string Path, string Content, int Size, bool IsBinary, bool Executable);

/// <summary>Result of parsing an Agent Skill package.</summary>
public sealed record ParsedSkill(
    string Name,
    string Description,
    string? License,
    IReadOnlyList<string> AllowedTools,
    string? Compatibility,
    JsonObject Frontmatter,
    string BodyMarkdown,
    IReadOnlyList<ParsedSkillFile> Files)
{
    public int TotalBytes => Files.Sum(f => f.Size);
}

/// <summary>Raised when a skill package does not follow the Agent Skills format.</summary>
public sealed class SkillValidationException(string message) : Exception(message);

/// <summary>
/// Parses and validates Agent Skills (<c>SKILL.md</c> with YAML frontmatter + optional <c>scripts/</c>,
/// <c>references/</c>, <c>assets/</c>): naming rules, description length, known keys only, folder name == name,
/// no path traversal, allowed directories, per-file and total size limits.
/// </summary>
public static partial class SkillPackageParser
{
    public const string SkillFile = "SKILL.md";

    private static readonly HashSet<string> AllowedKeys = new(StringComparer.Ordinal)
    {
        "name", "description", "license", "allowed-tools", "compatibility", "metadata", "version",
    };

    private static readonly HashSet<string> AllowedDirectories = new(StringComparer.Ordinal) { "scripts", "references", "assets" };

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".md", ".txt", ".py", ".sh", ".js", ".ts", ".tsx", ".jsx", ".json", ".yaml", ".yml", ".toml", ".csv", ".html",
        ".css", ".xml", ".sql", ".rb", ".go", ".rs", ".java", ".cs", ".ps1", ".bat", ".cfg", ".ini", ".mjs", ".cjs", ".svg",
    };

    [GeneratedRegex(@"\A---[ \t]*\r?\n(.*?)\r?\n---[ \t]*(?:\r?\n|\z)(.*)\z", RegexOptions.Singleline)]
    private static partial Regex FrontmatterRegex();

    [GeneratedRegex(@"^[-+]?(0|[1-9][0-9]*)$")]
    private static partial Regex IntegerRegex();

    [GeneratedRegex(@"^[-+]?([0-9]+\.[0-9]*|\.[0-9]+)([eE][-+]?[0-9]+)?$")]
    private static partial Regex FloatRegex();

    /// <summary>Parses raw files (relative path → bytes).</summary>
    public static ParsedSkill Parse(IReadOnlyDictionary<string, byte[]> rawFiles, int maxFileBytes, int maxTotalBytes)
    {
        ArgumentNullException.ThrowIfNull(rawFiles);
        if (rawFiles.Count == 0)
        {
            throw new SkillValidationException("A skill needs at least a SKILL.md file");
        }

        var normalised = rawFiles.Select(kv => (Path: NormalisePath(kv.Key), Data: kv.Value)).ToList();
        var root = CommonRootFolder(normalised.Select(f => f.Path).ToList());
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        foreach (var (path, data) in normalised)
        {
            var relative = root is null ? path : path[(root.Length + 1)..];
            if (relative.Length == 0 || relative.EndsWith('/'))
            {
                continue;
            }

            var baseName = relative[(relative.LastIndexOf('/') + 1)..];
            if (baseName.StartsWith('.') && relative != ".env.example")
            {
                continue; // .DS_Store, .git, …
            }

            files[relative] = data;
        }

        if (!files.TryGetValue(SkillFile, out var skillMd))
        {
            throw new SkillValidationException("SKILL.md not found at the root of the skill");
        }

        var (frontmatter, body) = ParseFrontmatter(Encoding.UTF8.GetString(skillMd));
        var (name, description) = ValidateFrontmatter(frontmatter);
        if (root is not null && root != name)
        {
            throw new SkillValidationException($"Skill folder name '{root}' must match frontmatter name '{name}'");
        }

        var parsed = new List<ParsedSkillFile>();
        var total = 0;
        foreach (var (relative, data) in files)
        {
            if (data.Length > maxFileBytes)
            {
                throw new SkillValidationException($"{relative} exceeds the per-file limit of {maxFileBytes} bytes");
            }

            total += data.Length;
            if (total > maxTotalBytes)
            {
                throw new SkillValidationException($"Skill exceeds the total size limit of {maxTotalBytes} bytes");
            }

            var slash = relative.IndexOf('/', StringComparison.Ordinal);
            if (slash > 0 && !AllowedDirectories.Contains(relative[..slash]))
            {
                throw new SkillValidationException($"Unexpected directory '{relative[..slash]}'; allowed: scripts/, references/, assets/");
            }

            parsed.Add(TryDecodeText(relative, data, out var text)
                ? new ParsedSkillFile(relative, text, data.Length, false, relative.StartsWith("scripts/", StringComparison.Ordinal))
                : new ParsedSkillFile(relative, Convert.ToBase64String(data), data.Length, true, false));
        }

        var allowedTools = frontmatter["allowed-tools"] switch
        {
            JsonValue v when v.TryGetValue<string>(out var s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList(),
            JsonArray a => a.Select(x => x?.ToString() ?? string.Empty).Where(x => x.Length > 0).ToList(),
            _ => [],
        };

        return new ParsedSkill(
            name,
            description,
            ScalarString(frontmatter["license"]),
            allowedTools,
            ScalarString(frontmatter["compatibility"]),
            frontmatter,
            body.Trim(),
            parsed);
    }

    /// <summary>Reads a zip archive (skips directories and <c>__MACOSX/</c>), enforcing the total size limit.</summary>
    public static Dictionary<string, byte[]> FilesFromZip(Stream archive, int maxTotalBytes)
    {
        ArgumentNullException.ThrowIfNull(archive);
        try
        {
            // Buffer the upload: request streams are not reliably seekable and a corrupt archive must not escape as a 500.
            using var input = new MemoryStream();
            archive.CopyTo(input);
            input.Position = 0;
            using var zip = new ZipArchive(input, ZipArchiveMode.Read);
            var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            long total = 0;
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith('/') || entry.FullName.StartsWith("__MACOSX/", StringComparison.Ordinal))
                {
                    continue;
                }

                using var stream = entry.Open();
                using var buffer = new MemoryStream();
                var chunk = new byte[81920];
                int read;
                while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
                {
                    total += read;
                    if (total > maxTotalBytes)
                    {
                        throw new SkillValidationException("Archive is too large");
                    }

                    buffer.Write(chunk, 0, read);
                }

                files[entry.FullName] = buffer.ToArray();
            }

            return files;
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentOutOfRangeException or IOException or NotSupportedException)
        {
            throw new SkillValidationException("Upload is not a valid zip archive");
        }
    }

    /// <summary>Builds a zip of the skill folder (<c>&lt;name&gt;/…</c>), preserving executable bits.</summary>
    public static byte[] BuildZip(string name, IEnumerable<(string Path, byte[] Data, bool Executable)> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (path, data, executable) in files)
            {
                var entry = zip.CreateEntry($"{name}/{path}", CompressionLevel.Optimal);
                entry.ExternalAttributes = (executable ? 0x1ED : 0x1A4) << 16; // 0755 / 0644
                using var stream = entry.Open();
                stream.Write(data);
            }
        }

        return buffer.ToArray();
    }

    public static string NormalisePath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Contains('\0', StringComparison.Ordinal))
        {
            throw new SkillValidationException($"Illegal path in skill: '{path}'");
        }

        var p = path.Replace('\\', '/');
        var isDirectory = p.EndsWith('/');
        var segments = new List<string>();
        foreach (var segment in p.Split('/'))
        {
            if (segment is "" or ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (segments.Count == 0)
                {
                    throw new SkillValidationException($"Illegal path in skill: '{path}'");
                }

                segments.RemoveAt(segments.Count - 1);
                continue;
            }

            segments.Add(segment);
        }

        if (path.StartsWith("../", StringComparison.Ordinal) || path == "..")
        {
            throw new SkillValidationException($"Illegal path in skill: '{path}'");
        }

        var joined = string.Join('/', segments);
        return isDirectory && joined.Length > 0 ? joined + "/" : joined;
    }

    public static (JsonObject Frontmatter, string Body) ParseFrontmatter(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var match = FrontmatterRegex().Match(text.TrimStart('﻿'));
        if (!match.Success)
        {
            throw new SkillValidationException("SKILL.md must start with a YAML frontmatter block delimited by ---");
        }

        try
        {
            var stream = new YamlStream();
            stream.Load(new StringReader(match.Groups[1].Value));
            var root = stream.Documents.Count == 0 ? null : stream.Documents[0].RootNode;
            if (root is null)
            {
                return (new JsonObject(), match.Groups[2].Value);
            }

            if (root is not YamlMappingNode mapping)
            {
                throw new SkillValidationException("Frontmatter must be a YAML mapping");
            }

            return ((JsonObject)ToJson(mapping)!, match.Groups[2].Value);
        }
        catch (YamlException ex)
        {
            throw new SkillValidationException($"Invalid YAML frontmatter: {ex.Message}");
        }
    }

    public static (string Name, string Description) ValidateFrontmatter(JsonObject data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var name = data["name"] is JsonValue n && n.TryGetValue<string>(out var ns) ? ns : null;
        var description = data["description"] is JsonValue d && d.TryGetValue<string>(out var ds) ? ds : null;
        if (name is null || name.Length is < 1 or > 64 || !Naming.SkillNameRegex().IsMatch(name))
        {
            throw new SkillValidationException("Frontmatter `name` is required: 1-64 chars, lowercase letters, digits and single hyphens");
        }

        if (description is null || description.Trim().Length is < 1 or > 1024)
        {
            throw new SkillValidationException("Frontmatter `description` is required (1-1024 characters)");
        }

        if (description.Contains('<', StringComparison.Ordinal) && description.Contains('>', StringComparison.Ordinal))
        {
            throw new SkillValidationException("`description` must not contain XML/HTML tags");
        }

        var unknown = data.Select(kv => kv.Key).Where(k => !AllowedKeys.Contains(k)).Order(StringComparer.Ordinal).ToList();
        if (unknown.Count > 0)
        {
            throw new SkillValidationException($"Unknown frontmatter keys: {string.Join(", ", unknown)}");
        }

        if (data.ContainsKey("metadata") && data["metadata"] is not JsonObject)
        {
            throw new SkillValidationException("`metadata` must be a mapping");
        }

        return (name, description.Trim());
    }

    private static string? CommonRootFolder(List<string> paths)
    {
        if (paths.Count == 0 || paths.Any(p => !p.Contains('/', StringComparison.Ordinal)))
        {
            return null;
        }

        var roots = paths.Select(p => p[..p.IndexOf('/', StringComparison.Ordinal)]).Distinct(StringComparer.Ordinal).ToList();
        return roots.Count == 1 ? roots[0] : null;
    }

    private static bool TryDecodeText(string path, byte[] data, out string text)
    {
        text = string.Empty;
        var fileName = path[(path.LastIndexOf('/') + 1)..];
        var extension = Path.GetExtension(fileName);
        var looksText = TextExtensions.Contains(extension) || !fileName.Contains('.', StringComparison.Ordinal) || fileName.EndsWith(".env.example", StringComparison.Ordinal);
        if (!looksText)
        {
            return false;
        }

        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(data);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    private static string? ScalarString(JsonNode? node) => node switch
    {
        null => null,
        JsonValue v => v.ToString(),
        _ => node.ToJsonString(),
    };

    /// <summary>YAML → JSON with YAML 1.2 core-schema scalar resolution for plain scalars (bool, int, float, null).</summary>
    private static JsonNode? ToJson(YamlNode node) => node switch
    {
        YamlMappingNode map => new JsonObject(map.Children.Select(kv =>
            new KeyValuePair<string, JsonNode?>(((YamlScalarNode)kv.Key).Value ?? string.Empty, ToJson(kv.Value)))),
        YamlSequenceNode seq => new JsonArray(seq.Children.Select(ToJson).ToArray()),
        YamlScalarNode scalar => Scalar(scalar),
        _ => null,
    };

    private static JsonNode? Scalar(YamlScalarNode scalar)
    {
        var value = scalar.Value ?? string.Empty;
        if (scalar.Style is not (ScalarStyle.Plain or ScalarStyle.Any))
        {
            return JsonValue.Create(value);
        }

        switch (value)
        {
            case "" or "~" or "null" or "Null" or "NULL":
                return null;
            case "true" or "True" or "TRUE":
                return JsonValue.Create(true);
            case "false" or "False" or "FALSE":
                return JsonValue.Create(false);
        }

        if (IntegerRegex().IsMatch(value) && long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l))
        {
            return JsonValue.Create(l);
        }

        if (FloatRegex().IsMatch(value) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
        {
            return JsonValue.Create(d);
        }

        return JsonValue.Create(value);
    }
}
