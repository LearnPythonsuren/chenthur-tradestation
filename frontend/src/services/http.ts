import type { ErrorBody, TokenResponse } from '../types/api';

export const API_BASE = '/api/v1';

export class ApiError extends Error {
  readonly status: number;
  readonly code: string;
  readonly correlationId: string | undefined;
  readonly details: Record<string, string[]> | undefined;

  constructor(status: number, body: Partial<ErrorBody>) {
    super(body.message ?? `Request failed (${status}).`);
    this.name = 'ApiError';
    this.status = status;
    this.code = body.code ?? `HTTP_${status}`;
    this.correlationId = body.correlationId;
    this.details = body.details ?? undefined;
  }
}

// The access token lives only in memory. The refresh token is an HttpOnly, SameSite=Strict cookie
// scoped to /api/v1/auth, so page scripts can never read it.
let accessToken: string | null = null;
let refreshInFlight: Promise<TokenResponse | null> | null = null;
const expiredListeners = new Set<() => void>();

export function setAccessToken(token: string | null): void {
  accessToken = token;
}

export function hasAccessToken(): boolean {
  return accessToken !== null;
}

/** Seconds since the epoch at which a JWT expires, or null if it cannot be read. Not a validity check. */
function expiresAt(token: string): number | null {
  try {
    const part = token.split('.')[1];
    if (!part) return null;
    const json = atob(
      part
        .replace(/-/g, '+')
        .replace(/_/g, '/')
        .padEnd(Math.ceil(part.length / 4) * 4, '='),
    );
    const exp = (JSON.parse(json) as { exp?: unknown }).exp;
    return typeof exp === 'number' ? exp : null;
  } catch {
    return null;
  }
}

/**
 * An access token for the realtime hub, which cannot retry a request after a 401 the way `request` does.
 * Refreshes first when the token is missing or expires within a minute; throws when the session is over.
 */
export async function freshAccessToken(): Promise<string> {
  const exp = accessToken ? expiresAt(accessToken) : null;
  if (!accessToken || (exp !== null && exp * 1000 - Date.now() < 60_000)) {
    await refreshSession();
  }
  if (!accessToken) {
    expiredListeners.forEach((listener) => listener());
    throw new ApiError(401, { code: 'SESSION_EXPIRED', message: 'Your session has ended. Sign in again.' });
  }
  return accessToken;
}

/** Called when the session can no longer be refreshed (signed out elsewhere, revoked or expired). */
export function onSessionExpired(listener: () => void): () => void {
  expiredListeners.add(listener);
  return () => expiredListeners.delete(listener);
}

async function readError(res: Response): Promise<ApiError> {
  try {
    const json = (await res.json()) as { error?: Partial<ErrorBody> };
    return new ApiError(res.status, json.error ?? {});
  } catch {
    return new ApiError(res.status, {});
  }
}

async function postRefresh(): Promise<TokenResponse | null> {
  const res = await fetch(`${API_BASE}/auth/refresh`, {
    method: 'POST',
    credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ tokenDelivery: 'cookie' }),
  });
  if (!res.ok) {
    accessToken = null;
    return null;
  }

  const tokens = (await res.json()) as TokenResponse;
  accessToken = tokens.accessToken;
  return tokens;
}

/**
 * Exchanges the refresh cookie for a new access token. Calls are de-duplicated within the tab and
 * serialised across tabs with the Web Locks API: refresh tokens rotate on every use and the server
 * treats a reused one as theft, so two tabs must never present the same cookie concurrently.
 */
export function refreshSession(): Promise<TokenResponse | null> {
  refreshInFlight ??= (async () => {
    try {
      if (typeof navigator !== 'undefined' && navigator.locks) {
        return await navigator.locks.request('ts-refresh-session', postRefresh);
      }
      return await postRefresh();
    } catch {
      return null;
    } finally {
      refreshInFlight = null;
    }
  })();
  return refreshInFlight;
}

export interface RequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';
  body?: unknown;
  /** Attach the access token and retry once after a refresh on 401. Default true. */
  auth?: boolean;
  signal?: AbortSignal;
}

export async function request<T>(path: string, options: RequestOptions = {}, retried = false): Promise<T> {
  const { method = 'GET', body, auth = true, signal } = options;
  const headers: Record<string, string> = { Accept: 'application/json' };
  if (body !== undefined) headers['Content-Type'] = 'application/json';
  if (auth && accessToken) headers.Authorization = `Bearer ${accessToken}`;

  const res = await fetch(`${API_BASE}${path}`, {
    method,
    headers,
    body: body === undefined ? undefined : JSON.stringify(body),
    credentials: 'same-origin',
    signal,
  });

  if (res.status === 401 && auth && !retried) {
    const refreshed = await refreshSession();
    if (refreshed) return request<T>(path, options, true);
    expiredListeners.forEach((listener) => listener());
  }

  if (!res.ok) throw await readError(res);
  if (res.status === 204 || res.headers.get('Content-Length') === '0') return undefined as T;
  const text = await res.text();
  return (text ? JSON.parse(text) : undefined) as T;
}
