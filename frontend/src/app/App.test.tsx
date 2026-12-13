import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { setAccessToken } from '../services/http';
import { error, json, me, mockFetch, signedInRoutes, systemInfo, tokens } from '../test/mockApi';
import { renderApp } from '../test/renderApp';

afterEach(() => {
  vi.unstubAllGlobals();
  setAccessToken(null);
});

describe('app shell', () => {
  it('restores the session from the refresh cookie and shows status honestly', async () => {
    const user = userEvent.setup();
    mockFetch(signedInRoutes(me()));
    renderApp('/');
    expect(await screen.findByRole('tab', { name: 'Trading board' })).toHaveAttribute('aria-selected', 'true');
    const banner = screen.getByRole('banner');
    expect(within(banner).getByText('PAPER')).toBeInTheDocument();
    expect(within(banner).queryByText('DEMO')).not.toBeInTheDocument();
    expect(within(banner).getByText('No data connection')).toBeInTheDocument();
    expect(await within(banner).findByText(/Server connected/)).toBeInTheDocument();
    // Without a data connection every panel says so; nothing invents a price, balance or order book.
    expect(screen.getAllByText('No data connection').length).toBeGreaterThanOrEqual(4);
    expect(screen.getByText('Order entry is unavailable')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'BUY' })).not.toBeInTheDocument();
    expect(document.body.textContent).not.toMatch(/₹\s?\d/);
    // The workspace starts with the navigation hidden; it holds all 17 sections.
    await user.click(within(banner).getByRole('button', { name: 'Show navigation' }));
    const nav = screen.getByRole('navigation', { name: 'Main' });
    expect(within(nav).getAllByRole('link')).toHaveLength(17);
    expect(within(nav).queryByText('Tenants & licences')).not.toBeInTheDocument();
  });

  it('labels demo mode everywhere it shows simulated data', async () => {
    mockFetch(signedInRoutes(me(), systemInfo({ demoMode: true })));
    renderApp('/');
    const banner = await screen.findByRole('banner');
    expect(await within(banner).findByText('DEMO')).toBeInTheDocument();
    expect(await within(banner).findByText('Demo data')).toBeInTheDocument();
    const watchlist = await screen.findByRole('region', { name: /^Watchlist/ });
    expect(within(watchlist).getByText('DEMO')).toBeInTheDocument();
    for (const tile of within(watchlist).getAllByRole('article')) {
      expect(tile).toHaveAccessibleName(/^DEMO/);
    }
    expect(screen.getByText('Simulated values. Not market data.')).toBeInTheDocument();
  });

  it('keeps the welcome checklist on its own page', async () => {
    mockFetch(signedInRoutes(me()));
    renderApp('/getting-started');
    expect(await screen.findByRole('heading', { name: 'Welcome, Asha' })).toBeInTheDocument();
  });

  it('shows planned modules without fake data', async () => {
    mockFetch(signedInRoutes(me()));
    renderApp('/market-watch');
    expect(await screen.findByRole('heading', { name: 'Planned for Phase 4' })).toBeInTheDocument();
    expect(screen.getByText(/never displays simulated prices/)).toBeInTheDocument();
  });

  it('redirects anonymous visitors to sign in', async () => {
    mockFetch({ 'POST /api/v1/auth/refresh': () => error(401, 'AUTH_INVALID_REFRESH_TOKEN') });
    renderApp('/settings/security');
    expect(await screen.findByRole('heading', { name: 'Sign in' })).toBeInTheDocument();
  });
});

describe('admin guard', () => {
  it('sends non-admins away from admin screens', async () => {
    mockFetch(signedInRoutes(me()));
    renderApp('/admin/plans');
    expect(await screen.findByRole('tab', { name: 'Trading board' })).toBeInTheDocument();
  });

  it('requires an MFA session for platform owners', async () => {
    mockFetch(signedInRoutes(me({ platformRole: 'PlatformOwner', mfaEnabled: true, authMethods: ['pwd'] })));
    renderApp('/admin/plans');
    expect(await screen.findByRole('heading', { name: 'Multi-factor sign-in required' })).toBeInTheDocument();
  });

  it('opens admin screens for an MFA-signed-in platform owner', async () => {
    mockFetch({
      ...signedInRoutes(me({ platformRole: 'PlatformOwner', mfaEnabled: true, authMethods: ['pwd', 'mfa'] })),
      'GET /api/v1/admin/plans': () => json(200, []),
    });
    renderApp('/admin/plans');
    expect(await screen.findByRole('heading', { name: 'Plans' })).toBeInTheDocument();
    expect(
      within(screen.getByRole('navigation', { name: 'Main' })).getByText('Tenants & licences'),
    ).toBeInTheDocument();
  });
});

describe('sign-in with MFA', () => {
  it('completes the second step with a TOTP code', async () => {
    const user = userEvent.setup();
    let signedIn = false;
    const { calls } = mockFetch({
      'POST /api/v1/auth/refresh': () => error(401, 'AUTH_INVALID_REFRESH_TOKEN'),
      'POST /api/v1/auth/login': () => json(200, { mfaRequired: true, mfaChallengeToken: 'challenge-1', tokens: null }),
      'POST /api/v1/auth/mfa/verify': () => {
        signedIn = true;
        return json(200, { mfaRequired: false, mfaChallengeToken: null, tokens });
      },
      'GET /api/v1/auth/me': () =>
        signedIn ? json(200, me({ mfaEnabled: true, authMethods: ['pwd', 'mfa'] })) : error(401, 'AUTH_REQUIRED'),
      ...Object.fromEntries(Object.entries(signedInRoutes(me())).filter(([k]) => !k.includes('/auth/'))),
    });

    renderApp('/login');
    await user.type(await screen.findByLabelText('E-mail'), 'asha@example.test');
    await user.type(screen.getByLabelText('Password'), 'Correct-Horse-Battery-42');
    await user.click(screen.getByRole('button', { name: 'Sign in' }));

    await user.type(await screen.findByLabelText('Authentication code'), '123 456');
    await user.click(screen.getByRole('button', { name: 'Verify' }));
    expect(await screen.findByRole('tab', { name: 'Trading board' })).toBeInTheDocument();

    const login = calls.find((c) => c.path.endsWith('/auth/login'));
    expect(login?.body).toMatchObject({ email: 'asha@example.test', tokenDelivery: 'cookie' });
    expect((login?.body as { deviceId?: string }).deviceId).toBeTruthy();
    const verify = calls.find((c) => c.path.endsWith('/auth/mfa/verify'));
    expect(verify?.body).toEqual({ challengeToken: 'challenge-1', code: '123456', tokenDelivery: 'cookie' });
  });

  it('explains unverified e-mail and offers a resend link', async () => {
    const user = userEvent.setup();
    mockFetch({
      'POST /api/v1/auth/refresh': () => error(401, 'AUTH_INVALID_REFRESH_TOKEN'),
      'POST /api/v1/auth/login': () => error(403, 'AUTH_EMAIL_NOT_VERIFIED', 'Verify your e-mail address first.'),
    });
    renderApp('/login');
    await user.type(await screen.findByLabelText('E-mail'), 'new@example.test');
    await user.type(screen.getByLabelText('Password'), 'whatever-password');
    await user.click(screen.getByRole('button', { name: 'Sign in' }));
    expect(await screen.findByRole('alert')).toHaveTextContent('Verify your e-mail address first.');
    expect(screen.getByRole('link', { name: 'Resend the verification e-mail' })).toBeInTheDocument();
  });
});

describe('verify e-mail', () => {
  it('posts the token exactly once', async () => {
    const { calls } = mockFetch({
      'POST /api/v1/auth/refresh': () => error(401, 'AUTH_INVALID_REFRESH_TOKEN'),
      'POST /api/v1/auth/verify-email': () => json(204),
    });
    renderApp('/verify-email?token=tok-1');
    expect(await screen.findByText(/Your e-mail is verified/)).toBeInTheDocument();
    await waitFor(() => expect(calls.filter((c) => c.path.endsWith('/verify-email'))).toHaveLength(1));
    expect(calls.find((c) => c.path.endsWith('/verify-email'))?.body).toEqual({ token: 'tok-1' });
  });
});
