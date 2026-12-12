using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace TradeStation.Infrastructure.Persistence;

internal static class JsonConversion
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    /// <summary>Maps a dictionary to a jsonb column with value-based change tracking.</summary>
    public static PropertyBuilder<Dictionary<string, T>> HasJsonbConversion<T>(this PropertyBuilder<Dictionary<string, T>> builder)
    {
        var comparer = new ValueComparer<Dictionary<string, T>>(
            (a, b) => Serialize(a) == Serialize(b),
            d => Serialize(d).GetHashCode(StringComparison.Ordinal),
            d => Deserialize<T>(Serialize(d)));
        builder.HasConversion(d => Serialize(d), s => Deserialize<T>(s))
            .HasColumnType("jsonb")
            .Metadata.SetValueComparer(comparer);
        return builder;
    }

    private static string Serialize<T>(Dictionary<string, T>? d) =>
        JsonSerializer.Serialize(d is null ? new SortedDictionary<string, T>() : new SortedDictionary<string, T>(d, StringComparer.Ordinal), Options);

    private static Dictionary<string, T> Deserialize<T>(string s) =>
        JsonSerializer.Deserialize<Dictionary<string, T>>(s, Options) ?? [];
}
