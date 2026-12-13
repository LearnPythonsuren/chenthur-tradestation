namespace TradeStation.Domain.Licensing;

/// <summary>
/// Software feature entitlements. These govern what the licensed software lets a tenant use.
/// They NEVER imply that a market-data subscription or broker permission exists (spec §3.2);
/// those are contracted by the client directly with the vendor and checked separately.
/// </summary>
public static class FeatureKeys
{
    public const string MarketWatch = "market.watch";
    public const string ChartsBasic = "charts.basic";
    public const string ChartsAdvanced = "charts.advanced";
    public const string OptionsAnalytics = "options.analytics";
    public const string Heatmaps = "heatmaps";
    public const string MarketBreadth = "market.breadth";
    public const string Screener = "screener";
    public const string Portfolio = "portfolio";
    public const string Alerts = "alerts";
    public const string StrategyBuilder = "strategy.builder";
    public const string Backtesting = "backtesting";
    public const string PaperTrading = "trading.paper";

    /// <summary>Allows the tenant to request live trading. Live execution additionally requires explicit
    /// per-broker-account opt-in, risk limits and approvals; this flag alone enables nothing.</summary>
    public const string LiveTradingEligible = "trading.live";
    public const string Reports = "reports";
    public const string AuditView = "audit.view";
    public const string ApiAccess = "api.access";

    public static readonly IReadOnlyList<string> All =
    [
        MarketWatch, ChartsBasic, ChartsAdvanced, OptionsAnalytics, Heatmaps, MarketBreadth, Screener,
        Portfolio, Alerts, StrategyBuilder, Backtesting, PaperTrading, LiveTradingEligible, Reports,
        AuditView, ApiAccess,
    ];
}

public static class LimitKeys
{
    public const string MaxDevices = "devices.max";
    public const string MaxWatchlists = "watchlists.max";
    public const string MaxWatchlistItems = "watchlistItems.max";
    public const string MaxProviderConnections = "providerConnections.max";
    public const string MaxBrokerConnections = "brokerConnections.max";
    public const string MaxAlerts = "alerts.max";
    public const string MaxStrategies = "strategies.max";
    public const string MaxChartLayouts = "chartLayouts.max";

    public static readonly IReadOnlyList<string> All =
    [
        MaxDevices, MaxWatchlists, MaxWatchlistItems, MaxProviderConnections, MaxBrokerConnections,
        MaxAlerts, MaxStrategies, MaxChartLayouts,
    ];
}
