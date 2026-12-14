import { useEffect, useMemo, useState, type FormEvent } from 'react';
import { useMe } from '../../auth/AuthProvider';
import { Dec } from '../../../utils/decimal';
import { fmtMoney, fmtPrice, fmtQty, fmtSigned, tone } from '../format';
import { Icon } from '../Icon';
import { DEMO_WATCHLISTS } from '../market/demoFeed';
import { useLiveMarket } from '../market/MarketProvider';
import type { Instrument, MarketFeed } from '../market/types';
import { Panel, type FrameProps } from '../Panel';
import type { DemoBroker } from '../trading/demoBroker';
import { useWorkspace } from '../WorkspaceContext';
import { AssetBadge, Change, NoDataConnection } from './common';
import { LiveWatchlist } from './LiveWatchlist';

const LOT_PRESETS = [1, 5, 10, 25, 50, 100];

interface Watchlist {
  id: string;
  name: string;
  instrumentIds: string[];
}

function loadLists(key: string): Watchlist[] {
  try {
    const raw = localStorage.getItem(key);
    if (raw) {
      const parsed = JSON.parse(raw) as Watchlist[];
      if (
        Array.isArray(parsed) &&
        parsed.length > 0 &&
        parsed.every((w) => typeof w.id === 'string' && typeof w.name === 'string' && Array.isArray(w.instrumentIds))
      ) {
        return parsed;
      }
    }
  } catch {
    // Fall back to the defaults below.
  }
  return DEMO_WATCHLISTS.map((w) => ({ ...w, instrumentIds: [...w.instrumentIds] }));
}

export function WatchlistWidget({ frame }: { frame: FrameProps }) {
  const market = useLiveMarket();
  return (
    <Panel title="Watchlist" demo={market.mode === 'demo'} {...frame}>
      {market.mode === 'demo' ? (
        <DemoWatchlist feed={market.feed} broker={market.broker} />
      ) : market.mode === 'live' ? (
        <LiveWatchlist live={market.live} />
      ) : (
        <NoDataConnection>Instrument search and quotes need a market-data connection.</NoDataConnection>
      )}
    </Panel>
  );
}

function DemoWatchlist({ feed, broker }: { feed: MarketFeed; broker: DemoBroker }) {
  const me = useMe();
  const ws = useWorkspace();
  const storageKey = `ts.demo-watchlists.v1:${me.tenantId}:${me.userId}`;
  const [lists, setLists] = useState(() => loadLists(storageKey));
  const [activeId, setActiveId] = useState(() => lists[0]?.id ?? 'main');
  const [search, setSearch] = useState('');
  const [searchError, setSearchError] = useState<string | null>(null);
  const active = lists.find((l) => l.id === activeId) ?? lists[0];

  useEffect(() => {
    localStorage.setItem(storageKey, JSON.stringify(lists));
  }, [lists, storageKey]);

  const instruments = useMemo(() => feed.instruments().filter((i) => i.tradable), [feed]);

  const update = (fn: (list: Watchlist) => Watchlist) =>
    setLists((all) => all.map((l) => (l.id === active?.id ? fn(l) : l)));

  const add = (e: FormEvent) => {
    e.preventDefault();
    const term = search.trim().toUpperCase();
    if (!term) return;
    const match = instruments.find((i) => i.symbol === term) ?? instruments.find((i) => i.symbol.includes(term));
    if (!match) return setSearchError(`No demo instrument matches "${search.trim()}".`);
    if (active?.instrumentIds.includes(match.id)) return setSearchError(`${match.symbol} is already in this list.`);
    update((l) => ({ ...l, instrumentIds: [...l.instrumentIds, match.id] }));
    setSearch('');
    setSearchError(null);
  };

  const newList = () => {
    const id = `list-${Date.now().toString(36)}`;
    setLists((all) => [...all, { id, name: `List ${all.length + 1}`, instrumentIds: [] }]);
    setActiveId(id);
  };

  return (
    <div className="watchlist">
      <div className="wl-tabs" role="tablist" aria-label="Watchlists">
        {lists.map((l) => (
          <button
            key={l.id}
            type="button"
            role="tab"
            aria-selected={l.id === active?.id}
            className={l.id === active?.id ? 'active' : ''}
            onClick={() => setActiveId(l.id)}
          >
            {l.name}
          </button>
        ))}
        <button type="button" className="wl-new" onClick={newList}>
          <Icon name="plus" size={13} /> New watchlist
        </button>
      </div>
      <div className="wl-toolbar">
        <form onSubmit={add} className="wl-search">
          <label className="sr-only" htmlFor="wl-add">
            Add instrument
          </label>
          <input
            id="wl-add"
            list="wl-instruments"
            placeholder="Add instrument"
            value={search}
            onChange={(e) => {
              setSearch(e.target.value);
              setSearchError(null);
            }}
            aria-invalid={searchError ? true : undefined}
            aria-describedby={searchError ? 'wl-add-error' : undefined}
          />
          <datalist id="wl-instruments">
            {instruments.map((i) => (
              <option key={i.id} value={i.symbol}>
                {i.name}
              </option>
            ))}
          </datalist>
          <button type="submit" className="icon-btn" aria-label="Add to watchlist">
            <Icon name="search" size={14} />
          </button>
        </form>
        <div className="lot-chips" role="group" aria-label="Default order size in lots">
          {LOT_PRESETS.map((n) => (
            <button
              key={n}
              type="button"
              aria-pressed={ws.defaultLots === n}
              className={ws.defaultLots === n ? 'active' : ''}
              onClick={() => ws.setDefaultLots(n)}
            >
              {n}
            </button>
          ))}
          <span className="muted">lots</span>
        </div>
      </div>
      {searchError && (
        <p id="wl-add-error" className="wl-error" role="alert">
          {searchError}
        </p>
      )}
      {active && active.instrumentIds.length === 0 ? (
        <p className="wempty">This list is empty. Add an instrument above.</p>
      ) : (
        <div className="tiles">
          {active?.instrumentIds.map((id) => {
            const instrument = feed.instrument(id);
            return instrument ? (
              <Tile
                key={id}
                instrument={instrument}
                feed={feed}
                broker={broker}
                onRemove={() => update((l) => ({ ...l, instrumentIds: l.instrumentIds.filter((x) => x !== id) }))}
              />
            ) : null;
          })}
        </div>
      )}
    </div>
  );
}

function Tile({
  instrument,
  feed,
  broker,
  onRemove,
}: {
  instrument: Instrument;
  feed: MarketFeed;
  broker: DemoBroker;
  onRemove(): void;
}) {
  const ws = useWorkspace();
  const quote = feed.quote(instrument.id);
  const position = broker.position(instrument.id);
  const selected = ws.selectedId === instrument.id;
  if (!quote) return null;
  const dp = instrument.priceDp;
  const range = quote.high.minus(quote.low);
  const where = range.isZero() ? 50 : quote.last.minus(quote.low).div(range).toNumber() * 100;
  const spread = quote.ask.minus(quote.bid);
  const qty = instrument.lotSize.timesInt(ws.defaultLots);
  const pnl = position ? broker.unrealised(instrument.id) : null;

  return (
    <article
      className={`tile${selected ? ' is-selected' : ''}`}
      aria-label={`${instrument.symbol}, ${instrument.name}`}
    >
      <div className="tile-head">
        <AssetBadge kind={instrument.assetClass} />
        <button type="button" className="tile-name" onClick={() => ws.select(instrument.id)} aria-pressed={selected}>
          <strong>{instrument.symbol}</strong>
          <span>{instrument.name}</span>
        </button>
        <span className="tile-chg">
          <Change change={quote.change} dp={dp} />
          <span className={`chg ${tone(quote.change)}`}>{fmtSigned(quote.changePct, 2)}%</span>
        </span>
        <button
          type="button"
          className="icon-btn"
          onClick={onRemove}
          aria-label={`Remove ${instrument.symbol} from list`}
        >
          <Icon name="close" size={12} />
        </button>
      </div>
      <div className="tile-range">
        <span>{fmtPrice(quote.low, dp)}</span>
        <span className="range-bar" aria-hidden="true">
          <span className="range-mark" style={{ left: `${Math.max(0, Math.min(100, where))}%` }} />
        </span>
        <span>{fmtPrice(quote.high, dp)}</span>
      </div>
      <div className="tile-prices">
        <button
          type="button"
          className="px px-sell"
          onClick={() => ws.prepareOrder(instrument.id, 'SELL')}
          aria-label={`Sell ${instrument.symbol}: bid ${fmtPrice(quote.bid, dp)}`}
        >
          <span>SELL</span>
          <strong>{fmtPrice(quote.bid, dp)}</strong>
        </button>
        <span className="spread" title="Spread">
          {fmtPrice(spread, dp)}
        </span>
        <button
          type="button"
          className="px px-buy"
          onClick={() => ws.prepareOrder(instrument.id, 'BUY')}
          aria-label={`Buy ${instrument.symbol}: ask ${fmtPrice(quote.ask, dp)}`}
        >
          <span>BUY</span>
          <strong>{fmtPrice(quote.ask, dp)}</strong>
        </button>
      </div>
      <div className="tile-foot">
        <span>
          {fmtQty(qty)} {instrument.lotSize.eq(Dec.ONE) ? 'qty' : `(${ws.defaultLots} × ${fmtQty(instrument.lotSize)})`}
        </span>
        {position && pnl ? (
          <span>
            {fmtQty(position.quantity)} @ {fmtPrice(position.averagePrice, dp)}{' '}
            <span className={`chg ${tone(pnl)}`}>P&amp;L {fmtMoney(pnl, true)}</span>
          </span>
        ) : (
          <span className="muted">No position</span>
        )}
      </div>
    </article>
  );
}
