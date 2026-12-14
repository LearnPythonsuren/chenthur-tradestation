using TradeStation.Contracts.MarketData;

namespace TradeStation.Application.MarketData;

/// <summary>
/// Distribution between the market-data workers and the realtime gateways (spec §4.3 steps 7–8). Every message is
/// addressed to one tenant; there is no broadcast, so one client's feed can never reach another (spec §0 rule 10).
/// Production uses Redis; tests use an in-memory implementation with the same behaviour.
/// </summary>
public interface IMarketBus
{
    /// <summary>Publishes a quote to the tenant's realtime clients and keeps it as the connection's last quote.</summary>
    Task PublishQuoteAsync(Guid tenantId, MarketQuoteDto quote, CancellationToken ct);

    Task PublishFeedStatusAsync(Guid tenantId, FeedStatusDto status, CancellationToken ct);

    Task<IReadOnlyList<MarketQuoteDto>> GetLastQuotesAsync(Guid connectionId, IReadOnlyCollection<Guid> instrumentIds, CancellationToken ct);

    /// <summary>Receives every tenant-addressed message (realtime gateways only).</summary>
    Task<IAsyncDisposable> SubscribeMessagesAsync(Func<MarketBusMessage, ValueTask> handler, CancellationToken ct);

    /// <summary>
    /// Replaces what one gateway instance wants from each data connection. Entries from an instance that stops
    /// refreshing them expire after <paramref name="ttl"/>, so a crashed gateway does not keep subscriptions alive.
    /// </summary>
    Task SetInterestAsync(string instanceId, IReadOnlyDictionary<Guid, IReadOnlyCollection<Guid>> instrumentsByConnection, TimeSpan ttl, CancellationToken ct);

    /// <summary>Union of the instruments every live gateway wants from the connection.</summary>
    Task<IReadOnlySet<Guid>> GetInterestAsync(Guid connectionId, CancellationToken ct);

    /// <summary>Calls back with a connection id whenever a gateway changes what it wants from that connection.</summary>
    Task<IAsyncDisposable> SubscribeInterestChangesAsync(Func<Guid, ValueTask> handler, CancellationToken ct);
}

public enum MarketBusMessageType
{
    Quote = 0,
    FeedStatus = 1,
}

public sealed record MarketBusMessage(MarketBusMessageType Type, Guid TenantId, MarketQuoteDto? Quote, FeedStatusDto? Status);
