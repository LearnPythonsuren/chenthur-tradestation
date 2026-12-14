using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using TradeStation.Application.MarketData;
using TradeStation.Contracts.MarketData;

namespace TradeStation.Infrastructure.MarketData;

/// <summary>
/// Redis implementation of <see cref="IMarketBus"/>. Each tenant has its own pub/sub channel
/// (<c>ts:md:t:{tenant}</c>); gateways pattern-subscribe and check that a message's tenant matches its channel before
/// delivering it. Last quotes are short-lived keys per connection and instrument. Interest is a hash per connection
/// with one field per gateway instance, each carrying its own expiry, so a crashed gateway's wishes lapse.
/// </summary>
public sealed class RedisMarketBus(IConnectionMultiplexer redis, TimeProvider clock, ILogger<RedisMarketBus> logger) : IMarketBus
{
    private const string TenantChannelPrefix = "ts:md:t:";
    private const string InterestChangedChannel = "ts:md:interest-changed";
    private static readonly TimeSpan LastQuoteTtl = TimeSpan.FromHours(12);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ConcurrentDictionary<string, Dictionary<Guid, string>> _publishedInterest = new(StringComparer.Ordinal);

    public async Task PublishQuoteAsync(Guid tenantId, MarketQuoteDto quote, CancellationToken ct)
    {
        var db = redis.GetDatabase();
        var envelope = JsonSerializer.Serialize(new MarketBusMessage(MarketBusMessageType.Quote, tenantId, quote, null), Json);
        await Task.WhenAll(
            db.PublishAsync(RedisChannel.Literal(TenantChannelPrefix + tenantId.ToString("N")), envelope),
            db.StringSetAsync(LastQuoteKey(quote.ProviderConnectionId, quote.InstrumentId), JsonSerializer.Serialize(quote, Json), LastQuoteTtl));
    }

    public Task PublishFeedStatusAsync(Guid tenantId, FeedStatusDto status, CancellationToken ct) =>
        redis.GetDatabase().PublishAsync(
            RedisChannel.Literal(TenantChannelPrefix + tenantId.ToString("N")),
            JsonSerializer.Serialize(new MarketBusMessage(MarketBusMessageType.FeedStatus, tenantId, null, status), Json));

    public async Task<IReadOnlyList<MarketQuoteDto>> GetLastQuotesAsync(Guid connectionId, IReadOnlyCollection<Guid> instrumentIds, CancellationToken ct)
    {
        if (instrumentIds.Count == 0)
        {
            return [];
        }

        var values = await redis.GetDatabase().StringGetAsync(instrumentIds.Select(id => (RedisKey)LastQuoteKey(connectionId, id)).ToArray());
        return values.Where(v => v.HasValue)
            .Select(v => JsonSerializer.Deserialize<MarketQuoteDto>((string)v!, Json))
            .OfType<MarketQuoteDto>()
            .Where(q => q.ProviderConnectionId == connectionId)
            .ToList();
    }

    public async Task<IAsyncDisposable> SubscribeMessagesAsync(Func<MarketBusMessage, ValueTask> handler, CancellationToken ct)
    {
        var queue = await redis.GetSubscriber().SubscribeAsync(RedisChannel.Pattern(TenantChannelPrefix + "*"));
        queue.OnMessage(async m =>
        {
            try
            {
                var message = JsonSerializer.Deserialize<MarketBusMessage>((string)m.Message!, Json);
                var channelTenant = ((string)m.Channel!)[TenantChannelPrefix.Length..];
                if (message is null || !string.Equals(message.TenantId.ToString("N"), channelTenant, StringComparison.Ordinal))
                {
                    logger.LogWarning("Dropped a market message whose tenant did not match its channel");
                    return;
                }

                await handler(message);
            }
            catch (Exception ex)
            {
                logger.LogWarning("Market message handler failed with {ExceptionType}", ex.GetType().Name);
            }
        });
        return new Unsubscriber(queue.UnsubscribeAsync);
    }

    public async Task SetInterestAsync(string instanceId, IReadOnlyDictionary<Guid, IReadOnlyCollection<Guid>> instrumentsByConnection, TimeSpan ttl, CancellationToken ct)
    {
        var db = redis.GetDatabase();
        var expires = clock.GetUtcNow() + ttl;
        var previous = _publishedInterest.GetOrAdd(instanceId, _ => []);
        var current = new Dictionary<Guid, string>();
        var changed = new List<Guid>();
        var writes = new List<Task>();
        foreach (var (connectionId, ids) in instrumentsByConnection)
        {
            if (ids.Count == 0)
            {
                continue;
            }

            var signature = string.Join(',', ids.Order());
            current[connectionId] = signature;
            var entry = JsonSerializer.Serialize(new InterestEntry(expires.ToUnixTimeMilliseconds(), [.. ids]), Json);
            writes.Add(db.HashSetAsync(InterestKey(connectionId), instanceId, entry));
            writes.Add(db.KeyExpireAsync(InterestKey(connectionId), ttl * 2));
            if (!previous.TryGetValue(connectionId, out var before) || before != signature)
            {
                changed.Add(connectionId);
            }
        }

        foreach (var gone in previous.Keys.Where(k => !current.ContainsKey(k)))
        {
            writes.Add(db.HashDeleteAsync(InterestKey(gone), instanceId));
            changed.Add(gone);
        }

        await Task.WhenAll(writes);
        _publishedInterest[instanceId] = current;
        foreach (var id in changed)
        {
            await db.PublishAsync(RedisChannel.Literal(InterestChangedChannel), id.ToString("N"));
        }
    }

    public async Task<IReadOnlySet<Guid>> GetInterestAsync(Guid connectionId, CancellationToken ct)
    {
        var db = redis.GetDatabase();
        var now = clock.GetUtcNow().ToUnixTimeMilliseconds();
        var result = new HashSet<Guid>();
        foreach (var field in await db.HashGetAllAsync(InterestKey(connectionId)))
        {
            var entry = JsonSerializer.Deserialize<InterestEntry>((string)field.Value!, Json);
            if (entry is null || entry.ExpiresAtMs < now)
            {
                await db.HashDeleteAsync(InterestKey(connectionId), field.Name);
                continue;
            }

            result.UnionWith(entry.Ids);
        }

        return result;
    }

    public async Task<IAsyncDisposable> SubscribeInterestChangesAsync(Func<Guid, ValueTask> handler, CancellationToken ct)
    {
        var queue = await redis.GetSubscriber().SubscribeAsync(RedisChannel.Literal(InterestChangedChannel));
        queue.OnMessage(async m =>
        {
            if (Guid.TryParseExact((string?)m.Message, "N", out var id))
            {
                await handler(id);
            }
        });
        return new Unsubscriber(queue.UnsubscribeAsync);
    }

    private static string LastQuoteKey(Guid connectionId, Guid instrumentId) => $"ts:md:last:{connectionId:N}:{instrumentId:N}";

    private static string InterestKey(Guid connectionId) => $"ts:md:interest:{connectionId:N}";

    private sealed record InterestEntry(long ExpiresAtMs, Guid[] Ids);

    private sealed class Unsubscriber(Func<CommandFlags, Task> unsubscribe) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await unsubscribe(CommandFlags.None);
    }
}

/// <summary>Single-process <see cref="IMarketBus"/> for tests and for development without Redis.</summary>
public sealed class InMemoryMarketBus(TimeProvider clock) : IMarketBus
{
    private readonly ConcurrentDictionary<(Guid Connection, Guid Instrument), MarketQuoteDto> _last = new();
    private readonly ConcurrentDictionary<Guid, ConcurrentDictionary<string, (DateTimeOffset Expires, Guid[] Ids)>> _interest = new();
    private readonly List<Func<MarketBusMessage, ValueTask>> _messageHandlers = [];
    private readonly List<Func<Guid, ValueTask>> _interestHandlers = [];
    private readonly object _gate = new();

    public async Task PublishQuoteAsync(Guid tenantId, MarketQuoteDto quote, CancellationToken ct)
    {
        _last[(quote.ProviderConnectionId, quote.InstrumentId)] = quote;
        await DispatchAsync(new MarketBusMessage(MarketBusMessageType.Quote, tenantId, quote, null));
    }

    public Task PublishFeedStatusAsync(Guid tenantId, FeedStatusDto status, CancellationToken ct) =>
        DispatchAsync(new MarketBusMessage(MarketBusMessageType.FeedStatus, tenantId, null, status));

    public Task<IReadOnlyList<MarketQuoteDto>> GetLastQuotesAsync(Guid connectionId, IReadOnlyCollection<Guid> instrumentIds, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<MarketQuoteDto>>(
            instrumentIds.Select(id => _last.GetValueOrDefault((connectionId, id))).OfType<MarketQuoteDto>().ToList());

    public Task<IAsyncDisposable> SubscribeMessagesAsync(Func<MarketBusMessage, ValueTask> handler, CancellationToken ct)
    {
        lock (_gate)
        {
            _messageHandlers.Add(handler);
        }

        return Task.FromResult<IAsyncDisposable>(new Remover(() =>
        {
            lock (_gate)
            {
                _messageHandlers.Remove(handler);
            }
        }));
    }

    public async Task SetInterestAsync(string instanceId, IReadOnlyDictionary<Guid, IReadOnlyCollection<Guid>> instrumentsByConnection, TimeSpan ttl, CancellationToken ct)
    {
        var expires = clock.GetUtcNow() + ttl;
        var changed = new List<Guid>();
        foreach (var (connectionId, ids) in instrumentsByConnection.Where(kv => kv.Value.Count > 0))
        {
            var byInstance = _interest.GetOrAdd(connectionId, _ => new(StringComparer.Ordinal));
            var before = byInstance.TryGetValue(instanceId, out var old) ? old.Ids : [];
            byInstance[instanceId] = (expires, [.. ids]);
            if (!before.Order().SequenceEqual(ids.Order()))
            {
                changed.Add(connectionId);
            }
        }

        foreach (var (connectionId, byInstance) in _interest)
        {
            if (!instrumentsByConnection.TryGetValue(connectionId, out var ids) || ids.Count == 0)
            {
                if (byInstance.TryRemove(instanceId, out _))
                {
                    changed.Add(connectionId);
                }
            }
        }

        Func<Guid, ValueTask>[] handlers;
        lock (_gate)
        {
            handlers = [.. _interestHandlers];
        }

        foreach (var id in changed)
        {
            foreach (var h in handlers)
            {
                await h(id);
            }
        }
    }

    public Task<IReadOnlySet<Guid>> GetInterestAsync(Guid connectionId, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var result = new HashSet<Guid>();
        if (_interest.TryGetValue(connectionId, out var byInstance))
        {
            foreach (var (instance, entry) in byInstance)
            {
                if (entry.Expires < now)
                {
                    byInstance.TryRemove(instance, out _);
                    continue;
                }

                result.UnionWith(entry.Ids);
            }
        }

        return Task.FromResult<IReadOnlySet<Guid>>(result);
    }

    public Task<IAsyncDisposable> SubscribeInterestChangesAsync(Func<Guid, ValueTask> handler, CancellationToken ct)
    {
        lock (_gate)
        {
            _interestHandlers.Add(handler);
        }

        return Task.FromResult<IAsyncDisposable>(new Remover(() =>
        {
            lock (_gate)
            {
                _interestHandlers.Remove(handler);
            }
        }));
    }

    private async Task DispatchAsync(MarketBusMessage message)
    {
        Func<MarketBusMessage, ValueTask>[] handlers;
        lock (_gate)
        {
            handlers = [.. _messageHandlers];
        }

        foreach (var h in handlers)
        {
            await h(message);
        }
    }

    private sealed class Remover(Action remove) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            remove();
            return ValueTask.CompletedTask;
        }
    }
}
