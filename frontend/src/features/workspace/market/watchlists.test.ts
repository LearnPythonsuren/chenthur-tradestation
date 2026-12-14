import { describe, expect, it } from 'vitest';
import { addInstrument, loadWatchlists, MAX_PER_LIST, saveWatchlists, watchlistKey } from './watchlists';

const uuid = (n: number) => `00000000-0000-4000-8000-${n.toString().padStart(12, '0')}`;

function memory(initial: Record<string, string> = {}) {
  const data = new Map(Object.entries(initial));
  return {
    getItem: (k: string) => data.get(k) ?? null,
    setItem: (k: string, v: string) => void data.set(k, v),
  };
}

describe('live watchlists', () => {
  it('keeps lists per workspace and user', () => {
    expect(watchlistKey('t1', 'u1')).not.toBe(watchlistKey('t2', 'u1'));
  });

  it('starts with one empty list', () => {
    expect(loadWatchlists('k', memory())).toEqual([{ id: 'main', name: 'Main', instrumentIds: [] }]);
  });

  it('round-trips and drops malformed entries from storage', () => {
    const store = memory();
    saveWatchlists('k', [{ id: 'a', name: 'Banks', instrumentIds: [uuid(1), uuid(2)] }], store);
    expect(loadWatchlists('k', store)).toEqual([{ id: 'a', name: 'Banks', instrumentIds: [uuid(1), uuid(2)] }]);

    const tampered = memory({
      k: JSON.stringify([
        { id: 'a', name: '  ', instrumentIds: [uuid(1), uuid(1), 'not-a-uuid', 42, '<script>'] },
        { id: 7, name: 'bad' },
        'junk',
      ]),
    });
    expect(loadWatchlists('k', tampered)).toEqual([{ id: 'a', name: 'Watchlist', instrumentIds: [uuid(1)] }]);
    expect(loadWatchlists('k', memory({ k: '{not json' }))).toHaveLength(1);
  });

  it('refuses duplicates and oversized lists with a reason', () => {
    const list = { id: 'a', name: 'A', instrumentIds: [uuid(1)] };
    expect(addInstrument(list, uuid(1), 'RELIANCE')).toEqual({
      ok: false,
      reason: 'RELIANCE is already in this list.',
    });
    const full = { ...list, instrumentIds: Array.from({ length: MAX_PER_LIST }, (_, n) => uuid(n)) };
    expect(addInstrument(full, uuid(999), 'X').ok).toBe(false);
    const added = addInstrument(list, uuid(2), 'TCS');
    expect(added.ok && added.list.instrumentIds).toEqual([uuid(1), uuid(2)]);
  });
});
