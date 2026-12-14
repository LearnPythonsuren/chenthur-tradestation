import type { Dec } from '../../../utils/decimal';

export type AssetClass = 'IDX' | 'EQ' | 'FUT' | 'OPT' | 'OTH';

export interface Instrument {
  id: string;
  symbol: string;
  name: string;
  exchange: string;
  assetClass: AssetClass;
  currency: 'INR';
  tickSize: Dec;
  lotSize: Dec;
  /** Decimals shown for prices. */
  priceDp: number;
  /** Simulated initial margin as a fraction of exposure (demo only, not a broker or exchange rule). */
  marginRate: Dec;
  tradable: boolean;
}

export interface Quote {
  instrumentId: string;
  bid: Dec;
  ask: Dec;
  last: Dec;
  open: Dec;
  high: Dec;
  low: Dec;
  prevClose: Dec;
  change: Dec;
  /** Percentage, e.g. 0.41 for +0.41 %. */
  changePct: Dec;
  volume: Dec;
  /** Exchange timestamp (UTC ms) when the source supplies one. Never filled with the receive time. */
  exchangeTime: number | null;
  /** When this client received or generated the quote (UTC ms). */
  receivedAt: number;
  simulated: boolean;
}

export interface DepthLevel {
  price: Dec;
  quantity: Dec;
  orders: number;
}

export interface Depth {
  bids: DepthLevel[];
  asks: DepthLevel[];
}

export interface Candle {
  /** Start of the interval, UTC ms. */
  time: number;
  open: Dec;
  high: Dec;
  low: Dec;
  close: Dec;
  volume: Dec;
}

/** The in-browser demo source of quotes, depth and candles. Live quotes come from `LiveMarket` instead. */
export interface MarketFeed {
  readonly kind: 'demo';
  instruments(): readonly Instrument[];
  instrument(id: string): Instrument | undefined;
  quote(id: string): Quote | undefined;
  depth(id: string): Depth | undefined;
  /** One-minute candles, oldest first. */
  candles(id: string): readonly Candle[];
  /** Called after every update. Returns an unsubscribe function. */
  subscribe(listener: () => void): () => void;
  /** Increments on every update (for useSyncExternalStore). */
  version(): number;
  /** Time of the latest update, UTC ms. */
  updatedAt(): number;
}
