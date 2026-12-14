namespace TradeStation.Application.MarketData;

public sealed class MarketDataOptions
{
    public const string Section = "MarketData";

    /// <summary>Offer the built-in synthetic provider. It never delivers real market data.</summary>
    public bool MockProviderEnabled { get; set; } = true;

    public int TestTimeoutSeconds { get; set; } = 15;

    public int ConnectTimeoutSeconds { get; set; } = 20;

    /// <summary>How often a market-data worker reconciles sessions with what clients asked for.</summary>
    public int ReconcileIntervalSeconds { get; set; } = 2;

    /// <summary>How long a worker's claim on a session lasts without renewal before another worker may take over.</summary>
    public int LeaseSeconds { get; set; } = 30;

    /// <summary>A connected session with no worker report for this long is shown as stale.</summary>
    public int StaleAfterSeconds { get; set; } = 30;

    public int MaxSessionsPerWorker { get; set; } = 200;

    public int ReconnectBaseDelaySeconds { get; set; } = 1;

    public int ReconnectMaxDelaySeconds { get; set; } = 60;

    /// <summary>Most instruments one connection subscribes to, whatever the provider allows.</summary>
    public int MaxSubscriptionsPerConnection { get; set; } = 500;

    /// <summary>A subscribed instrument with no update for this long is counted as stale.</summary>
    public int InstrumentStaleAfterSeconds { get; set; } = 60;

    /// <summary>How often each session reports its feed status to realtime clients.</summary>
    public int FeedStatusIntervalSeconds { get; set; } = 5;

    /// <summary>Instrument lists older than this are downloaded again when a session connects.</summary>
    public int InstrumentRefreshHours { get; set; } = 12;

    public int InstrumentSyncBatchSize { get; set; } = 1000;

    /// <summary>How long one worker may hold the lease on an instrument-list download.</summary>
    public int InstrumentSyncLeaseMinutes { get; set; } = 30;

    public GlobalDataFeedsOptions GlobalDataFeeds { get; set; } = new();
}

/// <summary>Operator settings for the GlobalDataFeeds adapter.</summary>
public sealed class GlobalDataFeedsOptions
{
    /// <summary>Offer the adapter at all. It is built from public documentation and not yet verified live.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Allow endpoints that resolve to private, loopback or link-local addresses. Off by default so a client cannot
    /// point the platform at its own internal services; tests turn it on for a local fake server.
    /// </summary>
    public bool AllowPrivateNetworkEndpoints { get; set; }

    /// <summary>Refuse unencrypted ws:// endpoints. GlobalDataFeeds documents ws://, so this is off by default.</summary>
    public bool RequireEncryptedEndpoint { get; set; }

    /// <summary>Largest single message accepted from the vendor (instrument lists can be large).</summary>
    public int MaxMessageBytes { get; set; } = 64 * 1024 * 1024;

    /// <summary>How long to wait for the answer to one request (authentication, limits, instrument lists).</summary>
    public int RequestTimeoutSeconds { get; set; } = 30;
}
