using TradeStation.Domain.Common;

namespace TradeStation.Domain.MarketData;

/// <summary>
/// Catalogue entry for a market-data provider. Rows are synchronised from the adapters compiled into the
/// application; <see cref="ConfigSchema"/> is a copy of the adapter's field and capability description.
/// </summary>
public sealed class Provider
{
    private Provider()
    {
        Code = string.Empty;
        DisplayName = string.Empty;
        ConfigSchema = "{}";
    }

    public Provider(
        Guid id,
        string code,
        string displayName,
        ProviderType providerType,
        ProviderAvailability availability,
        bool isSynthetic,
        string? documentationUrl,
        string configSchema,
        bool enabled,
        DateTimeOffset now)
    {
        Id = id;
        Code = NormalizeCode(code);
        DisplayName = string.Empty;
        ConfigSchema = "{}";
        CreatedAt = now;
        Update(displayName, providerType, availability, isSynthetic, documentationUrl, configSchema, enabled, now);
    }

    public Guid Id { get; private set; }

    public string Code { get; private set; }

    public string DisplayName { get; private set; }

    public ProviderType ProviderType { get; private set; }

    public ProviderAvailability Availability { get; private set; }

    /// <summary>True for simulators that never deliver real market data.</summary>
    public bool IsSynthetic { get; private set; }

    public string? DocumentationUrl { get; private set; }

    public bool Enabled { get; private set; }

    /// <summary>JSON describing the adapter's configuration fields and capabilities.</summary>
    public string ConfigSchema { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public static string NormalizeCode(string code) => Guard.NotBlank(code, "Provider code", 50).ToUpperInvariant();

    /// <returns>True when anything changed.</returns>
    public bool Update(
        string displayName,
        ProviderType providerType,
        ProviderAvailability availability,
        bool isSynthetic,
        string? documentationUrl,
        string configSchema,
        bool enabled,
        DateTimeOffset now)
    {
        var name = Guard.NotBlank(displayName, "Provider name", 100);
        var url = string.IsNullOrWhiteSpace(documentationUrl) ? null : documentationUrl.Trim();
        var changed = name != DisplayName || providerType != ProviderType || availability != Availability
                      || isSynthetic != IsSynthetic || url != DocumentationUrl || configSchema != ConfigSchema || enabled != Enabled;
        DisplayName = name;
        ProviderType = providerType;
        Availability = availability;
        IsSynthetic = isSynthetic;
        DocumentationUrl = url;
        ConfigSchema = configSchema;
        Enabled = enabled;
        if (changed)
        {
            UpdatedAt = now;
        }

        return changed;
    }
}
