import { describe, expect, it } from 'vitest';
import { Dec } from '../../../utils/decimal';
import { must } from '../../../utils/must';
import { createDemoFeed } from './demoFeed';

const T0 = Date.UTC(2026, 11, 14, 4, 0, 0);

describe('demo feed', () => {
  it('uses only fictional DEMO instruments and marks every quote as simulated', () => {
    const feed = createDemoFeed({ now: T0 });
    for (const instrument of feed.instruments()) {
      expect(instrument.symbol.startsWith('DEMO')).toBe(true);
      expect(instrument.exchange).toBe('DEMO');
      const quote = must(feed.quote(instrument.id));
      expect(quote.simulated).toBe(true);
      // There is no exchange, so there is no exchange time; receive time is never presented as one.
      expect(quote.exchangeTime).toBeNull();
    }
  });

  it('is repeatable for a seed and keeps prices on the tick grid', () => {
    const a = createDemoFeed({ seed: 7, now: T0 });
    const b = createDemoFeed({ seed: 7, now: T0 });
    for (let i = 1; i <= 30; i++) {
      a.step(T0 + i * 1000);
      b.step(T0 + i * 1000);
    }
    for (const instrument of a.instruments()) {
      const qa = must(a.quote(instrument.id));
      expect(qa.last.eq(must(b.quote(instrument.id)).last)).toBe(true);
      expect(qa.last.isMultipleOf(instrument.tickSize)).toBe(true);
      expect(qa.bid.lte(qa.ask)).toBe(true);
      expect(qa.low.lte(qa.last) && qa.last.lte(qa.high)).toBe(true);
      expect(qa.change.eq(qa.last.minus(qa.prevClose))).toBe(true);
    }
  });

  it('builds one-minute candles and sorted depth', () => {
    const feed = createDemoFeed({ now: T0, historyMinutes: 30 });
    const id = 'demo-eq-tech';
    expect(feed.candles(id)).toHaveLength(30);
    feed.step(T0 + 61_000);
    const candles = feed.candles(id);
    expect(candles.length).toBeGreaterThanOrEqual(30);
    for (const c of candles) {
      expect(c.low.lte(c.open) && c.low.lte(c.close) && c.high.gte(c.open) && c.high.gte(c.close)).toBe(true);
    }
    const depth = must(feed.depth(id));
    expect(depth.bids).toHaveLength(8);
    const bids = depth.bids.map((l) => l.price);
    const asks = depth.asks.map((l) => l.price);
    expect(bids.every((p, i) => i === 0 || p.lt(must(bids[i - 1])))).toBe(true);
    expect(asks.every((p, i) => i === 0 || p.gt(must(asks[i - 1])))).toBe(true);
    expect(must(bids[0]).lte(must(asks[0]))).toBe(true);
    expect(must(feed.depth('demo-idx-50')).bids).toHaveLength(0);
  });

  it('notifies subscribers and bumps the version', () => {
    const feed = createDemoFeed({ now: T0 });
    let calls = 0;
    const off = feed.subscribe(() => calls++);
    feed.step(T0 + 1000);
    off();
    feed.step(T0 + 2000);
    expect(calls).toBe(1);
    expect(feed.version()).toBe(2);
    expect(feed.updatedAt()).toBe(T0 + 2000);
    expect(Dec.ZERO.isZero()).toBe(true);
  });
});
