import { useQuery } from '@tanstack/react-query';
import { createContext, useContext, useEffect, useMemo, useSyncExternalStore, type ReactNode } from 'react';
import { systemApi } from '../../../services/api';
import { isActive, useConnections } from '../../data-connections/model';
import { createDemoBroker, type DemoBroker } from '../trading/demoBroker';
import { createDemoFeed } from './demoFeed';
import { createLiveMarket, type LiveMarket } from './liveMarket';
import type { MarketFeed } from './types';

/**
 * Which market source the workspace shows:
 * - none: no data connection is switched on, so panels say so instead of inventing data;
 * - demo: simulated in the browser and labelled DEMO (only when the installation runs in demo mode);
 * - live: quotes from the tenant's own data connections through the realtime hub.
 */
export type MarketState =
  { mode: 'none' } | { mode: 'demo'; feed: MarketFeed; broker: DemoBroker } | { mode: 'live'; live: LiveMarket };

const MarketContext = createContext<MarketState>({ mode: 'none' });

const TICK_MS = 1000;

export function MarketProvider({ children }: { children: ReactNode }) {
  const system = useQuery({ queryKey: ['system-info'], queryFn: systemApi.info, refetchInterval: 60_000, retry: 1 });
  const demo = system.data?.demoMode === true;
  const connections = useConnections();
  // Switched on, whether or not the session is up right now: a reconnecting feed keeps the watchlist in place.
  const anyActive = !demo && (connections.data ?? []).some(isActive);

  const state = useMemo<MarketState>(() => {
    if (demo) {
      const feed = createDemoFeed();
      return { mode: 'demo', feed, broker: createDemoBroker(feed) };
    }
    return anyActive ? { mode: 'live', live: createLiveMarket() } : { mode: 'none' };
  }, [demo, anyActive]);

  useEffect(() => {
    if (state.mode === 'demo') {
      const feed = state.feed as ReturnType<typeof createDemoFeed>;
      const id = window.setInterval(() => feed.step(Date.now()), TICK_MS);
      // The broker stays subscribed to its feed; an unused feed simply stops ticking.
      return () => window.clearInterval(id);
    }
    if (state.mode === 'live') {
      state.live.start();
      return () => void state.live.stop();
    }
    return undefined;
  }, [state]);

  return <MarketContext.Provider value={state}>{children}</MarketContext.Provider>;
}

export function useMarket(): MarketState {
  return useContext(MarketContext);
}

const noop = () => () => {};
const zero = () => 0;

/** Re-renders the caller on every tick, quote burst and order change; returns the market state. */
export function useLiveMarket(): MarketState {
  const market = useMarket();
  const source = market.mode === 'demo' ? market.broker : market.mode === 'live' ? market.live : null;
  useSyncExternalStore(source ? source.subscribe : noop, source ? source.version : zero);
  return market;
}
