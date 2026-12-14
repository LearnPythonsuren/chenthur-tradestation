using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using TradeStation.Application.MarketData;
using TradeStation.Domain.MarketData;

namespace TradeStation.Infrastructure.MarketData;

/// <summary>
/// Built-in synthetic provider (spec §14 Phase 2 "mock provider"). It exercises the whole connection workflow
/// without a vendor: credential checks, entitlements, rate-limit reporting, sessions, drops and reconnects.
/// It never produces real market data: every event is flagged <see cref="QualityFlags.Synthetic"/> and carries
/// no exchange timestamp. It lists a few made-up instruments on the synthetic MOCK exchange and streams a random
/// walk for the subscribed ones once a second, with sequence numbers. Special API keys simulate failures
/// (see <see cref="Keys"/>).
/// </summary>
public sealed class MockMarketDataProvider(TimeProvider clock) : IMarketDataProvider
{
    public const string Code = "MOCK";
    public const string ExchangeCode = "MOCK";

    public static readonly ProviderDescriptor DescriptorValue = new(
        Code,
        "Mock provider (synthetic)",
        "Built-in simulator for trying the connection workflow. It produces synthetic data only, never real market data.",
        ProviderType.MarketData,
        ProviderAvailability.Available,
        AvailabilityNote: null,
        IsSynthetic: true,
        DocumentationUrl: null,
        Environments: [ProviderEnvironment.Sandbox],
        Fields:
        [
            new ProviderField("apiKey", "API key", ProviderFieldKind.Secret, Required: true, MaxLength: 200, MinLength: 5,
                Help: "Any value starting with mock_. To see failure handling, try mock_bad_key, mock_rate_limited, mock_timeout, mock_no_derivatives, mock_flaky, mock_gaps or mock_connect_rejected."),
            new ProviderField("apiSecret", "API secret", ProviderFieldKind.Secret, Required: true, MaxLength: 200, MinLength: 8,
                Help: "Any value of 8 or more characters."),
            new ProviderField("clientId", "Client ID", ProviderFieldKind.Text, Required: false, MaxLength: 64,
                Help: "Optional and not secret. Shows how non-secret settings are stored and displayed."),
        ],
        Capabilities: new ProviderCapabilities(
            [
                MarketDataType.InstrumentMaster, MarketDataType.Quote, MarketDataType.LastTradedPrice, MarketDataType.Ohlc,
                MarketDataType.Tick, MarketDataType.Depth, MarketDataType.Futures, MarketDataType.OptionChain,
                MarketDataType.Greeks, MarketDataType.OpenInterest, MarketDataType.ExchangeStatus,
            ],
            [
                new ExchangeCapability(ExchangeCode, "Mock exchange (synthetic)",
                [
                    new SegmentCapability("CASH", "Cash equities",
                        [MarketDataType.InstrumentMaster, MarketDataType.Quote, MarketDataType.LastTradedPrice, MarketDataType.Ohlc, MarketDataType.Tick, MarketDataType.Depth]),
                    new SegmentCapability("FO", "Futures and options",
                        [MarketDataType.InstrumentMaster, MarketDataType.Quote, MarketDataType.Ohlc, MarketDataType.Depth, MarketDataType.Futures, MarketDataType.OptionChain, MarketDataType.Greeks, MarketDataType.OpenInterest]),
                    new SegmentCapability("INDEX", "Indices",
                        [MarketDataType.Quote, MarketDataType.LastTradedPrice, MarketDataType.Ohlc, MarketDataType.ExchangeStatus]),
                ]),
            ],
            new ProviderLimits(MaxSessionsPerConnection: 1, MaxSubscriptions: 200, MaxSubscriptionsPerRequest: 50, RequestsPerSecond: 5),
            SupportsMultiplexedSession: true,
            ProvidesExchangeTimestamps: false,
            ProvidesSequenceNumbers: true));

    public ProviderDescriptor Descriptor => DescriptorValue;

    public async Task<ConnectionTestResult> TestConnectionAsync(ProviderConnectionConfig config, CancellationToken ct)
    {
        var key = CheckCredentials(config);
        var now = clock.GetUtcNow();
        switch (key)
        {
            case Keys.Timeout:
                // Never answers; the caller's timeout ends the test.
                await Task.Delay(Timeout.InfiniteTimeSpan, clock, ct);
                throw new InvalidOperationException("Unreachable.");
            case Keys.RateLimited:
                return ConnectionTestResult.Failed(
                    ProviderErrorCodes.RateLimited,
                    "The mock provider reports that the request limit is used up. Try again after the reset time.",
                    new RateLimitStatus("api-requests-per-minute", 300, 0, now.AddSeconds(60)));
        }

        var segments = DescriptorValue.Capabilities.Exchanges[0].Segments
            .Where(s => key != Keys.NoDerivatives || s.Code != "FO")
            .ToList();
        var account = DescriptorValue.Capabilities with
        {
            Exchanges = [DescriptorValue.Capabilities.Exchanges[0] with { Segments = segments }],
            DataTypes = segments.SelectMany(s => s.DataTypes).Distinct().Order().ToList(),
        };
        var grants = segments.SelectMany(s => s.DataTypes.Select(t => new EntitlementGrant(ExchangeCode, s.Code, t))).ToList();
        return new ConnectionTestResult(true, null, "Credentials accepted by the mock provider (synthetic).", account, grants,
            new RateLimitStatus("api-requests-per-minute", 300, 299, now.AddSeconds(60)));
    }

    public Task<IMarketDataSession> ConnectAsync(ProviderConnectionConfig config, CancellationToken ct)
    {
        var key = CheckCredentials(config);
        if (key == Keys.ConnectRejected)
        {
            throw new ProviderException(ProviderErrorCodes.AuthFailed, "The mock provider rejected the session: the credentials were revoked.", isRetryable: false);
        }

        return Task.FromResult<IMarketDataSession>(new MockSession(config, clock, dropAfterSeconds: key == Keys.Flaky ? 3 : null, skipSequences: key == Keys.Gaps));
    }

    private static string CheckCredentials(ProviderConnectionConfig config)
    {
        if (config.Environment != ProviderEnvironment.Sandbox)
        {
            throw new ProviderException(ProviderErrorCodes.InvalidConfiguration, "The mock provider offers only a sandbox environment.", isRetryable: false);
        }

        var key = config.Secrets.Get("apiKey") ?? string.Empty;
        if (!key.StartsWith("mock_", StringComparison.Ordinal) || key == Keys.BadKey)
        {
            throw new ProviderException(ProviderErrorCodes.AuthFailed, "The mock provider rejected the API key. Mock keys start with mock_.", isRetryable: false);
        }

        if ((config.Secrets.Get("apiSecret") ?? string.Empty).Length < 8)
        {
            throw new ProviderException(ProviderErrorCodes.AuthFailed, "The mock provider rejected the API secret.", isRetryable: false);
        }

        return key;
    }

    /// <summary>API keys with simulated behaviour.</summary>
    public static class Keys
    {
        public const string BadKey = "mock_bad_key";
        public const string RateLimited = "mock_rate_limited";
        public const string Timeout = "mock_timeout";
        public const string NoDerivatives = "mock_no_derivatives";

        /// <summary>Passes the test, then every session drops after three seconds.</summary>
        public const string Flaky = "mock_flaky";

        /// <summary>Passes the test, but the provider refuses to open a session.</summary>
        public const string ConnectRejected = "mock_connect_rejected";

        /// <summary>Streams normally but skips a sequence number every fifth second, to show gap detection.</summary>
        public const string Gaps = "mock_gaps";
    }

    /// <summary>One made-up instrument. Prices are invented and move at random.</summary>
    public sealed record SyntheticInstrument(
        string Segment, string Symbol, string Name, InstrumentType Type, decimal StartPrice, decimal LotSize, bool HasExpiry);

    public static readonly IReadOnlyList<SyntheticInstrument> Instruments =
    [
        new("CASH", "ALPHA", "Alpha Synthetic Ltd", InstrumentType.Equity, 1520.00m, 1m, false),
        new("CASH", "BRAVO", "Bravo Synthetic Industries", InstrumentType.Equity, 642.50m, 1m, false),
        new("CASH", "CHARLIE", "Charlie Synthetic Power", InstrumentType.Equity, 287.35m, 1m, false),
        new("CASH", "DELTA", "Delta Synthetic Bank", InstrumentType.Equity, 1185.20m, 1m, false),
        new("CASH", "ECHO", "Echo Synthetic Pharma", InstrumentType.Equity, 3410.00m, 1m, false),
        new("CASH", "FOXTROT", "Foxtrot Synthetic Motors", InstrumentType.Equity, 905.75m, 1m, false),
        new("INDEX", "MOCK50", "Mock 50 Index (synthetic)", InstrumentType.Index, 22450.00m, 1m, false),
        new("INDEX", "MOCKBANK", "Mock Bank Index (synthetic)", InstrumentType.Index, 48120.00m, 1m, false),
        new("FO", "ALPHA-FUT", "ALPHA futures (synthetic)", InstrumentType.Future, 1528.00m, 250m, true),
        new("FO", "MOCK50-FUT", "MOCK50 futures (synthetic)", InstrumentType.Future, 22510.00m, 50m, true),
    ];

    private const decimal TickSize = 0.05m;

    private sealed class MockSession(ProviderConnectionConfig config, TimeProvider clock, int? dropAfterSeconds, bool skipSequences)
        : IMarketDataSession, IInstrumentSource
    {
        private readonly ConcurrentDictionary<Guid, InstrumentSubscription> _subscriptions = new();
        private readonly ConcurrentDictionary<string, Walk> _walks = new(StringComparer.Ordinal);
        private readonly Random _random = new();
        private bool _closed;

        public RateLimitStatus? RateLimit { get; private set; }

        public string? ListCodeFor(string exchangeCode, string segmentCode) =>
            string.Equals(exchangeCode, ExchangeCode, StringComparison.OrdinalIgnoreCase)
            && Instruments.Any(i => string.Equals(i.Segment, segmentCode, StringComparison.OrdinalIgnoreCase))
                ? $"{ExchangeCode}-{segmentCode.ToUpperInvariant()}"
                : null;

        public Task<IReadOnlyList<ProviderInstrument>> GetInstrumentsAsync(string listCode, CancellationToken ct)
        {
            var prefix = ExchangeCode + "-";
            var segment = listCode.StartsWith(prefix, StringComparison.Ordinal) ? listCode[prefix.Length..] : string.Empty;
            var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
            var expiry = new DateOnly(today.Year, today.Month, 1).AddMonths(2).AddDays(-1);
            IReadOnlyList<ProviderInstrument> list = Instruments
                .Where(i => i.Segment == segment)
                .Select(i => new ProviderInstrument(
                    listCode,
                    i.Symbol,
                    ProviderToken: null,
                    ProviderShortSymbol: null,
                    ExchangeCode,
                    i.Segment,
                    i.Symbol,
                    new InstrumentDetails(
                        i.Name,
                        InstrumentKinds.AssetClassFor(i.Segment, i.Type),
                        i.Type,
                        i.HasExpiry ? expiry : null,
                        StrikePrice: null,
                        OptionType: null,
                        i.LotSize,
                        TickSize,
                        Isin: null,
                        Underlying: i.HasExpiry ? i.Symbol.Split('-')[0] : null,
                        QuoteCurrency: "INR")))
                .ToList();
            return Task.FromResult(list);
        }

        public Task SubscribeAsync(IReadOnlyCollection<InstrumentSubscription> subscriptions, CancellationToken ct)
        {
            var limits = DescriptorValue.Capabilities.Limits;
            if (subscriptions.Count > limits.MaxSubscriptionsPerRequest || _subscriptions.Count + subscriptions.Count > limits.MaxSubscriptions)
            {
                throw new ProviderException(ProviderErrorCodes.SubscriptionLimit, "The mock provider's subscription limit would be exceeded.", isRetryable: false);
            }

            foreach (var s in subscriptions)
            {
                _subscriptions[s.InstrumentId] = s;
            }

            return Task.CompletedTask;
        }

        public Task UnsubscribeAsync(IReadOnlyCollection<InstrumentSubscription> subscriptions, CancellationToken ct)
        {
            foreach (var s in subscriptions)
            {
                _subscriptions.TryRemove(s.InstrumentId, out _);
            }

            return Task.CompletedTask;
        }

        public async IAsyncEnumerable<NormalizedMarketEvent> ReadEventsAsync([EnumeratorCancellation] CancellationToken ct)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), clock);
            long sequence = 0;
            var seconds = 0;
            while (!_closed && await timer.WaitForNextTickAsync(ct))
            {
                seconds++;
                if (dropAfterSeconds is { } limit && seconds > limit)
                {
                    throw new ProviderException(ProviderErrorCodes.SessionLost, "The mock provider dropped the session (simulated).", isRetryable: true);
                }

                if (skipSequences && seconds % 5 == 0)
                {
                    sequence++;
                }

                var now = clock.GetUtcNow();
                RateLimit = new RateLimitStatus("api-requests-per-minute", 300, 300, now.AddSeconds(60));
                yield return Event(++sequence, null, MarketEventType.Control,
                    JsonSerializer.SerializeToElement(new { kind = "heartbeat", subscriptions = _subscriptions.Count }), now);
                foreach (var s in _subscriptions.Values.OrderBy(s => s.ProviderSymbol, StringComparer.Ordinal))
                {
                    var definition = Instruments.FirstOrDefault(i => i.Symbol == s.ProviderSymbol);
                    if (definition is null)
                    {
                        continue;
                    }

                    var walk = _walks.GetOrAdd(definition.Symbol, _ => new Walk(definition.StartPrice));
                    yield return Event(++sequence, s.InstrumentId, MarketEventType.Quote, walk.Step(_random, definition.Type == InstrumentType.Index).ToJson(), now);
                }
            }
        }

        public Task DisconnectAsync(CancellationToken ct)
        {
            _closed = true;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            _closed = true;
            return ValueTask.CompletedTask;
        }

        private NormalizedMarketEvent Event(long sequence, Guid? instrumentId, MarketEventType type, JsonElement payload, DateTimeOffset now) => new(
            Guid.NewGuid(),
            config.TenantId,
            config.ConnectionId,
            Code,
            instrumentId,
            instrumentId is null ? null : ExchangeCode,
            type,
            ExchangeTimestampUtc: null,
            ProviderTimestampUtc: now,
            ReceivedAtUtc: now,
            sequence,
            QuotePayload.Version,
            payload,
            QualityFlags.Synthetic | QualityFlags.NoExchangeTimestamp);
    }

    /// <summary>A random walk in whole ticks, kept in decimals.</summary>
    private sealed class Walk(decimal start)
    {
        private readonly decimal _previousClose = start;
        private decimal _last = start;
        private decimal _high = start;
        private decimal _low = start;
        private decimal _volume;

        public QuotePayload Step(Random random, bool isIndex)
        {
            _last = Math.Max(TickSize, _last + (random.Next(-12, 13) * TickSize));
            _high = Math.Max(_high, _last);
            _low = Math.Min(_low, _last);
            var spread = TickSize * random.Next(1, 4);
            if (!isIndex)
            {
                _volume += random.Next(1, 400);
            }

            var change = _last - _previousClose;
            return new QuotePayload
            {
                Last = _last,
                Bid = isIndex ? null : _last - spread,
                BidQuantity = isIndex ? null : random.Next(1, 500),
                Ask = isIndex ? null : _last + spread,
                AskQuantity = isIndex ? null : random.Next(1, 500),
                Open = _previousClose,
                High = _high,
                Low = _low,
                PreviousClose = _previousClose,
                Change = change,
                ChangePercent = Math.Round(change / _previousClose * 100m, 2, MidpointRounding.AwayFromZero),
                Volume = isIndex ? null : _volume,
            };
        }
    }
}
