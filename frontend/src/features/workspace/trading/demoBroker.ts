import { Dec } from '../../../utils/decimal';
import type { MarketFeed } from '../market/types';

/**
 * DEMO order simulator that runs in the browser against the DEMO feed. Orders are never sent
 * anywhere. Phase 5 replaces it with the server's paper-trading engine; live execution is Phase 6.
 */

export type Side = 'BUY' | 'SELL';
export type OrderType = 'MARKET' | 'LIMIT' | 'STOP';
export type OrderStatus = 'WORKING' | 'FILLED' | 'CANCELLED' | 'REJECTED';

export interface OrderRequest {
  instrumentId: string;
  side: Side;
  type: OrderType;
  quantity: Dec;
  /** Limit or stop price; ignored for market orders. */
  price?: Dec;
}

export interface DemoOrder {
  id: string;
  instrumentId: string;
  side: Side;
  type: OrderType;
  quantity: Dec;
  price: Dec | null;
  status: OrderStatus;
  createdAt: number;
  updatedAt: number;
  fillPrice: Dec | null;
  reason: string | null;
}

export interface DemoPosition {
  instrumentId: string;
  /** Signed: positive long, negative short. */
  quantity: Dec;
  averagePrice: Dec;
  realisedPnl: Dec;
  openedAt: number;
}

export interface ClosedTrade {
  id: string;
  instrumentId: string;
  /** Side of the position that was closed. */
  positionSide: 'LONG' | 'SHORT';
  quantity: Dec;
  entryPrice: Dec;
  exitPrice: Dec;
  pnl: Dec;
  closedAt: number;
}

export interface DemoAccount {
  startingBalance: Dec;
  cash: Dec;
  unrealisedPnl: Dec;
  realisedPnl: Dec;
  equity: Dec;
  usedMargin: Dec;
  available: Dec;
}

export interface DemoBroker {
  place(request: OrderRequest): DemoOrder;
  cancel(orderId: string): void;
  /** Closes the whole position at market. */
  closePosition(instrumentId: string): DemoOrder | null;
  orders(): readonly DemoOrder[];
  positions(): readonly DemoPosition[];
  position(instrumentId: string): DemoPosition | undefined;
  closedTrades(): readonly ClosedTrade[];
  account(): DemoAccount;
  unrealised(instrumentId: string): Dec;
  subscribe(listener: () => void): () => void;
  version(): number;
  dispose(): void;
}

export const DEMO_STARTING_BALANCE = Dec.parse('1000000');

export function createDemoBroker(feed: MarketFeed, clock: () => number = Date.now): DemoBroker {
  const orders: DemoOrder[] = [];
  const positions = new Map<string, DemoPosition>();
  const closed: ClosedTrade[] = [];
  const listeners = new Set<() => void>();
  let cash = DEMO_STARTING_BALANCE;
  let realised = Dec.ZERO;
  let version = 0;
  let sequence = 0;

  const notify = () => {
    version++;
    for (const listener of [...listeners]) listener();
  };

  const nextId = (prefix: string) => `${prefix}-${(++sequence).toString().padStart(5, '0')}`;

  function unrealised(instrumentId: string): Dec {
    const position = positions.get(instrumentId);
    const quote = feed.quote(instrumentId);
    if (!position || !quote) return Dec.ZERO;
    return quote.last.minus(position.averagePrice).times(position.quantity);
  }

  function account(): DemoAccount {
    let open = Dec.ZERO;
    let used = Dec.ZERO;
    for (const position of positions.values()) {
      open = open.plus(unrealised(position.instrumentId));
      const quote = feed.quote(position.instrumentId);
      const instrument = feed.instrument(position.instrumentId);
      if (quote && instrument) used = used.plus(position.quantity.abs().times(quote.last).times(instrument.marginRate));
    }
    const equity = cash.plus(open);
    return {
      startingBalance: DEMO_STARTING_BALANCE,
      cash,
      unrealisedPnl: open,
      realisedPnl: realised,
      equity,
      usedMargin: used.round(2),
      available: equity.minus(used).round(2),
    };
  }

  function applyFill(order: DemoOrder, fillPrice: Dec, now: number) {
    order.status = 'FILLED';
    order.fillPrice = fillPrice;
    order.updatedAt = now;
    const signed = order.side === 'BUY' ? order.quantity : order.quantity.neg();
    const current = positions.get(order.instrumentId);
    if (!current || current.quantity.isZero() || current.quantity.sign() === signed.sign()) {
      const oldQty = current?.quantity.abs() ?? Dec.ZERO;
      const newQty = oldQty.plus(order.quantity);
      const cost = (current ? current.averagePrice.times(oldQty) : Dec.ZERO).plus(fillPrice.times(order.quantity));
      positions.set(order.instrumentId, {
        instrumentId: order.instrumentId,
        quantity: (current?.quantity ?? Dec.ZERO).plus(signed),
        averagePrice: cost.div(newQty),
        realisedPnl: current?.realisedPnl ?? Dec.ZERO,
        openedAt: current?.openedAt ?? now,
      });
      return;
    }
    // Reduces, closes or flips the position.
    const closing = Dec.min(current.quantity.abs(), order.quantity);
    const direction = Dec.fromInt(current.quantity.sign());
    const pnl = fillPrice.minus(current.averagePrice).times(closing).times(direction).round(2);
    realised = realised.plus(pnl);
    cash = cash.plus(pnl);
    closed.unshift({
      id: nextId('T'),
      instrumentId: order.instrumentId,
      positionSide: current.quantity.sign() > 0 ? 'LONG' : 'SHORT',
      quantity: closing,
      entryPrice: current.averagePrice,
      exitPrice: fillPrice,
      pnl,
      closedAt: now,
    });
    const remaining = current.quantity.plus(signed);
    if (remaining.isZero()) {
      positions.delete(order.instrumentId);
    } else if (remaining.sign() === current.quantity.sign()) {
      positions.set(order.instrumentId, {
        ...current,
        quantity: remaining,
        realisedPnl: current.realisedPnl.plus(pnl),
      });
    } else {
      positions.set(order.instrumentId, {
        instrumentId: order.instrumentId,
        quantity: remaining,
        averagePrice: fillPrice,
        realisedPnl: Dec.ZERO,
        openedAt: now,
      });
    }
  }

  /** The price the order would fill at now, or null if it should keep working. */
  function executable(order: DemoOrder): Dec | null {
    const quote = feed.quote(order.instrumentId);
    if (!quote) return null;
    const touch = order.side === 'BUY' ? quote.ask : quote.bid;
    if (order.type === 'MARKET') return touch;
    if (!order.price) return null;
    if (order.type === 'LIMIT') {
      return order.side === 'BUY' ? (touch.lte(order.price) ? touch : null) : touch.gte(order.price) ? touch : null;
    }
    // STOP: triggers when the market trades through the stop, then fills at the touch.
    return order.side === 'BUY' ? (touch.gte(order.price) ? touch : null) : touch.lte(order.price) ? touch : null;
  }

  function reject(order: DemoOrder, reason: string): DemoOrder {
    order.status = 'REJECTED';
    order.reason = reason;
    orders.unshift(order);
    notify();
    return order;
  }

  function place(request: OrderRequest): DemoOrder {
    const now = clock();
    const instrument = feed.instrument(request.instrumentId);
    const order: DemoOrder = {
      id: nextId('O'),
      instrumentId: request.instrumentId,
      side: request.side,
      type: request.type,
      quantity: request.quantity,
      price: request.type === 'MARKET' ? null : (request.price ?? null),
      status: 'WORKING',
      createdAt: now,
      updatedAt: now,
      fillPrice: null,
      reason: null,
    };
    if (!instrument) return reject(order, 'Unknown instrument.');
    if (!instrument.tradable) return reject(order, 'Indices cannot be traded.');
    if (!request.quantity.gt(Dec.ZERO)) return reject(order, 'Quantity must be greater than zero.');
    if (!request.quantity.isMultipleOf(instrument.lotSize)) {
      return reject(order, `Quantity must be a multiple of the lot size (${instrument.lotSize.toString()}).`);
    }
    if (request.type !== 'MARKET') {
      if (!request.price || !request.price.gt(Dec.ZERO)) return reject(order, 'Enter a price greater than zero.');
      if (!request.price.isMultipleOf(instrument.tickSize)) {
        return reject(order, `Price must be a multiple of the tick size (${instrument.tickSize.toString()}).`);
      }
    }
    const quote = feed.quote(instrument.id);
    if (!quote) return reject(order, 'No price for this instrument.');
    const position = positions.get(instrument.id);
    const signed = request.side === 'BUY' ? request.quantity : request.quantity.neg();
    const reduces = position && position.quantity.sign() !== 0 && position.quantity.sign() !== signed.sign();
    // Margin is needed only for the part of the order that opens or adds to a position.
    const opening = reduces ? request.quantity.minus(position.quantity.abs()) : request.quantity;
    if (opening.gt(Dec.ZERO)) {
      const reference = request.type === 'MARKET' ? quote.last : (request.price ?? quote.last);
      const required = opening.times(reference).times(instrument.marginRate);
      if (required.gt(account().available))
        return reject(order, 'Insufficient simulated funds for the required margin.');
    }
    orders.unshift(order);
    const fill = executable(order);
    if (fill) applyFill(order, fill, now);
    notify();
    return order;
  }

  const unsubscribeFeed = feed.subscribe(() => {
    const now = clock();
    for (const order of orders) {
      if (order.status !== 'WORKING') continue;
      const fill = executable(order);
      if (fill) {
        applyFill(order, fill, now);
      }
    }
    // Positions revalue on every tick, so listeners always hear about feed updates.
    notify();
  });

  return {
    place,
    cancel(orderId) {
      const order = orders.find((o) => o.id === orderId);
      if (!order || order.status !== 'WORKING') return;
      order.status = 'CANCELLED';
      order.updatedAt = clock();
      notify();
    },
    closePosition(instrumentId) {
      const position = positions.get(instrumentId);
      if (!position) return null;
      return place({
        instrumentId,
        side: position.quantity.sign() > 0 ? 'SELL' : 'BUY',
        type: 'MARKET',
        quantity: position.quantity.abs(),
      });
    },
    orders: () => orders,
    positions: () => [...positions.values()],
    position: (id) => positions.get(id),
    closedTrades: () => closed,
    account,
    unrealised,
    subscribe(listener) {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    version: () => version,
    dispose: unsubscribeFeed,
  };
}
