import { describe, expect, it } from 'vitest';
import { must } from '../../utils/must';
import {
  MIN_SHARE,
  addPanel,
  closePanel,
  defaultState,
  panelCount,
  parseState,
  resize,
  tradingBoard,
  type Workspace,
} from './layout';

const widgets = (w: Workspace) => w.rows.flatMap((r) => r.columns.flatMap((c) => c.panels.map((p) => p.widget)));
const firstRow = (w: Workspace) => must(w.rows[0]);
const sizes = (w: Workspace) => firstRow(w).columns.map((c) => c.size);
const total = (xs: number[]) => xs.reduce((a, b) => a + b, 0);

describe('workspace layout', () => {
  it('starts with a trading board and a charts board', () => {
    const state = defaultState();
    expect(state.workspaces.map((w) => w.name)).toEqual(['Trading board', 'Charts']);
    expect(widgets(must(state.workspaces[0]))).toEqual([
      'watchlist',
      'ticket',
      'depth',
      'chart',
      'chart',
      'positions',
      'news',
      'funds',
      'status',
    ]);
  });

  it('removes empty columns and rows when panels close, and adds panels back', () => {
    let w = tradingBoard();
    const ticket = must(must(firstRow(w).columns[1]).panels[0]);
    w = closePanel(w, ticket.id);
    expect(firstRow(w).columns).toHaveLength(3);
    for (const p of must(w.rows[1]).columns.flatMap((c) => c.panels)) w = closePanel(w, p.id);
    expect(w.rows).toHaveLength(1);
    w = addPanel(w, 'ticket');
    expect(widgets(w).at(-1)).toBe('ticket');
    expect(panelCount(w)).toBe(5);
    const fresh = addPanel({ ...w, rows: [] }, 'chart');
    expect(must(must(must(fresh.rows[0]).columns[0]).panels[0]).chartStyle).toBe('candles');
  });

  it('resizes neighbours and respects the minimum share', () => {
    const w = tradingBoard();
    const rowId = firstRow(w).id;
    const before = sizes(w);
    const grown = sizes(resize(w, { kind: 'columns', rowId }, 0, 0.05));
    expect(grown[0]).toBeCloseTo(must(before[0]) + total(before) * 0.05);
    expect(must(grown[0]) + must(grown[1])).toBeCloseTo(must(before[0]) + must(before[1]));
    const squeezed = sizes(resize(w, { kind: 'columns', rowId }, 0, 5));
    expect(squeezed[1]).toBeCloseTo(total(before) * MIN_SHARE);
    expect(firstRow(resize(w, { kind: 'rows' }, 0, -0.1)).size).toBeCloseTo(52);
  });

  it('round-trips through storage and rejects bad data', () => {
    const state = defaultState();
    expect(parseState(JSON.stringify(state))).toEqual(state);
    expect(parseState('not json').workspaces).toHaveLength(2);
    expect(must(parseState(JSON.stringify({ version: 2 })).workspaces[0]).name).toBe('Trading board');
    const tampered = JSON.parse(JSON.stringify(state).replace('"watchlist"', '"<script>"')) as typeof state;
    expect(firstRow(must(parseState(JSON.stringify(tampered)).workspaces[0])).columns).toHaveLength(3);
  });
});
