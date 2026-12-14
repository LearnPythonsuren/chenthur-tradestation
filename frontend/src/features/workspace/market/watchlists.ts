/**
 * Live watchlists, kept per user and workspace in this browser. They hold instrument ids only; names, prices and
 * entitlements always come from the server, so a stale list can never show data the tenant may not see.
 */
export interface Watchlist {
  id: string;
  name: string;
  instrumentIds: string[];
}

export const MAX_LISTS = 10;
export const MAX_PER_LIST = 50;
const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function watchlistKey(tenantId: string, userId: string): string {
  return `ts.watchlists.v1:${tenantId}:${userId}`;
}

export function defaultWatchlists(): Watchlist[] {
  return [{ id: 'main', name: 'Main', instrumentIds: [] }];
}

/** Reads saved lists, dropping anything malformed rather than trusting what is in storage. */
export function loadWatchlists(key: string, storage: Pick<Storage, 'getItem'> = localStorage): Watchlist[] {
  try {
    const raw = storage.getItem(key);
    const parsed: unknown = raw ? JSON.parse(raw) : null;
    if (!Array.isArray(parsed)) return defaultWatchlists();
    const lists = parsed
      .filter(
        (w): w is Watchlist =>
          typeof w === 'object' &&
          w !== null &&
          typeof (w as Watchlist).id === 'string' &&
          typeof (w as Watchlist).name === 'string' &&
          Array.isArray((w as Watchlist).instrumentIds),
      )
      .slice(0, MAX_LISTS)
      .map((w) => ({
        id: w.id.slice(0, 40),
        name: w.name.trim().slice(0, 40) || 'Watchlist',
        instrumentIds: [
          ...new Set(w.instrumentIds.filter((id): id is string => typeof id === 'string' && UUID.test(id))),
        ].slice(0, MAX_PER_LIST),
      }));
    return lists.length > 0 ? lists : defaultWatchlists();
  } catch {
    return defaultWatchlists();
  }
}

export function saveWatchlists(
  key: string,
  lists: readonly Watchlist[],
  storage: Pick<Storage, 'setItem'> = localStorage,
) {
  try {
    storage.setItem(key, JSON.stringify(lists));
  } catch {
    // Storage full or blocked: the lists still work for this visit.
  }
}

export type AddResult = { ok: true; list: Watchlist } | { ok: false; reason: string };

export function addInstrument(list: Watchlist, instrumentId: string, label: string): AddResult {
  if (list.instrumentIds.includes(instrumentId)) return { ok: false, reason: `${label} is already in this list.` };
  if (list.instrumentIds.length >= MAX_PER_LIST) {
    return { ok: false, reason: `A watchlist holds at most ${MAX_PER_LIST} instruments.` };
  }
  return { ok: true, list: { ...list, instrumentIds: [...list.instrumentIds, instrumentId] } };
}
