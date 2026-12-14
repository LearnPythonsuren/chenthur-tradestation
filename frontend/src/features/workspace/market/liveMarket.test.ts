import { describe, expect, it, vi } from 'vitest';
import { FakeHub, quoteDto } from '../../../test/fakeHub';
import { createLiveMarket, MAX_PER_CALL, retryDelay, toLiveQuote } from './liveMarket';

const flush = () => new Promise((resolve) => setTimeout(resolve, 0));
const id = (n: number) => `00000000-0000-4000-8000-${n.toString().padStart(12, '0')}`;

function setup(hub = new FakeHub()) {
  const timers: { fn: () => void; ms: number }[] = [];
  const live = createLiveMarket({
    createTransport: () => hub,
    setTimer: (fn, ms) => timers.push({ fn, ms }),
    clearTimer: () => undefined,
  });
  return { hub, live, timers };
}

describe('live market store', () => {
  it('subscribes watched instruments once connected and applies snapshots and pushes', async () => {
    const hub = new FakeHub();
    hub.respond = (ids) => ({
      accepted: ids,
      snapshots: [quoteDto({ instrumentId: 'i1', last: '100' })],
      rejected: [],
      subscribed: ids.length,
      limit: 200,
    });
    const { live } = setup(hub);
    const listener = vi.fn();
    live.subscribe(listener);
    live.watch(['i1']);
    live.start();
    await flush();

    expect(live.state()).toBe('connected');
    expect(hub.calls('Subscribe')).toEqual([[['i1']]]);
    expect(live.isSubscribed('i1')).toBe(true);
    expect(live.quote('i1')?.last?.toString()).toBe('100');
    expect(live.limit()).toBe(200);

    hub.emit('quote', quoteDto({ instrumentId: 'i1', last: '101.25', receivedAtUtc: '2026-12-14T04:00:01Z' }));
    hub.emit('quote', quoteDto({ instrumentId: 'other', last: '5' }));
    await flush();
    expect(live.quote('i1')?.last?.toString()).toBe('101.25');
    expect(live.quote('other')).toBeUndefined();
    expect(listener).toHaveBeenCalled();
  });

  it('keeps a newer live quote when an older snapshot arrives late', async () => {
    const { hub, live } = setup();
    live.start();
    live.watch(['i1']);
    await flush();
    hub.emit('quote', quoteDto({ last: '102', receivedAtUtc: '2026-12-14T04:00:05Z' }));
    hub.emit('quote', quoteDto({ last: '99', receivedAtUtc: '2026-12-14T04:00:01Z' }));
    expect(live.quote('i1')?.last?.toString()).toBe('102');
  });

  it('never fills a missing exchange time with the receive time', () => {
    const q = toLiveQuote(quoteDto({ exchangeTimestampUtc: null, receivedAtUtc: '2026-12-14T04:00:00Z' }));
    expect(q.exchangeTime).toBeNull();
    expect(q.receivedAt).toBe(Date.parse('2026-12-14T04:00:00Z'));
    const withTime = toLiveQuote(quoteDto({ exchangeTimestampUtc: '2026-12-14T03:59:59Z' }));
    expect(withTime.exchangeTime).toBe(Date.parse('2026-12-14T03:59:59Z'));
  });

  it('derives change only from the provider previous close, in decimals', () => {
    expect(toLiveQuote(quoteDto({ previousClose: null })).change).toBeNull();
    const q = toLiveQuote(quoteDto({ last: '110.10', previousClose: '100.00' }));
    expect(q.change?.toString()).toBe('10.1');
    expect(q.changePct?.toString()).toBe('10.1');
    const given = toLiveQuote(quoteDto({ change: '-1.5', changePercent: '-0.123456789123', previousClose: '100' }));
    expect(given.change?.toString()).toBe('-1.5');
    expect(given.changePct?.toString()).toBe('-0.12345678');
  });

  it('splits large subscriptions into calls the hub accepts', async () => {
    const { hub, live } = setup();
    live.start();
    await flush();
    live.watch(Array.from({ length: MAX_PER_CALL + 7 }, (_, n) => id(n)));
    await flush();
    const calls = hub.calls('Subscribe');
    expect(calls.map((c) => (c[0] as string[]).length)).toEqual([MAX_PER_CALL, 7]);
  });

  it('reference-counts watchers and unsubscribes when the last one leaves', async () => {
    const { hub, live } = setup();
    live.start();
    const first = live.watch(['i1']);
    const second = live.watch(['i1']);
    await flush();
    expect(hub.calls('Subscribe')).toHaveLength(1);
    first();
    await flush();
    expect(hub.calls('Unsubscribe')).toHaveLength(0);
    second();
    await flush();
    expect(hub.calls('Unsubscribe')).toEqual([[['i1']]]);
    expect(live.isSubscribed('i1')).toBe(false);
    expect(live.quote('i1')).toBeUndefined();
  });

  it('records refusals and asks again on request', async () => {
    const { hub, live } = setup();
    hub.respond = (ids) => ({
      accepted: [],
      snapshots: [],
      rejected: ids.map((i) => ({ instrumentId: i, code: 'NOT_ENTITLED', message: 'Not in your plan.' })),
      subscribed: 0,
      limit: 200,
    });
    live.start();
    live.watch(['i1']);
    await flush();
    expect(live.rejection('i1')?.code).toBe('NOT_ENTITLED');
    expect(hub.calls('Subscribe')).toHaveLength(1);

    hub.respond = (ids) => ({ accepted: ids, snapshots: [], rejected: [], subscribed: 1, limit: 200 });
    live.retryRejected();
    await flush();
    expect(live.rejection('i1')).toBeUndefined();
    expect(live.isSubscribed('i1')).toBe(true);
  });

  it('asks again for refused instruments when a data connection comes up', async () => {
    const { hub, live } = setup();
    let refuse = true;
    hub.respond = (ids) =>
      refuse
        ? {
            accepted: [],
            snapshots: [],
            rejected: ids.map((i) => ({ instrumentId: i, code: 'NO_ACTIVE_CONNECTION', message: 'Not connected.' })),
            subscribed: 0,
            limit: 200,
          }
        : { accepted: ids, snapshots: [], rejected: [], subscribed: 1, limit: 200 };
    live.start();
    live.watch(['i1']);
    await flush();
    const status = (state: string) => ({
      providerConnectionId: 'c1',
      providerCode: 'MOCK',
      state,
      lastEventAtUtc: null,
      subscriptions: 0,
      pendingSubscriptions: 0,
      staleInstruments: 0,
      sequenceGaps: 0,
      notice: null,
      atUtc: '2026-12-14T04:00:00Z',
    });
    hub.emit('feedStatus', status('Reconnecting'));
    refuse = false;
    hub.emit('feedStatus', status('Connected'));
    await flush();
    expect(live.isSubscribed('i1')).toBe(true);
    expect(live.feeds()[0]?.state).toBe('Connected');
  });

  it('resubscribes everything after the hub reconnects', async () => {
    const { hub, live } = setup();
    live.start();
    live.watch(['i1', 'i2']);
    await flush();
    hub.emit('quote', quoteDto());
    hub.dropAndRecover();
    expect(live.isSubscribed('i1')).toBe(false);
    await flush();
    expect(live.state()).toBe('connected');
    expect(hub.calls('Subscribe')).toEqual([[['i1', 'i2']], [['i1', 'i2']]]);
    // The last quote stays visible (labelled by the UI) until a new one arrives.
    expect(live.quote('i1')).toBeDefined();
  });

  it('retries a failed start with backoff and a fresh connection', async () => {
    const hubs: FakeHub[] = [];
    const timers: { fn: () => void; ms: number }[] = [];
    const live = createLiveMarket({
      createTransport: () => {
        const hub = new FakeHub();
        if (hubs.length === 0) hub.failStart = new Error('negotiate failed');
        hubs.push(hub);
        return hub;
      },
      setTimer: (fn, ms) => timers.push({ fn, ms }),
      clearTimer: () => undefined,
    });
    live.watch(['i1']);
    live.start();
    await flush();
    expect(live.state()).toBe('disconnected');
    expect(live.error()).toMatch(/unreachable/);
    expect(timers).toHaveLength(1);
    timers[0]?.fn();
    await flush();
    expect(hubs).toHaveLength(2);
    expect(live.state()).toBe('connected');
    expect(hubs[1]?.calls('Subscribe')).toEqual([[['i1']]]);
  });

  it('shows the hub refusal text and ignores a stopped connection', async () => {
    const { hub, live } = setup();
    hub.respond = () => {
      throw new Error(
        "An unexpected error occurred invoking 'Subscribe' on the server. HubException: Subscribe to between 1 and 50 instruments per call.",
      );
    };
    live.start();
    live.watch(['i1']);
    await flush();
    expect(live.error()).toBe('Subscribe to between 1 and 50 instruments per call.');

    await live.stop();
    expect(hub.stopped).toBe(1);
    expect(live.state()).toBe('idle');
    hub.emit('quote', quoteDto());
    expect(live.quote('i1')).toBeUndefined();
  });

  it('backs off with jitter up to 30 seconds', () => {
    expect(retryDelay(0, () => 0)).toBe(500);
    expect(retryDelay(0, () => 1)).toBe(1000);
    expect(retryDelay(3, () => 1)).toBe(8000);
    expect(retryDelay(20, () => 1)).toBe(30000);
    expect(retryDelay(20, () => 0)).toBe(15000);
  });
});

describe('live market store when the watched list changes', () => {
  it('keeps instruments that stay on screen subscribed when the list is replaced', async () => {
    const { hub, live } = setup();
    live.start();
    await flush();
    const releaseFirst = live.watch(['alpha']);
    await flush();
    hub.emit('quote', quoteDto({ instrumentId: 'alpha', last: '1519.6' }));

    // What a React effect does when an instrument is added: release the old list, watch the new one.
    releaseFirst();
    live.watch(['alpha', 'mock50']);
    await flush();

    expect(hub.calls('Unsubscribe')).toEqual([]);
    expect(hub.calls('Subscribe')).toEqual([[['alpha']], [['mock50']]]);
    expect(live.isSubscribed('alpha')).toBe(true);
    expect(live.quote('alpha')?.last?.toString()).toBe('1519.6');
  });

  it('subscribes again an instrument re-watched while its unsubscribe was in flight', async () => {
    const { hub, live } = setup();
    let finishUnsubscribe: () => void = () => undefined;
    const invoke = hub.invoke.bind(hub);
    hub.invoke = <T>(method: string, ...args: unknown[]): Promise<T> => {
      if (method !== 'Unsubscribe') return invoke<T>(method, ...args);
      hub.invocations.push({ method, args });
      return new Promise<T>((resolve) => (finishUnsubscribe = () => resolve(0 as T)));
    };
    live.start();
    await flush();
    const release = live.watch(['alpha']);
    await flush();
    release();
    await flush();
    expect(hub.calls('Unsubscribe')).toEqual([[['alpha']]]);

    live.watch(['alpha']);
    await flush();
    finishUnsubscribe();
    await flush();
    expect(hub.calls('Subscribe')).toEqual([[['alpha']], [['alpha']]]);
    expect(live.isSubscribed('alpha')).toBe(true);
  });
});
