import { createContext, useContext } from 'react';
import type { Side } from './trading/demoBroker';

export interface TicketIntent {
  instrumentId: string;
  side: Side;
  /** Changes on every request so the ticket reacts to repeated clicks. */
  nonce: number;
}

export interface WorkspaceContextValue {
  /** Instrument linked across the watchlist, ticket, depth and charts. */
  selectedId: string | null;
  select(id: string): void;
  intent: TicketIntent | null;
  prepareOrder(instrumentId: string, side: Side): void;
  /** Default order size in lots for the watchlist tiles and the ticket. */
  defaultLots: number;
  setDefaultLots(lots: number): void;
  tradingLocked: boolean;
  layoutLocked: boolean;
  timeZone: string;
}

export const WorkspaceContext = createContext<WorkspaceContextValue | null>(null);

export function useWorkspace(): WorkspaceContextValue {
  const value = useContext(WorkspaceContext);
  if (!value) throw new Error('useWorkspace must be used inside the workspace.');
  return value;
}
