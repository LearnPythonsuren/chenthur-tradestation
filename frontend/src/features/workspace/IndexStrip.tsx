import { useHasLiveConnection } from '../data-connections/model';
import { fmtPrice, priceDp } from './format';
import { DEMO_INDEX_IDS } from './market/demoFeed';
import type { LiveMarket } from './market/liveMarket';
import { useLiveMarket } from './market/MarketProvider';
import { Change } from './widgets/common';

/** Indices and market summary (spec §8.2). */
export function IndexStrip() {
  const market = useLiveMarket();
  const live = useHasLiveConnection();
  if (market.mode === 'live') return <LiveIndexStrip live={market.live} />;
  if (market.mode !== 'demo') {
    return (
      <div className="index-strip" aria-label="Market summary">
        <span className="muted">
          {live ? 'Indices: add index instruments to a watchlist' : 'Indices: no data connection'}
        </span>
      </div>
    );
  }
  return (
    <div className="index-strip" aria-label="Market summary">
      <span className="chip-demo">DEMO</span>
      {DEMO_INDEX_IDS.map((id) => {
        const instrument = market.feed.instrument(id);
        const quote = market.feed.quote(id);
        if (!instrument || !quote) return null;
        return (
          <span key={id} className="index-item">
            <span className="muted">{instrument.name}</span> <strong>{fmtPrice(quote.last, instrument.priceDp)}</strong>{' '}
            <Change change={quote.change} pct={quote.changePct} />
          </span>
        );
      })}
      <span className="muted index-note">Simulated values. Not market data.</span>
    </div>
  );
}

/** Index instruments the user is watching, with their live values. Nothing is shown that is not subscribed. */
function LiveIndexStrip({ live }: { live: LiveMarket }) {
  const indices = live
    .watched()
    .map((id) => ({ instrument: live.instrument(id), quote: live.quote(id) }))
    .filter((x) => x.instrument?.instrumentType === 'Index' && x.quote?.last);
  return (
    <div className="index-strip" aria-label="Market summary">
      {indices.length === 0 ? (
        <span className="muted">Indices: add index instruments to the open watchlist to see them here</span>
      ) : (
        indices.map(({ instrument, quote }) => {
          if (!instrument || !quote) return null;
          const dp = priceDp(instrument, quote.last);
          return (
            <span key={instrument.id} className="index-item">
              <span className="muted">{instrument.name}</span> <strong>{fmtPrice(quote.last, dp)}</strong>{' '}
              {quote.change && <Change change={quote.change} pct={quote.changePct ?? undefined} />}
              {quote.quality.includes('Synthetic') && <span className="chip-flag chip-synthetic">SYNTHETIC</span>}
              {quote.quality.includes('Delayed') && <span className="chip-flag chip-delayed">DELAYED</span>}
            </span>
          );
        })
      )}
      {live.state() !== 'connected' && <span className="muted index-note">Live quotes reconnecting…</span>}
    </div>
  );
}
