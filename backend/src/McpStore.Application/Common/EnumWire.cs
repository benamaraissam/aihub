using System.Text.Json;
using McpStore.Application.Exceptions;

namespace McpStore.Application.Common;

/// <summary>Parses enums from their JSON wire value (e.g. <c>streamable-http</c>, <c>api_key</c>).</summary>
public static class EnumWire
{
    public static TEnum? ParseOptional<TEnum>(string? value, string parameter)
        where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<TEnum>($"\"{JsonEncodedText.Encode(value.Trim())}\"");
        }
        catch (JsonException)
        {
            var allowed = string.Join(", ", Enum.GetValues<TEnum>().Select(v => JsonSerializer.Serialize(v).Trim('"')));
            throw new ValidationException(
                $"Invalid {parameter} '{value}'; expected one of: {allowed}",
                new Dictionary<string, string[]> { [parameter] = [$"expected one of: {allowed}"] });
        }
    }
}
