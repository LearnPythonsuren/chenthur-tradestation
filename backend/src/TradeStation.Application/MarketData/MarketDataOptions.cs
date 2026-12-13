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
}
