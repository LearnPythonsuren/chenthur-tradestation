import type { HubTransport } from '../features/workspace/market/liveMarket';
import type { MarketQuoteDto, SubscribeResultDto } from '../types/api';

/** An in-memory stand-in for the realtime hub, following the server's documented methods and messages. */
export class FakeHub implements HubTransport {
  readonly invocations: { method: string; args: unknown[] }[] = [];
  started = 0;
  stopped = 0;
  failStart: Error | null = null;
  respond: (ids: string[]) => SubscribeResultDto = (ids) => ({
    accepted: ids,
    snapshots: [],
    rejected: [],
    subscribed: ids.length,
    limit: 200,
  });

  private readonly handlers = new Map<string, (payload: unknown) => void>();
  private reconnecting: ((error?: Error) => void) | null = null;
  private reconnected: ((id?: string) => void) | null = null;
  private closed: ((error?: Error) => void) | null = null;

  start(): Promise<void> {
    this.started += 1;
    return this.failStart ? Promise.reject(this.failStart) : Promise.resolve();
  }

  stop(): Promise<void> {
    this.stopped += 1;
    return Promise.resolve();
  }

  invoke<T>(method: string, ...args: unknown[]): Promise<T> {
    this.invocations.push({ method, args });
    if (method === 'Subscribe') return Promise.resolve(this.respond(args[0] as string[]) as T);
    if (method === 'Unsubscribe') return Promise.resolve(0 as T);
    if (method === 'Ping') {
      return Promise.resolve({ serverTimeUtc: new Date().toISOString(), subscriptions: 0, limit: 200 } as T);
    }
    return Promise.reject(new Error(`Unknown hub method ${method}`));
  }

  on(method: string, handler: (...args: never[]) => void): void {
    this.handlers.set(method, handler as (payload: unknown) => void);
  }

  onreconnecting(callback: (error?: Error) => void): void {
    this.reconnecting = callback;
  }

  onreconnected(callback: (connectionId?: string) => void): void {
    this.reconnected = callback;
  }

  onclose(callback: (error?: Error) => void): void {
    this.closed = callback;
  }

  emit(method: 'quote' | 'feedStatus', payload: unknown): void {
    this.handlers.get(method)?.(payload);
  }

  dropAndRecover(): void {
    this.reconnecting?.(new Error('network'));
    this.reconnected?.('new-id');
  }

  close(): void {
    this.closed?.(new Error('closed'));
  }

  calls(method: string): unknown[][] {
    return this.invocations.filter((i) => i.method === method).map((i) => i.args);
  }
}

export const quoteDto = (overrides: Partial<MarketQuoteDto> = {}): MarketQuoteDto => ({
  instrumentId: 'i1',
  providerConnectionId: 'c1',
  providerCode: 'MOCK',
  last: '1234.5',
  lastQuantity: '10',
  bid: '1234.45',
  bidQuantity: '200',
  ask: '1234.55',
  askQuantity: '150',
  open: '1220',
  high: '1240',
  low: '1210',
  close: null,
  previousClose: null,
  change: null,
  changePercent: null,
  volume: '123456',
  turnover: null,
  averagePrice: null,
  openInterest: null,
  openInterestChange: null,
  exchangeTimestampUtc: null,
  providerTimestampUtc: null,
  receivedAtUtc: '2026-12-14T04:00:00Z',
  publishedAtUtc: '2026-12-14T04:00:00.050Z',
  sequenceNumber: 7,
  quality: ['Synthetic', 'NoExchangeTimestamp'],
  ...overrides,
});
