using System.Text;
using System.Text.RegularExpressions;

namespace McpStore.Domain.Rules;

/// <summary>Accepted icon formats (detected from the bytes, never from the file name) and limits.</summary>
public static partial class IconRules
{
    public const int MaxBytes = 256 * 1024;

    public const string Svg = "image/svg+xml";

    [GeneratedRegex(@"<\s*(script|foreignObject|iframe|embed|object)\b|\bon[a-z]+\s*=|javascript\s*:|<!ENTITY", RegexOptions.IgnoreCase)]
    private static partial Regex UnsafeSvg();

    /// <summary>PNG, JPEG, WebP or SVG content type, or <c>null</c> when the bytes are none of them.</summary>
    public static string? DetectContentType(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 8 && data[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
        {
            return "image/png";
        }

        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
        {
            return "image/jpeg";
        }

        if (data.Length >= 12 && data[..4].SequenceEqual("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8))
        {
            return "image/webp";
        }

        var head = Encoding.UTF8.GetString(data[..Math.Min(data.Length, 1024)]).TrimStart('﻿', ' ', '\t', '\r', '\n');
        return head.StartsWith('<') && (head.Contains("<svg", StringComparison.OrdinalIgnoreCase) || head.StartsWith("<?xml", StringComparison.OrdinalIgnoreCase))
            && Encoding.UTF8.GetString(data).Contains("<svg", StringComparison.OrdinalIgnoreCase)
                ? Svg
                : null;
    }

    /// <summary>SVG icons must not carry scripts, event handlers, embedded documents or entity declarations.</summary>
    public static bool IsSafeSvg(ReadOnlySpan<byte> data) => !UnsafeSvg().IsMatch(Encoding.UTF8.GetString(data));
}
