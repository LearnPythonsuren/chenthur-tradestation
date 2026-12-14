import { PriceChart } from '../charts/PriceChart';
import { Icon } from '../Icon';
import type { ChartStyle } from '../layout';
import { useLiveMarket } from '../market/MarketProvider';
import { Panel, Unavailable, type FrameProps } from '../Panel';
import { useWorkspace } from '../WorkspaceContext';
import { NoDataConnection } from './common';

export function ChartWidget({
  frame,
  style,
  onStyle,
}: {
  frame: FrameProps;
  style: ChartStyle;
  onStyle(style: ChartStyle): void;
}) {
  const market = useLiveMarket();
  const ws = useWorkspace();
  const instrument = market.mode === 'demo' && ws.selectedId ? market.feed.instrument(ws.selectedId) : undefined;
  const tools = (
    <div className="segmented segmented-icons" role="radiogroup" aria-label="Chart style">
      {(['candles', 'area'] as const).map((s) => (
        <button
          key={s}
          type="button"
          role="radio"
          aria-checked={style === s}
          className={style === s ? 'active' : ''}
          onClick={() => onStyle(s)}
          title={s === 'candles' ? 'Candles' : 'Area'}
          aria-label={s === 'candles' ? 'Candles' : 'Area'}
        >
          <Icon name={s} size={14} />
        </button>
      ))}
    </div>
  );
  return (
    <Panel
      title="Chart"
      subtitle={instrument ? `${instrument.symbol} · 1m` : undefined}
      demo={market.mode === 'demo'}
      tools={tools}
      {...frame}
    >
      {market.mode === 'demo' && instrument ? (
        <PriceChart
          candles={market.feed.candles(instrument.id)}
          style={style}
          dp={instrument.priceDp}
          timeZone={ws.timeZone}
          label={instrument.symbol}
          last={market.feed.quote(instrument.id)?.last}
        />
      ) : market.mode === 'demo' ? (
        <p className="wempty">Select an instrument in the watchlist.</p>
      ) : market.mode === 'live' ? (
        <Unavailable title="Charts arrive in Phase 4">
          <p>
            Charts need historical candles from your data connection, which Phase 4 adds. Live quotes are in the
            watchlist meanwhile; nothing is drawn from made-up history.
          </p>
        </Unavailable>
      ) : (
        <NoDataConnection>Charts need historical and live candles from your data connection.</NoDataConnection>
      )}
    </Panel>
  );
}
