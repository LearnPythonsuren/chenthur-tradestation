import { Fragment, useCallback, useEffect, useMemo, useRef, useState, type KeyboardEvent } from 'react';
import { useMe } from '../auth/AuthProvider';
import { DEMO_WATCHLISTS } from './market/demoFeed';
import { useMarket } from './market/MarketProvider';
import { Icon } from './Icon';
import { IndexStrip } from './IndexStrip';
import {
  addPanel,
  chartsBoard,
  closePanel,
  parseState,
  resize,
  setChartStyle,
  tradingBoard,
  type ChartStyle,
  type PanelNode,
  type SplitTarget,
  type WidgetKind,
  type Workspace,
  type WorkspaceState,
} from './layout';
import type { FrameProps } from './Panel';
import { Splitter } from './Splitter';
import type { Side } from './trading/demoBroker';
import { ChartWidget } from './widgets/ChartWidget';
import { DepthWidget } from './widgets/DepthWidget';
import { FundsWidget } from './widgets/FundsWidget';
import { NewsWidget } from './widgets/NewsWidget';
import { PositionsWidget } from './widgets/PositionsWidget';
import { StatusWidget } from './widgets/StatusWidget';
import { TicketWidget } from './widgets/TicketWidget';
import { WatchlistWidget } from './widgets/WatchlistWidget';
import { WorkspaceContext, type TicketIntent, type WorkspaceContextValue } from './WorkspaceContext';
import './workspace.css';

const ADDABLE: { widget: WidgetKind; chartStyle?: ChartStyle; label: string }[] = [
  { widget: 'watchlist', label: 'Watchlist' },
  { widget: 'ticket', label: 'Order ticket' },
  { widget: 'depth', label: 'Market depth' },
  { widget: 'chart', chartStyle: 'candles', label: 'Chart (candles)' },
  { widget: 'chart', chartStyle: 'area', label: 'Chart (area)' },
  { widget: 'positions', label: 'Positions & orders' },
  { widget: 'funds', label: 'Funds & margin' },
  { widget: 'news', label: 'News' },
  { widget: 'status', label: 'Account & connections' },
];

/** Spec §8.2 panels that arrive with later phases; listed so the roadmap is visible, not clickable. */
const PLANNED = ['Market breadth', 'Top gainers and losers', 'Sector heatmap', 'Option chain'];

function useWorkspaceState(userId: string) {
  const key = `ts.workspaces.v1:${userId}`;
  const [state, setState] = useState<WorkspaceState>(() => parseState(localStorage.getItem(key)));
  useEffect(() => {
    localStorage.setItem(key, JSON.stringify(state));
  }, [key, state]);
  return [state, setState] as const;
}

function share(items: { size: number }[], index: number): number {
  const total = items.reduce((sum, i) => sum + i.size, 0);
  return total > 0 ? ((items[index]?.size ?? 0) / total) * 100 : 0;
}

export function WorkspacePage() {
  const me = useMe();
  const market = useMarket();
  const [state, setState] = useWorkspaceState(`${me.tenantId}:${me.userId}`);
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [intent, setIntent] = useState<TicketIntent | null>(null);
  const [defaultLots, setDefaultLots] = useState(1);
  const [tradingLocked, setTradingLocked] = useState(false);
  const [layoutLocked, setLayoutLocked] = useState(false);
  const [maximized, setMaximized] = useState<string | null>(null);
  const [renaming, setRenaming] = useState<string | null>(null);
  const [menuOpen, setMenuOpen] = useState(false);
  const menuRef = useRef<HTMLDivElement>(null);

  const active = state.workspaces.find((w) => w.id === state.activeId) ?? state.workspaces[0];
  // In demo mode the first watchlist entry is selected until the user picks another.
  const effectiveSelected =
    selectedId ?? (market.mode === 'demo' ? (DEMO_WATCHLISTS[0]?.instrumentIds[0] ?? null) : null);

  const updateActive = useCallback(
    (fn: (w: Workspace) => Workspace) =>
      setState((s) => ({ ...s, workspaces: s.workspaces.map((w) => (w.id === s.activeId ? fn(w) : w)) })),
    [setState],
  );

  useEffect(() => {
    if (!menuOpen) return;
    const close = (e: MouseEvent | globalThis.KeyboardEvent) => {
      if (e instanceof globalThis.KeyboardEvent ? e.key === 'Escape' : !menuRef.current?.contains(e.target as Node)) {
        setMenuOpen(false);
      }
    };
    document.addEventListener('mousedown', close);
    document.addEventListener('keydown', close);
    return () => {
      document.removeEventListener('mousedown', close);
      document.removeEventListener('keydown', close);
    };
  }, [menuOpen]);

  const context = useMemo<WorkspaceContextValue>(
    () => ({
      selectedId: effectiveSelected,
      select: setSelectedId,
      intent,
      prepareOrder: (instrumentId: string, side: Side) => {
        setSelectedId(instrumentId);
        setIntent((prev) => ({ instrumentId, side, nonce: (prev?.nonce ?? 0) + 1 }));
      },
      defaultLots,
      setDefaultLots,
      tradingLocked,
      layoutLocked,
      timeZone: me.timezone,
    }),
    [effectiveSelected, intent, defaultLots, tradingLocked, layoutLocked, me.timezone],
  );

  if (!active) return null;

  const frame = (p: PanelNode): FrameProps => ({
    size: p.size,
    maximized: maximized === p.id,
    onToggleMaximize: () => setMaximized((m) => (m === p.id ? null : p.id)),
    ...(layoutLocked
      ? {}
      : {
          onClose: () => {
            if (maximized === p.id) setMaximized(null);
            updateActive((w) => closePanel(w, p.id));
          },
        }),
  });

  const renderPanel = (p: PanelNode) => {
    const f = frame(p);
    switch (p.widget) {
      case 'watchlist':
        return <WatchlistWidget key={p.id} frame={f} />;
      case 'ticket':
        return <TicketWidget key={p.id} frame={f} />;
      case 'depth':
        return <DepthWidget key={p.id} frame={f} />;
      case 'chart':
        return (
          <ChartWidget
            key={p.id}
            frame={f}
            style={p.chartStyle ?? 'candles'}
            onStyle={(s) => updateActive((w) => setChartStyle(w, p.id, s))}
          />
        );
      case 'positions':
        return <PositionsWidget key={p.id} frame={f} />;
      case 'funds':
        return <FundsWidget key={p.id} frame={f} />;
      case 'news':
        return <NewsWidget key={p.id} frame={f} />;
      case 'status':
        return <StatusWidget key={p.id} frame={f} />;
    }
  };

  const split = (
    target: SplitTarget,
    index: number,
    orientation: 'vertical' | 'horizontal',
    label: string,
    value: number,
  ) =>
    layoutLocked ? null : (
      <Splitter
        orientation={orientation}
        label={label}
        value={value}
        onResize={(fraction) => updateActive((w) => resize(w, target, index, fraction))}
      />
    );

  const maximizedPanel = maximized
    ? active.rows.flatMap((r) => r.columns.flatMap((c) => c.panels)).find((p) => p.id === maximized)
    : undefined;

  const addWorkspace = () => {
    const created = tradingBoard(`Workspace ${state.workspaces.length + 1}`);
    setState((s) => ({ ...s, activeId: created.id, workspaces: [...s.workspaces, created] }));
    setMaximized(null);
  };

  const removeWorkspace = (id: string) => {
    const target = state.workspaces.find((w) => w.id === id);
    if (!target || state.workspaces.length < 2) return;
    if (!window.confirm(`Close the workspace "${target.name}"? Its layout is deleted.`)) return;
    setState((s) => {
      const workspaces = s.workspaces.filter((w) => w.id !== id);
      return { ...s, workspaces, activeId: s.activeId === id ? (workspaces[0]?.id ?? s.activeId) : s.activeId };
    });
  };

  const rename = (id: string, name: string) => {
    const trimmed = name.trim().slice(0, 40);
    if (trimmed)
      setState((s) => ({ ...s, workspaces: s.workspaces.map((w) => (w.id === id ? { ...w, name: trimmed } : w)) }));
    setRenaming(null);
  };

  const resetActive = () => {
    if (!window.confirm(`Reset "${active.name}" to its default layout?`)) return;
    const fresh = active.name === 'Charts' ? chartsBoard() : tradingBoard();
    updateActive((w) => ({ ...fresh, id: w.id, name: w.name }));
    setMaximized(null);
  };

  const onTabKey = (e: KeyboardEvent<HTMLButtonElement>, index: number) => {
    if (e.key !== 'ArrowRight' && e.key !== 'ArrowLeft') return;
    const next =
      state.workspaces[(index + (e.key === 'ArrowRight' ? 1 : -1) + state.workspaces.length) % state.workspaces.length];
    if (next) {
      setState((s) => ({ ...s, activeId: next.id }));
      document.getElementById(`ws-tab-${next.id}`)?.focus();
    }
  };

  return (
    <WorkspaceContext.Provider value={context}>
      <div className="workspace">
        <div className="ws-bar">
          <div className="ws-tabs" role="tablist" aria-label="Workspaces">
            {state.workspaces.map((w, i) => (
              <div key={w.id} className={`ws-tab${w.id === active.id ? ' active' : ''}`}>
                {renaming === w.id ? (
                  <input
                    className="ws-rename"
                    aria-label="Workspace name"
                    defaultValue={w.name}
                    maxLength={40}
                    autoFocus
                    onBlur={(e) => rename(w.id, e.target.value)}
                    onKeyDown={(e) => {
                      if (e.key === 'Enter') rename(w.id, e.currentTarget.value);
                      if (e.key === 'Escape') setRenaming(null);
                    }}
                  />
                ) : (
                  <button
                    id={`ws-tab-${w.id}`}
                    type="button"
                    role="tab"
                    aria-selected={w.id === active.id}
                    aria-controls="ws-grid"
                    tabIndex={w.id === active.id ? 0 : -1}
                    onClick={() => {
                      setState((s) => ({ ...s, activeId: w.id }));
                      setMaximized(null);
                    }}
                    onDoubleClick={() => setRenaming(w.id)}
                    onKeyDown={(e) => onTabKey(e, i)}
                    title="Double-click to rename"
                  >
                    {w.name}
                  </button>
                )}
                {state.workspaces.length > 1 && w.id === active.id && renaming !== w.id && (
                  <button
                    type="button"
                    className="icon-btn"
                    onClick={() => removeWorkspace(w.id)}
                    aria-label={`Close workspace ${w.name}`}
                  >
                    <Icon name="close" size={12} />
                  </button>
                )}
              </div>
            ))}
            <button type="button" className="icon-btn ws-add" onClick={addWorkspace} aria-label="New workspace">
              <Icon name="plus" size={14} />
            </button>
          </div>
          <div className="ws-tools">
            <button
              type="button"
              className="ws-tool"
              aria-pressed={layoutLocked}
              onClick={() => setLayoutLocked((l) => !l)}
              title="Stops panels from being closed or resized"
            >
              <Icon name={layoutLocked ? 'lock' : 'layout'} size={14} />{' '}
              {layoutLocked ? 'Layout locked' : 'Lock layout'}
            </button>
            <button
              type="button"
              className={`ws-tool${tradingLocked ? ' is-on' : ''}`}
              aria-pressed={tradingLocked}
              onClick={() => setTradingLocked((l) => !l)}
              title="Blocks order entry from this workspace"
            >
              <Icon name={tradingLocked ? 'lock' : 'unlock'} size={14} />{' '}
              {tradingLocked ? 'Trading locked' : 'Lock trading'}
            </button>
            <button type="button" className="ws-tool" onClick={resetActive} disabled={layoutLocked}>
              <Icon name="reset" size={14} /> Reset layout
            </button>
            <div className="menu" ref={menuRef}>
              <button
                type="button"
                className="ws-tool"
                aria-haspopup="menu"
                aria-expanded={menuOpen}
                disabled={layoutLocked}
                onClick={() => setMenuOpen((o) => !o)}
              >
                <Icon name="plus" size={14} /> Add widget
              </button>
              {menuOpen && (
                <div className="menu-panel" role="menu" aria-label="Add widget">
                  {ADDABLE.map((a) => (
                    <button
                      key={a.label}
                      role="menuitem"
                      type="button"
                      className="menu-item"
                      onClick={() => {
                        updateActive((w) => addPanel(w, a.widget, a.chartStyle));
                        setMenuOpen(false);
                      }}
                    >
                      {a.label}
                    </button>
                  ))}
                  <div className="menu-sep" role="separator" />
                  {PLANNED.map((label) => (
                    <button
                      key={label}
                      role="menuitem"
                      type="button"
                      className="menu-item"
                      disabled
                      aria-disabled="true"
                    >
                      {label} <span className="muted">· Phase 4</span>
                    </button>
                  ))}
                </div>
              )}
            </div>
          </div>
        </div>
        <IndexStrip />
        <div className="ws-grid" id="ws-grid" role="tabpanel" aria-label={active.name}>
          {maximizedPanel ? (
            <div className="ws-row" style={{ flexGrow: 1 }}>
              <div className="ws-col" style={{ flexGrow: 1 }}>
                {renderPanel({ ...maximizedPanel, size: 1 })}
              </div>
            </div>
          ) : active.rows.length === 0 ? (
            <div className="wempty ws-empty">
              <strong>This workspace is empty.</strong>
              <p>Use “Add widget” to place panels, or reset the layout.</p>
            </div>
          ) : (
            active.rows.map((r, ri) => (
              <Fragment key={r.id}>
                {ri > 0 && split({ kind: 'rows' }, ri - 1, 'horizontal', 'Resize rows', share(active.rows, ri - 1))}
                <div className="ws-row" style={{ flexGrow: r.size }}>
                  {r.columns.map((c, ci) => (
                    <Fragment key={c.id}>
                      {ci > 0 &&
                        split(
                          { kind: 'columns', rowId: r.id },
                          ci - 1,
                          'vertical',
                          'Resize columns',
                          share(r.columns, ci - 1),
                        )}
                      <div className="ws-col" style={{ flexGrow: c.size }}>
                        {c.panels.map((p, pi) => (
                          <Fragment key={p.id}>
                            {pi > 0 &&
                              split(
                                { kind: 'panels', columnId: c.id },
                                pi - 1,
                                'horizontal',
                                'Resize panels',
                                share(c.panels, pi - 1),
                              )}
                            {renderPanel(p)}
                          </Fragment>
                        ))}
                      </div>
                    </Fragment>
                  ))}
                </div>
              </Fragment>
            ))
          )}
        </div>
      </div>
    </WorkspaceContext.Provider>
  );
}
