import { Dec } from '../../../utils/decimal';
import { fmtMoney, tone } from '../format';
import { useLiveMarket } from '../market/MarketProvider';
import { Panel, Unavailable, type FrameProps } from '../Panel';

const HIGH_UTILISATION = Dec.parse('80');

export function FundsWidget({ frame }: { frame: FrameProps }) {
  const market = useLiveMarket();
  if (market.mode !== 'demo') {
    return (
      <Panel title="Funds & margin" {...frame}>
        <Unavailable title="No account">
          <p>Balances and margin come from your paper account (Phase 5) or an authorized broker account (Phase 6).</p>
        </Unavailable>
      </Panel>
    );
  }
  const a = market.broker.account();
  const utilisation = a.equity.gt(Dec.ZERO)
    ? Dec.min(Dec.fromInt(100), a.usedMargin.div(a.equity).times(Dec.fromInt(100))).round(1)
    : Dec.ZERO;
  const high = utilisation.gte(HIGH_UTILISATION);
  return (
    <Panel title="Funds & margin" subtitle="INR" demo {...frame}>
      <div className="funds">
        <div className="funds-meter">
          <div className="funds-meter-label">
            <span>Margin used</span>
            <strong>{utilisation.toFixed(1)}%</strong>
          </div>
          <div
            className={`meter${high ? ' meter-high' : ''}`}
            role="meter"
            aria-label="Margin utilisation"
            aria-valuemin={0}
            aria-valuemax={100}
            aria-valuenow={utilisation.toNumber()}
            aria-valuetext={`${utilisation.toFixed(1)}%${high ? ', high' : ''}`}
          >
            <span style={{ width: `${utilisation.toNumber()}%` }} />
          </div>
          {high && <p className="funds-warning">▲ High utilisation: new orders may be rejected.</p>}
        </div>
        <dl className="kv funds-kv">
          <dt>Equity</dt>
          <dd>{fmtMoney(a.equity)}</dd>
          <dt>Available</dt>
          <dd>{fmtMoney(a.available)}</dd>
          <dt>Used margin</dt>
          <dd>{fmtMoney(a.usedMargin)}</dd>
          <dt>Unrealised P&amp;L</dt>
          <dd className={`chg ${tone(a.unrealisedPnl)}`}>{fmtMoney(a.unrealisedPnl, true)}</dd>
          <dt>Realised P&amp;L</dt>
          <dd className={`chg ${tone(a.realisedPnl)}`}>{fmtMoney(a.realisedPnl, true)}</dd>
          <dt>Starting balance</dt>
          <dd>{fmtMoney(a.startingBalance)}</dd>
        </dl>
        <p className="muted funds-note">
          Simulated margin: a fixed share of exposure per instrument, not a broker rule.
        </p>
      </div>
    </Panel>
  );
}
