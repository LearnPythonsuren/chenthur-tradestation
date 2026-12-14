namespace TradeStation.Realtime.Market;

/// <summary>Limits of the realtime gateway (spec §7.8: server-side quotas, bounded queues).</summary>
public sealed class RealtimeOptions
{
    public const string Section = "Realtime";

    /// <summary>Instruments one browser connection may watch at once.</summary>
    public int MaxSubscriptionsPerClient { get; set; } = 200;

    /// <summary>Instruments one Subscribe or Unsubscribe call may name.</summary>
    public int MaxInstrumentsPerCall { get; set; } = 50;

    /// <summary>How often quotes are sent to clients. Within one interval only the latest quote per instrument is
    /// sent (conflation), so a busy instrument cannot flood a slow client.</summary>
    public int FlushIntervalMilliseconds { get; set; } = 200;

    /// <summary>Most distinct instrument feeds held between two flushes; beyond it new feeds wait for the next one.</summary>
    public int MaxPendingFeeds { get; set; } = 50_000;

    /// <summary>A send that does not complete in this time is abandoned; the client gets the next quote instead.</summary>
    public int SendTimeoutMilliseconds { get; set; } = 2_000;

    /// <summary>How often this gateway re-announces what its clients watch to the market-data workers.</summary>
    public int InterestRefreshSeconds { get; set; } = 10;

    /// <summary>How long an announcement lasts if this gateway stops refreshing it (for example after a crash).</summary>
    public int InterestTtlSeconds { get; set; } = 45;
}
