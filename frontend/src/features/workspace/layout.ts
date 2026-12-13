import { must } from '../../utils/must';

/**
 * Workspace layout: rows of columns of stacked panels, each with a relative size. Closing a panel
 * lets its neighbours take the space; splitters move size between neighbours. Saved per user in
 * this browser (server-side layouts arrive with chart layouts in Phase 4).
 */

export type WidgetKind = 'watchlist' | 'ticket' | 'depth' | 'chart' | 'positions' | 'funds' | 'news' | 'status';
export type ChartStyle = 'candles' | 'area';

export interface PanelNode {
  id: string;
  widget: WidgetKind;
  size: number;
  chartStyle?: ChartStyle;
}

export interface ColumnNode {
  id: string;
  size: number;
  panels: PanelNode[];
}

export interface RowNode {
  id: string;
  size: number;
  columns: ColumnNode[];
}

export interface Workspace {
  id: string;
  name: string;
  rows: RowNode[];
}

export interface WorkspaceState {
  version: 1;
  activeId: string;
  workspaces: Workspace[];
}

export const WIDGET_KINDS: readonly WidgetKind[] = [
  'watchlist',
  'ticket',
  'depth',
  'chart',
  'positions',
  'funds',
  'news',
  'status',
];

let counter = 0;
export function newId(prefix: string): string {
  counter++;
  return `${prefix}-${Date.now().toString(36)}-${counter.toString(36)}`;
}

const panel = (widget: WidgetKind, size = 1, chartStyle?: ChartStyle): PanelNode => ({
  id: newId('p'),
  widget,
  size,
  ...(chartStyle ? { chartStyle } : {}),
});
const column = (size: number, ...panels: PanelNode[]): ColumnNode => ({ id: newId('c'), size, panels });
const row = (size: number, ...columns: ColumnNode[]): RowNode => ({ id: newId('r'), size, columns });

export function tradingBoard(name = 'Trading board'): Workspace {
  return {
    id: newId('w'),
    name,
    rows: [
      row(
        62,
        column(30, panel('watchlist')),
        column(17, panel('ticket')),
        column(16, panel('depth')),
        column(37, panel('chart', 1, 'candles'), panel('chart', 1, 'area')),
      ),
      row(
        38,
        column(46, panel('positions')),
        column(18, panel('news')),
        column(18, panel('funds')),
        column(18, panel('status')),
      ),
    ],
  };
}

export function chartsBoard(name = 'Charts'): Workspace {
  return {
    id: newId('w'),
    name,
    rows: [
      row(
        100,
        column(24, panel('watchlist')),
        column(38, panel('chart', 1, 'candles'), panel('chart', 1, 'area')),
        column(38, panel('chart', 1, 'area'), panel('chart', 1, 'candles')),
      ),
    ],
  };
}

export function defaultState(): WorkspaceState {
  const first = tradingBoard();
  return { version: 1, activeId: first.id, workspaces: [first, chartsBoard()] };
}

/** Removes a panel; empty columns and rows disappear so neighbours take the space. */
export function closePanel(workspace: Workspace, panelId: string): Workspace {
  const rows = workspace.rows
    .map((r) => ({
      ...r,
      columns: r.columns
        .map((c) => ({ ...c, panels: c.panels.filter((p) => p.id !== panelId) }))
        .filter((c) => c.panels.length > 0),
    }))
    .filter((r) => r.columns.length > 0);
  return { ...workspace, rows };
}

/** Adds a panel as a new column at the end of the last row (or a new row when the workspace is empty). */
export function addPanel(workspace: Workspace, widget: WidgetKind, chartStyle?: ChartStyle): Workspace {
  const added = panel(widget, 1, widget === 'chart' ? (chartStyle ?? 'candles') : undefined);
  if (workspace.rows.length === 0) return { ...workspace, rows: [row(100, column(100, added))] };
  const rows = [...workspace.rows];
  const last = rows.pop();
  if (!last) return workspace;
  const average = last.columns.reduce((sum, c) => sum + c.size, 0) / Math.max(1, last.columns.length);
  rows.push({ ...last, columns: [...last.columns, column(average, added)] });
  return { ...workspace, rows };
}

export function setChartStyle(workspace: Workspace, panelId: string, chartStyle: ChartStyle): Workspace {
  return mapPanels(workspace, (p) => (p.id === panelId ? { ...p, chartStyle } : p));
}

function mapPanels(workspace: Workspace, fn: (p: PanelNode) => PanelNode): Workspace {
  return {
    ...workspace,
    rows: workspace.rows.map((r) => ({ ...r, columns: r.columns.map((c) => ({ ...c, panels: c.panels.map(fn) })) })),
  };
}

export type SplitTarget = { kind: 'rows' } | { kind: 'columns'; rowId: string } | { kind: 'panels'; columnId: string };

/** Smallest share an item can be resized to, as a fraction of its siblings' total. */
export const MIN_SHARE = 0.08;

/**
 * Moves `fraction` of the siblings' total size from item index+1 to item index (negative moves
 * it the other way), keeping both above MIN_SHARE.
 */
export function resize(workspace: Workspace, target: SplitTarget, index: number, fraction: number): Workspace {
  const shift = <T extends { size: number }>(items: T[]): T[] => {
    const a = items[index];
    const b = items[index + 1];
    if (!a || !b) return items;
    const total = items.reduce((sum, i) => sum + i.size, 0);
    const pair = a.size + b.size;
    const min = total * MIN_SHARE;
    const first = Math.min(pair - min, Math.max(min, a.size + fraction * total));
    const next = [...items];
    next[index] = { ...a, size: first };
    next[index + 1] = { ...b, size: pair - first };
    return next;
  };
  if (target.kind === 'rows') return { ...workspace, rows: shift(workspace.rows) };
  return {
    ...workspace,
    rows: workspace.rows.map((r) =>
      target.kind === 'columns'
        ? r.id === target.rowId
          ? { ...r, columns: shift(r.columns) }
          : r
        : { ...r, columns: r.columns.map((c) => (c.id === target.columnId ? { ...c, panels: shift(c.panels) } : c)) },
    ),
  };
}

export function panelCount(workspace: Workspace): number {
  return workspace.rows.reduce((n, r) => n + r.columns.reduce((m, c) => m + c.panels.length, 0), 0);
}

const isNum = (v: unknown): v is number => typeof v === 'number' && Number.isFinite(v) && v > 0;
const isStr = (v: unknown): v is string => typeof v === 'string' && v.length > 0 && v.length <= 100;

/** Validates stored JSON; anything unexpected falls back to the default layout. */
export function parseState(raw: string | null): WorkspaceState {
  if (!raw) return defaultState();
  try {
    const data = JSON.parse(raw) as Partial<WorkspaceState>;
    if (data.version !== 1 || !Array.isArray(data.workspaces) || data.workspaces.length === 0) return defaultState();
    const workspaces: Workspace[] = [];
    for (const w of data.workspaces) {
      if (!isStr(w?.id) || !isStr(w?.name) || !Array.isArray(w.rows)) return defaultState();
      const rows: RowNode[] = [];
      for (const r of w.rows) {
        if (!isStr(r?.id) || !isNum(r.size) || !Array.isArray(r.columns)) return defaultState();
        const columns: ColumnNode[] = [];
        for (const c of r.columns) {
          if (!isStr(c?.id) || !isNum(c.size) || !Array.isArray(c.panels)) return defaultState();
          const panels = c.panels
            .filter((p) => isStr(p?.id) && isNum(p.size) && WIDGET_KINDS.includes(p.widget))
            .map((p) => ({
              id: p.id,
              widget: p.widget,
              size: p.size,
              ...(p.widget === 'chart'
                ? { chartStyle: p.chartStyle === 'area' ? ('area' as const) : ('candles' as const) }
                : {}),
            }));
          if (panels.length) columns.push({ id: c.id, size: c.size, panels });
        }
        if (columns.length) rows.push({ id: r.id, size: r.size, columns });
      }
      workspaces.push({ id: w.id, name: w.name, rows });
    }
    const activeId = workspaces.find((w) => w.id === data.activeId)?.id ?? must(workspaces[0]).id;
    return { version: 1, activeId, workspaces };
  } catch {
    return defaultState();
  }
}
