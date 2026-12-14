using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TradeStation.Application.MarketData;
using TradeStation.Domain.MarketData;
using TradeStation.Infrastructure.MarketData.GlobalDataFeeds;

namespace TradeStation.Infrastructure.MarketData;

/// <summary>
/// GlobalDataFeeds WebSockets API adapter (spec §5.4). It is built from the vendor's public documentation only:
/// no test credentials were supplied, so it has not been run against the live service and is listed as
/// <see cref="ProviderAvailability.Unverified"/> (spec §0 rule 8). Each client enters the endpoint address and API
/// key GlobalDataFeeds issued to them; their data reaches only their own tenant (rule 10).
///
/// Documented behaviour this adapter relies on: one active session per API key (a second session invalidates the
/// first), errors sent as plain text, quotes pushed once a second by SubscribeRealtime, times in Unix seconds, no
/// sequence numbers.
/// </summary>
public sealed class GlobalDataFeedsProvider(IOptions<MarketDataOptions> options, TimeProvider clock, ILoggerFactory loggers)
    : IMarketDataProvider
{
    public const string Code = "GLOBALDATAFEEDS";
    public const string DocumentationUrl = "https://globaldatafeeds.in/global-datafeeds-apis/global-datafeeds-apis/";

    public static readonly ProviderDescriptor DescriptorValue = new(
        Code,
        "GlobalDataFeeds",
        "Indian market data from GlobalDataFeeds over their WebSockets API, with your own API key.",
        ProviderType.MarketData,
        ProviderAvailability.Unverified,
        "Built from GlobalDataFeeds' public documentation and not yet tested against their live service. Test with your own key before relying on it, and check that your GlobalDataFeeds agreement allows this use. Each key allows one session: while this connection is connected, other programs using the same key are disconnected, and the reverse.",
        IsSynthetic: false,
        DocumentationUrl,
        Environments: [ProviderEnvironment.Live],
        Fields:
        [
            new ProviderField("endpoint", "WebSocket address", ProviderFieldKind.Text, Required: true, MaxLength: GdfEndpointGuard.MaxLength, MinLength: 8,
                Help: "The address and port GlobalDataFeeds emailed you, for example wss://host.example:port. A ws:// address is not encrypted: your key and data travel in clear text."),
            new ProviderField("apiKey", "API key", ProviderFieldKind.Secret, Required: true, MaxLength: 200, MinLength: 8,
                Help: "Your GlobalDataFeeds API key (access key). It is encrypted at rest and never shown again."),
        ],
        Capabilities: new ProviderCapabilities(
            [MarketDataType.InstrumentMaster, MarketDataType.Quote, MarketDataType.LastTradedPrice, MarketDataType.OpenInterest],
            [
                new ExchangeCapability("NSE", "National Stock Exchange of India",
                [
                    Segment(SegmentCodes.Cash, "Cash equities (NSE)"),
                    Segment(SegmentCodes.FuturesAndOptions, "Futures and options (NFO)"),
                    Segment(SegmentCodes.CurrencyDerivatives, "Currency derivatives (CDS)"),
                    Segment(SegmentCodes.Index, "Indices (NSE_IDX)"),
                ]),
                new ExchangeCapability("BSE", "BSE",
                [
                    Segment(SegmentCodes.Cash, "Cash equities (BSE)"),
                    Segment(SegmentCodes.FuturesAndOptions, "Futures and options (BFO)"),
                ]),
                new ExchangeCapability("MCX", "Multi Commodity Exchange of India", [Segment(SegmentCodes.Commodity, "Commodities (MCX)")]),
                new ExchangeCapability("NCDEX", "National Commodity & Derivatives Exchange", [Segment(SegmentCodes.Commodity, "Commodities (NCDEX)")]),
            ],

            // One session per key is documented. Subscription and request-rate limits depend on the plan and
            // are not published, so they are left open; the vendor refuses requests above the plan's limits.
            new ProviderLimits(MaxSessionsPerConnection: 1, MaxSubscriptions: null, MaxSubscriptionsPerRequest: null, RequestsPerSecond: null),
            SupportsMultiplexedSession: true,
            ProvidesExchangeTimestamps: true,
            ProvidesSequenceNumbers: false),
        TestOpensSession: true);

    private readonly ILogger _logger = loggers.CreateLogger<GlobalDataFeedsProvider>();

    public ProviderDescriptor Descriptor => DescriptorValue;

    private GlobalDataFeedsOptions Settings => options.Value.GlobalDataFeeds;

    public async Task<ConnectionTestResult> TestConnectionAsync(ProviderConnectionConfig config, CancellationToken ct)
    {
        await using var client = await OpenAsync(config, ct);
        var limitation = GdfProtocol.ParseLimitation(
            await client.RequestAsync(GdfProtocol.GetLimitation(), GdfProtocol.MessageTypes.LimitationResult, ct));
        await client.CloseAsync(ct);

        if (!limitation.Enabled)
        {
            return ConnectionTestResult.Failed(ProviderErrorCodes.AuthFailed, "GlobalDataFeeds reports that this API key is disabled.");
        }

        var now = clock.GetUtcNow();
        if (limitation.ExpiresAtUtc is { } expires && expires <= now)
        {
            return ConnectionTestResult.Failed(ProviderErrorCodes.AuthFailed, "GlobalDataFeeds reports that this API key has expired.");
        }

        var realtimeDisabled = limitation.DisabledFunctions.Contains(GdfProtocol.MessageTypes.SubscribeRealtime);
        var listsDisabled = limitation.DisabledFunctions.Contains(GdfProtocol.MessageTypes.GetInstruments);
        var grants = new List<EntitlementGrant>();
        var exchanges = new List<ExchangeCapability>();
        var delayed = new List<string>();
        foreach (var allowed in limitation.Exchanges)
        {
            if (GdfProtocol.FindExchange(allowed.ExchangeName) is not { } exchange)
            {
                continue; // not a documented code; never guessed
            }

            var types = GdfProtocol.DataTypesFor(exchange.SegmentCode)
                .Where(t => t == MarketDataType.InstrumentMaster ? !listsDisabled : !realtimeDisabled)
                .ToList();
            if (types.Count == 0)
            {
                continue;
            }

            if (allowed.DataDelay > 0)
            {
                delayed.Add(exchange.ProviderCode);
            }

            grants.AddRange(types.Select(t => new EntitlementGrant(exchange.ExchangeCode, exchange.SegmentCode, t, ValidTo: limitation.ExpiresAtUtc)));
            var segment = new SegmentCapability(exchange.SegmentCode, SegmentName(exchange), types);
            var index = exchanges.FindIndex(e => e.Code == exchange.ExchangeCode);
            if (index < 0)
            {
                exchanges.Add(new ExchangeCapability(exchange.ExchangeCode, ExchangeCatalogue.Find(exchange.ExchangeCode)?.Name ?? exchange.ExchangeCode, [segment]));
            }
            else
            {
                exchanges[index] = exchanges[index] with { Segments = [.. exchanges[index].Segments, segment] };
            }
        }

        var account = DescriptorValue.Capabilities with
        {
            Exchanges = exchanges,
            DataTypes = exchanges.SelectMany(e => e.Segments).SelectMany(s => s.DataTypes).Distinct().Order().ToList(),
        };
        var message = grants.Count == 0
            ? "GlobalDataFeeds accepted the key, but the plan lists no exchange this adapter supports."
            : $"GlobalDataFeeds accepted the key. Exchanges in your plan: {string.Join(", ", limitation.Exchanges.Select(e => e.ExchangeName).Where(n => GdfProtocol.FindExchange(n) is not null).Order(StringComparer.Ordinal))}."
              + (delayed.Count > 0 ? $" Delayed data: {string.Join(", ", delayed.Order(StringComparer.Ordinal))}." : string.Empty)
              + (Settings.RequireEncryptedEndpoint || config.Settings.GetValueOrDefault("endpoint")?.TrimStart().StartsWith("wss://", StringComparison.OrdinalIgnoreCase) == true
                  ? string.Empty
                  : " Warning: the address is ws://, so the key and data are not encrypted in transit.");
        return new ConnectionTestResult(true, null, message, account, grants, RateLimit: null);
    }

    public async Task<IMarketDataSession> ConnectAsync(ProviderConnectionConfig config, CancellationToken ct)
    {
        var client = await OpenAsync(config, ct);
        try
        {
            // The plan tells which exchanges are delayed, so their quotes can be labelled.
            var limitation = GdfProtocol.ParseLimitation(
                await client.RequestAsync(GdfProtocol.GetLimitation(), GdfProtocol.MessageTypes.LimitationResult, ct));
            return new GdfSession(config, client, limitation, clock, _logger);
        }
        catch
        {
            await client.DisposeAsync();
            throw;
        }
    }

    private async Task<GdfClient> OpenAsync(ProviderConnectionConfig config, CancellationToken ct)
    {
        if (config.Environment != ProviderEnvironment.Live)
        {
            throw new ProviderException(ProviderErrorCodes.InvalidConfiguration, "GlobalDataFeeds offers only a live environment.", isRetryable: false);
        }

        var key = config.Secrets.Get("apiKey");
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ProviderException(ProviderErrorCodes.InvalidConfiguration, "The API key is missing. Enter it again.", isRetryable: false);
        }

        var uri = GdfEndpointGuard.Parse(config.Settings.GetValueOrDefault("endpoint"), Settings.RequireEncryptedEndpoint);
        var endpoint = await GdfEndpointGuard.ResolveAsync(uri, Settings.AllowPrivateNetworkEndpoints, ct);
        return await GdfClient.ConnectAsync(endpoint, key.Trim(), Settings, _logger, ct);
    }

    private static SegmentCapability Segment(string code, string name) => new(code, name, GdfProtocol.DataTypesFor(code));

    private static string SegmentName(GdfExchange exchange) =>
        DescriptorValue.Capabilities.Exchanges.First(e => e.Code == exchange.ExchangeCode).Segments.First(s => s.Code == exchange.SegmentCode).Name;

    /// <summary>One authenticated GlobalDataFeeds session for one connection.</summary>
    private sealed class GdfSession(ProviderConnectionConfig config, GdfClient client, GdfLimitation limitation, TimeProvider clock, ILogger logger)
        : IMarketDataSession, IInstrumentSource
    {
        /// <summary>Instrument lists can be large (all derivatives contracts of an exchange).</summary>
        private static readonly TimeSpan InstrumentListTimeout = TimeSpan.FromMinutes(3);

        private readonly ConcurrentDictionary<(string Exchange, string Symbol), InstrumentSubscription> _subscriptions = new(new KeyComparer());
        private readonly SemaphoreSlim _listLock = new(1, 1);

        public RateLimitStatus? RateLimit => null;

        public string? ListCodeFor(string exchangeCode, string segmentCode) =>
            GdfProtocol.FindExchange(exchangeCode, segmentCode)?.ProviderCode;

        public async Task<IReadOnlyList<ProviderInstrument>> GetInstrumentsAsync(string listCode, CancellationToken ct)
        {
            var exchange = GdfProtocol.FindExchange(listCode)
                ?? throw new ProviderException(ProviderErrorCodes.InvalidConfiguration, "Unknown GlobalDataFeeds exchange code.", isRetryable: false);

            // One InstrumentsResult may be outstanding at a time: answers carry no request id.
            await _listLock.WaitAsync(ct);
            try
            {
                var answer = await client.RequestAsync(GdfProtocol.GetInstruments(exchange.ProviderCode), GdfProtocol.MessageTypes.InstrumentsResult, InstrumentListTimeout, ct);
                if (!answer.TryGetProperty("Result", out var result) || result.ValueKind != JsonValueKind.Array)
                {
                    return [];
                }

                var list = new List<ProviderInstrument>(result.GetArrayLength());
                var skipped = 0;
                foreach (var item in result.EnumerateArray())
                {
                    if (GdfProtocol.ParseInstrument(exchange, item) is { } instrument)
                    {
                        list.Add(instrument);
                    }
                    else
                    {
                        skipped++;
                    }
                }

                if (skipped > 0)
                {
                    MarketDataMetrics.ParseFailures.Add(skipped, new KeyValuePair<string, object?>("provider", Code));
                    logger.LogInformation("Skipped {Count} unreadable instruments in the GlobalDataFeeds {Exchange} list", skipped, exchange.ProviderCode);
                }

                return list;
            }
            finally
            {
                _listLock.Release();
            }
        }

        public async Task SubscribeAsync(IReadOnlyCollection<InstrumentSubscription> subscriptions, CancellationToken ct)
        {
            foreach (var s in subscriptions)
            {
                _subscriptions[(s.ProviderExchange, s.ProviderSymbol)] = s;
                await client.SendAsync(GdfProtocol.SubscribeRealtime(s.ProviderExchange, s.ProviderSymbol, unsubscribe: false), ct);
            }
        }

        public async Task UnsubscribeAsync(IReadOnlyCollection<InstrumentSubscription> subscriptions, CancellationToken ct)
        {
            foreach (var s in subscriptions)
            {
                _subscriptions.TryRemove((s.ProviderExchange, s.ProviderSymbol), out _);
                await client.SendAsync(GdfProtocol.SubscribeRealtime(s.ProviderExchange, s.ProviderSymbol, unsubscribe: true), ct);
            }
        }

        public async IAsyncEnumerable<NormalizedMarketEvent> ReadEventsAsync([EnumeratorCancellation] CancellationToken ct)
        {
            await foreach (var inbound in client.ReadPushesAsync(ct))
            {
                var now = clock.GetUtcNow();
                if (inbound.Notice is { } notice)
                {
                    yield return Event(null, null, MarketEventType.Control, null, null, now,
                        JsonSerializer.SerializeToElement(new { kind = "notice", notice }), QualityFlags.NoSequenceNumber);
                    continue;
                }

                if (inbound.Push is not { } push || !GdfProtocol.TryParseQuote(push, out var quote))
                {
                    MarketDataMetrics.ParseFailures.Add(1, new KeyValuePair<string, object?>("provider", Code));
                    continue;
                }

                if (!_subscriptions.TryGetValue((quote.Exchange, quote.Identifier), out var subscription))
                {
                    // Pushes can still arrive for a moment after unsubscribing.
                    MarketDataMetrics.EventsDropped.Add(1, new KeyValuePair<string, object?>("reason", "not_subscribed"));
                    continue;
                }

                var flags = QualityFlags.NoSequenceNumber;
                if (quote.LastTradeTimeUtc is null)
                {
                    flags |= QualityFlags.NoExchangeTimestamp;
                }

                if (limitation.IsDelayed(quote.Exchange))
                {
                    flags |= QualityFlags.Delayed;
                }

                // LastTradeTime is the only exchange-side time GlobalDataFeeds documents; ServerTime is the
                // vendor's own clock. Receive time is kept separately and never used as either.
                yield return Event(subscription.InstrumentId, subscription.ExchangeCode, MarketEventType.Quote,
                    quote.LastTradeTimeUtc, quote.ServerTimeUtc, now, quote.Payload.ToJson(), flags);
            }
        }

        public Task DisconnectAsync(CancellationToken ct) => client.CloseAsync(ct);

        public async ValueTask DisposeAsync()
        {
            await client.DisposeAsync();
            _listLock.Dispose();
        }

        private NormalizedMarketEvent Event(
            Guid? instrumentId, string? exchangeCode, MarketEventType type, DateTimeOffset? exchangeTime, DateTimeOffset? providerTime,
            DateTimeOffset receivedAt, JsonElement payload, QualityFlags flags) => new(
            Guid.NewGuid(),
            config.TenantId,
            config.ConnectionId,
            Code,
            instrumentId,
            exchangeCode,
            type,
            exchangeTime,
            providerTime,
            receivedAt,
            SequenceNumber: null,
            QuotePayload.Version,
            payload,
            flags);

        private sealed class KeyComparer : IEqualityComparer<(string Exchange, string Symbol)>
        {
            public bool Equals((string Exchange, string Symbol) x, (string Exchange, string Symbol) y) =>
                string.Equals(x.Exchange, y.Exchange, StringComparison.OrdinalIgnoreCase)
                && string.Equals(x.Symbol, y.Symbol, StringComparison.OrdinalIgnoreCase);

            public int GetHashCode((string Exchange, string Symbol) obj) =>
                HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Exchange), StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Symbol));
        }
    }
}
