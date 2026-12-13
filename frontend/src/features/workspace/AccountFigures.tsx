import { fmtMoney, tone } from './format';
import { useLiveMarket } from './market/MarketProvider';

/** Top-bar account summary. Says so plainly until a paper or broker account exists. */
export function AccountFigures() {
  const market = useLiveMarket();
  if (market.mode !== 'demo') {
    return (
      <span className="figures-none" title="No paper or broker account yet. Paper trading arrives in Phase 5.">
        No account
      </span>
    );
  }
  const a = market.broker.account();
  const items: [string, string, string][] = [
    ['Equity', fmtMoney(a.equity), ''],
    ['Available', fmtMoney(a.available), ''],
    ['Used margin', fmtMoney(a.usedMargin), ''],
    ['Unrealised P&L', fmtMoney(a.unrealisedPnl, true), tone(a.unrealisedPnl)],
  ];
  return (
    <dl
      className="figures"
      title="Simulated demo account in this browser. Not a real balance."
      aria-label="Demo account"
    >
      {items.map(([label, value, cls]) => (
        <div key={label}>
          <dt>{label}</dt>
          <dd className={cls ? `chg ${cls}` : undefined}>{value}</dd>
        </div>
      ))}
    </dl>
  );
}
