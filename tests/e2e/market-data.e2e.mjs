// Phase 3 deliverable: live authorized quotes in the dashboard.
// A Mock connection (synthetic, clearly labelled) is connected through the real market-data worker; the
// workspace searches the instrument master, subscribes through the realtime hub (WebSocket via nginx) and
// shows quotes that keep changing, with their receive time and no invented exchange time.
// Needs TS_MOCK_PROVIDER_ENABLED=true (the default).
import path from 'node:path';
import { chromium } from 'playwright';
import { BASE_URL, ok, registerAndSignIn } from './lib.mjs';

const screenshots = process.env.E2E_SCREENSHOTS;
const feedName = 'E2E live feed';
const PRICE = /^\d{1,3}(,\d{2,3})*\.\d{2,}$/;

const browser = await chromium.launch();
const problems = [];
try {
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: screenshots ? 2 : 1 });
  const page = await context.newPage();
  page.on('console', (m) => m.type() === 'error' && !/status of (401|429)/.test(m.text()) && problems.push(`console: ${m.text()}`));
  page.on('pageerror', (e) => problems.push(`page error: ${e.message}`));
  const sockets = [];
  page.on('websocket', (ws) => sockets.push(new URL(ws.url()).pathname));
  const shot = async (file) => screenshots && page.screenshot({ path: path.join(screenshots, file) });

  await registerAndSignIn(page, 'e2e-market');
  ok('signed in');

  // Before any connection: no search, no prices.
  const watchlist = page.getByRole('region', { name: /^Watchlist/ });
  await watchlist.getByText(/need a market-data connection/).waitFor();
  ok('without a data connection the watchlist offers nothing to price');

  await page.goto(`${BASE_URL}/data-connections/new?provider=MOCK`);
  const form = page.getByRole('form', { name: 'New data connection' });
  await form.getByLabel('Name', { exact: true }).fill(feedName);
  await form.getByLabel('API key', { exact: true }).fill(`mock_e2e_${Date.now()}`);
  await form.getByLabel('API secret', { exact: true }).fill(`e2e-secret-${Date.now()}`);
  await form.getByRole('button', { name: 'Save connection' }).click();
  await page.getByRole('button', { name: 'Test connection' }).click();
  await page.getByText(/Test passed in \d+ ms/).waitFor();
  await page.getByRole('button', { name: 'Connect', exact: true }).click();
  await page.getByRole('region', { name: 'Session health' }).locator('.badge', { hasText: 'Connected' }).waitFor({ timeout: 30_000 });
  ok('Mock connection tested and connected by the market-data worker');

  await page.goto(`${BASE_URL}/`);
  await watchlist.getByRole('status').getByText('Live').waitFor({ timeout: 30_000 });
  ok('realtime hub connected');

  // The instrument master is filled from the connection's own instrument list.
  const search = watchlist.getByRole('combobox', { name: 'Search instruments' });
  for (let attempt = 0; ; attempt++) {
    await search.fill('ALPHA');
    const option = watchlist.getByRole('option', { name: /^EQ ALPHA/ });
    if (await option.waitFor({ timeout: 5_000 }).then(() => true, () => false)) {
      await option.click();
      break;
    }
    if (attempt === 6) throw new Error('ALPHA never appeared in the instrument search');
    await search.fill('');
  }
  const tile = watchlist.getByRole('article', { name: 'ALPHA, MOCK CASH' });
  const last = tile.locator('.tile-last strong');
  await last.waitFor({ timeout: 30_000 });
  const first = (await last.innerText()).trim();
  if (!PRICE.test(first)) throw new Error(`unexpected price text "${first}"`);
  await tile.getByText('SYNTHETIC', { exact: true }).waitFor();
  await tile.getByText('No exchange time').waitFor();
  await tile.getByText(/^Recv \d\d:\d\d:\d\d$/).waitFor();
  ok(`ALPHA quote arrived (${first}), labelled SYNTHETIC, with receive time and no invented exchange time`);

  const firstRecv = await tile.getByText(/^Recv /).innerText();
  await page.waitForFunction(
    ([selector, before]) => [...document.querySelectorAll(selector)].some((el) => el.textContent?.startsWith('Recv') && el.textContent !== before),
    ['article[aria-label="ALPHA, MOCK CASH"] .tile-foot span', firstRecv],
    { timeout: 20_000 },
  );
  ok('quotes keep streaming');
  if (await tile.getByRole('button', { name: /^(Buy|Sell) / }).count()) throw new Error('order buttons shown on a live tile');

  await search.fill('MOCK50');
  await watchlist.getByRole('option', { name: /^IN MOCK50 / }).click();
  const strip = page.getByLabel('Market summary');
  await strip.getByText('Mock 50 Index (synthetic)').waitFor({ timeout: 30_000 });
  await strip.getByText('SYNTHETIC').first().waitFor();
  ok('index instrument shows in the index strip, labelled SYNTHETIC');

  // Adding to the list must not interrupt instruments already on it.
  const recvAfterAdd = await tile.getByText(/^Recv /).innerText();
  await page.waitForFunction(
    ([selector, before]) => [...document.querySelectorAll(selector)].some((el) => el.textContent?.startsWith('Recv') && el.textContent !== before),
    ['article[aria-label="ALPHA, MOCK CASH"] .tile-foot span', recvAfterAdd],
    { timeout: 20_000 },
  );
  if (await watchlist.getByText('GAP', { exact: true }).count()) throw new Error('a sequence gap is reported on an unbroken mock stream');
  ok('ALPHA keeps streaming after MOCK50 is added, and no false sequence gap is reported');

  const status = page.getByRole('region', { name: /^Account & connections/ });
  await status.getByText(/Quote stream: Live/).waitFor();
  await status.getByText(new RegExp(`${feedName}: (Connected|Stale)`)).waitFor({ timeout: 30_000 });
  ok('status panel reports the stream and the feed');
  await shot('20-workspace-live-quotes.png');

  if (!sockets.some((p) => p === '/hubs/market')) throw new Error('no WebSocket to /hubs/market was opened');
  ok('quotes arrive over a WebSocket on the same origin');

  await page.reload();
  await tile.locator('.tile-last strong').waitFor({ timeout: 30_000 });
  ok('after a reload the watchlist and its live quotes come back');

  await page.goto(`${BASE_URL}/data-connections`);
  await page.getByRole('link', { name: feedName, exact: true }).click();
  await page.getByRole('button', { name: 'Disconnect', exact: true }).click();
  await page.getByRole('region', { name: 'Session health' }).locator('.badge', { hasText: 'Disconnected' }).waitFor({ timeout: 30_000 });
  await page.goto(`${BASE_URL}/`);
  await watchlist.getByText(/need a market-data connection/).waitFor({ timeout: 30_000 });
  if (/\d,\d{3}\.\d\d/.test(await watchlist.innerText())) throw new Error('a price is still shown after disconnecting');
  ok('after disconnecting no price is shown');

  await page.goto(`${BASE_URL}/data-connections`);
  await page.getByRole('link', { name: feedName, exact: true }).click();
  await page.getByRole('button', { name: 'Delete…' }).click();
  await page.getByRole('button', { name: `Delete “${feedName}”` }).click();
  await page.getByText('No data connections yet.').waitFor();
  ok('connection deleted');

  if (problems.length > 0) throw new Error(problems.join('\n'));
  ok('no browser console errors (including Content-Security-Policy)');
} finally {
  await browser.close();
}
