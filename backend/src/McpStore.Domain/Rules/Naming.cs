using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace McpStore.Domain.Rules;

/// <summary>Naming rules shared by the registry (slugs, reverse-DNS names, tags, versions).</summary>
public static partial class Naming
{
    public const int MaxTags = 15;

    /// <summary>Reverse-DNS <c>namespace/name</c>, e.g. <c>io.contoso.mcp/weather</c>.</summary>
    [GeneratedRegex(@"^[a-z0-9]+(\.[a-z0-9\-]+)+/[a-z0-9][a-z0-9\-_.]*$")]
    public static partial Regex ServerNameRegex();

    /// <summary>Agent Skill name: lowercase letters, digits and single hyphens.</summary>
    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$")]
    public static partial Regex SkillNameRegex();

    /// <summary>Semver-ish version label.</summary>
    [GeneratedRegex(@"^[0-9A-Za-z.\-+]+$")]
    public static partial Regex VersionRegex();

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonSlugChars();

    [GeneratedRegex(@"[.\-+]")]
    private static partial Regex VersionSeparators();

    /// <summary>Lowercase, non-alphanumerics collapsed to single hyphens, max 200 chars.</summary>
    public static string Slugify(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var slug = NonSlugChars().Replace(value.ToLowerInvariant(), "-").Trim('-');
        return slug.Length > 200 ? slug[..200] : slug;
    }

    /// <summary>Slug of a server derived from its reverse-DNS name.</summary>
    public static string ServerSlug(string name) => Slugify(name.Replace('/', '-'));

    /// <summary>Slugified, de-duplicated tags, at most <see cref="MaxTags"/>.</summary>
    public static List<string> CleanTags(IEnumerable<string>? tags)
    {
        var result = new List<string>();
        foreach (var tag in tags ?? [])
        {
            var slug = Slugify(tag);
            if (slug.Length > 0 && !result.Contains(slug, StringComparer.Ordinal))
            {
                result.Add(slug);
            }
        }

        return result.Take(MaxTags).ToList();
    }

    /// <summary>Encodes tags as <c>|a|b|</c> so that SQL <c>LIKE '%|a|%'</c> filters them.</summary>
    public static string TagIndex(IEnumerable<string> tags)
    {
        var sb = new StringBuilder("|");
        foreach (var tag in tags)
        {
            sb.Append(tag).Append('|');
        }

        return sb.ToString();
    }

    /// <summary>Orders version labels numerically where possible (1.10.0 &gt; 1.9.0).</summary>
    public static int CompareVersions(string left, string right)
    {
        var a = VersionSeparators().Split(left);
        var b = VersionSeparators().Split(right);
        for (var i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            if (i >= a.Length)
            {
                return -1;
            }

            if (i >= b.Length)
            {
                return 1;
            }

            var bothNumeric = long.TryParse(a[i], NumberStyles.None, CultureInfo.InvariantCulture, out var x)
                & long.TryParse(b[i], NumberStyles.None, CultureInfo.InvariantCulture, out var y);
            var cmp = bothNumeric ? x.CompareTo(y) : string.CompareOrdinal(a[i], b[i]);
            if (cmp != 0)
            {
                return cmp;
            }
        }

        return 0;
    }
}
