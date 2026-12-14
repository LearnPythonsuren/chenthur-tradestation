import { NoMarketData } from '../../data-connections/DataStatus';
import { useHasLiveConnection } from '../../data-connections/model';
import type { Dec } from '../../../utils/decimal';
import { arrow, fmtSigned, tone } from '../format';
import type { AssetClass } from '../market/types';
import { Unavailable } from '../Panel';

const ASSET_LABEL: Record<AssetClass, [title: string, short: string]> = {
  IDX: ['Index', 'IN'],
  EQ: ['Equity', 'EQ'],
  FUT: ['Future', 'FU'],
  OPT: ['Option', 'OP'],
  OTH: ['Other', '··'],
};

export function AssetBadge({ kind }: { kind: AssetClass }) {
  const [label, short] = ASSET_LABEL[kind];
  return (
    <span className={`asset-badge asset-${kind.toLowerCase()}`} title={label}>
      {short}
    </span>
  );
}

/** Change with sign and arrow, so direction never depends on colour alone. */
export function Change({ change, pct, dp = 2 }: { change: Dec; pct?: Dec; dp?: number }) {
  return (
    <span className={`chg ${tone(change)}`}>
      <span aria-hidden="true">{arrow(change)} </span>
      {fmtSigned(change, dp)}
      {pct && ` (${fmtSigned(pct, 2)}%)`}
    </span>
  );
}

export function NoDataConnection({ children }: { children: React.ReactNode }) {
  const live = useHasLiveConnection();
  return (
    <Unavailable title={live ? 'No market data yet' : 'No data connection'}>
      <NoMarketData>{children}</NoMarketData>
    </Unavailable>
  );
}
