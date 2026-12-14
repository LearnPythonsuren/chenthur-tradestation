using System.Globalization;
using System.Text.Json;
using TradeStation.Application.MarketData;
using TradeStation.Domain.MarketData;

namespace TradeStation.Infrastructure.MarketData.GlobalDataFeeds;

/// <summary>
/// GlobalDataFeeds WebSocket API message names and field names, exactly as the vendor's public documentation
/// writes them (globaldatafeeds.in, "WebSockets API documentation", read in December 2026). None of this has
/// been checked against the live API: no test credentials were available. Anything this class interprets beyond
/// the documentation is marked "interpretation".
/// </summary>
public static class GdfProtocol
{
    public static class MessageTypes
    {
        public const string Authenticate = "Authenticate";
        public const string AuthenticateResult = "AuthenticateResult";
        public const string GetLimitation = "GetLimitation";
        public const string LimitationResult = "LimitationResult";
        public const string GetExchanges = "GetExchanges";
        public const string ExchangesResult = "ExchangesResult";
        public const string GetInstruments = "GetInstruments";
        public const string InstrumentsResult = "InstrumentsResult";
        public const string SubscribeRealtime = "SubscribeRealtime";
        public const string RealtimeResult = "RealtimeResult";
        public const string GetLastQuote = "GetLastQuote";
        public const string LastQuoteResult = "LastQuoteResult";
    }

    /// <summary>Messages the server sends after authenticating without being asked. Ignored.</summary>
    public static readonly IReadOnlySet<string> UnpromptedMessageTypes =
        new HashSet<string>(StringComparer.Ordinal) { "AllowVMRunningResult", "AllowServerOSRunningResult" };

    // ----- Exchanges -----------------------------------------------------------------------------------------

    /// <summary>
    /// GlobalDataFeeds exchange codes mapped to canonical exchange and segment. The codes are the documented ones;
    /// the mapping (for example NFO = NSE futures and options, CDS = NSE currency derivatives) is an
    /// interpretation of their usual meaning in the Indian market and is not stated by the vendor.
    /// </summary>
    public static readonly IReadOnlyList<GdfExchange> Exchanges =
    [
        new("NSE", "NSE", SegmentCodes.Cash),
        new("NFO", "NSE", SegmentCodes.FuturesAndOptions),
        new("CDS", "NSE", SegmentCodes.CurrencyDerivatives),
        new("NSE_IDX", "NSE", SegmentCodes.Index),
        new("BSE", "BSE", SegmentCodes.Cash),
        new("BFO", "BSE", SegmentCodes.FuturesAndOptions),
        new("MCX", "MCX", SegmentCodes.Commodity),
        new("NCDEX", "NCDEX", SegmentCodes.Commodity),
    ];

    public static GdfExchange? FindExchange(string providerCode) =>
        Exchanges.FirstOrDefault(e => string.Equals(e.ProviderCode, providerCode, StringComparison.OrdinalIgnoreCase));

    public static GdfExchange? FindExchange(string exchangeCode, string segmentCode) =>
        Exchanges.FirstOrDefault(e => string.Equals(e.ExchangeCode, exchangeCode, StringComparison.OrdinalIgnoreCase)
                                      && string.Equals(e.SegmentCode, segmentCode, StringComparison.OrdinalIgnoreCase));

    /// <summary>Data types this adapter can deliver for a segment (from SubscribeRealtime and GetInstruments).</summary>
    public static IReadOnlyList<MarketDataType> DataTypesFor(string segmentCode) => segmentCode switch
    {
        SegmentCodes.Cash or SegmentCodes.Index =>
            [MarketDataType.InstrumentMaster, MarketDataType.Quote, MarketDataType.LastTradedPrice],
        _ => [MarketDataType.InstrumentMaster, MarketDataType.Quote, MarketDataType.LastTradedPrice, MarketDataType.OpenInterest],
    };

    // ----- Requests ------------------------------------------------------------------------------------------

    public static Dictionary<string, object?> Authenticate(string apiKey) => new()
    {
        ["MessageType"] = MessageTypes.Authenticate,
        ["Password"] = apiKey,
    };

    public static Dictionary<string, object?> GetLimitation() => new() { ["MessageType"] = MessageTypes.GetLimitation };

    public static Dictionary<string, object?> GetInstruments(string providerExchange) => new()
    {
        ["MessageType"] = MessageTypes.GetInstruments,
        ["Exchange"] = providerExchange,
        ["OnlyActive"] = true,
        ["detailedInfo"] = true,
    };

    public static Dictionary<string, object?> SubscribeRealtime(string providerExchange, string identifier, bool unsubscribe) => new()
    {
        ["MessageType"] = MessageTypes.SubscribeRealtime,
        ["Exchange"] = providerExchange,
        ["InstrumentIdentifier"] = identifier,
        ["Unsubscribe"] = unsubscribe,
    };

    // ----- Diagnostics ---------------------------------------------------------------------------------------

    /// <summary>
    /// Maps a plain-text diagnostic (the vendor's "Diagnostic API responses" page) to what the adapter does with it.
    /// The vendor text itself is never shown or logged; each known message has its own wording here.
    /// Unknown text is reported as unrecognised.
    /// </summary>
    public static GdfDiagnostic Classify(string text)
    {
        var t = text.Trim();
        return t switch
        {
            "Welcome!" => new(GdfDiagnosticKind.Ignore, null),
            "Authentication request received. Try request data in next moment." => new(GdfDiagnosticKind.Ignore, null),
            "Duplicated Request Not Allowed." => new(GdfDiagnosticKind.Ignore, null),

            "Access Denied. Key not found." or "Access Denied. Key unknown or empty." or "Access Denied. Key Invalid." =>
                Fatal(ProviderErrorCodes.AuthFailed, "GlobalDataFeeds rejected the API key."),
            "Access Denied. Key blocked." =>
                Fatal(ProviderErrorCodes.AuthFailed, "GlobalDataFeeds reports that this API key is blocked. Contact GlobalDataFeeds."),
            "Key Expired." =>
                Fatal(ProviderErrorCodes.AuthFailed, "GlobalDataFeeds reports that this API key has expired."),
            "IP address not allowed." =>
                Fatal(ProviderErrorCodes.NotEntitled, "GlobalDataFeeds does not accept connections from this server's IP address. Ask GlobalDataFeeds to allow it."),
            "Access Denied. Key already in use by other session." =>
                Fatal(ProviderErrorCodes.SessionLimit, "GlobalDataFeeds closed this session because the same API key was used to open another one. Each key allows one session: stop the other program or connection that uses it, then connect again."),

            "Data for requested exchange is disabled." =>
                Rejected(ProviderErrorCodes.NotEntitled, "Your GlobalDataFeeds plan does not include data for this exchange."),
            "Function not enabled." =>
                Rejected(ProviderErrorCodes.NotEntitled, "Your GlobalDataFeeds plan does not include this function."),
            "RealtimeSubscription disabled for delayed data." =>
                Rejected(ProviderErrorCodes.NotEntitled, "Your GlobalDataFeeds plan provides delayed data, which cannot be streamed in real time."),
            "Selected periodicity or period disabled." =>
                Rejected(ProviderErrorCodes.NotEntitled, "Your GlobalDataFeeds plan does not include this periodicity."),
            "Reached instrument limitation." =>
                Rejected(ProviderErrorCodes.SubscriptionLimit, "The instrument limit of your GlobalDataFeeds plan is reached."),
            "Bandwidth per hour is limited." or "Calls per hour are limited." =>
                Rejected(ProviderErrorCodes.RateLimited, "The hourly limit of your GlobalDataFeeds plan is reached. Requests resume next hour.", retryable: true),
            "Calls limitation is reached." or "Bandwidth limitation is reached." =>
                Rejected(ProviderErrorCodes.RateLimited, "A usage limit of your GlobalDataFeeds plan is reached.", retryable: true),
            "More than 1 match found. Use exact long format identifier instead." =>
                Rejected(ProviderErrorCodes.ProviderError, "GlobalDataFeeds found more than one instrument for an identifier."),
            "Data unavailable." or "Data unavailable. Send request after market close to get same day's data." =>
                Rejected(ProviderErrorCodes.ProviderError, "GlobalDataFeeds has no data for this request.", retryable: true),

            _ => new(GdfDiagnosticKind.Unrecognised, "GlobalDataFeeds sent a message this adapter does not recognise."),
        };

        static GdfDiagnostic Fatal(string code, string message) =>
            new(GdfDiagnosticKind.Fatal, message, new ProviderException(code, message, isRetryable: false));

        static GdfDiagnostic Rejected(string code, string message, bool retryable = false) =>
            new(GdfDiagnosticKind.RequestRejected, message, new ProviderException(code, message, retryable));
    }

    // ----- Responses -----------------------------------------------------------------------------------------

    /// <summary>The documented MessageType of a JSON message, or null.</summary>
    public static string? MessageTypeOf(JsonElement message) =>
        message.ValueKind == JsonValueKind.Object && message.TryGetProperty("MessageType", out var t) && t.ValueKind == JsonValueKind.String
            ? t.GetString()
            : null;

    /// <summary>Reads a RealtimeResult or LastQuoteResult. Returns false when a required field is missing or malformed.</summary>
    public static bool TryParseQuote(JsonElement m, out GdfQuote quote)
    {
        quote = default!;
        var exchange = String(m, "Exchange");
        var identifier = String(m, "InstrumentIdentifier");
        if (exchange is null || identifier is null)
        {
            return false;
        }

        try
        {
            var lastTrade = EpochSeconds(m, "LastTradeTime");
            var payload = new QuotePayload
            {
                Last = Decimal(m, "LastTradePrice"),
                LastQuantity = Decimal(m, "LastTradeQty"),

                // Interpretation: the documented samples send 0 for a side with no order (an equity's SellPrice 0.0
                // in the GetLastQuote sample). A zero price is shown as "no bid"/"no ask", never as a price of 0.
                Bid = Positive(Decimal(m, "BuyPrice")),
                BidQuantity = Decimal(m, "BuyQty"),
                Ask = Positive(Decimal(m, "SellPrice")),
                AskQuantity = Decimal(m, "SellQty"),
                Open = Decimal(m, "Open"),
                High = Decimal(m, "High"),
                Low = Decimal(m, "Low"),

                // Passed through as the vendor defines it; the documentation does not say whether "Close" is the
                // previous session's close, so it is not used as PreviousClose.
                Close = Decimal(m, "Close"),
                Change = Decimal(m, "PriceChange"),
                ChangePercent = Decimal(m, "PriceChangePercentage"),
                Volume = Decimal(m, "TotalQtyTraded"),
                Turnover = Decimal(m, "Value"),
                AveragePrice = Decimal(m, "AverageTradedPrice"),
                OpenInterest = Decimal(m, "OpenInterest"),
                OpenInterestChange = Decimal(m, "OpenInterestChange"),
                TotalBuyQuantity = Decimal(m, "TotalBuyQty"),
                TotalSellQuantity = Decimal(m, "TotalSellQty"),
                LastTradeTimeUtc = lastTrade,
            };
            quote = new GdfQuote(exchange, identifier, lastTrade, EpochSeconds(m, "ServerTime"), payload);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Reads a LimitationResult (the account's plan).</summary>
    public static GdfLimitation ParseLimitation(JsonElement m)
    {
        var general = m.TryGetProperty("GeneralParams", out var g) && g.ValueKind == JsonValueKind.Object ? g : default;
        var enabled = general.ValueKind != JsonValueKind.Object || Bool(general, "Enabled") != false;
        var expires = general.ValueKind == JsonValueKind.Object ? EpochSeconds(general, "ExpirationDate") : null;

        var exchanges = new List<GdfAllowedExchange>();
        if (m.TryGetProperty("AllowedExchanges", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in list.EnumerateArray())
            {
                if (e.ValueKind == JsonValueKind.Object && String(e, "ExchangeName") is { } name)
                {
                    exchanges.Add(new GdfAllowedExchange(name, Integer(e, "DataDelay"), Integer(e, "AllowedInstruments")));
                }
            }
        }

        var disabled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (m.TryGetProperty("AllowedFunctions", out var functions) && functions.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in functions.EnumerateArray())
            {
                if (f.ValueKind == JsonValueKind.Object && String(f, "FunctionName") is { } name && Bool(f, "IsEnabled") == false)
                {
                    disabled.Add(name);
                }
            }
        }

        return new GdfLimitation(enabled, expires, exchanges, disabled);
    }

    /// <summary>
    /// Converts one item of an InstrumentsResult. Classification follows the documented identifier layout
    /// ("FUTIDX_NIFTY_28NOV2024_XX_0" = type, product, expiry, option type, strike); the mapping of type prefixes
    /// to futures and options is an interpretation. Returns null for items without an identifier.
    /// </summary>
    public static ProviderInstrument? ParseInstrument(GdfExchange exchange, JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object || String(item, "Identifier") is not { } identifier
            || identifier.Length > 200)
        {
            return null;
        }

        var typeCode = identifier.Contains('_', StringComparison.Ordinal) ? identifier[..identifier.IndexOf('_', StringComparison.Ordinal)] : String(item, "Name") ?? string.Empty;
        var type = exchange.SegmentCode == SegmentCodes.Index ? InstrumentType.Index
            : typeCode.StartsWith("FUT", StringComparison.OrdinalIgnoreCase) ? InstrumentType.Future
            : typeCode.StartsWith("OPT", StringComparison.OrdinalIgnoreCase) ? InstrumentType.Option
            : exchange.SegmentCode == SegmentCodes.Cash ? InstrumentType.Equity
            : InstrumentType.Other;

        var tradeSymbol = String(item, "TradeSymbol");
        var isDerivative = type is InstrumentType.Future or InstrumentType.Option;
        var canonical = (isDerivative && tradeSymbol is not null ? tradeSymbol : identifier).ToUpperInvariant();
        if (canonical.Length > 100)
        {
            return null;
        }

        var optionType = String(item, "OptionType")?.ToUpperInvariant() switch
        {
            "CE" => OptionType.Call,
            "PE" => OptionType.Put,
            _ => (OptionType?)null,
        };

        decimal? strike = null;
        decimal? lot = null;
        try
        {
            strike = type == InstrumentType.Option ? Positive(Decimal(item, "StrikePrice")) : null;
            lot = Positive(Decimal(item, "QuotationLot"));
        }
        catch (FormatException)
        {
            // A malformed number leaves the field empty; the instrument itself is still usable.
        }

        var product = String(item, "Product");
        var description = String(item, "Description");
        var name = !string.IsNullOrWhiteSpace(description) ? description : isDerivative ? canonical : identifier;
        return new ProviderInstrument(
            exchange.ProviderCode,
            identifier,
            ProviderToken: Text(item, "TokenNumber"),
            ProviderShortSymbol: tradeSymbol,
            exchange.ExchangeCode,
            exchange.SegmentCode,
            canonical,
            new InstrumentDetails(
                Truncate(name, 200),
                InstrumentKinds.AssetClassFor(exchange.SegmentCode, type),
                type,
                isDerivative ? ParseExpiry(String(item, "Expiry")) : null,
                strike,
                type == InstrumentType.Option ? optionType : null,
                lot,
                TickSize: null, // not in the documented fields
                Isin: String(item, "ISIN") is { Length: 12 } isin ? isin.ToUpperInvariant() : null,
                Underlying: isDerivative ? product?.ToUpperInvariant() : null,
                QuoteCurrency: "INR"));
    }

    /// <summary>Expiry as documented ("25Nov2024"; request samples also use lower case, "30jul2020").</summary>
    public static DateOnly? ParseExpiry(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && DateTime.TryParseExact(value.Trim(), "ddMMMyyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? DateOnly.FromDateTime(d)
            : null;

    // ----- Field readers -------------------------------------------------------------------------------------

    private static string? String(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString())
            ? v.GetString()!.Trim()
            : null;

    /// <summary>A string or a number, as text (token numbers may be either).</summary>
    private static string? Text(JsonElement e, string name) =>
        !e.TryGetProperty(name, out var v) ? null
        : v.ValueKind == JsonValueKind.Number ? v.GetRawText()
        : v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString()!.Trim()
        : null;

    /// <summary>Reads a number without binary floating point. Throws <see cref="FormatException"/> for a malformed value.</summary>
    private static decimal? Decimal(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (v.ValueKind == JsonValueKind.Number)
        {
            return v.TryGetDecimal(out var d) ? d : throw new FormatException(name);
        }

        if (v.ValueKind == JsonValueKind.String)
        {
            var s = v.GetString();
            return string.IsNullOrWhiteSpace(s) ? null
                : decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d
                : throw new FormatException(name);
        }

        throw new FormatException(name);
    }

    private static int? Integer(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;

    private static bool? Bool(JsonElement e, string name) =>
        !e.TryGetProperty(name, out var v) ? null
        : v.ValueKind == JsonValueKind.True ? true
        : v.ValueKind == JsonValueKind.False ? false
        : v.ValueKind == JsonValueKind.String && bool.TryParse(v.GetString(), out var b) ? b
        : null;

    /// <summary>Unix seconds as documented ("no. of seconds since Epoch time"). Zero or absent means unknown.</summary>
    private static DateTimeOffset? EpochSeconds(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var s)
        && s > 0 && s < 253402300800 // before year 10000
            ? DateTimeOffset.FromUnixTimeSeconds(s)
            : null;

    private static decimal? Positive(decimal? value) => value > 0 ? value : null;

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}

/// <summary>A documented GlobalDataFeeds exchange code and its canonical exchange and segment.</summary>
public sealed record GdfExchange(string ProviderCode, string ExchangeCode, string SegmentCode);

public enum GdfDiagnosticKind
{
    /// <summary>Informational; nothing to do.</summary>
    Ignore = 0,

    /// <summary>The session cannot continue (rejected key, key used elsewhere, IP not allowed).</summary>
    Fatal = 1,

    /// <summary>The request just sent was refused; the session continues.</summary>
    RequestRejected = 2,

    Unrecognised = 3,
}

/// <param name="Message">Our own wording, safe to show.</param>
public sealed record GdfDiagnostic(GdfDiagnosticKind Kind, string? Message, ProviderException? Error = null);

public sealed record GdfQuote(
    string Exchange, string Identifier, DateTimeOffset? LastTradeTimeUtc, DateTimeOffset? ServerTimeUtc, QuotePayload Payload);

/// <param name="DataDelay">As documented; the unit is not stated. Any value above zero is treated as delayed.</param>
/// <param name="AllowedInstruments">As documented; the meaning of negative values is not stated.</param>
public sealed record GdfAllowedExchange(string ExchangeName, int? DataDelay, int? AllowedInstruments);

public sealed record GdfLimitation(
    bool Enabled, DateTimeOffset? ExpiresAtUtc, IReadOnlyList<GdfAllowedExchange> Exchanges, IReadOnlySet<string> DisabledFunctions)
{
    public bool IsDelayed(string providerExchange) =>
        Exchanges.Any(e => string.Equals(e.ExchangeName, providerExchange, StringComparison.OrdinalIgnoreCase) && e.DataDelay > 0);
}
