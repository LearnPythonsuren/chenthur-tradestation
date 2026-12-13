import { vi } from 'vitest';
import type { EntitlementsDto, LicenceDto, MeResponse, SystemInfo } from '../types/api';

export type Handler = (init: RequestInit & { url: string }) => Response | Promise<Response>;

export function json(status: number, body?: unknown): Response {
  return new Response(body === undefined ? null : JSON.stringify(body), {
    status,
    headers: body === undefined ? {} : { 'Content-Type': 'application/json' },
  });
}

export function error(status: number, code: string, message = code): Response {
  return json(status, { error: { code, message, correlationId: 'corr-1', details: null } });
}

/** Installs a fetch mock routing "METHOD /path" (query string ignored) to handlers; records calls. */
export function mockFetch(routes: Record<string, Handler>) {
  const calls: { method: string; path: string; body: unknown; headers: Record<string, string> }[] = [];
  const fn = vi.fn(async (input: RequestInfo | URL, init: RequestInit = {}) => {
    const url = typeof input === 'string' ? input : input.toString();
    const method = (init.method ?? 'GET').toUpperCase();
    const path = url.split('?')[0] ?? url;
    calls.push({
      method,
      path,
      body: typeof init.body === 'string' ? JSON.parse(init.body) : undefined,
      headers: (init.headers ?? {}) as Record<string, string>,
    });
    const handler = routes[`${method} ${path}`];
    if (!handler) return error(404, 'NOT_FOUND', `No mock for ${method} ${path}`);
    return handler({ ...init, url });
  });
  vi.stubGlobal('fetch', fn);
  return { fn, calls };
}

export const me = (overrides: Partial<MeResponse> = {}): MeResponse => ({
  userId: 'u1',
  email: 'asha@example.test',
  displayName: 'Asha',
  emailVerified: true,
  mfaEnabled: false,
  platformRole: 'None',
  tenantId: 't1',
  tenantName: 'Asha Capital',
  tenantRole: 'TenantOwner',
  timezone: 'Asia/Kolkata',
  authMethods: ['pwd'],
  ...overrides,
});

export const systemInfo = (overrides: Partial<SystemInfo> = {}): SystemInfo => ({
  product: 'Chenthur TradeStation',
  vendor: 'Chenthur Info Tech',
  version: '0.1.0',
  deploymentMode: 'Cloud',
  defaultTimezone: 'Asia/Kolkata',
  demoMode: false,
  liveTradingAvailable: false,
  paperTradingAvailable: false,
  ...overrides,
});

export const licence: LicenceDto = {
  id: 'l1',
  planCode: 'PROFESSIONAL',
  planName: 'Professional',
  status: 'Active',
  isTrial: true,
  startsAt: '2026-12-12T00:00:00Z',
  expiresAt: '2026-12-26T00:00:00Z',
  graceUntil: '2026-12-26T00:00:00Z',
  maxDevices: 2,
  activeDevices: 0,
  keyHint: 'AB12',
  statusReason: null,
};

export const entitlements: EntitlementsDto = {
  licenceStatus: 'Active',
  planCode: 'PROFESSIONAL',
  features: { 'market.watch': true, 'audit.view': true, 'trading.live': false },
  limits: { 'devices.max': 2 },
  notice: 'Software entitlements do not grant market-data or broker permissions.',
};

export const tokens = {
  accessToken: 'access-1',
  accessTokenExpiresAt: '2026-12-12T00:10:00Z',
  refreshToken: null,
  refreshTokenExpiresAt: '2026-12-26T00:00:00Z',
  sessionId: 's1',
};

/** Routes for a signed-in user restored from the refresh cookie. */
export function signedInRoutes(profile: MeResponse, system: SystemInfo = systemInfo()): Record<string, Handler> {
  return {
    'POST /api/v1/auth/refresh': () => json(200, tokens),
    'GET /api/v1/auth/me': () => json(200, profile),
    'GET /api/v1/system/info': () => json(200, system),
    'GET /api/v1/licences/current': () => json(200, licence),
    'GET /api/v1/licences/features': () => json(200, entitlements),
    'GET /api/v1/provider-connections': () => json(200, []),
  };
}
