import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { setAccessToken } from '../../services/http';
import { error, json, me, mockFetch, signedInRoutes, type Handler } from '../../test/mockApi';
import { renderApp } from '../../test/renderApp';
import type {
  ProviderCapabilitiesDto,
  ProviderConnectionDto,
  ProviderConnectionHealthDto,
  ProviderDto,
  ProviderEntitlementDto,
} from '../../types/api';

afterEach(() => {
  vi.unstubAllGlobals();
  setAccessToken(null);
});

const BASE = '/api/v1/provider-connections';

const mockProvider: ProviderDto = {
  code: 'MOCK',
  displayName: 'Mock provider (synthetic)',
  type: 'MarketData',
  description: 'A simulator for trying the connection flow.',
  availability: 'Available',
  availabilityNote: null,
  testRequiresDisconnect: false,
  enabled: true,
  synthetic: true,
  documentationUrl: null,
  environments: ['Sandbox'],
  fields: [
    { key: 'apiKey', label: 'API key', kind: 'secret', required: true, minLength: 5, maxLength: 200, help: null },
    { key: 'apiSecret', label: 'API secret', kind: 'secret', required: true, minLength: 8, maxLength: 200, help: null },
    { key: 'clientId', label: 'Client ID', kind: 'text', required: false, minLength: null, maxLength: 64, help: null },
  ],
};

const planned: ProviderDto = {
  code: 'PLANNED',
  displayName: 'Planned vendor',
  type: 'MarketData',
  description: 'A provider without an adapter yet.',
  availability: 'DocumentationRequired',
  testRequiresDisconnect: false,
  availabilityNote: 'Not available yet. Building this adapter needs official API documentation and test credentials.',
  enabled: false,
  synthetic: false,
  documentationUrl: null,
  environments: [],
  fields: [],
};

const gdf: ProviderDto = {
  code: 'GLOBALDATAFEEDS',
  displayName: 'GlobalDataFeeds',
  type: 'MarketData',
  description: 'Indian exchange data over the vendor WebSocket API.',
  availability: 'Unverified',
  testRequiresDisconnect: true,
  availabilityNote: 'Built from the public documentation and not yet tested against their live service.',
  enabled: true,
  synthetic: false,
  documentationUrl: null,
  environments: ['Live'],
  fields: [
    {
      key: 'endpoint',
      label: 'WebSocket address',
      kind: 'text',
      required: true,
      minLength: 8,
      maxLength: 200,
      help: 'The address and port the vendor emailed you.',
    },
    { key: 'apiKey', label: 'API key', kind: 'secret', required: true, minLength: 8, maxLength: 200, help: null },
  ],
};

const capabilities: ProviderCapabilitiesDto = {
  providerCode: 'MOCK',
  synthetic: true,
  dataTypes: ['Quote', 'LastTradedPrice', 'OptionChain'],
  exchanges: [
    {
      code: 'MOCK',
      name: 'Mock exchange',
      segments: [
        { code: 'CASH', name: 'Cash', dataTypes: ['Quote'] },
        { code: 'FO', name: 'Futures & options', dataTypes: ['OptionChain'] },
      ],
    },
  ],
  limits: { maxSessionsPerConnection: 1, maxSubscriptions: 200, maxSubscriptionsPerRequest: 50, requestsPerSecond: 5 },
  supportsMultiplexedSession: true,
  providesExchangeTimestamps: false,
  providesSequenceNumbers: true,
};

const connection = (overrides: Partial<ProviderConnectionDto> = {}): ProviderConnectionDto => ({
  id: 'c1',
  providerCode: 'MOCK',
  providerName: 'Mock provider (synthetic)',
  synthetic: true,
  displayName: 'Primary feed',
  environment: 'Sandbox',
  status: 'Untested',
  desiredState: 'Disconnected',
  settings: { clientId: 'client-7' },
  credentialHints: { apiKey: '…0001', apiSecret: '' },
  credentialsUpdatedAt: '2026-12-13T09:00:00Z',
  selectedSegments: {},
  lastTest: null,
  lastConnectedAt: null,
  lastDisconnectedAt: null,
  lastError: null,
  createdAt: '2026-12-13T09:00:00Z',
  updatedAt: '2026-12-13T09:00:00Z',
  ...overrides,
});

const health = (overrides: Partial<ProviderConnectionHealthDto> = {}): ProviderConnectionHealthDto => ({
  connectionId: 'c1',
  status: 'Untested',
  desiredState: 'Disconnected',
  waitingForWorker: false,
  stale: false,
  staleAfterSeconds: 30,
  lastHeartbeatAt: null,
  heartbeatAgeSeconds: null,
  lastConnectedAt: null,
  lastDisconnectedAt: null,
  eventsReceived: 0,
  lastEventAt: null,
  reconnectAttempts: 0,
  nextRetryAt: null,
  lastError: null,
  rateLimit: null,
  lastTest: null,
  accountCapabilities: null,
  checkedAt: '2026-12-13T09:00:00Z',
  ...overrides,
});

const passedTest = { testedAt: '2026-12-13T09:05:00Z', succeeded: true, errorCode: null, message: null, latencyMs: 12 };

const entitlement = (dataType: string, segmentCode = 'CASH'): ProviderEntitlementDto => ({
  id: `${segmentCode}-${dataType}`,
  exchangeCode: 'MOCK',
  segmentCode,
  dataType,
  status: 'Active',
  validFrom: '2026-12-13T09:05:00Z',
  validTo: null,
  source: 'ProviderReported',
  verifiedAt: '2026-12-13T09:05:00Z',
  effective: true,
});

function routes(state: { list?: ProviderConnectionDto[]; health?: ProviderConnectionHealthDto } = {}, role = me()) {
  const current = state.list?.[0] ?? connection();
  const handlers: Record<string, Handler> = {
    ...signedInRoutes(role),
    'GET /api/v1/providers': () => json(200, [mockProvider, gdf, planned]),
    'GET /api/v1/providers/MOCK/capabilities': () => json(200, capabilities),
    [`GET ${BASE}`]: () => json(200, state.list ?? []),
    [`GET ${BASE}/c1`]: () => json(200, current),
    [`GET ${BASE}/c1/health`]: () => json(200, state.health ?? health({ status: current.status })),
    [`GET ${BASE}/c1/entitlements`]: () => json(200, []),
  };
  return handlers;
}

describe('Data Connections list', () => {
  it('shows connections, plan usage and providers, labelling unverified and planned ones', async () => {
    mockFetch(routes({ list: [connection({ status: 'Verified', lastTest: passedTest })] }));
    renderApp('/data-connections');
    expect(await screen.findByRole('heading', { name: 'Data Connections' })).toBeInTheDocument();
    expect(screen.getByText(/can never place orders/)).toBeInTheDocument();
    const table = await screen.findByRole('table');
    expect(within(table).getByRole('link', { name: 'Primary feed' })).toHaveAttribute('href', '/data-connections/c1');
    expect(within(table).getByText('Verified')).toBeInTheDocument();
    expect(within(table).getByText('SYNTHETIC')).toBeInTheDocument();

    const plannedCard = await screen.findByRole('listitem', { name: 'Planned vendor' });
    expect(within(plannedCard).getByText('Not available yet', { selector: '.badge' })).toBeInTheDocument();
    expect(within(plannedCard).getByText(/needs official API documentation/)).toBeInTheDocument();
    expect(within(plannedCard).queryByRole('link', { name: /Connect/ })).not.toBeInTheDocument();
    const gdfCard = screen.getByRole('listitem', { name: 'GlobalDataFeeds' });
    expect(within(gdfCard).getByText('Unverified', { selector: '.badge' })).toBeInTheDocument();
    expect(within(gdfCard).getByText(/not yet tested against their live service/)).toBeInTheDocument();
    expect(within(gdfCard).getByRole('link', { name: 'Connect GlobalDataFeeds' })).toBeInTheDocument();
    const mockCard = screen.getByRole('listitem', { name: 'Mock provider (synthetic)' });
    expect(within(mockCard).getByRole('link', { name: /Connect Mock/ })).toHaveAttribute(
      'href',
      '/data-connections/new?provider=MOCK',
    );
  });

  it('hides every change for roles that may only view', async () => {
    mockFetch(routes({ list: [connection()] }, me({ tenantRole: 'ReadOnly' })));
    renderApp('/data-connections');
    expect(await screen.findByText(/Your role \(ReadOnly\) can view data connections/)).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Add connection' })).not.toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /Connect Mock/ })).not.toBeInTheDocument();
  });
});

describe('Adding a connection', () => {
  it('sends secrets write-only in their own group and opens the new connection', async () => {
    const user = userEvent.setup();
    const created = connection();
    const { calls } = mockFetch({
      ...routes({ list: [created] }),
      [`POST ${BASE}`]: () => json(201, created),
    });
    renderApp('/data-connections/new?provider=MOCK');
    const form = await screen.findByRole('form', { name: 'New data connection' });
    expect(within(form).getByRole('radio', { name: /Planned vendor/ })).toBeDisabled();
    expect(within(form).getByRole('radio', { name: /GlobalDataFeeds.*Unverified/ })).toBeEnabled();
    expect(within(form).getByText(/never delivers real market data/)).toBeInTheDocument();

    const apiKey = within(form).getByLabelText('API key');
    const apiSecret = within(form).getByLabelText('API secret');
    expect(apiKey).toHaveAttribute('type', 'password');
    expect(apiSecret).toHaveAttribute('type', 'password');
    expect(apiKey).toHaveAttribute('autocomplete', 'new-password');
    expect(apiKey).toHaveValue('');

    await user.clear(within(form).getByLabelText('Name'));
    await user.type(within(form).getByLabelText('Name'), 'Primary feed');
    await user.type(apiKey, 'mock_valid_key_0001');
    await user.type(within(form).getByLabelText('Client ID (optional)'), ' client-7 ');
    await user.click(within(form).getByRole('button', { name: 'Save connection' }));
    // Client-side check first: the secret is missing, so nothing is sent.
    expect(await within(form).findByText('API secret is required.')).toBeInTheDocument();
    expect(calls.filter((c) => c.method === 'POST' && c.path === BASE)).toHaveLength(0);

    await user.type(apiSecret, 'secret-value-123');
    await user.click(within(form).getByRole('button', { name: 'Save connection' }));
    expect(await screen.findByText(/Connection saved\. Test it/)).toBeInTheDocument();
    const post = calls.find((c) => c.method === 'POST' && c.path === BASE);
    expect(post?.body).toEqual({
      providerCode: 'MOCK',
      displayName: 'Primary feed',
      environment: 'Sandbox',
      settings: { clientId: 'client-7' },
      secrets: { apiKey: 'mock_valid_key_0001', apiSecret: 'secret-value-123' },
    });
    // The detail page never shows a stored secret.
    expect(document.body.textContent).not.toContain('mock_valid_key_0001');
    expect(document.body.textContent).not.toContain('secret-value-123');
    expect(screen.getByText('Stored (ends 0001)')).toBeInTheDocument();
  });

  it('warns about an unverified adapter and an unencrypted address', async () => {
    const user = userEvent.setup();
    mockFetch(routes());
    renderApp('/data-connections/new?provider=GLOBALDATAFEEDS');
    expect(await screen.findByRole('note')).toHaveTextContent(/not yet tested against their live service/);
    const address = screen.getByLabelText('WebSocket address');
    await user.type(address, 'ws://feed.example.test:4575');
    expect(screen.getByText(/Warning: this address is not encrypted/)).toBeInTheDocument();
    await user.clear(address);
    await user.type(address, 'wss://feed.example.test:4575');
    expect(screen.queryByText(/Warning: this address is not encrypted/)).not.toBeInTheDocument();
  });

  it('shows the server’s field errors without echoing values', async () => {
    const user = userEvent.setup();
    mockFetch({
      ...routes(),
      [`POST ${BASE}`]: () =>
        json(400, {
          error: {
            code: 'VALIDATION_FAILED',
            message: 'Some connection fields are missing or invalid.',
            correlationId: 'corr-9',
            details: { 'secrets.apiKey': ['API key contains characters that are not allowed.'] },
          },
        }),
    });
    renderApp('/data-connections/new?provider=MOCK');
    const form = await screen.findByRole('form', { name: 'New data connection' });
    await user.type(within(form).getByLabelText('API key'), 'mock_valid_key');
    await user.type(within(form).getByLabelText('API secret'), 'secret-value');
    await user.click(within(form).getByRole('button', { name: 'Save connection' }));
    expect(await within(form).findByText('API key contains characters that are not allowed.')).toBeInTheDocument();
    expect(within(form).getByText('corr-9')).toBeInTheDocument();
  });
});

describe('Connection detail', () => {
  it('requires a passing test before Connect, then reports the result', async () => {
    const user = userEvent.setup();
    let current = connection();
    const handlers = routes();
    const { calls } = mockFetch({
      ...handlers,
      [`GET ${BASE}/c1`]: () => json(200, current),
      [`GET ${BASE}/c1/entitlements`]: () =>
        json(200, current.lastTest ? [entitlement('Quote'), entitlement('LastTradedPrice')] : []),
      [`POST ${BASE}/c1/test`]: () => {
        current = connection({ status: 'Verified', lastTest: passedTest });
        return json(200, {
          succeeded: true,
          errorCode: null,
          message: null,
          latencyMs: 12,
          entitlementCount: 2,
          rateLimit: { scope: 'requests/minute', limit: 300, remaining: 299, resetsAt: null },
          connection: current,
        });
      },
      [`POST ${BASE}/c1/connect`]: () => {
        current = connection({ status: 'Connecting', desiredState: 'Connected', lastTest: passedTest });
        return json(202, current);
      },
    });
    renderApp('/data-connections/c1');
    expect(await screen.findByRole('heading', { name: 'Primary feed' })).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Connect' })).toBeDisabled();
    expect(screen.getByText('Connect is available after a successful test.')).toBeInTheDocument();
    // Secrets are only ever shown as masked hints; plain settings are shown.
    expect(screen.getByText('Stored (ends 0001)')).toBeInTheDocument();
    expect(screen.getByText('Stored')).toBeInTheDocument();
    expect(screen.getByText('client-7')).toBeInTheDocument();
    // Capabilities are honest about timestamps.
    expect(await screen.findByText(/Not provided: times shown are when the terminal received/)).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Test connection' }));
    expect(await screen.findByText('Test passed in 12 ms. The provider reported 2 entitlements.')).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole('button', { name: 'Connect' })).toBeEnabled());
    const entitlementsCard = screen.getByRole('region', { name: 'Entitlements' });
    expect(await within(entitlementsCard).findByText('Last Traded Price')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Connect' }));
    expect(await screen.findByRole('button', { name: 'Disconnect' })).toBeInTheDocument();
    expect(calls.filter((c) => c.method === 'POST' && c.path === `${BASE}/c1/connect`)).toHaveLength(1);
  });

  it('reports a failed test with its code and keeps Connect off', async () => {
    const user = userEvent.setup();
    const failed = connection({
      status: 'TestFailed',
      lastTest: {
        testedAt: '2026-12-13T09:05:00Z',
        succeeded: false,
        errorCode: 'PROVIDER_AUTH_FAILED',
        message: 'The provider rejected the API key.',
        latencyMs: 8,
      },
    });
    mockFetch({
      ...routes({ list: [failed] }),
      [`POST ${BASE}/c1/test`]: () =>
        json(200, {
          succeeded: false,
          errorCode: 'PROVIDER_AUTH_FAILED',
          message: 'The provider rejected the API key.',
          latencyMs: 8,
          entitlementCount: 0,
          rateLimit: null,
          connection: failed,
        }),
    });
    renderApp('/data-connections/c1');
    await user.click(await screen.findByRole('button', { name: 'Test connection' }));
    const alert = await screen.findByText(/Test failed: The provider rejected the API key\./);
    expect(alert).toHaveTextContent('PROVIDER_AUTH_FAILED');
    expect(screen.getByRole('button', { name: 'Connect' })).toBeDisabled();
  });

  it('says when no worker has picked the session up, and when the session went quiet', async () => {
    const connecting = connection({ status: 'Connecting', desiredState: 'Connected', lastTest: passedTest });
    mockFetch(
      routes({
        list: [connecting],
        health: health({ status: 'Connecting', desiredState: 'Connected', waitingForWorker: true }),
      }),
    );
    const first = renderApp('/data-connections/c1');
    expect(await screen.findByText(/Waiting for the market-data worker to open the session/)).toBeInTheDocument();
    // Credentials cannot change while a session is active.
    expect(screen.getByRole('button', { name: 'Replace credentials' })).toBeDisabled();
    expect(screen.getByText('Disconnect first to replace the credentials.')).toBeInTheDocument();
    first.unmount();

    const connected = connection({ status: 'Connected', desiredState: 'Connected', lastTest: passedTest });
    mockFetch(
      routes({
        list: [connected],
        health: health({
          status: 'Connected',
          desiredState: 'Connected',
          stale: true,
          lastHeartbeatAt: '2026-12-13T09:10:00Z',
          heartbeatAgeSeconds: 95,
          eventsReceived: 42,
        }),
      }),
    );
    renderApp('/data-connections/c1');
    expect(await screen.findByText(/No report from the market-data worker for over 30 seconds/)).toBeInTheDocument();
    expect(screen.getByText(/\(95 s ago\)/)).toBeInTheDocument();
    expect(screen.getByText('42')).toBeInTheDocument();
  });

  it('keeps Test off while a one-session provider is connected', async () => {
    const live = connection({
      providerCode: 'GLOBALDATAFEEDS',
      providerName: 'GlobalDataFeeds',
      synthetic: false,
      environment: 'Live',
      status: 'Connected',
      desiredState: 'Connected',
      lastTest: passedTest,
    });
    mockFetch(routes({ list: [live] }));
    renderApp('/data-connections/c1');
    await waitFor(() => expect(screen.getByRole('button', { name: 'Test connection' })).toBeDisabled());
    expect(screen.getByText(/allows one session per key, so a test would end the live session/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Disconnect' })).toBeEnabled();
  });

  it('asks for confirmation before deleting', async () => {
    const user = userEvent.setup();
    const { calls } = mockFetch({
      ...routes({ list: [connection()] }),
      [`DELETE ${BASE}/c1`]: () => json(204),
    });
    renderApp('/data-connections/c1');
    await user.click(await screen.findByRole('button', { name: 'Delete…' }));
    expect(calls.some((c) => c.method === 'DELETE')).toBe(false);
    await user.click(screen.getByRole('button', { name: 'Delete “Primary feed”' }));
    expect(await screen.findByRole('heading', { name: 'Data Connections' })).toBeInTheDocument();
    expect(calls.filter((c) => c.method === 'DELETE' && c.path === `${BASE}/c1`)).toHaveLength(1);
  });

  it('shows no management controls to members who may only view', async () => {
    mockFetch(routes({ list: [connection()] }, me({ tenantRole: 'Trader' })));
    renderApp('/data-connections/c1');
    expect(await screen.findByRole('heading', { name: 'Primary feed' })).toBeInTheDocument();
    for (const name of ['Test connection', 'Connect', 'Replace credentials', 'Delete…', 'Save']) {
      expect(screen.queryByRole('button', { name })).not.toBeInTheDocument();
    }
  });

  it('says a connection of another workspace does not exist', async () => {
    mockFetch({ ...routes(), [`GET ${BASE}/c1`]: () => error(404, 'CONNECTION_NOT_FOUND') });
    renderApp('/data-connections/c1');
    expect(await screen.findByRole('heading', { name: 'Data connection not found' })).toBeInTheDocument();
  });
});

describe('Workspace status', () => {
  it('opens the live workspace for a connected session without inventing prices', async () => {
    const live = connection({ status: 'Connected', desiredState: 'Connected', lastTest: passedTest });
    mockFetch(routes({ list: [live] }));
    renderApp('/');
    const banner = await screen.findByRole('banner');
    expect(await within(banner).findByText('Data: Primary feed connected')).toBeInTheDocument();
    expect(within(banner).queryByText('No data connection')).not.toBeInTheDocument();
    // Live mode: an empty watchlist and honest placeholders, never a price that did not come from the feed.
    expect(await screen.findByText(/Indices: add index instruments/)).toBeInTheDocument();
    expect(screen.getByText(/This list is empty/)).toBeInTheDocument();
    expect(screen.getAllByText('Charts arrive in Phase 4').length).toBeGreaterThan(0);
    expect(screen.getByText('No order book yet')).toBeInTheDocument();
    expect(screen.queryByText('DEMO')).not.toBeInTheDocument();
    expect(document.body.textContent).not.toMatch(/₹\s?\d/);
  });
});
