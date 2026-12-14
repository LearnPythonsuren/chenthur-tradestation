using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using TradeStation.Application.MarketData;
using TradeStation.Contracts.MarketData;

namespace TradeStation.Realtime.Market;

/// <summary>
/// Moves messages from the market bus to browser connections, and tells the market-data workers what this
/// gateway's clients watch. Quotes are conflated: between two flushes only the latest quote per feed is kept, so
/// memory is bounded by the number of watched feeds and a slow client receives fewer, current updates instead of a
/// growing backlog (spec §7.8 backpressure). A quote is sent only to the group of its own tenant and data
/// connection.
/// </summary>
public sealed class MarketFanout(
    IMarketBus bus,
    IHubContext<MarketHub> hub,
    SubscriptionRegistry registry,
    IOptions<RealtimeOptions> options,
    TimeProvider clock,
    ILogger<MarketFanout> logger) : BackgroundService
{
    private static readonly Meter Meter = new("TradeStation.Realtime");
    private static readonly Counter<long> Sent = Meter.CreateCounter<long>(
        "tradestation.realtime.quotes.sent", description: "Quote messages sent to client groups.");
    private static readonly Counter<long> Conflated = Meter.CreateCounter<long>(
        "tradestation.realtime.quotes.conflated", description: "Quotes replaced by a newer one before they were sent.");
    private static readonly Counter<long> Dropped = Meter.CreateCounter<long>(
        "tradestation.realtime.quotes.dropped", description: "Quotes not sent, by reason.");

    private readonly object _gate = new();
    private Dictionary<FeedKey, MarketQuoteDto> _pending = [];

    /// <summary>Identifies this gateway's interest entries; they expire if it stops refreshing them.</summary>
    public string InstanceId { get; } = $"{Environment.MachineName}-{Guid.NewGuid():N}";

    /// <summary>Registries of the running gateways in this process (one in production; several in tests).</summary>
    private static readonly ConcurrentDictionary<SubscriptionRegistry, byte> Registries = new();

    static MarketFanout()
    {
        Meter.CreateObservableGauge("tradestation.realtime.clients", () => Registries.Keys.Sum(r => r.ClientCount), description: "Connected realtime clients.");
        Meter.CreateObservableGauge("tradestation.realtime.feeds", () => Registries.Keys.Sum(r => r.FeedCount), description: "Distinct feeds watched by clients.");
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        Registries[registry] = 0;
        try
        {
            await using var subscription = await SubscribeWithRetryAsync(stoppingToken);
            await Task.WhenAll(FlushLoopAsync(stoppingToken), InterestLoopAsync(stoppingToken));
        }
        finally
        {
            Registries.TryRemove(registry, out _);
        }
    }

    private async Task<IAsyncDisposable> SubscribeWithRetryAsync(CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(1);
        while (true)
        {
            try
            {
                return await bus.SubscribeMessagesAsync(OnMessageAsync, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Market bus subscription failed ({ExceptionType}); retrying", ex.GetType().Name);
                await Task.Delay(delay, clock, ct);
                delay = TimeSpan.FromSeconds(Math.Min(30, delay.TotalSeconds * 2));
            }
        }
    }

    private async ValueTask OnMessageAsync(MarketBusMessage message)
    {
        switch (message.Type)
        {
            case MarketBusMessageType.Quote when message.Quote is { } quote:
                var key = new FeedKey(message.TenantId, quote.ProviderConnectionId, quote.InstrumentId);
                if (!registry.IsWatched(key))
                {
                    return;
                }

                lock (_gate)
                {
                    if (_pending.ContainsKey(key))
                    {
                        Conflated.Add(1);
                    }
                    else if (_pending.Count >= options.Value.MaxPendingFeeds)
                    {
                        Dropped.Add(1, new KeyValuePair<string, object?>("reason", "pending_full"));
                        return;
                    }

                    _pending[key] = quote;
                }

                break;
            case MarketBusMessageType.FeedStatus when message.Status is { } status:
                await hub.Clients.Group(SubscriptionRegistry.TenantGroup(message.TenantId)).SendAsync(MarketHub.FeedStatusMethod, status);
                break;
        }
    }

    private async Task FlushLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(Math.Max(20, options.Value.FlushIntervalMilliseconds)), clock);
        while (await timer.WaitForNextTickAsync(ct))
        {
            await FlushAsync(ct);
        }
    }

    /// <summary>Sends the pending quotes. Public for tests.</summary>
    public async Task FlushAsync(CancellationToken ct)
    {
        Dictionary<FeedKey, MarketQuoteDto> batch;
        lock (_gate)
        {
            if (_pending.Count == 0)
            {
                return;
            }

            batch = _pending;
            _pending = new Dictionary<FeedKey, MarketQuoteDto>(batch.Count);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(100, options.Value.SendTimeoutMilliseconds)));
        var sends = batch.Select(async kv =>
        {
            try
            {
                await hub.Clients.Group(SubscriptionRegistry.Group(kv.Key)).SendAsync(MarketHub.QuoteMethod, kv.Value, timeout.Token);
                Sent.Add(1);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                Dropped.Add(1, new KeyValuePair<string, object?>("reason", "send_timeout"));
            }
        });
        await Task.WhenAll(sends);
    }

    private async Task InterestLoopAsync(CancellationToken ct)
    {
        var refresh = TimeSpan.FromSeconds(Math.Max(1, options.Value.InterestRefreshSeconds));
        var ttl = TimeSpan.FromSeconds(Math.Max(options.Value.InterestTtlSeconds, options.Value.InterestRefreshSeconds * 2));
        while (!ct.IsCancellationRequested)
        {
            var changed = registry.Changed;
            try
            {
                await bus.SetInterestAsync(InstanceId, registry.Interest(), ttl, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning("Could not announce client interest ({ExceptionType}); retrying", ex.GetType().Name);
            }

            // Announce changes promptly, but at most every 250 ms, and refresh before the entries expire.
            await Task.WhenAny(changed, Task.Delay(refresh, clock, ct));
            await Task.Delay(TimeSpan.FromMilliseconds(250), clock, ct);
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        try
        {
            // Withdraw this gateway's interest so the workers can unsubscribe without waiting for the expiry.
            await bus.SetInterestAsync(InstanceId, new Dictionary<Guid, IReadOnlyCollection<Guid>>(), TimeSpan.FromSeconds(1), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug("Interest withdrawal skipped ({ExceptionType})", ex.GetType().Name);
        }
    }
}
