import { useQuery } from '@tanstack/react-query';
import { connectionApi, licenceApi, providerApi } from '../../services/api';
import type { ConnectionStatus, ProviderConnectionDto, TenantRole } from '../../types/api';

export const CONNECTIONS_KEY = ['provider-connections'] as const;
export const PROVIDERS_KEY = ['providers'] as const;
export const MAX_CONNECTIONS_LIMIT = 'providerConnections.max';

/** Mirrors TenantPermissions.CanManageDataConnections. The API enforces it; the UI only hides controls. */
export function canManageDataConnections(role: TenantRole | null | undefined): boolean {
  return role === 'TenantOwner' || role === 'IndividualClient';
}

const LABELS: Record<ConnectionStatus, string> = {
  Untested: 'Not tested',
  Verified: 'Verified',
  TestFailed: 'Test failed',
  Connecting: 'Connecting',
  Connected: 'Connected',
  Reconnecting: 'Reconnecting',
  Disconnecting: 'Disconnecting',
  Disconnected: 'Disconnected',
  Failed: 'Failed',
};

export const STATUS_TONES: Partial<Record<ConnectionStatus, string>> = {
  Verified: 'badge-success',
  Connected: 'badge-success',
  Connecting: 'badge-warning',
  Reconnecting: 'badge-warning',
  Disconnecting: 'badge-warning',
  TestFailed: 'badge-danger',
  Failed: 'badge-danger',
};

export function statusLabel(status: ConnectionStatus): string {
  return LABELS[status] ?? status;
}

const TRANSITIONAL: readonly ConnectionStatus[] = ['Connecting', 'Reconnecting', 'Disconnecting'];
const RUNNING: readonly ConnectionStatus[] = ['Connecting', 'Connected', 'Reconnecting', 'Disconnecting'];

/** Same rule as ProviderConnection.IsActive on the server. */
export function isActive(c: Pick<ProviderConnectionDto, 'status' | 'desiredState'>): boolean {
  return c.desiredState === 'Connected' || RUNNING.includes(c.status);
}

export function isTransitional(c: Pick<ProviderConnectionDto, 'status' | 'desiredState'>): boolean {
  return TRANSITIONAL.includes(c.status) || (c.desiredState === 'Connected') !== (c.status === 'Connected');
}

/** A successful test of the credentials as they are now. Connecting requires one. */
export function hasCurrentSuccessfulTest(c: ProviderConnectionDto): boolean {
  return (
    c.lastTest !== null && c.lastTest.succeeded && Date.parse(c.lastTest.testedAt) >= Date.parse(c.credentialsUpdatedAt)
  );
}

export interface ConnectionSummary {
  total: number;
  connected: ProviderConnectionDto[];
  pending: ProviderConnectionDto[];
  failed: ProviderConnectionDto[];
}

export function summarize(list: readonly ProviderConnectionDto[]): ConnectionSummary {
  return {
    total: list.length,
    connected: list.filter((c) => c.status === 'Connected'),
    pending: list.filter((c) => c.status === 'Connecting' || c.status === 'Reconnecting'),
    failed: list.filter((c) => c.status === 'Failed'),
  };
}

/**
 * The tenant's connections, shared by the Data Connections page and the workspace status. Polls
 * faster while a session is changing state so the screen follows the worker.
 */
export function useConnections() {
  return useQuery({
    queryKey: CONNECTIONS_KEY,
    queryFn: connectionApi.list,
    refetchInterval: (query) => (query.state.data?.some(isTransitional) ? 3_000 : 30_000),
  });
}

/** Human description of a data type code such as "LastTradedPrice". */
export function dataTypeLabel(code: string): string {
  return code.replace(/([a-z])([A-Z])/g, '$1 $2');
}

/** "…a1b2" as returned by the API; short secrets have no hint at all. */
export function hintText(hint: string | undefined): string {
  return hint ? `Stored (ends ${hint.replace(/^…/, '')})` : 'Stored';
}

export function useProviders() {
  return useQuery({ queryKey: PROVIDERS_KEY, queryFn: providerApi.list, staleTime: 5 * 60_000 });
}

/** The plan's connection allowance, or null when the plan does not say. */
export function useConnectionAllowance() {
  const entitlements = useQuery({ queryKey: ['entitlements'], queryFn: licenceApi.features });
  return entitlements.data?.limits[MAX_CONNECTIONS_LIMIT] ?? null;
}

export function useHasLiveConnection(): boolean {
  const connections = useConnections();
  return summarize(connections.data ?? []).connected.length > 0;
}
