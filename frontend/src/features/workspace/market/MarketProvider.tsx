import { useQuery } from '@tanstack/react-query';
import { createContext, useContext, useEffect, useMemo, useSyncExternalStore, type ReactNode } from 'react';
import { systemApi } from '../../../services/api';
import { createDemoBroker, type DemoBroker } from '../trading/demoBroker';
import { createDemoFeed } from './demoFeed';
import type { MarketFeed } from './types';

/**
 * Which market source the workspace shows. Until Phase 3 streams quotes from a customer's own provider,
 * there are only two states: no connection (panels say so) and DEMO (simulated, labelled).
 */
export type MarketState = { mode: 'none' } | { mode: 'demo'; feed: MarketFeed; broker: DemoBroker };

const MarketContext = createContext<MarketState>({ mode: 'none' });

const TICK_MS = 1000;

export function MarketProvider({ children }: { children: ReactNode }) {
  const system = useQuery({ queryKey: ['system-info'], queryFn: systemApi.info, refetchInterval: 60_000, retry: 1 });
  const demo = system.data?.demoMode === true;

  const state = useMemo<MarketState>(() => {
    if (!demo) return { mode: 'none' };
    const feed = createDemoFeed();
    return { mode: 'demo', feed, broker: createDemoBroker(feed) };
  }, [demo]);

  useEffect(() => {
    if (state.mode !== 'demo') return;
    const feed = state.feed as ReturnType<typeof createDemoFeed>;
    const id = window.setInterval(() => feed.step(Date.now()), TICK_MS);
    // The broker stays subscribed to its feed; an unused feed simply stops ticking.
    return () => window.clearInterval(id);
  }, [state]);

  return <MarketContext.Provider value={state}>{children}</MarketContext.Provider>;
}

export function useMarket(): MarketState {
  return useContext(MarketContext);
}

const noop = () => () => {};
const zero = () => 0;

/** Re-renders the caller on every simulated tick and order change; returns the market state. */
export function useLiveMarket(): MarketState {
  const market = useMarket();
  const broker = market.mode === 'demo' ? market.broker : null;
  useSyncExternalStore(broker ? broker.subscribe : noop, broker ? broker.version : zero);
  return market;
}
