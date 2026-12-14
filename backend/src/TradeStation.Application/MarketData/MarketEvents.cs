using System.Text.Json;
using System.Text.Json.Serialization;
using TradeStation.Domain.MarketData;

namespace TradeStation.Application.MarketData;

/// <summary>
/// Payload of a <see cref="MarketEventType.Quote"/> event, version 1. Every field is optional: a provider fills
/// what it sends and nothing is derived or invented. Values are decimals (spec §0 rule 13) and travel as strings.
/// </summary>
public sealed record QuotePayload
{
    public const int Version = 1;

    public decimal? Last { get; init; }

    public decimal? LastQuantity { get; init; }

    public decimal? Bid { get; init; }

    public decimal? BidQuantity { get; init; }

    public decimal? Ask { get; init; }

    public decimal? AskQuantity { get; init; }

    public decimal? Open { get; init; }

    public decimal? High { get; init; }

    public decimal? Low { get; init; }

    /// <summary>The provider's "close" field, passed through as the provider defines it.</summary>
    public decimal? Close { get; init; }

    public decimal? PreviousClose { get; init; }

    public decimal? Change { get; init; }

    public decimal? ChangePercent { get; init; }

    public decimal? Volume { get; init; }

    public decimal? Turnover { get; init; }

    public decimal? AveragePrice { get; init; }

    public decimal? OpenInterest { get; init; }

    public decimal? OpenInterestChange { get; init; }

    public decimal? TotalBuyQuantity { get; init; }

    public decimal? TotalSellQuantity { get; init; }

    /// <summary>Time of the last trade as the provider reports it (UTC).</summary>
    public DateTimeOffset? LastTradeTimeUtc { get; init; }

    public JsonElement ToJson() => JsonSerializer.SerializeToElement(this, MarketDataWire.Options);

    public static QuotePayload? FromJson(JsonElement payload) =>
        payload.ValueKind == JsonValueKind.Object ? payload.Deserialize<QuotePayload>(MarketDataWire.Options) : null;
}

/// <summary>JSON settings for market events: decimals as strings so no value passes through binary floating point.</summary>
public static class MarketDataWire
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };
}

public static class SegmentCodes
{
    public const string Cash = "CASH";
    public const string FuturesAndOptions = "FO";
    public const string CurrencyDerivatives = "CDS";
    public const string Index = "INDEX";
    public const string Commodity = "COMMODITY";
}

/// <summary>A venue the platform knows. Vendors map their own exchange codes onto these.</summary>
public sealed record ExchangeDefinition(string Code, string Name, string? CountryCode, string Timezone, bool IsSynthetic);

/// <summary>
/// Canonical exchanges. Names and time zones are public facts about each venue; sessions, holidays and trading
/// calendars are deliberately absent until an authoritative source is integrated (spec §0 rule 15).
/// </summary>
public static class ExchangeCatalogue
{
    public const string IndiaTimezone = "Asia/Kolkata";

    public static readonly IReadOnlyList<ExchangeDefinition> All =
    [
        new("NSE", "National Stock Exchange of India", "IN", IndiaTimezone, false),
        new("BSE", "BSE", "IN", IndiaTimezone, false),
        new("MCX", "Multi Commodity Exchange of India", "IN", IndiaTimezone, false),
        new("NCDEX", "National Commodity & Derivatives Exchange", "IN", IndiaTimezone, false),
        new("MOCK", "Mock exchange (synthetic)", null, "Etc/UTC", true),
    ];

    public static ExchangeDefinition? Find(string code) =>
        All.FirstOrDefault(e => string.Equals(e.Code, code, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Instrument classification helpers shared by adapters.</summary>
public static class InstrumentKinds
{
    public static AssetClass AssetClassFor(string segmentCode, InstrumentType type) => segmentCode switch
    {
        SegmentCodes.Index => AssetClass.Index,
        SegmentCodes.CurrencyDerivatives => AssetClass.Currency,
        SegmentCodes.Commodity => AssetClass.Commodity,
        _ when type == InstrumentType.Index => AssetClass.Index,
        _ => AssetClass.Equity,
    };
}
