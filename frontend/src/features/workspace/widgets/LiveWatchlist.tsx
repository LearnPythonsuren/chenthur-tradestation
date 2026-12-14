import { useQuery } from '@tanstack/react-query';
import { useEffect, useId, useMemo, useState, type FormEvent, type KeyboardEvent } from 'react';
import { marketApi } from '../../../services/api';
import { ApiError } from '../../../services/http';
import type { InstrumentDto } from '../../../types/api';
import { useMe } from '../../auth/AuthProvider';
import { assetKind, DASH, fmtPrice, fmtQty, fmtSigned, fmtTime, priceDp, tone } from '../format';
import { Icon } from '../Icon';
import type { LiveMarket, LiveQuote } from '../market/liveMarket';
import {
  addInstrument,
  loadWatchlists,
  MAX_LISTS,
  saveWatchlists,
  watchlistKey,
  type Watchlist,
} from '../market/watchlists';
import { useWorkspace } from '../WorkspaceContext';
import { useNow } from '../useNow';
import { AssetBadge, Change } from './common';

/** A quote older than this is labelled with its age (normal outside market hours). */
const QUIET_AFTER_MS = 60_000;

function age(ms: number): string {
  const s = Math.max(0, Math.round(ms / 1000));
  if (s < 90) return `${s} s`;
  const m = Math.round(s / 60);
  return m < 90 ? `${m} min` : `${Math.round(m / 60)} h`;
}

function describe(i: InstrumentDto): string {
  const parts = [i.name !== i.symbol ? i.name : null, `${i.exchangeCode} ${i.segmentCode}`];
  if (i.expiryDate) parts.push(`exp ${i.expiryDate}`);
  return parts.filter(Boolean).join(' · ');
}

export function LiveWatchlist({ live }: { live: LiveMarket }) {
  const me = useMe();
  const storageKey = watchlistKey(me.tenantId, me.userId);
  const [lists, setLists] = useState(() => loadWatchlists(storageKey));
  const [activeId, setActiveId] = useState(() => lists[0]?.id ?? 'main');
  const [notice, setNotice] = useState<string | null>(null);
  const active = lists.find((l) => l.id === activeId) ?? lists[0];
  const ids = useMemo(() => active?.instrumentIds ?? [], [active]);
  const idsKey = ids.join(',');
  const now = useNow(5_000);

  useEffect(() => saveWatchlists(storageKey, lists), [lists, storageKey]);

  // Names and details come from the server, which only returns instruments this tenant may see.
  const details = useQuery({
    queryKey: ['instruments', 'lookup', idsKey],
    queryFn: () => marketApi.instruments(idsKey.split(',')),
    enabled: idsKey.length > 0,
    staleTime: 5 * 60_000,
  });
  useEffect(() => {
    if (details.data) live.remember(details.data);
  }, [details.data, live]);

  useEffect(() => (idsKey ? live.watch(idsKey.split(',')) : undefined), [idsKey, live]);

  const update = (fn: (list: Watchlist) => Watchlist) =>
    setLists((all) => all.map((l) => (l.id === active?.id ? fn(l) : l)));

  const pick = (instrument: InstrumentDto) => {
    if (!active) return;
    const result = addInstrument(active, instrument.id, instrument.symbol);
    if (!result.ok) return setNotice(result.reason);
    live.remember([instrument]);
    update(() => result.list);
    setNotice(null);
  };

  const newList = () => {
    if (lists.length >= MAX_LISTS) return setNotice(`You can keep at most ${MAX_LISTS} watchlists.`);
    const id = `list-${Date.now().toString(36)}`;
    setLists((all) => [...all, { id, name: `List ${all.length + 1}`, instrumentIds: [] }]);
    setActiveId(id);
  };

  const state = live.state();
  const hubError = live.error();
  const looked = new Set(details.data?.map((i) => i.id));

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
        <InstrumentSearch onPick={pick} />
        <span className={`wl-live wl-live-${state}`} role="status">
          <span className="dot" aria-hidden="true" />{' '}
          {state === 'connected'
            ? 'Live'
            : state === 'reconnecting'
              ? 'Reconnecting…'
              : state === 'disconnected'
                ? 'Offline'
                : 'Connecting…'}
        </span>
      </div>
      {(notice ?? hubError) && (
        <p className="wl-error" role="alert">
          {notice ?? hubError}
        </p>
      )}
      {ids.length === 0 ? (
        <p className="wempty">
          This list is empty. Search above for an instrument your data connection is entitled to, then add it.
        </p>
      ) : (
        <div className="tiles">
          {ids.map((id) => (
            <LiveTile
              key={id}
              id={id}
              live={live}
              now={now}
              missing={details.isSuccess && !looked.has(id)}
              onRemove={() => update((l) => ({ ...l, instrumentIds: l.instrumentIds.filter((x) => x !== id) }))}
            />
          ))}
        </div>
      )}
    </div>
  );
}

function InstrumentSearch({ onPick }: { onPick(instrument: InstrumentDto): void }) {
  const listId = useId();
  const [term, setTerm] = useState('');
  const [query, setQuery] = useState('');
  const [open, setOpen] = useState(false);
  const [cursor, setCursor] = useState(0);

  useEffect(() => {
    const id = window.setTimeout(() => setQuery(term.trim().slice(0, 50)), 250);
    return () => window.clearTimeout(id);
  }, [term]);

  const results = useQuery({
    queryKey: ['instruments', 'search', query],
    queryFn: ({ signal }) => marketApi.search({ q: query, limit: 20 }, signal),
    enabled: query.length > 0,
    staleTime: 30_000,
  });
  const items = results.data?.items ?? [];
  const showList = open && term.trim().length > 0;

  const choose = (i: InstrumentDto | undefined) => {
    if (!i) return;
    onPick(i);
    setTerm('');
    setQuery('');
    setOpen(false);
    setCursor(0);
  };

  const onKey = (e: KeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'ArrowDown') {
      e.preventDefault();
      setOpen(true);
      setCursor((c) => Math.min(items.length - 1, c + 1));
    } else if (e.key === 'ArrowUp') {
      e.preventDefault();
      setCursor((c) => Math.max(0, c - 1));
    } else if (e.key === 'Escape') {
      setOpen(false);
    }
  };

  const submit = (e: FormEvent) => {
    e.preventDefault();
    choose(items[cursor] ?? items[0]);
  };

  const optionId = (i: number) => `${listId}-o${i}`;
  const error = results.error instanceof ApiError ? results.error.message : results.error ? 'Search failed.' : null;

  return (
    <form onSubmit={submit} className="wl-search wl-search-live">
      <label className="sr-only" htmlFor={`${listId}-input`}>
        Search instruments
      </label>
      <input
        id={`${listId}-input`}
        role="combobox"
        aria-expanded={showList}
        aria-controls={listId}
        aria-autocomplete="list"
        aria-activedescendant={showList && items[cursor] ? optionId(cursor) : undefined}
        placeholder="Search symbol or name"
        autoComplete="off"
        maxLength={50}
        value={term}
        onChange={(e) => {
          setTerm(e.target.value);
          setOpen(true);
          setCursor(0);
        }}
        onFocus={() => setOpen(true)}
        onBlur={() => window.setTimeout(() => setOpen(false), 150)}
        onKeyDown={onKey}
      />
      <Icon name="search" size={14} />
      {showList && (
        <div className="wl-results">
          <ul id={listId} role="listbox" aria-label="Matching instruments">
            {items.map((i, n) => (
              <li
                key={i.id}
                id={optionId(n)}
                role="option"
                aria-selected={n === cursor}
                className={n === cursor ? 'active' : ''}
                onMouseDown={(e) => e.preventDefault()}
                onClick={() => choose(i)}
              >
                <AssetBadge kind={assetKind(i.instrumentType)} />
                <span className="wl-result-name">
                  <strong>{i.symbol}</strong>
                  <span>{describe(i)}</span>
                </span>
                {i.synthetic && <span className="chip-flag chip-synthetic">SYNTHETIC</span>}
              </li>
            ))}
          </ul>
          <p className="wl-results-note muted" aria-live="polite">
            {error ??
              (term.trim() !== query || results.isFetching
                ? 'Searching…'
                : items.length === 0
                  ? 'No match among the exchanges your data connections are entitled to.'
                  : results.data?.truncated
                    ? `First ${items.length} matches. Type more to narrow the search.`
                    : `${items.length} ${items.length === 1 ? 'match' : 'matches'}.`)}
          </p>
        </div>
      )}
    </form>
  );
}

function QualityChips({ quote, instrument }: { quote: LiveQuote | undefined; instrument: InstrumentDto | undefined }) {
  const flags = new Set(quote?.quality ?? []);
  const synthetic = flags.has('Synthetic') || instrument?.synthetic === true;
  return (
    <>
      {synthetic && (
        <span className="chip-flag chip-synthetic" title="Made-up data from the mock provider. Not market data.">
          SYNTHETIC
        </span>
      )}
      {flags.has('Delayed') && (
        <span className="chip-flag chip-delayed" title="Your provider plan delivers this exchange with a delay.">
          DELAYED
        </span>
      )}
      {flags.has('SequenceGap') && (
        <span className="chip-flag chip-gap" title="Messages were missed before this quote.">
          GAP
        </span>
      )}
    </>
  );
}

function LiveTile({
  id,
  live,
  now,
  missing,
  onRemove,
}: {
  id: string;
  live: LiveMarket;
  now: number;
  missing: boolean;
  onRemove(): void;
}) {
  const ws = useWorkspace();
  const instrument = live.instrument(id);
  const quote = live.quote(id);
  const rejection = live.rejection(id);
  const connected = live.state() === 'connected';
  const subscribed = live.isSubscribed(id);
  const selected = ws.selectedId === id;
  const symbol = instrument?.symbol ?? (missing ? 'Unavailable' : 'Loading…');
  const dp = priceDp(instrument, quote?.last, quote?.bid, quote?.ask);
  const quiet = quote && now - quote.receivedAt > QUIET_AFTER_MS ? now - quote.receivedAt : null;
  const notLive = quote && (!connected || !subscribed);

  let body: React.ReactNode;
  if (missing) {
    body = (
      <p className="tile-note">This instrument is no longer offered to your workspace. Remove it from the list.</p>
    );
  } else if (rejection) {
    body = (
      <p className="tile-note tile-note-error" title={rejection.code}>
        {rejection.message}
      </p>
    );
  } else if (!quote) {
    body = (
      <p className="tile-note">
        {!connected
          ? 'Connecting to live quotes…'
          : subscribed
            ? 'Subscribed. Waiting for the first quote.'
            : 'Subscribing…'}
      </p>
    );
  } else {
    const range = quote.high && quote.low ? quote.high.minus(quote.low) : null;
    const where =
      range && quote.last && quote.low && !range.isZero()
        ? quote.last.minus(quote.low).div(range).toNumber() * 100
        : null;
    body = (
      <>
        <div className="tile-last">
          <strong className="mono">{fmtPrice(quote.last, dp)}</strong>
          {quote.lastQuantity && <span className="muted">× {fmtQty(quote.lastQuantity)}</span>}
        </div>
        {(quote.low || quote.high) && (
          <div className="tile-range">
            <span title="Day low">{fmtPrice(quote.low, dp)}</span>
            <span className="range-bar" aria-hidden="true">
              {where !== null && (
                <span className="range-mark" style={{ left: `${Math.max(0, Math.min(100, where))}%` }} />
              )}
            </span>
            <span title="Day high">{fmtPrice(quote.high, dp)}</span>
          </div>
        )}
        <dl className="tile-book">
          {/* An index has no order book and no traded volume; other instruments show a dash when the feed omits one. */}
          {instrument?.instrumentType !== 'Index' && (
            <>
              <div>
                <dt>Bid</dt>
                <dd className="mono">
                  {fmtPrice(quote.bid, dp)}
                  {quote.bidQuantity && <span className="muted"> × {fmtQty(quote.bidQuantity)}</span>}
                </dd>
              </div>
              <div>
                <dt>Ask</dt>
                <dd className="mono">
                  {fmtPrice(quote.ask, dp)}
                  {quote.askQuantity && <span className="muted"> × {fmtQty(quote.askQuantity)}</span>}
                </dd>
              </div>
            </>
          )}
          {(quote.volume || instrument?.instrumentType !== 'Index') && (
            <div>
              <dt>Volume</dt>
              <dd className="mono">{fmtQty(quote.volume)}</dd>
            </div>
          )}
          {quote.openInterest && (
            <div>
              <dt>OI</dt>
              <dd className="mono">{fmtQty(quote.openInterest)}</dd>
            </div>
          )}
        </dl>
        <div className="tile-foot">
          <span title="Exchange time as reported by your provider">
            {quote.exchangeTime !== null ? `Exch ${fmtTime(quote.exchangeTime, ws.timeZone)}` : 'No exchange time'}
          </span>
          <span title="When the platform received this quote">Recv {fmtTime(quote.receivedAt, ws.timeZone)}</span>
        </div>
        {(quiet !== null || notLive) && (
          <p className="tile-note tile-note-warn">
            {notLive
              ? 'Not live: showing the last quote received while the stream reconnects.'
              : `No update for ${age(quiet ?? 0)}.`}
          </p>
        )}
      </>
    );
  }

  return (
    <article
      className={`tile tile-live${selected ? ' is-selected' : ''}${notLive ? ' is-stale' : ''}`}
      aria-label={instrument ? `${instrument.symbol}, ${instrument.exchangeCode} ${instrument.segmentCode}` : symbol}
    >
      <div className="tile-head">
        {instrument && <AssetBadge kind={assetKind(instrument.instrumentType)} />}
        <button type="button" className="tile-name" onClick={() => ws.select(id)} aria-pressed={selected}>
          <strong>{symbol}</strong>
          <span>{instrument ? describe(instrument) : DASH}</span>
        </button>
        {quote?.change && (
          <span className="tile-chg">
            <Change change={quote.change} dp={dp} />
            {quote.changePct && <span className={`chg ${tone(quote.change)}`}>{fmtSigned(quote.changePct, 2)}%</span>}
          </span>
        )}
        <button type="button" className="icon-btn" onClick={onRemove} aria-label={`Remove ${symbol} from list`}>
          <Icon name="close" size={12} />
        </button>
      </div>
      <div className="tile-flags">
        <QualityChips quote={quote} instrument={instrument} />
      </div>
      {body}
    </article>
  );
}
