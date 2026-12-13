import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { error, json, mockFetch, tokens } from '../test/mockApi';
import { ApiError, onSessionExpired, refreshSession, request, setAccessToken } from './http';

describe('http client', () => {
  beforeEach(() => setAccessToken(null));
  afterEach(() => vi.unstubAllGlobals());

  it('sends the access token and parses the error envelope', async () => {
    setAccessToken('abc');
    const { calls } = mockFetch({
      'GET /api/v1/tenant': () =>
        json(400, {
          error: { code: 'VALIDATION_FAILED', message: 'Bad', correlationId: 'c-9', details: { name: ['Required'] } },
        }),
    });
    const err = await request('/tenant').catch((e: unknown) => e);
    expect(err).toBeInstanceOf(ApiError);
    expect(err).toMatchObject({
      status: 400,
      code: 'VALIDATION_FAILED',
      correlationId: 'c-9',
      details: { name: ['Required'] },
    });
    expect(calls[0]?.headers.Authorization).toBe('Bearer abc');
  });

  it('refreshes once on 401 and retries with the new token', async () => {
    setAccessToken('expired');
    let attempt = 0;
    const { calls } = mockFetch({
      'GET /api/v1/auth/me': () => (attempt++ === 0 ? error(401, 'AUTH_REQUIRED') : json(200, { ok: true })),
      'POST /api/v1/auth/refresh': () => json(200, tokens),
    });
    await expect(request('/auth/me')).resolves.toEqual({ ok: true });
    expect(calls.map((c) => `${c.method} ${c.path}`)).toEqual([
      'GET /api/v1/auth/me',
      'POST /api/v1/auth/refresh',
      'GET /api/v1/auth/me',
    ]);
    expect(calls[2]?.headers.Authorization).toBe('Bearer access-1');
    expect(calls[1]?.body).toEqual({ tokenDelivery: 'cookie' });
  });

  it('de-duplicates concurrent refreshes so a rotating refresh token is presented once', async () => {
    const { calls } = mockFetch({ 'POST /api/v1/auth/refresh': () => json(200, tokens) });
    const results = await Promise.all([refreshSession(), refreshSession(), refreshSession()]);
    expect(results.every((r) => r?.accessToken === 'access-1')).toBe(true);
    expect(calls.filter((c) => c.path.endsWith('/auth/refresh'))).toHaveLength(1);
  });

  it('notifies listeners when the session cannot be refreshed', async () => {
    setAccessToken('expired');
    mockFetch({
      'GET /api/v1/auth/me': () => error(401, 'AUTH_REQUIRED'),
      'POST /api/v1/auth/refresh': () => error(401, 'AUTH_INVALID_REFRESH_TOKEN'),
    });
    const listener = vi.fn();
    const unsubscribe = onSessionExpired(listener);
    await expect(request('/auth/me')).rejects.toMatchObject({ code: 'AUTH_REQUIRED' });
    expect(listener).toHaveBeenCalledOnce();
    unsubscribe();
  });

  it('does not attach tokens or refresh for anonymous calls', async () => {
    setAccessToken('abc');
    const { calls } = mockFetch({ 'POST /api/v1/auth/login': () => error(401, 'AUTH_INVALID_CREDENTIALS') });
    await expect(request('/auth/login', { method: 'POST', body: {}, auth: false })).rejects.toMatchObject({
      code: 'AUTH_INVALID_CREDENTIALS',
    });
    expect(calls).toHaveLength(1);
    expect(calls[0]?.headers.Authorization).toBeUndefined();
  });
});
