import { Dec } from '../../../utils/decimal';
import type { Candle, Depth, DepthLevel, Instrument, MarketFeed, Quote } from './types';

/**
 * DEMO market simulator. Fictional instruments, random-walk prices, generated in the browser.
 * Nothing here comes from, or resembles a claim about, any real exchange or company.
 * Only used when the server runs in demo mode; every screen that shows it carries a DEMO label.
 */

interface DemoSpec {
  id: string;
  symbol: string;
  name: string;
  assetClass: Instrument['assetClass'];
  /** Start price in ticks. */
  startTicks: number;
  tick: string;
  lot: string;
  margin: string;
  /** Typical move per update, in ticks. */
  volatility: number;
}

const SPECS: readonly DemoSpec[] = [
  {
    id: 'demo-idx-50',
    symbol: 'DEMO50',
    name: 'Demo 50 Index',
    assetClass: 'IDX',
    startTicks: 2214530,
    tick: '0.01',
    lot: '1',
    margin: '0',
    volatility: 900,
  },
  {
    id: 'demo-idx-bank',
    symbol: 'DEMOBANKIDX',
    name: 'Demo Bank Index',
    assetClass: 'IDX',
    startTicks: 4812075,
    tick: '0.01',
    lot: '1',
    margin: '0',
    volatility: 2200,
  },
  {
    id: 'demo-eq-auto',
    symbol: 'DEMOAUTO',
    name: 'Demo Auto Ltd',
    assetClass: 'EQ',
    startTicks: 24690,
    tick: '0.05',
    lot: '1',
    margin: '0.2',
    volatility: 6,
  },
  {
    id: 'demo-eq-bank',
    symbol: 'DEMOBANK',
    name: 'Demo Bank Ltd',
    assetClass: 'EQ',
    startTicks: 31842,
    tick: '0.05',
    lot: '1',
    margin: '0.2',
    volatility: 7,
  },
  {
    id: 'demo-eq-tech',
    symbol: 'DEMOTECH',
    name: 'Demo Technologies Ltd',
    assetClass: 'EQ',
    startTicks: 76315,
    tick: '0.05',
    lot: '1',
    margin: '0.2',
    volatility: 14,
  },
  {
    id: 'demo-eq-pharma',
    symbol: 'DEMOPHARMA',
    name: 'Demo Pharma Ltd',
    assetClass: 'EQ',
    startTicks: 28417,
    tick: '0.05',
    lot: '1',
    margin: '0.2',
    volatility: 6,
  },
  {
    id: 'demo-eq-power',
    symbol: 'DEMOPOWER',
    name: 'Demo Power Ltd',
    assetClass: 'EQ',
    startTicks: 6278,
    tick: '0.05',
    lot: '1',
    margin: '0.2',
    volatility: 2,
  },
  {
    id: 'demo-eq-foods',
    symbol: 'DEMOFOODS',
    name: 'Demo Foods Ltd',
    assetClass: 'EQ',
    startTicks: 49580,
    tick: '0.05',
    lot: '1',
    margin: '0.2',
    volatility: 9,
  },
  {
    id: 'demo-fut-50',
    symbol: 'DEMO50-FUT',
    name: 'Demo 50 Index future',
    assetClass: 'FUT',
    startTicks: 443300,
    tick: '0.05',
    lot: '25',
    margin: '0.12',
    volatility: 180,
  },
  {
    id: 'demo-fut-bank',
    symbol: 'DEMOBANK-FUT',
    name: 'Demo Bank Index future',
    assetClass: 'FUT',
    startTicks: 963100,
    tick: '0.05',
    lot: '15',
    margin: '0.12',
    volatility: 420,
  },
];

export const DEMO_WATCHLISTS: readonly { id: string; name: string; instrumentIds: string[] }[] = [
  {
    id: 'main',
    name: 'Main',
    instrumentIds: ['demo-eq-auto', 'demo-eq-bank', 'demo-eq-tech', 'demo-eq-pharma', 'demo-eq-power', 'demo-eq-foods'],
  },
  { id: 'fno', name: 'Futures', instrumentIds: ['demo-fut-50', 'demo-fut-bank'] },
];

export const DEMO_INDEX_IDS = ['demo-idx-50', 'demo-idx-bank'] as const;

/** Small seeded PRNG (mulberry32) so tests are repeatable. */
function prng(seed: number): () => number {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

interface CandleTicks {
  time: number;
  open: number;
  high: number;
  low: number;
  close: number;
  volume: number;
}

interface SimState {
  instrument: Instrument;
  volatility: number;
  ticks: number;
  prevClose: number;
  open: number;
  high: number;
  low: number;
  volume: number;
  candles: CandleTicks[];
  quote: Quote;
  depth: Depth;
  candleCache: { key: string; value: Candle[] } | null;
}

export interface DemoFeedOptions {
  seed?: number;
  now?: number;
  historyMinutes?: number;
}

const MINUTE = 60_000;
const MAX_CANDLES = 600;

export interface DemoFeed extends MarketFeed {
  /** Advances the simulation to `now` (UTC ms). */
  step(now: number): void;
}

export function createDemoFeed(options: DemoFeedOptions = {}): DemoFeed {
  const random = prng(options.seed ?? 20261213);
  const start = options.now ?? Date.now();
  const historyMinutes = options.historyMinutes ?? 240;
  const listeners = new Set<() => void>();
  let version = 0;
  let updatedAt = start;

  const gauss = () => {
    // Box–Muller; used only to move integer tick counts, never for money arithmetic.
    const u = Math.max(random(), 1e-12);
    const v = random();
    return Math.sqrt(-2 * Math.log(u)) * Math.cos(2 * Math.PI * v);
  };
  const move = (vol: number) => Math.round(gauss() * vol);

  const states = new Map<string, SimState>();
  for (const spec of SPECS) {
    const instrument: Instrument = {
      id: spec.id,
      symbol: spec.symbol,
      name: spec.name,
      exchange: 'DEMO',
      assetClass: spec.assetClass,
      currency: 'INR',
      tickSize: Dec.parse(spec.tick),
      lotSize: Dec.parse(spec.lot),
      priceDp: 2,
      marginRate: Dec.parse(spec.margin),
      tradable: spec.assetClass !== 'IDX',
    };
    // History: walk forward from a start price so the series ends near the spec price.
    const first = Math.floor(start / MINUTE) * MINUTE - historyMinutes * MINUTE;
    let ticks = Math.max(1, spec.startTicks + move(spec.volatility * 12));
    const candles: CandleTicks[] = [];
    for (let i = 0; i < historyMinutes; i++) {
      const open = ticks;
      let high = open;
      let low = open;
      for (let s = 0; s < 6; s++) {
        ticks = Math.max(1, ticks + move(spec.volatility));
        high = Math.max(high, ticks);
        low = Math.min(low, ticks);
      }
      candles.push({
        time: first + i * MINUTE,
        open,
        high,
        low,
        close: ticks,
        volume: 100 + Math.floor(random() * 5000),
      });
    }
    const prevClose = candles[0]?.open ?? ticks;
    const state: SimState = {
      instrument,
      volatility: spec.volatility,
      ticks,
      prevClose,
      open: prevClose,
      high: Math.max(...candles.map((c) => c.high)),
      low: Math.min(...candles.map((c) => c.low)),
      volume: candles.reduce((sum, c) => sum + c.volume, 0),
      candles,
      quote: undefined as unknown as Quote,
      depth: { bids: [], asks: [] },
      candleCache: null,
    };
    refresh(state, start);
    states.set(spec.id, state);
  }

  function price(state: SimState, ticks: number): Dec {
    return state.instrument.tickSize.timesInt(ticks);
  }

  function refresh(state: SimState, now: number) {
    const spread = state.instrument.assetClass === 'IDX' ? 0 : 1 + (random() < 0.3 ? 1 : 0);
    const bidTicks = state.ticks - Math.floor(spread / 2);
    const askTicks = bidTicks + spread;
    const last = price(state, state.ticks);
    const prevClose = price(state, state.prevClose);
    const change = last.minus(prevClose);
    state.quote = {
      instrumentId: state.instrument.id,
      bid: price(state, bidTicks),
      ask: price(state, askTicks),
      last,
      open: price(state, state.open),
      high: price(state, state.high),
      low: price(state, state.low),
      prevClose,
      change,
      changePct: prevClose.isZero() ? Dec.ZERO : change.div(prevClose).times(Dec.fromInt(100)).round(2),
      volume: Dec.fromInt(state.volume),
      exchangeTime: null,
      receivedAt: now,
      simulated: true,
    };
    if (state.instrument.assetClass === 'IDX') {
      state.depth = { bids: [], asks: [] };
      return;
    }
    const level = (ticks: number): DepthLevel => ({
      price: price(state, ticks),
      quantity: state.instrument.lotSize.timesInt(1 + Math.floor(random() * 400)),
      orders: 1 + Math.floor(random() * 40),
    });
    state.depth = {
      bids: Array.from({ length: 8 }, (_, i) => level(bidTicks - i)),
      asks: Array.from({ length: 8 }, (_, i) => level(askTicks + i)),
    };
  }

  function step(now: number) {
    for (const state of states.values()) {
      if (random() < 0.35) continue;
      state.ticks = Math.max(1, state.ticks + move(state.volatility));
      state.high = Math.max(state.high, state.ticks);
      state.low = Math.min(state.low, state.ticks);
      const traded = 1 + Math.floor(random() * 200);
      state.volume += traded;
      const minute = Math.floor(now / MINUTE) * MINUTE;
      const lastCandle = state.candles[state.candles.length - 1];
      if (lastCandle && lastCandle.time === minute) {
        lastCandle.high = Math.max(lastCandle.high, state.ticks);
        lastCandle.low = Math.min(lastCandle.low, state.ticks);
        lastCandle.close = state.ticks;
        lastCandle.volume += traded;
      } else if (!lastCandle || minute > lastCandle.time) {
        const open = lastCandle?.close ?? state.ticks;
        state.candles.push({
          time: minute,
          open,
          high: Math.max(open, state.ticks),
          low: Math.min(open, state.ticks),
          close: state.ticks,
          volume: traded,
        });
        if (state.candles.length > MAX_CANDLES) state.candles.shift();
      }
      state.candleCache = null;
      refresh(state, now);
    }
    updatedAt = now;
    version++;
    for (const listener of [...listeners]) listener();
  }

  return {
    kind: 'demo',
    instruments: () => [...states.values()].map((s) => s.instrument),
    instrument: (id) => states.get(id)?.instrument,
    quote: (id) => states.get(id)?.quote,
    depth: (id) => states.get(id)?.depth,
    candles: (id) => {
      const state = states.get(id);
      if (!state) return [];
      if (!state.candleCache) {
        state.candleCache = {
          key: String(version),
          value: state.candles.map((c) => ({
            time: c.time,
            open: price(state, c.open),
            high: price(state, c.high),
            low: price(state, c.low),
            close: price(state, c.close),
            volume: Dec.fromInt(c.volume),
          })),
        };
      }
      return state.candleCache.value;
    },
    subscribe: (listener) => {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    version: () => version,
    updatedAt: () => updatedAt,
    step,
  };
}
