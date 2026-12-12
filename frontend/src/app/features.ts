/** Mirrors TradeStation.Domain.Licensing.FeatureKeys. */
export const FeatureKeys = {
  MarketWatch: 'market.watch',
  ChartsBasic: 'charts.basic',
  ChartsAdvanced: 'charts.advanced',
  OptionsAnalytics: 'options.analytics',
  Heatmaps: 'heatmaps',
  MarketBreadth: 'market.breadth',
  Screener: 'screener',
  Alerts: 'alerts',
  Portfolio: 'portfolio',
  PaperTrading: 'trading.paper',
  /** Plan eligibility only. Live execution additionally needs broker authorization, risk limits and opt-in. */
  LiveTradingEligible: 'trading.live',
  StrategyBuilder: 'strategy.builder',
  Backtesting: 'backtesting',
  Reports: 'reports',
  AuditView: 'audit.view',
  ApiAccess: 'api.access',
} as const;
