import { useId, useState, type FormEvent } from 'react';
import { Link } from 'react-router-dom';
import { Dec } from '../../../utils/decimal';
import { fmtMoney, fmtPrice, fmtQty } from '../format';
import { useLiveMarket } from '../market/MarketProvider';
import type { Instrument, MarketFeed } from '../market/types';
import { Panel, Unavailable, type FrameProps } from '../Panel';
import type { DemoBroker, DemoOrder, OrderType, Side } from '../trading/demoBroker';
import { useWorkspace } from '../WorkspaceContext';
import { AssetBadge, Change } from './common';

const TYPES: { value: OrderType; label: string }[] = [
  { value: 'MARKET', label: 'Market' },
  { value: 'LIMIT', label: 'Limit' },
  { value: 'STOP', label: 'Stop' },
];

export function TicketWidget({ frame }: { frame: FrameProps }) {
  const market = useLiveMarket();
  const ws = useWorkspace();
  const instrument = market.mode === 'demo' && ws.selectedId ? market.feed.instrument(ws.selectedId) : undefined;
  return (
    <Panel title="Order ticket" demo={market.mode === 'demo'} {...frame}>
      {market.mode === 'demo' && instrument ? (
        <DemoTicket key={instrument.id} instrument={instrument} feed={market.feed} broker={market.broker} />
      ) : market.mode === 'demo' ? (
        <p className="wempty">Select an instrument in the watchlist.</p>
      ) : (
        <Unavailable title="Order entry is unavailable">
          <p>Live trading is off. Paper trading arrives in Phase 5 and needs a data connection for prices.</p>
          <p>
            Broker accounts are connected separately under <Link to="/broker-connections">Broker Connections</Link>{' '}
            (Phase 6), and live orders will always need your explicit opt-in.
          </p>
        </Unavailable>
      )}
    </Panel>
  );
}

function describe(order: DemoOrder, instrument: Instrument): string {
  const verb = order.side === 'BUY' ? 'Buy' : 'Sell';
  const what = `${verb} ${fmtQty(order.quantity)} ${instrument.symbol}`;
  switch (order.status) {
    case 'FILLED':
      return `${what} filled at ${fmtPrice(order.fillPrice, instrument.priceDp)} (simulated).`;
    case 'WORKING':
      return `${what} ${order.type.toLowerCase()} at ${fmtPrice(order.price, instrument.priceDp)} is working (simulated).`;
    case 'REJECTED':
      return `Rejected: ${order.reason ?? 'unknown reason'}`;
    default:
      return `${what} cancelled.`;
  }
}

function DemoTicket({ instrument, feed, broker }: { instrument: Instrument; feed: MarketFeed; broker: DemoBroker }) {
  const ws = useWorkspace();
  const ids = { qty: useId(), price: useId() };
  const [side, setSide] = useState<Side>(ws.intent?.instrumentId === instrument.id ? ws.intent.side : 'BUY');
  const [seenNonce, setSeenNonce] = useState(ws.intent?.nonce);
  const [type, setType] = useState<OrderType>('MARKET');
  const [qtyText, setQtyText] = useState(() => instrument.lotSize.timesInt(ws.defaultLots).toString());
  const [seenLots, setSeenLots] = useState(ws.defaultLots);
  const [priceText, setPriceText] = useState('');
  const [result, setResult] = useState<{ ok: boolean; text: string } | null>(null);
  const quote = feed.quote(instrument.id);

  // Follow SELL/BUY clicks from the watchlist and lot-size changes (React's "adjust state on prop change").
  if (ws.intent && ws.intent.nonce !== seenNonce) {
    setSeenNonce(ws.intent.nonce);
    if (ws.intent.instrumentId === instrument.id) setSide(ws.intent.side);
  }
  if (ws.defaultLots !== seenLots) {
    setSeenLots(ws.defaultLots);
    setQtyText(instrument.lotSize.timesInt(ws.defaultLots).toString());
  }

  if (!quote) return null;
  const dp = instrument.priceDp;
  const touch = side === 'BUY' ? quote.ask : quote.bid;
  const quantity = Dec.tryParse(qtyText);
  const price = type === 'MARKET' ? touch : Dec.tryParse(priceText);
  const value = quantity && price ? quantity.times(price) : null;
  const margin = value ? value.times(instrument.marginRate).round(2) : null;
  const position = broker.position(instrument.id);

  const chooseType = (next: OrderType) => {
    setType(next);
    if (next !== 'MARKET' && !priceText) setPriceText(touch.toFixed(dp));
  };

  const step = (direction: 1 | -1) => {
    const current = Dec.tryParse(qtyText) ?? Dec.ZERO;
    const next = current.plus(direction > 0 ? instrument.lotSize : instrument.lotSize.neg());
    setQtyText(Dec.max(instrument.lotSize, next).toString());
  };

  const submit = (orderSide: Side) => (e?: FormEvent) => {
    e?.preventDefault();
    if (ws.tradingLocked) return setResult({ ok: false, text: 'Trading is locked.' });
    setSide(orderSide);
    if (!quantity) return setResult({ ok: false, text: 'Enter a quantity.' });
    if (type !== 'MARKET' && !Dec.tryParse(priceText)) return setResult({ ok: false, text: 'Enter a valid price.' });
    const order = broker.place({
      instrumentId: instrument.id,
      side: orderSide,
      type,
      quantity,
      ...(type !== 'MARKET' ? { price: Dec.tryParse(priceText) ?? undefined } : {}),
    });
    setResult({ ok: order.status !== 'REJECTED', text: describe(order, instrument) });
  };

  return (
    <form className="ticket" onSubmit={submit(side)} aria-label={`Order ticket for ${instrument.symbol}`}>
      <div className="ticket-head">
        <AssetBadge kind={instrument.assetClass} />
        <div>
          <strong>{instrument.symbol}</strong>
          <div className="muted">{instrument.name}</div>
        </div>
      </div>
      <div className="ticket-range">
        <span className="muted">
          {fmtPrice(quote.low, dp)} – {fmtPrice(quote.high, dp)}
        </span>
        <Change change={quote.change} pct={quote.changePct} dp={dp} />
      </div>
      <div className="ticket-sides" role="radiogroup" aria-label="Side">
        <button
          type="button"
          role="radio"
          aria-checked={side === 'SELL'}
          className={`px px-sell${side === 'SELL' ? ' is-active' : ''}`}
          onClick={() => setSide('SELL')}
        >
          <span>SELL</span>
          <strong>{fmtPrice(quote.bid, dp)}</strong>
        </button>
        <span className="spread">{fmtPrice(quote.ask.minus(quote.bid), dp)}</span>
        <button
          type="button"
          role="radio"
          aria-checked={side === 'BUY'}
          className={`px px-buy${side === 'BUY' ? ' is-active' : ''}`}
          onClick={() => setSide('BUY')}
        >
          <span>BUY</span>
          <strong>{fmtPrice(quote.ask, dp)}</strong>
        </button>
      </div>
      <div className="segmented" role="radiogroup" aria-label="Order type">
        {TYPES.map((t) => (
          <button
            key={t.value}
            type="button"
            role="radio"
            aria-checked={type === t.value}
            className={type === t.value ? 'active' : ''}
            onClick={() => chooseType(t.value)}
          >
            {t.label}
          </button>
        ))}
      </div>
      <div className="ticket-field">
        <label htmlFor={ids.qty}>Quantity</label>
        <div className="stepper">
          <button type="button" className="icon-btn" onClick={() => step(-1)} aria-label="Decrease quantity by one lot">
            −
          </button>
          <input
            id={ids.qty}
            inputMode="decimal"
            value={qtyText}
            onChange={(e) => setQtyText(e.target.value)}
            aria-describedby={`${ids.qty}-hint`}
          />
          <button type="button" className="icon-btn" onClick={() => step(1)} aria-label="Increase quantity by one lot">
            +
          </button>
        </div>
        <span id={`${ids.qty}-hint`} className="muted">
          Lot {fmtQty(instrument.lotSize)}
        </span>
      </div>
      {type !== 'MARKET' && (
        <div className="ticket-field">
          <label htmlFor={ids.price}>{type === 'LIMIT' ? 'Limit price' : 'Stop price'}</label>
          <input
            id={ids.price}
            inputMode="decimal"
            value={priceText}
            onChange={(e) => setPriceText(e.target.value)}
            aria-describedby={`${ids.price}-hint`}
          />
          <span id={`${ids.price}-hint`} className="muted">
            Tick {instrument.tickSize.toString()}
          </span>
        </div>
      )}
      <dl className="ticket-est">
        <dt>Est. value</dt>
        <dd>{fmtMoney(value)}</dd>
        <dt>Est. margin</dt>
        <dd>{fmtMoney(margin)}</dd>
        <dt>Position</dt>
        <dd>{position ? `${fmtQty(position.quantity)} @ ${fmtPrice(position.averagePrice, dp)}` : 'None'}</dd>
      </dl>
      <p className="ticket-note">
        <span className="chip-demo">DEMO</span> Simulated in this browser. Never sent to a broker.
      </p>
      {ws.tradingLocked && <p className="ticket-locked">Trading is locked. Unlock it in the workspace toolbar.</p>}
      <div className="ticket-actions">
        <button type="button" className="btn-sell" disabled={ws.tradingLocked} onClick={() => submit('SELL')()}>
          SELL
        </button>
        <button type="button" className="btn-buy" disabled={ws.tradingLocked} onClick={() => submit('BUY')()}>
          BUY
        </button>
      </div>
      <p className={`ticket-result ${result ? (result.ok ? 'ok' : 'bad') : ''}`} role="status">
        {result?.text}
      </p>
    </form>
  );
}
