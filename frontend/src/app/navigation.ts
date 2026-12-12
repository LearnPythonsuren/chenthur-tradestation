import { FeatureKeys } from './features';

export interface NavItem {
  path: string;
  label: string;
  /** Delivery phase from the product roadmap; absent when the screen is available now. */
  phase?: number;
  /** Plan feature that unlocks the screen, if any. */
  feature?: string;
  summary: string;
}

/** Spec §8.1: the 17 primary navigation entries, in order. */
export const MAIN_NAV: readonly NavItem[] = [
  { path: '/', label: 'Overview', summary: 'Account, licence and connection status at a glance.' },
  {
    path: '/market-watch',
    label: 'Market Watch',
    phase: 4,
    feature: FeatureKeys.MarketWatch,
    summary: 'Watchlists with live quotes from your own authorized data provider.',
  },
  {
    path: '/charts',
    label: 'Charts',
    phase: 4,
    feature: FeatureKeys.ChartsBasic,
    summary: 'Historical and live candles, indicators and saved multi-chart layouts.',
  },
  {
    path: '/options',
    label: 'Options Analytics',
    phase: 4,
    feature: FeatureKeys.OptionsAnalytics,
    summary: 'Option chain, open interest and Greeks.',
  },
  {
    path: '/futures',
    label: 'Futures',
    phase: 4,
    feature: FeatureKeys.MarketWatch,
    summary: 'Futures contracts, basis and rollover views.',
  },
  {
    path: '/heatmaps',
    label: 'Heatmaps',
    phase: 4,
    feature: FeatureKeys.Heatmaps,
    summary: 'Sector and index heatmaps.',
  },
  {
    path: '/breadth',
    label: 'Market Breadth',
    phase: 4,
    feature: FeatureKeys.MarketBreadth,
    summary: 'Advance/decline, new highs and lows.',
  },
  {
    path: '/screener',
    label: 'Screener',
    phase: 4,
    feature: FeatureKeys.Screener,
    summary: 'Filter instruments on price, volume and indicator conditions.',
  },
  {
    path: '/portfolio',
    label: 'Portfolio',
    phase: 5,
    feature: FeatureKeys.Portfolio,
    summary: 'Positions, holdings and a trading journal.',
  },
  {
    path: '/strategies',
    label: 'Strategy Lab',
    phase: 5,
    feature: FeatureKeys.StrategyBuilder,
    summary: 'Build rule-based strategies.',
  },
  {
    path: '/backtesting',
    label: 'Backtesting',
    phase: 5,
    feature: FeatureKeys.Backtesting,
    summary: 'Backtests and market replay.',
  },
  {
    path: '/orders',
    label: 'Orders',
    phase: 5,
    feature: FeatureKeys.PaperTrading,
    summary: 'Paper orders first (Phase 5). Live orders only after explicit opt-in (Phase 6).',
  },
  {
    path: '/alerts',
    label: 'Alerts',
    phase: 4,
    feature: FeatureKeys.Alerts,
    summary: 'Price and indicator alerts.',
  },
  {
    path: '/data-connections',
    label: 'Data Connections',
    phase: 2,
    summary: 'Connect market-data providers with your own credentials and subscriptions.',
  },
  {
    path: '/broker-connections',
    label: 'Broker Connections',
    phase: 6,
    summary: 'Connect broker accounts separately from data providers. Off until you opt in.',
  },
  {
    path: '/reports',
    label: 'Reports',
    phase: 5,
    feature: FeatureKeys.Reports,
    summary: 'Performance and tax reports.',
  },
  { path: '/settings', label: 'Settings', summary: 'Account, security, licence, organization and audit log.' },
];

export const ADMIN_NAV: readonly NavItem[] = [
  { path: '/admin/tenants', label: 'Tenants & licences', summary: 'Find customers and manage their licences.' },
  { path: '/admin/plans', label: 'Plans', summary: 'Plan prices, features and limits.' },
  { path: '/admin/audit', label: 'Audit log', summary: 'Platform-wide audit events.' },
];
