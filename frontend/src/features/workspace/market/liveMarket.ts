import type { HubConnection, IRetryPolicy, RetryContext } from '@microsoft/signalr';
import { freshAccessToken } from '../../../services/http';
import type {
  FeedStatusDto,
  InstrumentDto,
  MarketQuoteDto,
  PingResultDto,
  SubscribeResultDto,
  SubscriptionRejectionDto,
} from '../../../types/api';
import { Dec } from '../../../utils/decimal';

/**
 * Live quotes from the realtime hub (spec §7.8). The browser asks for instruments explicitly; the server checks
 * each against the tenant's licence and its own data connections, and pushes only those. Subscriptions do not
 * survive a reconnect, so the store re-sends everything it is watching whenever the hub comes back.
 */

export const HUB_PATH = '/hubs/market';
/** The hub refuses more per call. */
export const MAX_PER_CALL = 50;

/** The part of SignalR's HubConnection this store uses; tests substitute a fake. */
export interface HubTransport {
  start(): Promise<void>;
  stop(): Promise<void>;
  invoke<T>(method: string, ...args: unknown[]): Promise<T>;
  on(method: string, handler: (...args: never[]) => void): void;
  onreconnecting(callback: (error?: Error) => void): void;
  onreconnected(callback: (connectionId?: string) => void): void;
  onclose(callback: (error?: Error) => void): void;
}

export type HubState = 'idle' | 'connecting' | 'connected' | 'reconnecting' | 'disconnected';

export interface LiveQuote {
  instrumentId: string;
  connectionId: string;
  providerCode: string;
  last: Dec | null;
  lastQuantity: Dec | null;
  bid: Dec | null;
  bidQuantity: Dec | null;
  ask: Dec | null;
  askQuantity: Dec | null;
  open: Dec | null;
  high: Dec | null;
  low: Dec | null;
  close: Dec | null;
  previousClose: Dec | null;
  /** From the provider, or last minus previous close when the provider sends both of those instead. */
  change: Dec | null;
  changePct: Dec | null;
  volume: Dec | null;
  openInterest: Dec | null;
  /** Exchange time (UTC ms) as the provider reported it; null when it sent none. Never the receive time. */
  exchangeTime: number | null;
  /** When the platform received the message (UTC ms). */
  receivedAt: number;
  publishedAt: number;
  sequence: number | null;
  quality: readonly string[];
}

export interface FeedStatus {
  connectionId: string;
  providerCode: string;
  state: string;
  lastEventAt: number | null;
  subscriptions: number;
  pendingSubscriptions: number;
  staleInstruments: number;
  sequenceGaps: number;
  notice: string | null;
  at: number;
}

export interface LiveMarket {
  readonly kind: 'live';
  /** Opens the hub connection and keeps it open until stop(). Safe to call more than once. */
  start(): void;
  stop(): Promise<void>;
  /** Asks for quotes for these instruments until the returned function is called. Reference-counted. */
  watch(instrumentIds: readonly string[]): () => void;
  /** Instrument details the screen already has, so other panels can label quotes without another request. */
  remember(instruments: readonly InstrumentDto[]): void;
  instrument(id: string): InstrumentDto | undefined;
  quote(id: string): LiveQuote | undefined;
  rejection(id: string): SubscriptionRejectionDto | undefined;
  /** True once the server has accepted the instrument on the current hub connection. */
  isSubscribed(id: string): boolean;
  watched(): readonly string[];
  feeds(): readonly FeedStatus[];
  state(): HubState;
  /** The latest hub-level failure, already safe to show. */
  error(): string | null;
  limit(): number | null;
  /** Round trip of the last heartbeat, ms. */
  roundTripMs(): number | null;
  /** Clears refusals and asks again, e.g. after a data connection reconnects. */
  retryRejected(): void;
  subscribe(listener: () => void): () => void;
  version(): number;
}

/** Parses a wire decimal; digits past the eighth decimal place (only ever in derived ratios) are dropped. */
const num = (text: string | null | undefined): Dec | null => {
  if (text == null) return null;
  return Dec.tryParse(text) ?? Dec.tryParse(text.replace(/^([+-]?\d+\.\d{8})\d+$/, '$1'));
};
const time = (iso: string | null | undefined): number | null => {
  if (!iso) return null;
  const ms = Date.parse(iso);
  return Number.isNaN(ms) ? null : ms;
};

export function toLiveQuote(dto: MarketQuoteDto): LiveQuote {
  const last = num(dto.last);
  const previousClose = num(dto.previousClose);
  let change = num(dto.change);
  let changePct = num(dto.changePercent);
  // Derived only from two provider figures; never from a guessed reference price.
  if (change === null && last && previousClose && !previousClose.isZero()) {
    change = last.minus(previousClose);
    changePct = change.times(Dec.fromInt(100)).div(previousClose);
  }
  return {
    instrumentId: dto.instrumentId,
    connectionId: dto.providerConnectionId,
    providerCode: dto.providerCode,
    last,
    lastQuantity: num(dto.lastQuantity),
    bid: num(dto.bid),
    bidQuantity: num(dto.bidQuantity),
    ask: num(dto.ask),
    askQuantity: num(dto.askQuantity),
    open: num(dto.open),
    high: num(dto.high),
    low: num(dto.low),
    close: num(dto.close),
    previousClose,
    change,
    changePct,
    volume: num(dto.volume),
    openInterest: num(dto.openInterest),
    exchangeTime: time(dto.exchangeTimestampUtc),
    receivedAt: time(dto.receivedAtUtc) ?? 0,
    publishedAt: time(dto.publishedAtUtc) ?? 0,
    sequence: dto.sequenceNumber,
    quality: dto.quality,
  };
}

function toFeedStatus(dto: FeedStatusDto): FeedStatus {
  return {
    connectionId: dto.providerConnectionId,
    providerCode: dto.providerCode,
    state: dto.state,
    lastEventAt: time(dto.lastEventAtUtc),
    subscriptions: dto.subscriptions,
    pendingSubscriptions: dto.pendingSubscriptions,
    staleInstruments: dto.staleInstruments,
    sequenceGaps: dto.sequenceGaps,
    notice: dto.notice,
    at: time(dto.atUtc) ?? Date.now(),
  };
}

/** Exponential backoff with full jitter, capped at 30 s; never gives up while the workspace is open. */
export function retryDelay(attempt: number, random: () => number = Math.random): number {
  const ceiling = Math.min(30_000, 1_000 * 2 ** Math.min(attempt, 5));
  return Math.round(ceiling / 2 + random() * (ceiling / 2));
}

const retryPolicy: IRetryPolicy = {
  nextRetryDelayInMilliseconds: (context: RetryContext) => retryDelay(context.previousRetryCount),
};

/**
 * SignalR's HubConnection, loaded on first start so the library is only downloaded once a live data connection
 * exists. Handlers registered before then are attached when the connection is built.
 */
class SignalRTransport implements HubTransport {
  private connection: HubConnection | null = null;
  private readonly setup: ((c: HubConnection) => void)[] = [];
  private stopped = false;

  async start(): Promise<void> {
    const { HubConnectionBuilder, LogLevel } = await import('@microsoft/signalr');
    if (this.stopped) return;
    const connection = new HubConnectionBuilder()
      // Absolute, on the page's own origin: nginx (or Vite in development) proxies /hubs to the realtime service.
      .withUrl(new URL(HUB_PATH, window.location.href).toString(), { accessTokenFactory: freshAccessToken })
      .withAutomaticReconnect(retryPolicy)
      .configureLogging(LogLevel.Warning)
      .build();
    this.setup.forEach((apply) => apply(connection));
    this.connection = connection;
    await connection.start();
  }

  async stop(): Promise<void> {
    this.stopped = true;
    await this.connection?.stop();
  }

  invoke<T>(method: string, ...args: unknown[]): Promise<T> {
    return this.connection
      ? this.connection.invoke<T>(method, ...args)
      : Promise.reject(new Error('The live-quote connection is not open.'));
  }

  on(method: string, handler: (...args: never[]) => void): void {
    this.setup.push((c) => c.on(method, handler));
  }

  onreconnecting(callback: (error?: Error) => void): void {
    this.setup.push((c) => c.onreconnecting(callback));
  }

  onreconnected(callback: (connectionId?: string) => void): void {
    this.setup.push((c) => c.onreconnected(callback));
  }

  onclose(callback: (error?: Error) => void): void {
    this.setup.push((c) => c.onclose(callback));
  }
}

export function createHubTransport(): HubTransport {
  return new SignalRTransport();
}

let defaultTransport: () => HubTransport = createHubTransport;

/** Replaces the SignalR connection for every new store (tests use a fake hub); null restores it. */
export function setHubTransportFactory(factory: (() => HubTransport) | null): void {
  defaultTransport = factory ?? createHubTransport;
}

function messageOf(error: unknown): string {
  const text = error instanceof Error ? error.message : '';
  // SignalR prefixes server HubException text; anything else is a transport failure we describe ourselves.
  const hub = /HubException: (.+)$/.exec(text);
  if (hub?.[1]) return hub[1];
  return 'The live-quote service is unreachable. Retrying.';
}

interface Options {
  createTransport?: () => HubTransport;
  heartbeatMs?: number;
  setTimer?: (fn: () => void, ms: number) => unknown;
  clearTimer?: (handle: unknown) => void;
}

export function createLiveMarket(options: Options = {}): LiveMarket {
  const createTransport = options.createTransport ?? (() => defaultTransport());
  const heartbeatMs = options.heartbeatMs ?? 30_000;
  const setTimer = options.setTimer ?? ((fn, ms) => setTimeout(fn, ms));
  const clearTimer = options.clearTimer ?? ((h) => clearTimeout(h as ReturnType<typeof setTimeout>));

  const wanted = new Map<string, number>();
  const subscribed = new Set<string>();
  const quotes = new Map<string, LiveQuote>();
  const rejections = new Map<string, SubscriptionRejectionDto>();
  const feeds = new Map<string, FeedStatus>();
  const instruments = new Map<string, InstrumentDto>();
  const listeners = new Set<() => void>();

  let transport: HubTransport | null = null;
  let generation = 0;
  let hubState: HubState = 'idle';
  let lastError: string | null = null;
  let subscriptionLimit: number | null = null;
  let rtt: number | null = null;
  let ver = 0;
  let notifyQueued = false;
  let syncing: Promise<void> | null = null;
  let dirty = false;
  let restartTimer: unknown = null;
  let heartbeatTimer: unknown = null;
  let startAttempts = 0;

  const notify = () => {
    ver += 1;
    if (notifyQueued) return;
    notifyQueued = true;
    // Quotes arrive in bursts (the server flushes every ~200 ms); one render per burst is enough.
    queueMicrotask(() => {
      notifyQueued = false;
      listeners.forEach((l) => l());
    });
  };

  const applyQuote = (dto: MarketQuoteDto) => {
    if (!wanted.has(dto.instrumentId)) return;
    const next = toLiveQuote(dto);
    const current = quotes.get(dto.instrumentId);
    // A snapshot can arrive after a newer live quote; keep the newer one.
    if (current && current.connectionId === next.connectionId && current.receivedAt > next.receivedAt) return;
    quotes.set(dto.instrumentId, next);
    notify();
  };

  const applyFeed = (dto: FeedStatusDto) => {
    const next = toFeedStatus(dto);
    const previous = feeds.get(next.connectionId);
    feeds.set(next.connectionId, next);
    // A connection that has just come up may now serve instruments it refused before.
    if (next.state === 'Connected' && previous && previous.state !== 'Connected' && rejections.size > 0) {
      rejections.clear();
      requestSync();
    }
    notify();
  };

  const syncOnce = async (t: HubTransport, gen: number) => {
    const add = [...wanted.keys()].filter((id) => !subscribed.has(id) && !rejections.has(id));
    const remove = [...subscribed].filter((id) => !wanted.has(id));
    for (let i = 0; i < add.length; i += MAX_PER_CALL) {
      const batch = add.slice(i, i + MAX_PER_CALL);
      const result = await t.invoke<SubscribeResultDto>('Subscribe', batch);
      if (gen !== generation) return;
      result.accepted.forEach((id) => subscribed.add(id));
      result.rejected.forEach((r) => rejections.set(r.instrumentId, r));
      result.snapshots.forEach(applyQuote);
      subscriptionLimit = result.limit;
      // Unwatched while the call was in flight: the remove pass below drops it.
      notify();
    }
    for (let i = 0; i < remove.length; i += MAX_PER_CALL) {
      const batch = remove.slice(i, i + MAX_PER_CALL);
      await t.invoke<number>('Unsubscribe', batch);
      if (gen !== generation) return;
      // The server has dropped them; any watched again meanwhile are re-added by the next pass.
      batch.forEach((id) => subscribed.delete(id));
    }
  };

  let syncQueued = false;

  /**
   * Batches watch changes made in one go (React releases the old list and watches the new one in the same commit)
   * into one pass, so an instrument kept on screen is never unsubscribed and re-subscribed.
   */
  function scheduleSync() {
    if (syncQueued) return;
    syncQueued = true;
    queueMicrotask(() => {
      syncQueued = false;
      let pruned = false;
      for (const map of [quotes, rejections]) {
        for (const id of map.keys()) {
          if (!wanted.has(id)) {
            map.delete(id);
            pruned = true;
          }
        }
      }
      if (pruned) notify();
      requestSync();
    });
  }

  function requestSync() {
    if (hubState !== 'connected' || !transport) return;
    if (syncing) {
      dirty = true;
      return;
    }
    const t = transport;
    const gen = generation;
    syncing = (async () => {
      try {
        do {
          dirty = false;
          await syncOnce(t, gen);
        } while (dirty && gen === generation && hubState === 'connected');
        if (lastError) {
          lastError = null;
          notify();
        }
      } catch (error) {
        lastError = messageOf(error);
        notify();
      } finally {
        syncing = null;
      }
    })();
  }

  const heartbeat = () => {
    heartbeatTimer = null;
    const t = transport;
    const gen = generation;
    if (!t || hubState !== 'connected') return;
    const sent = Date.now();
    t.invoke<PingResultDto>('Ping')
      .then((result) => {
        if (gen !== generation) return;
        rtt = Date.now() - sent;
        subscriptionLimit = result.limit;
        notify();
      })
      .catch(() => undefined)
      .finally(() => {
        if (gen === generation && hubState === 'connected' && heartbeatTimer === null) {
          heartbeatTimer = setTimer(heartbeat, heartbeatMs);
        }
      });
  };

  const onConnected = () => {
    hubState = 'connected';
    lastError = null;
    startAttempts = 0;
    subscribed.clear();
    // Refusals may no longer hold after a reconnect (e.g. the data connection came back).
    rejections.clear();
    notify();
    requestSync();
    if (heartbeatTimer === null) heartbeatTimer = setTimer(heartbeat, heartbeatMs);
  };

  const connect = () => {
    restartTimer = null;
    // Each transport gets its own generation, so late callbacks from an old one are ignored.
    const gen = ++generation;
    let t: HubTransport;
    try {
      t = createTransport();
    } catch (error) {
      hubState = 'disconnected';
      lastError = messageOf(error);
      notify();
      scheduleRestart();
      return;
    }
    transport = t;
    t.on('quote', (dto: MarketQuoteDto) => {
      if (gen === generation) applyQuote(dto);
    });
    t.on('feedStatus', (dto: FeedStatusDto) => {
      if (gen === generation) applyFeed(dto);
    });
    t.onreconnecting(() => {
      if (gen !== generation) return;
      hubState = 'reconnecting';
      subscribed.clear();
      notify();
    });
    t.onreconnected(() => {
      if (gen === generation) onConnected();
    });
    t.onclose(() => {
      if (gen !== generation) return;
      hubState = 'disconnected';
      subscribed.clear();
      lastError ??= 'The live-quote service closed the connection. Retrying.';
      notify();
      scheduleRestart();
    });
    hubState = 'connecting';
    notify();
    t.start().then(
      () => {
        if (gen === generation) onConnected();
      },
      (error: unknown) => {
        if (gen !== generation) return;
        hubState = 'disconnected';
        lastError = messageOf(error);
        notify();
        scheduleRestart();
      },
    );
  };

  function scheduleRestart() {
    if (restartTimer !== null) return;
    const gen = generation;
    restartTimer = setTimer(() => {
      restartTimer = null;
      if (gen === generation) connect();
    }, retryDelay(startAttempts++));
  }

  const store: LiveMarket = {
    kind: 'live',
    start() {
      if (transport) return;
      connect();
    },
    async stop() {
      generation += 1;
      const t = transport;
      transport = null;
      if (restartTimer !== null) clearTimer(restartTimer);
      if (heartbeatTimer !== null) clearTimer(heartbeatTimer);
      restartTimer = null;
      heartbeatTimer = null;
      hubState = 'idle';
      subscribed.clear();
      notify();
      await t?.stop().catch(() => undefined);
    },
    watch(ids) {
      const unique = [...new Set(ids)];
      unique.forEach((id) => wanted.set(id, (wanted.get(id) ?? 0) + 1));
      scheduleSync();
      let released = false;
      return () => {
        if (released) return;
        released = true;
        unique.forEach((id) => {
          const n = (wanted.get(id) ?? 1) - 1;
          if (n > 0) {
            wanted.set(id, n);
            return;
          }
          wanted.delete(id);
        });
        scheduleSync();
      };
    },
    remember(list) {
      let changed = false;
      list.forEach((i) => {
        if (instruments.get(i.id) !== i) {
          instruments.set(i.id, i);
          changed = true;
        }
      });
      if (changed) notify();
    },
    instrument: (id) => instruments.get(id),
    quote: (id) => quotes.get(id),
    rejection: (id) => rejections.get(id),
    isSubscribed: (id) => subscribed.has(id),
    watched: () => [...wanted.keys()],
    feeds: () => [...feeds.values()],
    state: () => hubState,
    error: () => lastError,
    limit: () => subscriptionLimit,
    roundTripMs: () => rtt,
    retryRejected() {
      if (rejections.size === 0) return;
      rejections.clear();
      notify();
      requestSync();
    },
    subscribe(listener) {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    version: () => ver,
  };
  return store;
}
