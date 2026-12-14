using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TradeStation.Application.MarketData;
using TradeStation.Contracts.MarketData;
using TradeStation.Domain.MarketData;
using TradeStation.Infrastructure.Persistence;

namespace TradeStation.Infrastructure.MarketData;

/// <summary>
/// Everything that happens to one open provider session's data (spec §4.3 steps 4–7, §11.1):
/// <list type="bullet">
/// <item>subscribes exactly the instruments realtime clients want and the connection may serve, within limits, and
/// re-sends them after every reconnect (a new session starts with nothing subscribed);</item>
/// <item>checks each quote, flags missing exchange timestamps and sequence gaps, drops duplicates and out-of-order
/// messages, and publishes the rest to the tenant's channel;</item>
/// <item>reports feed health (stale feed, stale instruments, gaps, provider notices) at a fixed interval.</item>
/// </list>
/// </summary>
public sealed class SessionPipeline(
    Guid connectionId,
    Guid tenantId,
    Guid providerId,
    string providerCode,
    IMarketDataSession session,
    ProviderDescriptor descriptor,
    IMarketBus bus,
    IServiceScopeFactory scopes,
    MarketDataOptions options,
    TimeProvider clock,
    ILogger logger) : IDisposable
{
    private static readonly TimeSpan ResolveCacheFor = TimeSpan.FromSeconds(30);

    private readonly Dictionary<Guid, InstrumentSubscription> _subscribed = [];
    private readonly ConcurrentDictionary<Guid, InstrumentState> _instruments = new();
    private readonly SemaphoreSlim _subscriptionLock = new(1, 1);
    private readonly KeyValuePair<string, object?> _providerTag = new("provider", providerCode);
    private TaskCompletionSource _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Dictionary<Guid, InstrumentSubscription> _desired = [];
    private string _interestSignature = string.Empty;
    private DateTimeOffset _resolvedAt;
    private long? _lastSequence;
    private long _gaps;
    private long _lastEventTicks;
    private int _pending;
    private volatile string? _notice;
    private string? _lastState;
    private DateTimeOffset _lastStatusAt;
    private DateTimeOffset _lastBusWarningAt;

    public int Subscriptions { get; private set; }

    public int StaleInstruments { get; private set; }

    public long SequenceGapCount => Interlocked.Read(ref _gaps);

    /// <summary>Call only after <see cref="RunAsync"/> has ended.</summary>
    public void Dispose() => _subscriptionLock.Dispose();

    /// <summary>Ask for a subscription pass now instead of at the next interval.</summary>
    public void Wake() => _wake.TrySetResult();

    /// <summary>Keeps subscriptions in line with client interest and reports status until cancelled.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, options.ReconcileIntervalSeconds));
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await ReconcileSubscriptionsAsync(ct);
                await PublishStatusIfDueAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (ProviderException ex)
            {
                _notice = ex.Message;
            }
            catch (Exception ex)
            {
                logger.LogWarning("Subscription pass for {ConnectionId} failed with {ExceptionType}", connectionId, ex.GetType().Name);
            }

            var wake = _wake.Task;
            try
            {
                await Task.WhenAny(wake, Task.Delay(interval, clock, ct));
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (wake.IsCompleted)
            {
                _wake = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }
    }

    /// <summary>One subscription pass. Public so tests can drive it deterministically.</summary>
    public async Task ReconcileSubscriptionsAsync(CancellationToken ct)
    {
        await _subscriptionLock.WaitAsync(ct);
        try
        {
            var interest = await bus.GetInterestAsync(connectionId, ct);
            var signature = string.Join(',', interest.Order());
            var now = clock.GetUtcNow();
            if (signature != _interestSignature || now - _resolvedAt > ResolveCacheFor)
            {
                _desired = await ResolveAsync(interest, ct);
                _interestSignature = signature;
                _resolvedAt = now;
            }

            var limit = Math.Min(Math.Max(0, options.MaxSubscriptionsPerConnection), descriptor.Capabilities.Limits.MaxSubscriptions ?? int.MaxValue);

            // Keep what is already subscribed before adding new instruments, so a full connection is stable.
            var keep = _desired.Values
                .OrderByDescending(s => _subscribed.ContainsKey(s.InstrumentId))
                .ThenBy(s => s.InstrumentId)
                .Take(limit)
                .ToDictionary(s => s.InstrumentId);
            var remove = _subscribed.Values.Where(s => !keep.ContainsKey(s.InstrumentId)).ToList();
            if (remove.Count > 0)
            {
                await session.UnsubscribeAsync(remove, ct);
                foreach (var s in remove)
                {
                    _subscribed.Remove(s.InstrumentId);
                    _instruments.TryRemove(s.InstrumentId, out _);
                }

                MarketDataMetrics.SubscriptionChanges.Add(remove.Count, _providerTag, new("change", "unsubscribe"));
            }

            var add = keep.Values.Where(s => !_subscribed.ContainsKey(s.InstrumentId)).ToList();
            var perRequest = Math.Max(1, descriptor.Capabilities.Limits.MaxSubscriptionsPerRequest ?? 50);
            foreach (var batch in add.Chunk(perRequest))
            {
                try
                {
                    await session.SubscribeAsync(batch, ct);
                }
                catch (ProviderException ex) when (!ex.IsRetryable)
                {
                    // The provider refused (for example its symbol limit): report it and keep what already works.
                    _notice = ex.Message;
                    break;
                }

                foreach (var s in batch)
                {
                    _subscribed[s.InstrumentId] = s;
                    _instruments[s.InstrumentId] = new InstrumentState(now);
                }

                MarketDataMetrics.SubscriptionChanges.Add(batch.Length, _providerTag, new("change", "subscribe"));
            }

            Subscriptions = _subscribed.Count;
            _pending = _desired.Keys.Count(id => !_subscribed.ContainsKey(id));
            if (_pending > 0 && keep.Count < _desired.Count)
            {
                _notice = $"Subscription limit reached: {_pending} instrument{(_pending == 1 ? " is" : "s are")} not subscribed.";
            }
        }
        finally
        {
            _subscriptionLock.Release();
        }
    }

    /// <summary>Checks, de-duplicates and publishes one event from the session.</summary>
    public async ValueTask HandleAsync(NormalizedMarketEvent e, CancellationToken ct)
    {
        MarketDataMetrics.MessagesReceived.Add(1, _providerTag);
        Interlocked.Exchange(ref _lastEventTicks, e.ReceivedAtUtc.UtcTicks);
        if (e.TenantId != tenantId || e.ProviderConnectionId != connectionId)
        {
            // An adapter must only emit events for its own session; anything else is a bug, never data to forward.
            Drop("wrong_session");
            return;
        }

        // Sequence numbers count every message of the session (control messages too), so they are checked here,
        // before anything is filtered out; checking quotes alone would report every heartbeat as a gap.
        var gap = false;
        if (e.SequenceNumber is { } sequence)
        {
            if (_lastSequence is { } last)
            {
                if (sequence <= last)
                {
                    Drop("out_of_order");
                    return;
                }

                if (sequence > last + 1)
                {
                    var missing = sequence - last - 1;
                    Interlocked.Add(ref _gaps, missing);
                    MarketDataMetrics.SequenceGaps.Add(missing, _providerTag);
                    gap = true;
                }
            }

            _lastSequence = sequence;
        }

        switch (e.EventType)
        {
            case MarketEventType.Control:
                if (e.Payload.ValueKind == JsonValueKind.Object && e.Payload.TryGetProperty("notice", out var notice) && notice.ValueKind == JsonValueKind.String)
                {
                    _notice = notice.GetString();
                }

                return;
            case MarketEventType.Quote:
                await HandleQuoteAsync(e, gap, ct);
                return;
            default:
                Drop("unsupported_type");
                return;
        }
    }

    /// <summary>Publishes the feed status now, for example when the session ends.</summary>
    public Task PublishStateAsync(string state, string? notice, CancellationToken ct) =>
        SafePublishStatusAsync(BuildStatus(state, notice ?? _notice), ct);

    /// <param name="afterGap">Messages were missed just before this one.</param>
    private async Task HandleQuoteAsync(NormalizedMarketEvent e, bool afterGap, CancellationToken ct)
    {
        if (e.InstrumentId is not { } instrumentId || !_instruments.TryGetValue(instrumentId, out var state))
        {
            Drop("not_subscribed");
            return;
        }

        var flags = e.QualityFlags;
        if (e.SequenceNumber is null)
        {
            flags |= QualityFlags.NoSequenceNumber;
        }
        else if (afterGap)
        {
            flags |= QualityFlags.SequenceGap;
        }

        if (e.ExchangeTimestampUtc is null)
        {
            flags |= QualityFlags.NoExchangeTimestamp;
        }

        QuotePayload? payload;
        try
        {
            payload = QuotePayload.FromJson(e.Payload);
        }
        catch (JsonException)
        {
            payload = null;
        }

        if (payload is null)
        {
            MarketDataMetrics.ParseFailures.Add(1, _providerTag);
            Drop("invalid_payload");
            return;
        }

        state.LastSeen = e.ReceivedAtUtc;
        var fingerprint = e.Payload.GetRawText() + "|" + e.ExchangeTimestampUtc?.UtcTicks.ToString(CultureInfo.InvariantCulture);
        if (fingerprint == state.Fingerprint && (flags & QualityFlags.SequenceGap) == 0)
        {
            Drop("duplicate");
            return;
        }

        state.Fingerprint = fingerprint;
        var quote = ToDto(e, instrumentId, payload, flags, clock.GetUtcNow());
        try
        {
            await bus.PublishQuoteAsync(tenantId, quote, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Drop("bus_unavailable");
            WarnBusUnavailable(ex);
            return;
        }

        MarketDataMetrics.EventsPublished.Add(1, _providerTag);
        MarketDataMetrics.ProcessingLatency.Record((quote.PublishedAtUtc - e.ReceivedAtUtc).TotalMilliseconds, _providerTag);
    }

    private async Task<Dictionary<Guid, InstrumentSubscription>> ResolveAsync(IReadOnlySet<Guid> interest, CancellationToken ct)
    {
        if (interest.Count == 0)
        {
            return [];
        }

        await using var scope = scopes.CreateAsyncScope();
        var access = scope.ServiceProvider.GetRequiredService<MarketAccessService>();
        var connection = (await access.GetConnectionsAsync(tenantId, ct)).FirstOrDefault(c => c.Id == connectionId);
        if (connection is null)
        {
            return [];
        }

        // The gateway already checked entitlements; check again here, because this is where data leaves the vendor.
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ids = interest.ToList();
        var rows = await db.ProviderInstrumentMappings.AsNoTracking()
            .Where(m => ids.Contains(m.InstrumentId) && m.ProviderId == providerId && m.ValidTo == null)
            .Join(db.Instruments.Where(i => i.Active), m => m.InstrumentId, i => i.Id,
                (m, i) => new { i.Id, i.ExchangeCode, i.SegmentCode, m.ProviderExchange, m.ProviderSymbol })
            .ToListAsync(ct);
        return rows
            .Where(r => connection.Covers(r.ExchangeCode, r.SegmentCode))
            .GroupBy(r => r.Id)
            .Select(g => g.OrderBy(r => r.ProviderExchange, StringComparer.Ordinal).ThenBy(r => r.ProviderSymbol, StringComparer.Ordinal).First())
            .ToDictionary(r => r.Id, r => new InstrumentSubscription(r.Id, r.ExchangeCode, r.SegmentCode, r.ProviderExchange, r.ProviderSymbol, [MarketDataType.Quote]));
    }

    private async Task PublishStatusIfDueAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var status = BuildStatus(null, _notice);
        if (status.State != _lastState || now - _lastStatusAt >= TimeSpan.FromSeconds(Math.Max(1, options.FeedStatusIntervalSeconds)))
        {
            await SafePublishStatusAsync(status, ct);
        }
    }

    private FeedStatusDto BuildStatus(string? state, string? notice)
    {
        var now = clock.GetUtcNow();
        var ticks = Interlocked.Read(ref _lastEventTicks);
        DateTimeOffset? lastEvent = ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
        var staleAfter = TimeSpan.FromSeconds(Math.Max(1, options.InstrumentStaleAfterSeconds));
        StaleInstruments = _instruments.Values.Count(s => now - (s.LastSeen ?? s.SubscribedAt) > staleAfter);
        state ??= Subscriptions > 0 && (lastEvent is null || now - lastEvent > TimeSpan.FromSeconds(Math.Max(1, options.StaleAfterSeconds)))
            ? "Stale"
            : "Connected";
        return new FeedStatusDto(connectionId, providerCode, state, lastEvent, Subscriptions, _pending, StaleInstruments, SequenceGapCount, notice, now);
    }

    private async Task SafePublishStatusAsync(FeedStatusDto status, CancellationToken ct)
    {
        try
        {
            await bus.PublishFeedStatusAsync(tenantId, status, ct);
            _lastState = status.State;
            _lastStatusAt = status.AtUtc;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            WarnBusUnavailable(ex);
        }
    }

    private void WarnBusUnavailable(Exception ex)
    {
        var now = clock.GetUtcNow();
        if (now - _lastBusWarningAt > TimeSpan.FromSeconds(30))
        {
            _lastBusWarningAt = now;
            logger.LogWarning("Market bus unavailable for {ConnectionId} ({ExceptionType}); quotes are being dropped", connectionId, ex.GetType().Name);
        }
    }

    private void Drop(string reason) => MarketDataMetrics.EventsDropped.Add(1, _providerTag, new("reason", reason));

    private MarketQuoteDto ToDto(NormalizedMarketEvent e, Guid instrumentId, QuotePayload p, QualityFlags flags, DateTimeOffset publishedAt) => new(
        instrumentId,
        connectionId,
        providerCode,
        InstrumentService.Format(p.Last),
        InstrumentService.Format(p.LastQuantity),
        InstrumentService.Format(p.Bid),
        InstrumentService.Format(p.BidQuantity),
        InstrumentService.Format(p.Ask),
        InstrumentService.Format(p.AskQuantity),
        InstrumentService.Format(p.Open),
        InstrumentService.Format(p.High),
        InstrumentService.Format(p.Low),
        InstrumentService.Format(p.Close),
        InstrumentService.Format(p.PreviousClose),
        InstrumentService.Format(p.Change),
        InstrumentService.Format(p.ChangePercent),
        InstrumentService.Format(p.Volume),
        InstrumentService.Format(p.Turnover),
        InstrumentService.Format(p.AveragePrice),
        InstrumentService.Format(p.OpenInterest),
        InstrumentService.Format(p.OpenInterestChange),
        e.ExchangeTimestampUtc,
        e.ProviderTimestampUtc,
        e.ReceivedAtUtc,
        publishedAt,
        e.SequenceNumber,
        Enum.GetValues<QualityFlags>().Where(f => f != QualityFlags.None && flags.HasFlag(f)).Select(f => f.ToString()).ToList());

    private sealed class InstrumentState(DateTimeOffset subscribedAt)
    {
        public DateTimeOffset SubscribedAt { get; } = subscribedAt;

        public DateTimeOffset? LastSeen { get; set; }

        public string? Fingerprint { get; set; }
    }
}
