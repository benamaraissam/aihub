using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace McpStore.Infrastructure.Persistence;

/// <summary>Stores a CLR value as JSON text (portable across SQLite and PostgreSQL).</summary>
internal static class JsonColumn
{
    internal static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static PropertyBuilder<T> HasJsonConversion<T>(this PropertyBuilder<T> builder)
        where T : class, new() => builder.HasJsonConversion(static () => new T());

    public static PropertyBuilder<T> HasJsonConversion<T>(this PropertyBuilder<T> builder, Func<T> empty)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(empty);
        var converter = new ValueConverter<T, string>(
            v => JsonSerializer.Serialize(v, Options),
            v => string.IsNullOrEmpty(v) ? empty() : JsonSerializer.Deserialize<T>(v, Options) ?? empty());
        var comparer = new ValueComparer<T>(
            (a, b) => JsonSerializer.Serialize(a, Options) == JsonSerializer.Serialize(b, Options),
            v => JsonSerializer.Serialize(v, Options).GetHashCode(StringComparison.Ordinal),
            v => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(v, Options), Options)!);
        builder.HasConversion(converter, comparer).IsRequired();
        return builder;
    }

    public static PropertyBuilder<T?> HasNullableJsonConversion<T>(this PropertyBuilder<T?> builder)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        var converter = new ValueConverter<T?, string?>(
            v => v == null ? null : JsonSerializer.Serialize(v, Options),
            v => string.IsNullOrEmpty(v) ? null : JsonSerializer.Deserialize<T>(v, Options));
        var comparer = new ValueComparer<T?>(
            (a, b) => JsonSerializer.Serialize(a, Options) == JsonSerializer.Serialize(b, Options),
            v => v == null ? 0 : JsonSerializer.Serialize(v, Options).GetHashCode(StringComparison.Ordinal),
            v => v == null ? null : JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(v, Options), Options));
        builder.HasConversion(converter, comparer);
        return builder;
    }
}
