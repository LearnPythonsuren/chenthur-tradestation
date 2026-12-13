import { describe, expect, it } from 'vitest';
import { Dec } from '../../../utils/decimal';
import { must } from '../../../utils/must';
import type { Instrument, MarketFeed, Quote } from '../market/types';
import { DEMO_STARTING_BALANCE, createDemoBroker } from './demoBroker';

const d = Dec.parse;

/** A feed whose prices the test sets by hand. */
function fakeFeed() {
  const instrument: Instrument = {
    id: 'x',
    symbol: 'DEMOX',
    name: 'Demo X',
    exchange: 'DEMO',
    assetClass: 'EQ',
    currency: 'INR',
    tickSize: d('0.05'),
    lotSize: d('1'),
    priceDp: 2,
    marginRate: d('0.2'),
    tradable: true,
  };
  const index: Instrument = { ...instrument, id: 'i', symbol: 'DEMOIDX', assetClass: 'IDX', tradable: false };
  const quotes = new Map<string, Quote>();
  const listeners = new Set<() => void>();
  let version = 0;
  const set = (id: string, bid: string, ask: string, last = bid) => {
    const q = { bid: d(bid), ask: d(ask), last: d(last) };
    quotes.set(id, {
      instrumentId: id,
      ...q,
      open: q.last,
      high: q.last,
      low: q.last,
      prevClose: q.last,
      change: Dec.ZERO,
      changePct: Dec.ZERO,
      volume: Dec.ZERO,
      exchangeTime: null,
      receivedAt: 0,
      simulated: true,
    });
    version++;
    for (const l of [...listeners]) l();
  };
  const feed: MarketFeed = {
    kind: 'demo',
    instruments: () => [instrument, index],
    instrument: (id) => (id === 'x' ? instrument : id === 'i' ? index : undefined),
    quote: (id) => quotes.get(id),
    depth: () => undefined,
    candles: () => [],
    subscribe: (l) => {
      listeners.add(l);
      return () => listeners.delete(l);
    },
    version: () => version,
    updatedAt: () => 0,
  };
  set('x', '100.00', '100.10', '100.05');
  set('i', '20000', '20000');
  return { feed, set };
}

describe('demo broker', () => {
  it('fills market orders at the touch and values the position at the last price', () => {
    const { feed, set } = fakeFeed();
    const broker = createDemoBroker(feed, () => 1);
    const order = broker.place({ instrumentId: 'x', side: 'BUY', type: 'MARKET', quantity: d('10') });
    expect(order.status).toBe('FILLED');
    expect(must(order.fillPrice).toString()).toBe('100.1');
    set('x', '101.00', '101.10', '101.05');
    expect(broker.unrealised('x').toString()).toBe('9.5'); // (101.05 - 100.10) × 10
    const account = broker.account();
    expect(account.equity.toString()).toBe(DEMO_STARTING_BALANCE.plus(d('9.5')).toString());
    expect(account.usedMargin.toString()).toBe('202.1'); // 10 × 101.05 × 0.2
  });

  it('averages in, realises P&L on reduction and flips cleanly', () => {
    const { feed, set } = fakeFeed();
    const broker = createDemoBroker(feed, () => 1);
    broker.place({ instrumentId: 'x', side: 'BUY', type: 'MARKET', quantity: d('10') }); // 100.10
    set('x', '102.00', '102.20');
    broker.place({ instrumentId: 'x', side: 'BUY', type: 'MARKET', quantity: d('10') }); // 102.20
    expect(must(broker.position('x')).averagePrice.toString()).toBe('101.15');
    set('x', '103.00', '103.10');
    broker.place({ instrumentId: 'x', side: 'SELL', type: 'MARKET', quantity: d('30') }); // sells at 103.00
    const trade = must(broker.closedTrades()[0]);
    expect(trade.pnl.toString()).toBe('37'); // (103.00 - 101.15) × 20
    expect(trade.positionSide).toBe('LONG');
    const position = must(broker.position('x'));
    expect(position.quantity.toString()).toBe('-10');
    expect(position.averagePrice.toString()).toBe('103');
    expect(broker.account().realisedPnl.toString()).toBe('37');
  });

  it('works limit and stop orders until the market reaches them, and cancels', () => {
    const { feed, set } = fakeFeed();
    const broker = createDemoBroker(feed, () => 1);
    const limit = broker.place({ instrumentId: 'x', side: 'BUY', type: 'LIMIT', quantity: d('5'), price: d('99.50') });
    const stop = broker.place({ instrumentId: 'x', side: 'BUY', type: 'STOP', quantity: d('5'), price: d('105.00') });
    const cancelled = broker.place({
      instrumentId: 'x',
      side: 'SELL',
      type: 'LIMIT',
      quantity: d('1'),
      price: d('200'),
    });
    expect([limit.status, stop.status, cancelled.status]).toEqual(['WORKING', 'WORKING', 'WORKING']);
    broker.cancel(cancelled.id);
    set('x', '99.40', '99.45');
    expect(limit.status).toBe('FILLED');
    expect(must(limit.fillPrice).toString()).toBe('99.45');
    expect(stop.status).toBe('WORKING');
    set('x', '105.00', '105.05');
    expect(stop.status).toBe('FILLED');
    expect(cancelled.status).toBe('CANCELLED');
  });

  it('rejects invalid orders with a reason', () => {
    const { feed } = fakeFeed();
    const broker = createDemoBroker(feed, () => 1);
    const cases: [Parameters<typeof broker.place>[0], RegExp][] = [
      [{ instrumentId: 'i', side: 'BUY', type: 'MARKET', quantity: d('1') }, /Indices cannot be traded/],
      [{ instrumentId: 'x', side: 'BUY', type: 'MARKET', quantity: d('0') }, /greater than zero/],
      [{ instrumentId: 'x', side: 'BUY', type: 'MARKET', quantity: d('1.5') }, /lot size/],
      [{ instrumentId: 'x', side: 'BUY', type: 'LIMIT', quantity: d('1'), price: d('100.03') }, /tick size/],
      [{ instrumentId: 'x', side: 'BUY', type: 'LIMIT', quantity: d('1') }, /Enter a price/],
      [{ instrumentId: 'x', side: 'BUY', type: 'MARKET', quantity: d('60000') }, /Insufficient simulated funds/],
    ];
    for (const [request, reason] of cases) {
      const order = broker.place(request);
      expect(order.status).toBe('REJECTED');
      expect(order.reason).toMatch(reason);
    }
    expect(broker.positions()).toHaveLength(0);
  });
});
