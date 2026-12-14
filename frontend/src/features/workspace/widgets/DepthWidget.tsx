import { Dec } from '../../../utils/decimal';
import { fmtPrice, fmtQty } from '../format';
import { useLiveMarket } from '../market/MarketProvider';
import type { DepthLevel } from '../market/types';
import { Panel, Unavailable, type FrameProps } from '../Panel';
import { useWorkspace } from '../WorkspaceContext';
import { AssetBadge, NoDataConnection } from './common';

export function DepthWidget({ frame }: { frame: FrameProps }) {
  const market = useLiveMarket();
  const ws = useWorkspace();
  const instrument = market.mode === 'demo' && ws.selectedId ? market.feed.instrument(ws.selectedId) : undefined;
  const depth = market.mode === 'demo' && instrument ? market.feed.depth(instrument.id) : undefined;
  const quote = market.mode === 'demo' && instrument ? market.feed.quote(instrument.id) : undefined;

  let body;
  if (market.mode === 'none') {
    body = <NoDataConnection>Market depth needs a provider that supplies order-book data.</NoDataConnection>;
  } else if (market.mode === 'live') {
    body = (
      <Unavailable title="No order book yet">
        <p>
          Live quotes carry the best bid and ask only (see the watchlist). Deeper order-book levels need a provider feed
          that supplies them, and no adapter requests one yet.
        </p>
      </Unavailable>
    );
  } else if (!instrument || !depth || !quote) {
    body = <p className="wempty">Select an instrument in the watchlist.</p>;
  } else if (depth.bids.length === 0) {
    body = <p className="wempty">{instrument.symbol} is an index and has no order book.</p>;
  } else {
    const all = [...depth.bids, ...depth.asks];
    const max = all.reduce((m, l) => Dec.max(m, l.quantity), Dec.ZERO);
    const share = (l: DepthLevel) => (max.isZero() ? 0 : l.quantity.div(max).toNumber() * 100);
    const dp = instrument.priceDp;
    const asks = [...depth.asks].reverse();
    body = (
      <div className="depth">
        <div className="depth-title">
          <AssetBadge kind={instrument.assetClass} />
          <strong>{instrument.symbol}</strong>
          <span className="muted">{instrument.name}</span>
        </div>
        <table className="depth-table">
          <caption className="sr-only">{`Order book for ${instrument.symbol}: asks above, bids below`}</caption>
          <thead>
            <tr>
              <th scope="col" className="num">
                Bid qty
              </th>
              <th scope="col" className="num">
                Price
              </th>
              <th scope="col">Ask qty</th>
            </tr>
          </thead>
          <tbody>
            {asks.map((l) => (
              <tr key={`a${l.price.toString()}`} className="depth-ask">
                <td />
                <td className="num">{fmtPrice(l.price, dp)}</td>
                <td className="depth-qty">
                  <span className="depth-bar" style={{ width: `${share(l)}%` }} aria-hidden="true" />
                  <span>{fmtQty(l.quantity)}</span>
                </td>
              </tr>
            ))}
            <tr className="depth-spread">
              <td />
              <td className="num" title="Spread">
                {fmtPrice(quote.ask.minus(quote.bid), dp)}
              </td>
              <td className="muted">spread</td>
            </tr>
            {depth.bids.map((l) => (
              <tr key={`b${l.price.toString()}`} className="depth-bid">
                <td className="depth-qty num">
                  <span className="depth-bar" style={{ width: `${share(l)}%` }} aria-hidden="true" />
                  <span>{fmtQty(l.quantity)}</span>
                </td>
                <td className="num">{fmtPrice(l.price, dp)}</td>
                <td />
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr>
              <td className="num">{fmtQty(Dec.sum(depth.bids.map((l) => l.quantity)))}</td>
              <td className="num muted">Total</td>
              <td>{fmtQty(Dec.sum(depth.asks.map((l) => l.quantity)))}</td>
            </tr>
          </tfoot>
        </table>
      </div>
    );
  }
  return (
    <Panel title="Market depth" demo={market.mode === 'demo'} {...frame}>
      {body}
    </Panel>
  );
}
