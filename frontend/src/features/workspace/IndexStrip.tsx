import { useHasLiveConnection } from '../data-connections/model';
import { fmtPrice } from './format';
import { DEMO_INDEX_IDS } from './market/demoFeed';
import { useLiveMarket } from './market/MarketProvider';
import { Change } from './widgets/common';

/** Indices and market summary (spec §8.2). */
export function IndexStrip() {
  const market = useLiveMarket();
  const live = useHasLiveConnection();
  if (market.mode !== 'demo') {
    return (
      <div className="index-strip" aria-label="Market summary">
        <span className="muted">
          {live ? 'Indices: no market data yet (subscriptions arrive in Phase 3)' : 'Indices: no data connection'}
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
