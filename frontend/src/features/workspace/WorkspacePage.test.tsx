import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { setAccessToken } from '../../services/http';
import { me, mockFetch, signedInRoutes, systemInfo } from '../../test/mockApi';
import { renderApp } from '../../test/renderApp';

beforeEach(() => localStorage.clear());
afterEach(() => {
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
  setAccessToken(null);
});

async function openDemoWorkspace() {
  mockFetch(signedInRoutes(me(), systemInfo({ demoMode: true })));
  renderApp('/');
  // Demo mode starts once the server's system info arrives.
  await screen.findByRole('form', { name: /^Order ticket for/ });
  return screen.getByRole('region', { name: /^Order ticket/ });
}

describe('trading workspace in demo mode', () => {
  it('simulates an order from the watchlist through the ticket to positions and funds', async () => {
    const user = userEvent.setup();
    await openDemoWorkspace();
    const watchlist = screen.getByRole('region', { name: /^Watchlist/ });
    await user.click(within(watchlist).getByRole('button', { name: /^Buy DEMOBANK/ }));

    const ticket = screen.getByRole('region', { name: /^Order ticket/ });
    expect(within(ticket).getByRole('form', { name: 'Order ticket for DEMOBANK' })).toBeInTheDocument();
    expect(within(ticket).getByRole('radio', { name: /BUY/ })).toHaveAttribute('aria-checked', 'true');
    expect(within(ticket).getByText(/Never sent to a broker/)).toBeInTheDocument();
    await user.click(within(ticket).getByRole('button', { name: 'BUY' }));
    expect(within(ticket).getByRole('status')).toHaveTextContent(/Buy 1 DEMOBANK filled at [\d,]+\.\d\d \(simulated\)/);

    const blotter = screen.getByRole('region', { name: /^Positions & orders/ });
    expect(within(blotter).getByRole('tab', { name: 'Positions (1)' })).toBeInTheDocument();
    expect(within(blotter).getByRole('row', { name: /DEMOBANK Long 1/ })).toBeInTheDocument();
    const funds = screen.getByRole('region', { name: /^Funds & margin/ });
    expect(within(funds).getByRole('meter', { name: 'Margin utilisation' })).toBeInTheDocument();
    expect(within(screen.getByRole('banner')).getByText('Equity')).toBeInTheDocument();
  });

  it('rejects prices off the tick grid with a reason', async () => {
    const user = userEvent.setup();
    const ticket = await openDemoWorkspace();
    await user.click(within(ticket).getByRole('radio', { name: 'Limit' }));
    const price = within(ticket).getByLabelText('Limit price');
    await user.clear(price);
    await user.type(price, '100.03');
    await user.click(within(ticket).getByRole('button', { name: 'SELL' }));
    expect(within(ticket).getByRole('status')).toHaveTextContent(
      'Rejected: Price must be a multiple of the tick size (0.05).',
    );
  });

  it('locks trading from the toolbar', async () => {
    const user = userEvent.setup();
    const ticket = await openDemoWorkspace();
    await user.click(screen.getByRole('button', { name: /Lock trading/ }));
    expect(within(ticket).getByRole('button', { name: 'BUY' })).toBeDisabled();
    expect(within(ticket).getByRole('button', { name: 'SELL' })).toBeDisabled();
    expect(within(ticket).getByText(/Trading is locked/)).toBeInTheDocument();
  });

  it('closes a panel, adds it back, and remembers the layout', async () => {
    const user = userEvent.setup();
    await openDemoWorkspace();
    await user.click(screen.getByRole('button', { name: /^Close Market depth/ }));
    expect(screen.queryByRole('region', { name: /^Market depth/ })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: /Add widget/ }));
    expect(screen.getByRole('menuitem', { name: /Market breadth/ })).toBeDisabled();
    await user.click(screen.getByRole('menuitem', { name: 'Market depth' }));
    expect(screen.getByRole('region', { name: /^Market depth/ })).toBeInTheDocument();
    const saved = Object.keys(localStorage).find((k) => k.startsWith('ts.workspaces.v1:'));
    expect(saved && localStorage.getItem(saved)).toContain('"depth"');
  });

  it('resizes columns from the keyboard', async () => {
    const user = userEvent.setup();
    await openDemoWorkspace();
    const [splitter] = screen.getAllByRole('separator', { name: 'Resize columns' });
    if (!splitter) throw new Error('no splitter');
    const before = Number(splitter.getAttribute('aria-valuenow'));
    splitter.focus();
    await user.keyboard('{ArrowRight}{ArrowRight}');
    expect(Number(splitter.getAttribute('aria-valuenow'))).toBe(before + 4);
  });

  it('adds and renames workspaces', async () => {
    const user = userEvent.setup();
    await openDemoWorkspace();
    await user.click(screen.getByRole('button', { name: 'New workspace' }));
    const tab = screen.getByRole('tab', { name: 'Workspace 3' });
    expect(tab).toHaveAttribute('aria-selected', 'true');
    await user.dblClick(tab);
    const input = screen.getByRole('textbox', { name: 'Workspace name' });
    await user.clear(input);
    await user.type(input, 'Intraday{Enter}');
    expect(screen.getByRole('tab', { name: 'Intraday' })).toBeInTheDocument();
  });
});
