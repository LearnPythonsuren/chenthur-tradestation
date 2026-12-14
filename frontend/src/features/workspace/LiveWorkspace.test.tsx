import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { setAccessToken } from '../../services/http';
import { FakeHub, quoteDto } from '../../test/fakeHub';
import { json, me, mockFetch, signedInRoutes } from '../../test/mockApi';
import { renderApp } from '../../test/renderApp';
import type { InstrumentDto, ProviderConnectionDto } from '../../types/api';
import { setHubTransportFactory } from './market/liveMarket';

const RELIANCE: InstrumentDto = {
  id: '11111111-1111-4111-8111-111111111111',
  exchangeCode: 'NSE',
  segmentCode: 'CASH',
  symbol: 'RELIANCE',
  name: 'Reliance Industries',
  assetClass: 'Equity',
  instrumentType: 'Equity',
  quoteCurrency: 'INR',
  expiryDate: null,
  strikePrice: null,
  optionType: null,
  lotSize: '1',
  tickSize: null,
  isin: null,
  underlying: null,
  active: true,
  synthetic: false,
};

const connection: ProviderConnectionDto = {
  id: 'c1',
  providerCode: 'GLOBALDATAFEEDS',
  providerName: 'GlobalDataFeeds',
  synthetic: false,
  displayName: 'GDF feed',
  environment: 'Live',
  status: 'Connected',
  desiredState: 'Connected',
  settings: { endpoint: 'wss://feed.example.test:443' },
  credentialHints: { apiKey: '…0001' },
  credentialsUpdatedAt: '2026-12-13T09:00:00Z',
  selectedSegments: {},
  lastTest: null,
  lastConnectedAt: '2026-12-14T03:45:00Z',
  lastDisconnectedAt: null,
  lastError: null,
  createdAt: '2026-12-13T09:00:00Z',
  updatedAt: '2026-12-14T03:45:00Z',
};

let hub: FakeHub;

beforeEach(() => {
  localStorage.clear();
  hub = new FakeHub();
  setHubTransportFactory(() => hub);
});

afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
  setAccessToken(null);
});

function openLiveWorkspace() {
  const api = mockFetch({
    ...signedInRoutes(me()),
    'GET /api/v1/provider-connections': () => json(200, [connection]),
    'GET /api/v1/instruments/search': ({ url }) =>
      json(200, { items: url.includes('q=REL') ? [RELIANCE] : [], truncated: false }),
    'GET /api/v1/instruments': () => json(200, [RELIANCE]),
  });
  renderApp('/');
  return api;
}

describe('trading workspace with a live data connection', () => {
  it('searches entitled instruments and streams their quotes without simulating anything', async () => {
    const user = userEvent.setup();
    openLiveWorkspace();
    const watchlist = await screen.findByRole('region', { name: /^Watchlist/ });
    expect(within(watchlist).queryByText('DEMO')).not.toBeInTheDocument();
    await waitFor(() => expect(within(watchlist).getByRole('status')).toHaveTextContent('Live'));

    await user.type(within(watchlist).getByRole('combobox', { name: 'Search instruments' }), 'REL');
    await user.click(await within(watchlist).findByRole('option', { name: /RELIANCE/ }));

    const tile = await within(watchlist).findByRole('article', { name: 'RELIANCE, NSE CASH' });
    await waitFor(() => expect(hub.calls('Subscribe')).toEqual([[[RELIANCE.id]]]));
    expect(within(tile).getByText('Subscribed. Waiting for the first quote.')).toBeInTheDocument();

    hub.emit(
      'quote',
      quoteDto({
        instrumentId: RELIANCE.id,
        last: '2950.35',
        previousClose: '2900',
        quality: ['NoExchangeTimestamp', 'NoSequenceNumber', 'Delayed'],
        receivedAtUtc: new Date().toISOString(),
      }),
    );
    expect(await within(tile).findByText('2,950.35')).toBeInTheDocument();
    expect(within(tile).getByText('No exchange time')).toBeInTheDocument();
    expect(within(tile).getByText(/^Recv /)).toBeInTheDocument();
    expect(within(tile).getByText('DELAYED')).toBeInTheDocument();
    expect(within(tile).getByText('+1.74%')).toBeInTheDocument();
    // Quotes only: no order buttons until paper trading exists.
    expect(within(tile).queryByRole('button', { name: /^(Buy|Sell) / })).not.toBeInTheDocument();
    const ticket = screen.getByRole('region', { name: /^Order ticket/ });
    expect(within(ticket).getByText('Order entry is unavailable')).toBeInTheDocument();

    const saved = localStorage.getItem('ts.watchlists.v1:t1:u1');
    expect(saved).toContain(RELIANCE.id);

    await user.click(within(tile).getByRole('button', { name: 'Remove RELIANCE from list' }));
    await waitFor(() => expect(hub.calls('Unsubscribe')).toEqual([[[RELIANCE.id]]]));
  });

  it('shows why the server refused an instrument', async () => {
    localStorage.setItem(
      'ts.watchlists.v1:t1:u1',
      JSON.stringify([{ id: 'main', name: 'Main', instrumentIds: [RELIANCE.id] }]),
    );
    hub.respond = (ids) => ({
      accepted: [],
      snapshots: [],
      rejected: ids.map((id) => ({
        instrumentId: id,
        code: 'NOT_ENTITLED',
        message: 'Your data connection is not entitled to NSE CASH.',
      })),
      subscribed: 0,
      limit: 200,
    });
    openLiveWorkspace();
    const watchlist = await screen.findByRole('region', { name: /^Watchlist/ });
    const tile = await within(watchlist).findByRole('article', { name: 'RELIANCE, NSE CASH' });
    expect(await within(tile).findByText('Your data connection is not entitled to NSE CASH.')).toBeInTheDocument();
    expect(within(tile).queryByText(/\d,\d{3}\.\d\d/)).not.toBeInTheDocument();
  });

  it('reports feed health in the status panel', async () => {
    openLiveWorkspace();
    const status = await screen.findByRole('region', { name: /^Account & connections/ });
    await waitFor(() => expect(within(status).getByText(/Quote stream: Live/)).toBeInTheDocument());
    hub.emit('feedStatus', {
      providerConnectionId: 'c1',
      providerCode: 'GLOBALDATAFEEDS',
      state: 'Stale',
      lastEventAtUtc: '2026-12-14T04:00:00Z',
      subscriptions: 3,
      pendingSubscriptions: 0,
      staleInstruments: 2,
      sequenceGaps: 0,
      notice: 'The provider reported a notice.',
      atUtc: '2026-12-14T04:00:05Z',
    });
    expect(await within(status).findByText(/GDF feed/)).toBeInTheDocument();
    expect(within(status).getByText(/Stale/)).toBeInTheDocument();
    expect(within(status).getByText(/2 quiet/)).toBeInTheDocument();
  });
});
