using System.Runtime.CompilerServices;
using System.Text.Json;
using TradeStation.Application.MarketData;
using TradeStation.Domain.MarketData;

namespace TradeStation.Infrastructure.MarketData;

/// <summary>
/// Built-in synthetic provider (spec §14 Phase 2 "mock provider"). It exercises the whole connection workflow
/// without a vendor: credential checks, entitlements, rate-limit reporting, sessions, drops and reconnects.
/// It never produces real market data: every event is flagged <see cref="QualityFlags.Synthetic"/> and carries
/// no exchange timestamp. Special API keys simulate failures (see <see cref="Keys"/>).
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
                Help: "Any value starting with mock_. To see failure handling, try mock_bad_key, mock_rate_limited, mock_timeout, mock_no_derivatives, mock_flaky or mock_connect_rejected."),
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

        return Task.FromResult<IMarketDataSession>(new MockSession(config, clock, dropAfterEvents: key == Keys.Flaky ? 3 : null));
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

        /// <summary>Passes the test, then every session drops after three heartbeats.</summary>
        public const string Flaky = "mock_flaky";

        /// <summary>Passes the test, but the provider refuses to open a session.</summary>
        public const string ConnectRejected = "mock_connect_rejected";
    }

    private sealed class MockSession(ProviderConnectionConfig config, TimeProvider clock, int? dropAfterEvents) : IMarketDataSession
    {
        private readonly HashSet<InstrumentSubscription> _subscriptions = [];
        private bool _closed;

        public RateLimitStatus? RateLimit { get; private set; }

        public Task SubscribeAsync(IReadOnlyCollection<InstrumentSubscription> subscriptions, CancellationToken ct)
        {
            var limits = DescriptorValue.Capabilities.Limits;
            if (subscriptions.Count > limits.MaxSubscriptionsPerRequest || _subscriptions.Count + subscriptions.Count > limits.MaxSubscriptions)
            {
                throw new ProviderException(ProviderErrorCodes.SubscriptionLimit, "The mock provider's subscription limit would be exceeded.", isRetryable: false);
            }

            _subscriptions.UnionWith(subscriptions);
            return Task.CompletedTask;
        }

        public Task UnsubscribeAsync(IReadOnlyCollection<InstrumentSubscription> subscriptions, CancellationToken ct)
        {
            _subscriptions.ExceptWith(subscriptions);
            return Task.CompletedTask;
        }

        public async IAsyncEnumerable<NormalizedMarketEvent> ReadEventsAsync([EnumeratorCancellation] CancellationToken ct)
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), clock);
            long sequence = 0;
            while (!_closed && await timer.WaitForNextTickAsync(ct))
            {
                if (dropAfterEvents is { } limit && sequence >= limit)
                {
                    throw new ProviderException(ProviderErrorCodes.SessionLost, "The mock provider dropped the session (simulated).", isRetryable: true);
                }

                sequence++;
                var now = clock.GetUtcNow();
                RateLimit = new RateLimitStatus("api-requests-per-minute", 300, 300, now.AddSeconds(60));
                yield return new NormalizedMarketEvent(
                    Guid.NewGuid(),
                    config.TenantId,
                    config.ConnectionId,
                    Code,
                    InstrumentId: null,
                    ExchangeCode: null,
                    MarketEventType.Control,
                    ExchangeTimestampUtc: null,
                    ProviderTimestampUtc: now,
                    ReceivedAtUtc: now,
                    sequence,
                    PayloadVersion: 1,
                    JsonSerializer.SerializeToElement(new { kind = "heartbeat", subscriptions = _subscriptions.Count }),
                    QualityFlags.Synthetic | QualityFlags.NoExchangeTimestamp);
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
    }
}
