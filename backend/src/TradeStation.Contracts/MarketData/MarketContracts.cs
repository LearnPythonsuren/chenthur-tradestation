namespace TradeStation.Contracts.MarketData;

// Instruments and market data (spec §7.4). Prices and quantities are decimal strings, never floating-point
// numbers. Times are UTC; the client converts them to the user's time zone.

public sealed record ExchangeSegmentDto(string Code, string Name);

/// <param name="Segments">Segments the caller's own data connections are entitled to on this exchange.</param>
public sealed record ExchangeDto(
    string Code,
    string Name,
    string? CountryCode,
    string Timezone,
    bool Synthetic,
    IReadOnlyList<ExchangeSegmentDto> Segments);

/// <param name="AssetClass">Equity, Index, Currency, Commodity or Other.</param>
/// <param name="InstrumentType">Equity, Index, Future, Option or Other.</param>
/// <param name="OptionType">Call or Put; null for non-options.</param>
/// <param name="ExpiryDate">yyyy-MM-dd, the exchange's own calendar date.</param>
/// <param name="Synthetic">True for the mock exchange's made-up instruments.</param>
public sealed record InstrumentDto(
    Guid Id,
    string ExchangeCode,
    string SegmentCode,
    string Symbol,
    string Name,
    string AssetClass,
    string InstrumentType,
    string QuoteCurrency,
    string? ExpiryDate,
    string? StrikePrice,
    string? OptionType,
    string? LotSize,
    string? TickSize,
    string? Isin,
    string? Underlying,
    bool Active,
    bool Synthetic);

/// <param name="Truncated">True when more instruments matched than were returned.</param>
public sealed record InstrumentSearchResponse(IReadOnlyList<InstrumentDto> Items, bool Truncated);

/// <summary>
/// One normalised quote. Only fields the provider supplied are present. <see cref="ExchangeTimestampUtc"/> is the
/// provider-reported exchange (last trade) time and is null when the provider sends none; <see cref="ReceivedAtUtc"/>
/// is when the platform received the message and must never be shown as exchange time.
/// </summary>
/// <param name="Quality">Flags such as Synthetic, NoExchangeTimestamp, NoSequenceNumber, SequenceGap, Delayed.</param>
public sealed record MarketQuoteDto(
    Guid InstrumentId,
    Guid ProviderConnectionId,
    string ProviderCode,
    string? Last,
    string? LastQuantity,
    string? Bid,
    string? BidQuantity,
    string? Ask,
    string? AskQuantity,
    string? Open,
    string? High,
    string? Low,
    string? Close,
    string? PreviousClose,
    string? Change,
    string? ChangePercent,
    string? Volume,
    string? Turnover,
    string? AveragePrice,
    string? OpenInterest,
    string? OpenInterestChange,
    DateTimeOffset? ExchangeTimestampUtc,
    DateTimeOffset? ProviderTimestampUtc,
    DateTimeOffset ReceivedAtUtc,
    DateTimeOffset PublishedAtUtc,
    long? SequenceNumber,
    IReadOnlyList<string> Quality);

/// <summary>Health of one data connection's feed, pushed to the tenant's realtime clients.</summary>
/// <param name="State">Connected, Stale (connected but nothing received lately), Reconnecting or Disconnected.</param>
/// <param name="Notice">Latest provider notice, already rewritten as safe text.</param>
public sealed record FeedStatusDto(
    Guid ProviderConnectionId,
    string ProviderCode,
    string State,
    DateTimeOffset? LastEventAtUtc,
    int Subscriptions,
    int PendingSubscriptions,
    int StaleInstruments,
    long SequenceGaps,
    string? Notice,
    DateTimeOffset AtUtc);

public sealed record SubscriptionRejectionDto(Guid InstrumentId, string Code, string Message);

/// <param name="Accepted">Instruments now subscribed, each with its last known quote when there is one.</param>
public sealed record SubscribeResultDto(
    IReadOnlyList<Guid> Accepted,
    IReadOnlyList<MarketQuoteDto> Snapshots,
    IReadOnlyList<SubscriptionRejectionDto> Rejected,
    int Subscribed,
    int Limit);
