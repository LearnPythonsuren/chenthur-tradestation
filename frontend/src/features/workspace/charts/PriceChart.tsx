import { useEffect, useMemo, useRef, useState, type KeyboardEvent, type PointerEvent } from 'react';
import type { Dec } from '../../../utils/decimal';
import { fmtPrice, fmtQty, fmtTime } from '../format';
import type { Candle } from '../market/types';
import type { ChartStyle } from '../layout';

interface PriceChartProps {
  candles: readonly Candle[];
  style: ChartStyle;
  dp: number;
  timeZone: string;
  /** For the accessible name, e.g. "DEMOAUTO". */
  label: string;
  last?: Dec;
}

const AXIS_W = 66;
const AXIS_H = 22;
const PAD_TOP = 26;
const PAD_LEFT = 4;
const MIN_SLOT = 6;

function useSize<T extends HTMLElement>() {
  const ref = useRef<T>(null);
  const [size, setSize] = useState({ width: 640, height: 280 });
  useEffect(() => {
    const el = ref.current;
    if (!el || typeof ResizeObserver === 'undefined') return;
    const observer = new ResizeObserver(([entry]) => {
      if (!entry) return;
      const { width, height } = entry.contentRect;
      if (width > 0 && height > 0) setSize({ width: Math.floor(width), height: Math.floor(height) });
    });
    observer.observe(el);
    return () => observer.disconnect();
  }, []);
  return [ref, size] as const;
}

/** Round tick steps: 1, 2, 2.5, 5 × 10^k. Geometry only. */
function niceStep(range: number, count: number): number {
  const raw = range / Math.max(1, count);
  const power = 10 ** Math.floor(Math.log10(raw));
  const unit = raw / power;
  const nice = unit <= 1 ? 1 : unit <= 2 ? 2 : unit <= 2.5 ? 2.5 : unit <= 5 ? 5 : 10;
  return nice * power;
}

export function PriceChart({ candles, style, dp, timeZone, label, last }: PriceChartProps) {
  const [ref, { width, height }] = useSize<HTMLDivElement>();
  const [hover, setHover] = useState<{ index: number; y: number | null } | null>(null);
  const [showTable, setShowTable] = useState(false);

  const plotW = Math.max(40, width - AXIS_W - PAD_LEFT);
  const plotH = Math.max(40, height - AXIS_H - PAD_TOP);
  const count = Math.max(10, Math.min(candles.length, Math.floor(plotW / MIN_SLOT)));
  const visible = candles.slice(-count);
  const slot = plotW / Math.max(1, visible.length);

  const geometry = useMemo(() => {
    if (visible.length === 0) return null;
    // Chart geometry uses numbers; prices themselves stay Dec everywhere else.
    const highs = visible.map((c) => c.high.toNumber());
    const lows = visible.map((c) => c.low.toNumber());
    let max = Math.max(...highs);
    let min = Math.min(...lows);
    if (max === min) {
      max += 1;
      min -= 1;
    }
    const pad = (max - min) * 0.08;
    max += pad;
    min -= pad;
    const y = (v: number) => PAD_TOP + ((max - v) / (max - min)) * plotH;
    const step = niceStep(max - min, Math.max(2, Math.floor(plotH / 48)));
    const ticks: number[] = [];
    for (let t = Math.ceil(min / step) * step; t <= max; t += step) ticks.push(t);
    return { y, ticks, min, max };
  }, [visible, plotH]);

  const numberFormat = useMemo(
    () => new Intl.NumberFormat('en-IN', { minimumFractionDigits: dp, maximumFractionDigits: dp }),
    [dp],
  );

  const x = (i: number) => PAD_LEFT + (i + 0.5) * slot;
  const active: Candle | undefined = hover
    ? visible[Math.min(hover.index, visible.length - 1)]
    : visible[visible.length - 1];
  const bodyW = Math.max(1, Math.min(9, slot * 0.68));
  const labelEvery = Math.max(1, Math.ceil(72 / slot));
  const lastY = last && geometry ? geometry.y(last.toNumber()) : null;
  const surface = 'var(--chart-surface)';

  const onMove = (e: PointerEvent<SVGSVGElement>) => {
    const rect = e.currentTarget.getBoundingClientRect();
    const px = e.clientX - rect.left - PAD_LEFT;
    const py = e.clientY - rect.top;
    if (px < 0 || px > plotW) return setHover(null);
    setHover({ index: Math.max(0, Math.min(visible.length - 1, Math.floor(px / slot))), y: py });
  };
  const onKey = (e: KeyboardEvent<HTMLDivElement>) => {
    const current = hover?.index ?? visible.length - 1;
    if (e.key === 'ArrowLeft') setHover({ index: Math.max(0, current - 1), y: null });
    else if (e.key === 'ArrowRight') setHover({ index: Math.min(visible.length - 1, current + 1), y: null });
    else if (e.key === 'Escape') setHover(null);
    else return;
    e.preventDefault();
  };

  const linePath = geometry
    ? visible.map((c, i) => `${i ? 'L' : 'M'}${x(i).toFixed(1)},${geometry.y(c.close.toNumber()).toFixed(1)}`).join('')
    : '';
  const areaPath = `${linePath}L${x(visible.length - 1).toFixed(1)},${PAD_TOP + plotH}L${x(0).toFixed(1)},${PAD_TOP + plotH}Z`;
  const up = active ? active.close.gte(active.open) : true;

  return (
    <div className="chart">
      <div className="chart-legend">
        {active && (
          <>
            <span className="muted">{fmtTime(active.time, timeZone, false)}</span>
            <span>
              O <strong>{fmtPrice(active.open, dp)}</strong>
            </span>
            <span>
              H <strong>{fmtPrice(active.high, dp)}</strong>
            </span>
            <span>
              L <strong>{fmtPrice(active.low, dp)}</strong>
            </span>
            <span>
              C <strong className={up ? 'up' : 'down'}>{fmtPrice(active.close, dp)}</strong>
            </span>
            <span className="muted">Vol {fmtQty(active.volume)}</span>
          </>
        )}
        <button
          type="button"
          className="chart-table-toggle"
          onClick={() => setShowTable((s) => !s)}
          aria-pressed={showTable}
        >
          {showTable ? 'Chart' : 'Table'}
        </button>
      </div>
      <div className="chart-body" ref={ref}>
        {!geometry || !active ? (
          <p className="wempty">No candles yet.</p>
        ) : showTable ? (
          <div className="chart-table">
            <table className="wtable">
              <caption className="sr-only">{`${label} one-minute candles, newest first`}</caption>
              <thead>
                <tr>
                  <th scope="col">Time</th>
                  <th scope="col" className="num">
                    Open
                  </th>
                  <th scope="col" className="num">
                    High
                  </th>
                  <th scope="col" className="num">
                    Low
                  </th>
                  <th scope="col" className="num">
                    Close
                  </th>
                  <th scope="col" className="num">
                    Volume
                  </th>
                </tr>
              </thead>
              <tbody>
                {[...visible].reverse().map((c) => (
                  <tr key={c.time}>
                    <td>{fmtTime(c.time, timeZone, false)}</td>
                    <td className="num">{fmtPrice(c.open, dp)}</td>
                    <td className="num">{fmtPrice(c.high, dp)}</td>
                    <td className="num">{fmtPrice(c.low, dp)}</td>
                    <td className="num">{fmtPrice(c.close, dp)}</td>
                    <td className="num">{fmtQty(c.volume)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        ) : (
          <div
            className="chart-plot"
            tabIndex={0}
            role="img"
            aria-label={`${label} price chart, one-minute ${style === 'area' ? 'closing prices' : 'candles'}. Last ${fmtPrice(last ?? active.close, dp)}. Use the left and right arrow keys to read candles, or open the table.`}
            onKeyDown={onKey}
          >
            <svg width={width} height={height} onPointerMove={onMove} onPointerLeave={() => setHover(null)}>
              <g className="chart-grid">
                {geometry.ticks.map((t) => (
                  <line key={t} x1={PAD_LEFT} x2={PAD_LEFT + plotW} y1={geometry.y(t)} y2={geometry.y(t)} />
                ))}
              </g>
              <g className="chart-axis">
                {geometry.ticks
                  .filter((t) => lastY === null || Math.abs(geometry.y(t) - lastY) > 12)
                  .map((t) => (
                    <text key={t} x={PAD_LEFT + plotW + 8} y={geometry.y(t) + 4}>
                      {numberFormat.format(t)}
                    </text>
                  ))}
                {visible.map((c, i) =>
                  i % labelEvery === 0 && i > 0 ? (
                    <text key={c.time} x={x(i)} y={PAD_TOP + plotH + 16} textAnchor="middle">
                      {fmtTime(c.time, timeZone, false)}
                    </text>
                  ) : null,
                )}
                <line
                  className="chart-baseline"
                  x1={PAD_LEFT}
                  x2={PAD_LEFT + plotW}
                  y1={PAD_TOP + plotH}
                  y2={PAD_TOP + plotH}
                />
              </g>
              {style === 'area' ? (
                <g>
                  <path d={areaPath} className="chart-area" />
                  <path d={linePath} className="chart-line" />
                  <circle
                    cx={x(visible.length - 1)}
                    cy={geometry.y((visible.at(-1) ?? active).close.toNumber())}
                    r={4}
                    className="chart-end"
                    stroke={surface}
                    strokeWidth={2}
                  />
                </g>
              ) : (
                <g>
                  {visible.map((c, i) => {
                    const rising = c.close.gte(c.open);
                    const top = geometry.y(Math.max(c.open.toNumber(), c.close.toNumber()));
                    const bottom = geometry.y(Math.min(c.open.toNumber(), c.close.toNumber()));
                    const hollow = rising && bodyW >= 3;
                    return (
                      <g key={c.time} className={rising ? 'candle-up' : 'candle-down'}>
                        <line
                          x1={x(i)}
                          x2={x(i)}
                          y1={geometry.y(c.high.toNumber())}
                          y2={geometry.y(c.low.toNumber())}
                        />
                        <rect
                          x={x(i) - bodyW / 2 + (hollow ? 0.5 : 0)}
                          y={top + (hollow ? 0.5 : 0)}
                          width={Math.max(1, bodyW - (hollow ? 1 : 0))}
                          height={Math.max(1, bottom - top - (hollow ? 1 : 0))}
                          className={hollow ? 'candle-hollow' : undefined}
                        />
                      </g>
                    );
                  })}
                </g>
              )}
              {last && lastY !== null && !(hover?.y != null && Math.abs(hover.y - lastY) < 20) && (
                <g className="chart-last">
                  <line x1={PAD_LEFT} x2={PAD_LEFT + plotW} y1={lastY} y2={lastY} />
                  <rect x={PAD_LEFT + plotW + 2} y={lastY - 9} width={AXIS_W - 4} height={18} rx={3} />
                  <text x={PAD_LEFT + plotW + 8} y={lastY + 4}>
                    {fmtPrice(last, dp)}
                  </text>
                </g>
              )}
              {hover && (
                <g className="chart-crosshair">
                  <line x1={x(hover.index)} x2={x(hover.index)} y1={PAD_TOP} y2={PAD_TOP + plotH} />
                  {hover.y !== null && hover.y >= PAD_TOP && hover.y <= PAD_TOP + plotH && (
                    <>
                      <line x1={PAD_LEFT} x2={PAD_LEFT + plotW} y1={hover.y} y2={hover.y} />
                      <rect x={PAD_LEFT + plotW + 2} y={hover.y - 9} width={AXIS_W - 4} height={18} rx={3} />
                      <text x={PAD_LEFT + plotW + 8} y={hover.y + 4}>
                        {numberFormat.format(
                          geometry.max - ((hover.y - PAD_TOP) / plotH) * (geometry.max - geometry.min),
                        )}
                      </text>
                    </>
                  )}
                </g>
              )}
            </svg>
          </div>
        )}
      </div>
    </div>
  );
}
