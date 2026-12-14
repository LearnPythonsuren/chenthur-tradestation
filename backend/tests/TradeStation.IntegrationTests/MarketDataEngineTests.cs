using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TradeStation.Application.MarketData;
using TradeStation.Contracts.MarketData;
using TradeStation.Domain.MarketData;
using TradeStation.Infrastructure.MarketData;
using TradeStation.Infrastructure.Persistence;
using TradeStation.Testing;

namespace TradeStation.IntegrationTests;

/// <summary>
/// Phase 3 end to end with the mock provider: instrument sync, search scoped to the tenant's own connections,
/// interest-driven subscriptions, the normalised quote pipeline, the last-quote endpoint and the realtime hub.
/// </summary>
public class MarketDataEngineTests(ApiFactory f) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Instruments_are_synced_searched_and_scoped_to_the_tenants_own_connections()
    {
        var user = await f.CreateUserAsync();
        var outsider = await f.CreateUserAsync();
        var (connectionId, supervisor) = await StartMockAsync(user, "worker-instruments");
        try
        {
            var alpha = await FindAsync(user, "ALPHA");
            Assert.Equal("MOCK", alpha.ExchangeCode);
            Assert.Equal("CASH", alpha.SegmentCode);
            Assert.Equal("Equity", alpha.InstrumentType);
            Assert.True(alpha.Synthetic);
            Assert.Equal("0.05", alpha.TickSize);

            // Ranking: the exact symbol first, then symbols that start with the term.
            var search = await (await user.Client.GetAsync("/api/v1/instruments/search?q=alpha")).ReadAsync<InstrumentSearchResponse>(HttpStatusCode.OK);
            Assert.Equal(["ALPHA", "ALPHA-FUT"], search.Items.Select(i => i.Symbol));
            var future = search.Items[1];
            Assert.Equal("Future", future.InstrumentType);
            Assert.Equal("250", future.LotSize);
            Assert.Equal("ALPHA", future.Underlying);
            Assert.NotNull(future.ExpiryDate);

            var filtered = await (await user.Client.GetAsync("/api/v1/instruments/search?q=mock&segment=INDEX")).ReadAsync<InstrumentSearchResponse>(HttpStatusCode.OK);
            Assert.Equal(["MOCK50", "MOCKBANK"], filtered.Items.Select(i => i.Symbol));
            Assert.All(filtered.Items, i => Assert.Equal("Index", i.AssetClass));

            var exchanges = await (await user.Client.GetAsync("/api/v1/exchanges")).ReadAsync<List<ExchangeDto>>(HttpStatusCode.OK);
            var mock = Assert.Single(exchanges);
            Assert.Equal("MOCK", mock.Code);
            Assert.True(mock.Synthetic);
            Assert.Equal(["CASH", "FO", "INDEX"], mock.Segments.Select(s => s.Code));

            var one = await (await user.Client.GetAsync($"/api/v1/instruments/{alpha.Id}")).ReadAsync<InstrumentDto>(HttpStatusCode.OK);
            Assert.Equal(alpha, one);
            var many = await (await user.Client.GetAsync($"/api/v1/instruments?ids={future.Id},{Guid.NewGuid()},{alpha.Id}")).ReadAsync<List<InstrumentDto>>(HttpStatusCode.OK);
            Assert.Equal([future.Id, alpha.Id], many.Select(i => i.Id));

            await (await user.Client.GetAsync("/api/v1/instruments/search?q=")).ExpectErrorAsync(HttpStatusCode.BadRequest, "SEARCH_QUERY_INVALID");
            await (await user.Client.GetAsync("/api/v1/instruments/search?q=a&type=Bond")).ExpectErrorAsync(HttpStatusCode.BadRequest, "INSTRUMENT_TYPE_INVALID");
            await (await user.Client.GetAsync("/api/v1/instruments?ids=nope")).ExpectErrorAsync(HttpStatusCode.BadRequest, "INSTRUMENT_ID_INVALID");

            // Another workspace without a data connection sees nothing of this one's subscription.
            var none = await (await outsider.Client.GetAsync("/api/v1/instruments/search?q=alpha")).ReadAsync<InstrumentSearchResponse>(HttpStatusCode.OK);
            Assert.Empty(none.Items);
            Assert.Empty(await (await outsider.Client.GetAsync("/api/v1/exchanges")).ReadAsync<List<ExchangeDto>>(HttpStatusCode.OK));
            await (await outsider.Client.GetAsync($"/api/v1/instruments/{alpha.Id}")).ExpectErrorAsync(HttpStatusCode.NotFound, "INSTRUMENT_NOT_FOUND");
            Assert.Empty(await (await outsider.Client.GetAsync($"/api/v1/instruments?ids={alpha.Id}")).ReadAsync<List<InstrumentDto>>(HttpStatusCode.OK));
            await (await outsider.Client.GetAsync($"/api/v1/market/quote/{alpha.Id}")).ExpectErrorAsync(HttpStatusCode.Conflict, "NO_ACTIVE_CONNECTION");

            // Provider mappings record the vendor's own identifiers, scoped to the provider and its list code.
            var mapping = await f.WithScopeAsync(sp => sp.GetRequiredService<AppDbContext>().ProviderInstrumentMappings.AsNoTracking()
                .SingleAsync(m => m.InstrumentId == alpha.Id));
            Assert.Equal("MOCK-CASH", mapping.ProviderExchange);
            Assert.Equal("ALPHA", mapping.ProviderSymbol);
            Assert.Null(mapping.ValidTo);
        }
        finally
        {
            await supervisor.ShutDownAsync(user, connectionId);
        }
    }

    [Fact]
    public async Task A_symbol_that_vanishes_from_a_provider_list_is_closed_not_deleted()
    {
        var sync = f.Services.GetRequiredService<InstrumentMasterSynchronizer>();
        var providerId = await f.WithScopeAsync(sp => sp.GetRequiredService<AppDbContext>().Providers.AsNoTracking()
            .Where(p => p.Code == MockMarketDataProvider.Code).Select(p => p.Id).SingleAsync());

        // A list of its own, so the shared mock lists the other tests use are untouched.
        var suffix = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var listCode = $"TEST-{suffix}";
        var kept = $"ZZKEEP{suffix}";
        var gone = $"ZZGONE{suffix}";
        ProviderInstrument Row(string symbol) => new(
            listCode, symbol, ProviderToken: null, ProviderShortSymbol: null, MockMarketDataProvider.ExchangeCode, "CASH", symbol,
            new InstrumentDetails(symbol, AssetClass.Equity, InstrumentType.Equity, null, null, null, 1m, 0.05m, null, null, "INR"));

        var first = await sync.ApplyAsync(providerId, MockMarketDataProvider.Code, listCode, [Row(kept), Row(gone)], CancellationToken.None);
        Assert.Equal((2, 2, 0, 0), (first.Total, first.Added, first.Retired, first.Skipped));

        f.Clock.Advance(TimeSpan.FromSeconds(1)); // the next download is a new list version
        var second = await sync.ApplyAsync(providerId, MockMarketDataProvider.Code, listCode, [Row(kept)], CancellationToken.None);
        Assert.Equal((1, 0, 1, 0), (second.Total, second.Added, second.Retired, second.Skipped));
        Assert.NotEqual(first.Version, second.Version);

        var (mappings, instruments) = await f.WithScopeAsync(async sp =>
        {
            var db = sp.GetRequiredService<AppDbContext>();
            var m = await db.ProviderInstrumentMappings.AsNoTracking().Where(x => x.ProviderExchange == listCode).ToListAsync();
            var i = await db.Instruments.AsNoTracking().Where(x => x.CanonicalSymbol == kept || x.CanonicalSymbol == gone).ToListAsync();
            return (m, i);
        });

        // Both mappings are still there: the vanished one is closed with the time it vanished, never deleted.
        Assert.Equal(2, mappings.Count);
        var keptMapping = Assert.Single(mappings, m => m.ProviderSymbol == kept);
        var goneMapping = Assert.Single(mappings, m => m.ProviderSymbol == gone);
        Assert.Null(keptMapping.ValidTo);
        Assert.Equal(second.Version, keptMapping.MasterVersion);
        // PostgreSQL keeps microseconds; .NET keeps 100 ns ticks.
        Assert.Equal(f.Clock.GetUtcNow(), Assert.NotNull(goneMapping.ValidTo), TimeSpan.FromMilliseconds(1));

        // An instrument no provider maps any more is kept for history but no longer active.
        Assert.True(Assert.Single(instruments, i => i.CanonicalSymbol == kept).Active);
        Assert.False(Assert.Single(instruments, i => i.CanonicalSymbol == gone).Active);
    }

    [Fact]
    public async Task Client_interest_drives_subscriptions_and_quotes_reach_the_last_quote_endpoint()
    {
        var user = await f.CreateUserAsync();
        var (connectionId, supervisor) = await StartMockAsync(user, "worker-quotes");
        var bus = f.Services.GetRequiredService<IMarketBus>();
        var received = new ConcurrentQueue<MarketBusMessage>();
        await using var listener = await bus.SubscribeMessagesAsync(m =>
        {
            received.Enqueue(m);
            return ValueTask.CompletedTask;
        }, CancellationToken.None);
        try
        {
            var bravo = await FindAsync(user, "BRAVO");
            await (await user.Client.GetAsync($"/api/v1/market/quote/{bravo.Id}")).ExpectErrorAsync(HttpStatusCode.NotFound, "NO_QUOTE_YET");

            // A gateway announces that a client watches BRAVO: the worker subscribes and quotes flow.
            await bus.SetInterestAsync("gateway-test", new Dictionary<Guid, IReadOnlyCollection<Guid>> { [connectionId] = [bravo.Id] }, TimeSpan.FromMinutes(5), CancellationToken.None);
            await DriveAsync(supervisor, () => received.Count(m => m.Quote?.InstrumentId == bravo.Id) >= 3, "three BRAVO quotes");
            Assert.Equal(1, supervisor.PipelineFor(connectionId)!.Subscriptions);

            // Heartbeats share the session's sequence numbers: an unbroken stream must report no gap.
            Assert.Equal(0, supervisor.PipelineFor(connectionId)!.SequenceGapCount);
            Assert.DoesNotContain(received, m => m.Quote is { } q && q.Quality.Contains("SequenceGap"));

            var quote = await (await user.Client.GetAsync($"/api/v1/market/quote/{bravo.Id}")).ReadAsync<MarketQuoteDto>(HttpStatusCode.OK);
            Assert.Equal(connectionId, quote.ProviderConnectionId);
            Assert.Equal("MOCK", quote.ProviderCode);
            Assert.NotNull(quote.Last);
            Assert.True(decimal.TryParse(quote.Last, System.Globalization.CultureInfo.InvariantCulture, out var last) && last > 0);

            // Synthetic, and never an exchange time the provider did not send.
            Assert.Contains("Synthetic", quote.Quality);
            Assert.Contains("NoExchangeTimestamp", quote.Quality);
            Assert.Null(quote.ExchangeTimestampUtc);
            Assert.NotNull(quote.ProviderTimestampUtc);

            // Every message is addressed to this tenant only.
            Assert.All(received, m => Assert.Equal(user.Me.TenantId, m.TenantId));
            Assert.Contains(received, m => m.Type == MarketBusMessageType.FeedStatus && m.Status!.ProviderConnectionId == connectionId);

            // Interest withdrawn: the worker unsubscribes.
            await bus.SetInterestAsync("gateway-test", new Dictionary<Guid, IReadOnlyCollection<Guid>>(), TimeSpan.FromMinutes(5), CancellationToken.None);
            await DriveAsync(supervisor, () => supervisor.PipelineFor(connectionId)?.Subscriptions == 0, "unsubscribe");
        }
        finally
        {
            await supervisor.ShutDownAsync(user, connectionId);
        }
    }

    [Fact]
    public async Task Sequence_gaps_are_detected_and_reported_on_the_feed_status()
    {
        var user = await f.CreateUserAsync();
        var (connectionId, supervisor) = await StartMockAsync(user, "worker-gaps", apiKey: "mock_gaps");
        var bus = f.Services.GetRequiredService<IMarketBus>();
        var statuses = new ConcurrentQueue<FeedStatusDto>();
        await using var listener = await bus.SubscribeMessagesAsync(m =>
        {
            if (m.Status is { } s && s.ProviderConnectionId == connectionId)
            {
                statuses.Enqueue(s);
            }

            return ValueTask.CompletedTask;
        }, CancellationToken.None);
        try
        {
            var charlie = await FindAsync(user, "CHARLIE");
            await bus.SetInterestAsync("gateway-gaps", new Dictionary<Guid, IReadOnlyCollection<Guid>> { [connectionId] = [charlie.Id] }, TimeSpan.FromMinutes(5), CancellationToken.None);
            await DriveAsync(supervisor, () => statuses.Any(s => s.SequenceGaps > 0), "a reported sequence gap");
            Assert.True(supervisor.PipelineFor(connectionId)!.SequenceGapCount > 0);
        }
        finally
        {
            await supervisor.ShutDownAsync(user, connectionId);
        }
    }

    [Fact]
    public async Task Hub_streams_quotes_to_the_subscribing_tenant_only()
    {
        var user = await f.CreateUserAsync();
        var outsider = await f.CreateUserAsync();
        var (connectionId, supervisor) = await StartMockAsync(user, "worker-hub");
        await using var gateway = new RealtimeFactory(f, new Dictionary<string, string?> { ["Realtime:MaxSubscriptionsPerClient"] = "2" });
        var mine = new ConcurrentQueue<MarketQuoteDto>();
        var theirs = new ConcurrentQueue<MarketQuoteDto>();
        var statuses = new ConcurrentQueue<FeedStatusDto>();
        await using var hub = gateway.Connect(user.Tokens.AccessToken);
        await using var otherHub = gateway.Connect(outsider.Tokens.AccessToken);
        hub.On<MarketQuoteDto>("quote", mine.Enqueue);
        hub.On<FeedStatusDto>("feedStatus", statuses.Enqueue);
        otherHub.On<MarketQuoteDto>("quote", theirs.Enqueue);
        otherHub.On<FeedStatusDto>("feedStatus", _ => throw new InvalidOperationException("Another tenant's feed status leaked."));
        try
        {
            var delta = await FindAsync(user, "DELTA");
            var echo = await FindAsync(user, "ECHO");
            var foxtrot = await FindAsync(user, "FOXTROT");
            await hub.StartAsync();
            await otherHub.StartAsync();

            var unknown = Guid.NewGuid();
            var result = await hub.InvokeAsync<SubscribeResultDto>("Subscribe", new[] { delta.Id, unknown });
            Assert.Equal([delta.Id], result.Accepted);
            Assert.Equal(MarketAccessCodes.InstrumentNotFound, Assert.Single(result.Rejected).Code);
            Assert.Equal(1, result.Subscribed);
            Assert.Equal(2, result.Limit);

            // Per-client quota: the third instrument is refused, the first two are kept.
            var full = await hub.InvokeAsync<SubscribeResultDto>("Subscribe", new[] { echo.Id, foxtrot.Id });
            Assert.Equal([echo.Id], full.Accepted);
            Assert.Equal(new SubscriptionRejectionDto(foxtrot.Id, MarketAccessCodes.QuotaExceeded, "You can watch at most 2 instruments at once."), Assert.Single(full.Rejected));

            // The other workspace has no connection of its own: it cannot borrow this one.
            var refused = await otherHub.InvokeAsync<SubscribeResultDto>("Subscribe", new[] { delta.Id });
            Assert.Empty(refused.Accepted);
            Assert.Equal(MarketAccessCodes.NoActiveConnection, Assert.Single(refused.Rejected).Code);

            // Feed status is pushed every few seconds, so wait for it together with the quotes.
            await DriveAsync(
                supervisor,
                () => mine.Any(q => q.InstrumentId == delta.Id) && mine.Any(q => q.InstrumentId == echo.Id) && statuses.Any(s => s.ProviderConnectionId == connectionId),
                "live quotes and feed status on the hub",
                gateway);
            Assert.All(mine, q => Assert.Equal(connectionId, q.ProviderConnectionId));
            Assert.All(mine, q => Assert.Contains("Synthetic", q.Quality));
            Assert.Empty(theirs);

            var remaining = await hub.InvokeAsync<int>("Unsubscribe", new[] { delta.Id, echo.Id });
            Assert.Equal(0, remaining);
            await DriveAsync(supervisor, () => supervisor.PipelineFor(connectionId)?.Subscriptions == 0, "unsubscribe from the vendor", gateway);
            Assert.Equal(0, gateway.WatchedFeeds);

            var ping = await hub.InvokeAsync<PingDto>("Ping");
            Assert.Equal(0, ping.Subscriptions);
        }
        finally
        {
            await supervisor.ShutDownAsync(user, connectionId);
        }
    }

    [Fact]
    public async Task Hub_refuses_anonymous_and_oversized_requests()
    {
        await using var gateway = new RealtimeFactory(f);
        await using var anonymous = gateway.Connect(accessToken: null);
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => anonymous.StartAsync());
        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);

        var user = await f.CreateUserAsync();
        await using var hub = gateway.Connect(user.Tokens.AccessToken);
        await hub.StartAsync();
        var tooMany = Enumerable.Range(0, 51).Select(_ => Guid.NewGuid()).ToArray();
        await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync<SubscribeResultDto>("Subscribe", tooMany));
        var empty = await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync<SubscribeResultDto>("Subscribe", Array.Empty<Guid>()));
        Assert.Contains("between 1 and 50", empty.Message, StringComparison.Ordinal);
    }

    private sealed record PingDto(DateTimeOffset ServerTimeUtc, int Subscriptions, int Limit);

    private async Task<(Guid ConnectionId, ConnectionSupervisor Supervisor)> StartMockAsync(TestUser user, string worker, string apiKey = "mock_valid_key")
    {
        var created = await user.CreateMockAsync(apiKey: apiKey);
        Assert.True((await user.TestConnectionAsync(created.Id)).Succeeded);
        await user.ConnectAsync(created.Id);
        var supervisor = f.NewSupervisor(worker);
        await f.DriveUntilAsync(user, created.Id, supervisor, h => h.Status == "Connected", "connected");
        return (created.Id, supervisor);
    }

    /// <summary>Waits for the instrument list sync (it runs in the background once the session opens).</summary>
    private static async Task<InstrumentDto> FindAsync(TestUser user, string symbol)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            var found = await (await user.Client.GetAsync($"/api/v1/instruments/search?q={symbol}")).ReadAsync<InstrumentSearchResponse>(HttpStatusCode.OK);
            if (found.Items.FirstOrDefault(i => i.Symbol == symbol) is { } hit)
            {
                return hit;
            }

            await Task.Delay(50);
        }

        throw new Xunit.Sdk.XunitException($"Instrument {symbol} was not synced in time.");
    }

    /// <summary>Advances the fake clock a second per pass (the mock streams once a second) until the condition holds.</summary>
    private async Task DriveAsync(ConnectionSupervisor supervisor, Func<bool> done, string what, RealtimeFactory? gateway = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < deadline)
        {
            await supervisor.ReconcileAsync(CancellationToken.None);
            if (gateway is not null)
            {
                await gateway.FlushQuotesAsync();
            }

            if (done())
            {
                return;
            }

            f.Clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(40);
        }

        throw new Xunit.Sdk.XunitException($"Timed out waiting for {what}.");
    }
}
