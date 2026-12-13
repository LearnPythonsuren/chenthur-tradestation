import { useState } from 'react';
import { Dec } from '../../../utils/decimal';
import { DASH, fmtMoney, fmtPrice, fmtQty, fmtTime, tone } from '../format';
import { useLiveMarket } from '../market/MarketProvider';
import type { MarketFeed } from '../market/types';
import { Panel, Unavailable, type FrameProps } from '../Panel';
import type { DemoBroker } from '../trading/demoBroker';
import { useWorkspace } from '../WorkspaceContext';
import { AssetBadge } from './common';

type Tab = 'positions' | 'orders' | 'closed';

export function PositionsWidget({ frame }: { frame: FrameProps }) {
  const market = useLiveMarket();
  return (
    <Panel title="Positions & orders" demo={market.mode === 'demo'} {...frame}>
      {market.mode === 'demo' ? (
        <DemoBlotter feed={market.feed} broker={market.broker} />
      ) : (
        <Unavailable title="No account">
          <p>
            Positions and orders appear here once paper trading arrives (Phase 5) or a broker account is connected and
            authorized (Phase 6). Live trading is off.
          </p>
        </Unavailable>
      )}
    </Panel>
  );
}

function DemoBlotter({ feed, broker }: { feed: MarketFeed; broker: DemoBroker }) {
  const ws = useWorkspace();
  const [tab, setTab] = useState<Tab>('positions');
  const positions = broker.positions();
  const orders = broker.orders();
  const closed = broker.closedTrades();
  const working = orders.filter((o) => o.status === 'WORKING').length;
  const symbol = (id: string) => feed.instrument(id)?.symbol ?? id;
  const dpOf = (id: string) => feed.instrument(id)?.priceDp ?? 2;
  const totalOpen = Dec.sum(positions.map((p) => broker.unrealised(p.instrumentId)));
  const totalClosed = Dec.sum(closed.map((t) => t.pnl));

  const tabs: { id: Tab; label: string }[] = [
    { id: 'positions', label: `Positions (${positions.length})` },
    { id: 'orders', label: `Orders (${working} working)` },
    { id: 'closed', label: `Closed (${closed.length})` },
  ];

  return (
    <div className="blotter">
      <div className="wl-tabs" role="tablist" aria-label="Blotter">
        {tabs.map((t) => (
          <button
            key={t.id}
            type="button"
            role="tab"
            aria-selected={tab === t.id}
            className={tab === t.id ? 'active' : ''}
            onClick={() => setTab(t.id)}
          >
            {t.label}
          </button>
        ))}
      </div>
      <div className="blotter-body">
        {tab === 'positions' &&
          (positions.length === 0 ? (
            <p className="wempty">No open positions. Use the order ticket to simulate one.</p>
          ) : (
            <table className="wtable">
              <thead>
                <tr>
                  <th scope="col">Instrument</th>
                  <th scope="col">Side</th>
                  <th scope="col" className="num">
                    Qty
                  </th>
                  <th scope="col" className="num">
                    Avg price
                  </th>
                  <th scope="col" className="num">
                    Last
                  </th>
                  <th scope="col" className="num">
                    Unrealised P&amp;L
                  </th>
                  <th scope="col">Opened</th>
                  <th scope="col">
                    <span className="sr-only">Actions</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {positions.map((p) => {
                  const pnl = broker.unrealised(p.instrumentId);
                  const instrument = feed.instrument(p.instrumentId);
                  return (
                    <tr key={p.instrumentId}>
                      <td>
                        {instrument && <AssetBadge kind={instrument.assetClass} />} {symbol(p.instrumentId)}
                      </td>
                      <td>{p.quantity.sign() > 0 ? 'Long' : 'Short'}</td>
                      <td className="num">{fmtQty(p.quantity.abs())}</td>
                      <td className="num">{fmtPrice(p.averagePrice, dpOf(p.instrumentId))}</td>
                      <td className="num">{fmtPrice(feed.quote(p.instrumentId)?.last, dpOf(p.instrumentId))}</td>
                      <td className={`num chg ${tone(pnl)}`}>{fmtMoney(pnl, true)}</td>
                      <td>{fmtTime(p.openedAt, ws.timeZone)}</td>
                      <td>
                        <button
                          type="button"
                          className="btn btn-sm"
                          disabled={ws.tradingLocked}
                          onClick={() => broker.closePosition(p.instrumentId)}
                        >
                          Close
                        </button>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
              <tfoot>
                <tr>
                  <td colSpan={5}>Total</td>
                  <td className={`num chg ${tone(totalOpen)}`}>{fmtMoney(totalOpen, true)}</td>
                  <td colSpan={2} />
                </tr>
              </tfoot>
            </table>
          ))}
        {tab === 'orders' &&
          (orders.length === 0 ? (
            <p className="wempty">No orders yet.</p>
          ) : (
            <table className="wtable">
              <thead>
                <tr>
                  <th scope="col">Time</th>
                  <th scope="col">Instrument</th>
                  <th scope="col">Side</th>
                  <th scope="col">Type</th>
                  <th scope="col" className="num">
                    Qty
                  </th>
                  <th scope="col" className="num">
                    Price
                  </th>
                  <th scope="col">Status</th>
                  <th scope="col" className="num">
                    Fill
                  </th>
                  <th scope="col">
                    <span className="sr-only">Actions</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                {orders.map((o) => (
                  <tr key={o.id}>
                    <td>{fmtTime(o.createdAt, ws.timeZone)}</td>
                    <td>{symbol(o.instrumentId)}</td>
                    <td>{o.side === 'BUY' ? 'Buy' : 'Sell'}</td>
                    <td>{o.type[0] + o.type.slice(1).toLowerCase()}</td>
                    <td className="num">{fmtQty(o.quantity)}</td>
                    <td className="num">{o.price ? fmtPrice(o.price, dpOf(o.instrumentId)) : 'Market'}</td>
                    <td title={o.reason ?? undefined}>
                      <span className={`ostatus ostatus-${o.status.toLowerCase()}`}>{o.status.toLowerCase()}</span>
                      {o.reason && <span className="sr-only">: {o.reason}</span>}
                    </td>
                    <td className="num">{o.fillPrice ? fmtPrice(o.fillPrice, dpOf(o.instrumentId)) : DASH}</td>
                    <td>
                      {o.status === 'WORKING' && (
                        <button type="button" className="btn btn-sm" onClick={() => broker.cancel(o.id)}>
                          Cancel
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          ))}
        {tab === 'closed' &&
          (closed.length === 0 ? (
            <p className="wempty">No closed trades yet.</p>
          ) : (
            <table className="wtable">
              <thead>
                <tr>
                  <th scope="col">Closed</th>
                  <th scope="col">Instrument</th>
                  <th scope="col">Side</th>
                  <th scope="col" className="num">
                    Qty
                  </th>
                  <th scope="col" className="num">
                    Entry
                  </th>
                  <th scope="col" className="num">
                    Exit
                  </th>
                  <th scope="col" className="num">
                    Realised P&amp;L
                  </th>
                </tr>
              </thead>
              <tbody>
                {closed.map((t) => (
                  <tr key={t.id}>
                    <td>{fmtTime(t.closedAt, ws.timeZone)}</td>
                    <td>{symbol(t.instrumentId)}</td>
                    <td>{t.positionSide === 'LONG' ? 'Long' : 'Short'}</td>
                    <td className="num">{fmtQty(t.quantity)}</td>
                    <td className="num">{fmtPrice(t.entryPrice, dpOf(t.instrumentId))}</td>
                    <td className="num">{fmtPrice(t.exitPrice, dpOf(t.instrumentId))}</td>
                    <td className={`num chg ${tone(t.pnl)}`}>{fmtMoney(t.pnl, true)}</td>
                  </tr>
                ))}
              </tbody>
              <tfoot>
                <tr>
                  <td colSpan={6}>Total</td>
                  <td className={`num chg ${tone(totalClosed)}`}>{fmtMoney(totalClosed, true)}</td>
                </tr>
              </tfoot>
            </table>
          ))}
      </div>
    </div>
  );
}
