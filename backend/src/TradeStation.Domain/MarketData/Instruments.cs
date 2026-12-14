using TradeStation.Domain.Common;

namespace TradeStation.Domain.MarketData;

public enum AssetClass
{
    Equity = 0,
    Index = 1,
    Currency = 2,
    Commodity = 3,
    Other = 4,
}

public enum InstrumentType
{
    Equity = 0,
    Index = 1,
    Future = 2,
    Option = 3,
    Other = 4,
}

public enum OptionType
{
    Call = 0,
    Put = 1,
}

/// <summary>
/// A trading venue (spec §6.3). Rows come from <c>ExchangeCatalogue</c> in code, not from vendors, so a provider
/// cannot invent an exchange. Trading calendars are not modelled yet: <see cref="CalendarCode"/> stays empty until
/// an authoritative calendar source is integrated (spec §0 rule 15).
/// </summary>
public sealed class Exchange
{
    private Exchange()
    {
        Code = string.Empty;
        Name = string.Empty;
        Timezone = string.Empty;
    }

    public Exchange(Guid id, string code, string name, string? countryCode, string timezone, bool isSynthetic, DateTimeOffset now)
    {
        Id = id;
        Code = NormalizeCode(code);
        Name = Guard.NotBlank(name, "Exchange name", 100);
        CountryCode = string.IsNullOrWhiteSpace(countryCode) ? null : countryCode.Trim().ToUpperInvariant();
        Timezone = TimeZones.Require(timezone);
        IsSynthetic = isSynthetic;
        Active = true;
        CreatedAt = now;
    }

    public Guid Id { get; private set; }

    public string Code { get; private set; }

    public string Name { get; private set; }

    public string? CountryCode { get; private set; }

    /// <summary>IANA time zone used to display this venue's times (Asia/Kolkata for Indian exchanges).</summary>
    public string Timezone { get; private set; }

    public string? CalendarCode { get; private set; }

    /// <summary>True for the simulator's venue: nothing listed there is a real instrument.</summary>
    public bool IsSynthetic { get; private set; }

    public bool Active { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public static string NormalizeCode(string code) => Guard.NotBlank(code, "Exchange code", 20).ToUpperInvariant();
}

/// <summary>
/// A canonical instrument with a stable internal id (spec §5.3, §6.3). The same instrument can be reachable through
/// several providers; each provider's own symbol or token lives in <see cref="ProviderInstrumentMapping"/>.
/// Prices, strikes, lot and tick sizes are decimals (spec §0 rule 13); a value the source did not supply stays null.
/// </summary>
public sealed class Instrument
{
    public const int MaxSymbolLength = 100;
    public const int MaxNameLength = 200;

    private Instrument()
    {
        ExchangeCode = string.Empty;
        SegmentCode = string.Empty;
        CanonicalSymbol = string.Empty;
        DisplayName = string.Empty;
        QuoteCurrency = string.Empty;
        SearchText = string.Empty;
    }

    public Instrument(Guid id, Guid exchangeId, string exchangeCode, string segmentCode, string canonicalSymbol, DateTimeOffset now)
    {
        Id = id;
        ExchangeId = exchangeId;
        ExchangeCode = Exchange.NormalizeCode(exchangeCode);
        SegmentCode = Guard.NotBlank(segmentCode, "Segment code", 20).ToUpperInvariant();
        CanonicalSymbol = Guard.NotBlank(canonicalSymbol, "Symbol", MaxSymbolLength).ToUpperInvariant();
        DisplayName = CanonicalSymbol;
        QuoteCurrency = "INR";
        SearchText = CanonicalSymbol.ToLowerInvariant();
        Active = true;
        CreatedAt = now;
        UpdatedAt = now;
    }

    public Guid Id { get; private set; }

    public Guid ExchangeId { get; private set; }

    /// <summary>Copy of the exchange code, so searches and entitlement checks need no join.</summary>
    public string ExchangeCode { get; private set; }

    public string SegmentCode { get; private set; }

    public string CanonicalSymbol { get; private set; }

    public string DisplayName { get; private set; }

    public AssetClass AssetClass { get; private set; }

    public InstrumentType InstrumentType { get; private set; }

    public string? BaseCurrency { get; private set; }

    public string QuoteCurrency { get; private set; }

    public DateOnly? ExpiryDate { get; private set; }

    public decimal? StrikePrice { get; private set; }

    public OptionType? OptionType { get; private set; }

    public decimal? LotSize { get; private set; }

    public decimal? TickSize { get; private set; }

    public string? Isin { get; private set; }

    public string? Underlying { get; private set; }

    public bool Active { get; private set; }

    /// <summary>Lower-case symbol, name, underlying and ISIN, for case-insensitive search.</summary>
    public string SearchText { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    /// <returns>True when anything changed.</returns>
    public bool Update(InstrumentDetails d, DateTimeOffset now)
    {
        var name = string.IsNullOrWhiteSpace(d.DisplayName) ? CanonicalSymbol : Truncate(d.DisplayName.Trim(), MaxNameLength);
        var isin = string.IsNullOrWhiteSpace(d.Isin) ? null : d.Isin.Trim().ToUpperInvariant();
        var underlying = string.IsNullOrWhiteSpace(d.Underlying) ? null : Truncate(d.Underlying.Trim().ToUpperInvariant(), MaxSymbolLength);
        var currency = string.IsNullOrWhiteSpace(d.QuoteCurrency) ? "INR" : d.QuoteCurrency.Trim().ToUpperInvariant();
        var changed = name != DisplayName || d.AssetClass != AssetClass || d.InstrumentType != InstrumentType
                      || d.ExpiryDate != ExpiryDate || d.StrikePrice != StrikePrice || d.OptionType != OptionType
                      || d.LotSize != LotSize || d.TickSize != TickSize || isin != Isin || underlying != Underlying
                      || currency != QuoteCurrency || !Active;
        if (!changed)
        {
            return false;
        }

        DisplayName = name;
        AssetClass = d.AssetClass;
        InstrumentType = d.InstrumentType;
        ExpiryDate = d.ExpiryDate;
        StrikePrice = d.StrikePrice;
        OptionType = d.OptionType;
        LotSize = d.LotSize;
        TickSize = d.TickSize;
        Isin = isin;
        Underlying = underlying;
        QuoteCurrency = currency;
        Active = true;
        SearchText = string.Join(' ', new[] { CanonicalSymbol, name, underlying, isin }.Where(s => !string.IsNullOrEmpty(s))).ToLowerInvariant();
        UpdatedAt = now;
        return true;
    }

    public void Deactivate(DateTimeOffset now)
    {
        if (Active)
        {
            Active = false;
            UpdatedAt = now;
        }
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}

/// <summary>Instrument attributes as one provider describes them.</summary>
public sealed record InstrumentDetails(
    string? DisplayName,
    AssetClass AssetClass,
    InstrumentType InstrumentType,
    DateOnly? ExpiryDate,
    decimal? StrikePrice,
    OptionType? OptionType,
    decimal? LotSize,
    decimal? TickSize,
    string? Isin,
    string? Underlying,
    string? QuoteCurrency);

/// <summary>
/// A provider's own identifier for a canonical instrument (spec §5.3). Identifiers are unique only within one
/// provider and one provider exchange code, never globally; a mapping that disappears from the provider's list is
/// closed with <see cref="ValidTo"/> instead of deleted, so symbol changes and expiries keep their history.
/// </summary>
public sealed class ProviderInstrumentMapping
{
    private ProviderInstrumentMapping()
    {
        ProviderCode = string.Empty;
        ProviderExchange = string.Empty;
        ProviderSymbol = string.Empty;
        MasterVersion = string.Empty;
    }

    public ProviderInstrumentMapping(
        Guid id,
        Guid providerId,
        string providerCode,
        Guid exchangeId,
        Guid instrumentId,
        string providerExchange,
        string providerSymbol,
        string? providerToken,
        string? providerShortSymbol,
        string masterVersion,
        DateTimeOffset now)
    {
        Id = id;
        ProviderId = providerId;
        ProviderCode = providerCode;
        ExchangeId = exchangeId;
        InstrumentId = instrumentId;
        ProviderExchange = Guard.NotBlank(providerExchange, "Provider exchange", 20).ToUpperInvariant();
        ProviderSymbol = Guard.NotBlank(providerSymbol, "Provider symbol", 150);
        ProviderToken = string.IsNullOrWhiteSpace(providerToken) ? null : providerToken.Trim();
        ProviderShortSymbol = string.IsNullOrWhiteSpace(providerShortSymbol) ? null : providerShortSymbol.Trim();
        MasterVersion = masterVersion;
        ValidFrom = now;
        UpdatedAt = now;
    }

    public Guid Id { get; private set; }

    public Guid ProviderId { get; private set; }

    public string ProviderCode { get; private set; }

    public Guid ExchangeId { get; private set; }

    public Guid InstrumentId { get; private set; }

    /// <summary>The vendor's exchange or segment code (for example NFO), which may differ from the canonical one.</summary>
    public string ProviderExchange { get; private set; }

    /// <summary>The identifier the vendor expects in subscription requests.</summary>
    public string ProviderSymbol { get; private set; }

    /// <summary>Exchange token number, when the vendor supplies one.</summary>
    public string? ProviderToken { get; private set; }

    public string? ProviderShortSymbol { get; private set; }

    public string MasterVersion { get; private set; }

    public DateTimeOffset ValidFrom { get; private set; }

    public DateTimeOffset? ValidTo { get; private set; }

    public DateTimeOffset UpdatedAt { get; private set; }

    public bool IsCurrent => ValidTo is null;

    public void Refresh(string? providerToken, string? providerShortSymbol, string masterVersion, DateTimeOffset now)
    {
        ProviderToken = string.IsNullOrWhiteSpace(providerToken) ? null : providerToken.Trim();
        ProviderShortSymbol = string.IsNullOrWhiteSpace(providerShortSymbol) ? null : providerShortSymbol.Trim();
        MasterVersion = masterVersion;
        UpdatedAt = now;
    }

    public void Close(DateTimeOffset now)
    {
        ValidTo ??= now;
        UpdatedAt = now;
    }
}

public enum InstrumentSyncStatus
{
    Running = 0,
    Succeeded = 1,
    Failed = 2,
}

/// <summary>
/// State of the instrument list for one provider and one provider exchange code. The row doubles as a lease, so
/// only one market-data session in the whole deployment downloads a given list at a time.
/// </summary>
public sealed class InstrumentMasterSync
{
    private InstrumentMasterSync()
    {
        ProviderCode = string.Empty;
        ProviderExchange = string.Empty;
    }

    public InstrumentMasterSync(Guid id, Guid providerId, string providerCode, string providerExchange)
    {
        Id = id;
        ProviderId = providerId;
        ProviderCode = providerCode;
        ProviderExchange = providerExchange.Trim().ToUpperInvariant();
        Status = InstrumentSyncStatus.Failed;
    }

    public Guid Id { get; private set; }

    public Guid ProviderId { get; private set; }

    public string ProviderCode { get; private set; }

    public string ProviderExchange { get; private set; }

    public InstrumentSyncStatus Status { get; private set; }

    public string? LeaseOwner { get; private set; }

    public DateTimeOffset? LeaseExpiresAt { get; private set; }

    public DateTimeOffset? StartedAt { get; private set; }

    public DateTimeOffset? CompletedAt { get; private set; }

    /// <summary>When the last successful download finished.</summary>
    public DateTimeOffset? LastSucceededAt { get; private set; }

    public string? MasterVersion { get; private set; }

    public int InstrumentCount { get; private set; }

    public int AddedCount { get; private set; }

    public int RetiredCount { get; private set; }

    /// <summary>Provider rows skipped because they could not be mapped unambiguously.</summary>
    public int SkippedCount { get; private set; }

    public string? ErrorCode { get; private set; }

    public string? ErrorMessage { get; private set; }

    public void Complete(string masterVersion, int total, int added, int retired, int skipped, DateTimeOffset now)
    {
        Status = InstrumentSyncStatus.Succeeded;
        MasterVersion = masterVersion;
        InstrumentCount = total;
        AddedCount = added;
        RetiredCount = retired;
        SkippedCount = skipped;
        ErrorCode = null;
        ErrorMessage = null;
        CompletedAt = now;
        LastSucceededAt = now;
        LeaseOwner = null;
        LeaseExpiresAt = null;
    }

    public void Fail(string code, string message, DateTimeOffset now)
    {
        Status = InstrumentSyncStatus.Failed;
        ErrorCode = code;
        ErrorMessage = ProviderConnection.Truncate(message);
        CompletedAt = now;
        LeaseOwner = null;
        LeaseExpiresAt = null;
    }
}
