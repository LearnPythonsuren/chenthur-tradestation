using Microsoft.Extensions.Time.Testing;
using TradeStation.Application.MarketData;
using TradeStation.Domain.MarketData;
using TradeStation.Infrastructure.MarketData;

namespace TradeStation.UnitTests.MarketData;

public class MockProviderTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 4, 0, 0, TimeSpan.Zero));

    private static ProviderConnectionConfig Config(string apiKey, ProviderEnvironment env = ProviderEnvironment.Sandbox) => new(
        Guid.NewGuid(), Guid.NewGuid(), MockMarketDataProvider.Code, env, new Dictionary<string, string>(),
        new ProviderSecrets(new Dictionary<string, string> { ["apiKey"] = apiKey, ["apiSecret"] = "secret-value" }));

    [Fact]
    public async Task A_valid_key_reports_synthetic_capabilities_and_entitlements()
    {
        var result = await new MockMarketDataProvider(_clock).TestConnectionAsync(Config("mock_ok"), CancellationToken.None);
        Assert.True(result.Succeeded);
        Assert.Contains(result.Entitlements, g => g is { SegmentCode: "FO", DataType: MarketDataType.OptionChain });
        Assert.All(result.Entitlements, g => Assert.Equal(MockMarketDataProvider.ExchangeCode, g.ExchangeCode));
        Assert.False(result.AccountCapabilities!.ProvidesExchangeTimestamps);
        Assert.Equal(299, result.RateLimit!.Remaining);
    }

    [Fact]
    public async Task An_account_without_derivatives_gets_no_derivative_entitlements()
    {
        var result = await new MockMarketDataProvider(_clock).TestConnectionAsync(Config(MockMarketDataProvider.Keys.NoDerivatives), CancellationToken.None);
        Assert.True(result.Succeeded);
        Assert.DoesNotContain(result.Entitlements, g => g.SegmentCode == "FO");
        Assert.DoesNotContain(MarketDataType.OptionChain, result.AccountCapabilities!.DataTypes);
    }

    [Theory]
    [InlineData("not_a_mock_key")]
    [InlineData(MockMarketDataProvider.Keys.BadKey)]
    public async Task Rejected_keys_fail_without_retry(string key)
    {
        var ex = await Assert.ThrowsAsync<ProviderException>(() => new MockMarketDataProvider(_clock).TestConnectionAsync(Config(key), CancellationToken.None));
        Assert.Equal(ProviderErrorCodes.AuthFailed, ex.Code);
        Assert.False(ex.IsRetryable);
        Assert.DoesNotContain(key, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rate_limited_and_live_environment_are_reported()
    {
        var provider = new MockMarketDataProvider(_clock);
        var limited = await provider.TestConnectionAsync(Config(MockMarketDataProvider.Keys.RateLimited), CancellationToken.None);
        Assert.False(limited.Succeeded);
        Assert.Equal(ProviderErrorCodes.RateLimited, limited.ErrorCode);
        Assert.Equal(0, limited.RateLimit!.Remaining);

        var live = await Assert.ThrowsAsync<ProviderException>(() => provider.TestConnectionAsync(Config("mock_ok", ProviderEnvironment.Live), CancellationToken.None));
        Assert.Equal(ProviderErrorCodes.InvalidConfiguration, live.Code);
    }

    [Fact]
    public async Task A_rejected_session_is_not_retryable()
    {
        var provider = new MockMarketDataProvider(_clock);
        Assert.True((await provider.TestConnectionAsync(Config(MockMarketDataProvider.Keys.ConnectRejected), CancellationToken.None)).Succeeded);
        var ex = await Assert.ThrowsAsync<ProviderException>(() => provider.ConnectAsync(Config(MockMarketDataProvider.Keys.ConnectRejected), CancellationToken.None));
        Assert.False(ex.IsRetryable);
    }

    [Fact]
    public async Task Session_events_are_synthetic_and_never_claim_an_exchange_time()
    {
        var config = Config("mock_ok");
        await using var session = await new MockMarketDataProvider(_clock).ConnectAsync(config, CancellationToken.None);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var events = session.ReadEventsAsync(cts.Token).GetAsyncEnumerator(cts.Token);
        var next = events.MoveNextAsync().AsTask();
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.True(await next);
        var e = events.Current;
        Assert.Equal(MarketEventType.Control, e.EventType);
        Assert.Null(e.ExchangeTimestampUtc);
        Assert.True(e.QualityFlags.HasFlag(QualityFlags.Synthetic));
        Assert.True(e.QualityFlags.HasFlag(QualityFlags.NoExchangeTimestamp));
        Assert.Equal(config.TenantId, e.TenantId);
        Assert.Equal(config.ConnectionId, e.ProviderConnectionId);
        Assert.Equal(1, e.SequenceNumber);
    }

    [Fact]
    public async Task A_flaky_session_drops_with_a_retryable_error()
    {
        await using var session = await new MockMarketDataProvider(_clock).ConnectAsync(Config(MockMarketDataProvider.Keys.Flaky), CancellationToken.None);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var events = session.ReadEventsAsync(cts.Token).GetAsyncEnumerator(cts.Token);
        for (var i = 0; i < 3; i++)
        {
            var next = events.MoveNextAsync().AsTask();
            _clock.Advance(TimeSpan.FromSeconds(1));
            Assert.True(await next);
        }

        var dropped = events.MoveNextAsync().AsTask();
        _clock.Advance(TimeSpan.FromSeconds(1));
        var ex = await Assert.ThrowsAsync<ProviderException>(() => dropped);
        Assert.Equal(ProviderErrorCodes.SessionLost, ex.Code);
        Assert.True(ex.IsRetryable);
    }

    [Fact]
    public async Task Subscription_limits_are_enforced()
    {
        await using var session = await new MockMarketDataProvider(_clock).ConnectAsync(Config("mock_ok"), CancellationToken.None);
        var tooMany = Enumerable.Range(0, 51)
            .Select(i => new InstrumentSubscription(Guid.NewGuid(), "MOCK", "CASH", "MOCK-CASH", $"T{i}", [MarketDataType.Quote]))
            .ToList();
        var ex = await Assert.ThrowsAsync<ProviderException>(() => session.SubscribeAsync(tooMany, CancellationToken.None));
        Assert.Equal(ProviderErrorCodes.SubscriptionLimit, ex.Code);
    }
}
