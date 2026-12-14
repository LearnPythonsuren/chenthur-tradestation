// Phase 2 deliverable: a client securely connects and tests an authorized provider (quotes: market-data.e2e.mjs).
// Uses the synthetic Mock provider (the stack must run with TS_MOCK_PROVIDER_ENABLED=true, the default)
// and the real market-data worker. Fails if a secret ever appears in an API response or on screen.
import path from 'node:path';
import { chromium } from 'playwright';
import { BASE_URL, ok, registerAndSignIn } from './lib.mjs';

const screenshots = process.env.E2E_SCREENSHOTS;
const apiKey = `mock_e2e_${Date.now()}_k7q2`;
const apiSecret = `e2e-secret-${Date.now()}-x9`;
const feedName = 'E2E feed';

const browser = await chromium.launch();
const problems = [];
try {
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 } });
  const page = await context.newPage();
  page.on('console', (m) => m.type() === 'error' && !/status of (401|429)/.test(m.text()) && problems.push(`console: ${m.text()}`));
  page.on('pageerror', (e) => problems.push(`page error: ${e.message}`));
  const shot = async (file) => screenshots && page.screenshot({ path: path.join(screenshots, file), fullPage: true });
  // Every API response body is checked for the secrets.
  const leaks = [];
  page.on('response', async (r) => {
    if (!new URL(r.url()).pathname.startsWith('/api/')) return;
    const body = await r.text().catch(() => '');
    if (body.includes(apiKey) || body.includes(apiSecret)) leaks.push(new URL(r.url()).pathname);
  });

  await registerAndSignIn(page, 'e2e-data');
  ok('signed in');

  await page.goto(`${BASE_URL}/data-connections`);
  await page.getByRole('heading', { name: 'Data Connections' }).waitFor();
  const gdf = page.getByRole('listitem', { name: 'GlobalDataFeeds' });
  await gdf.getByText('Unverified', { exact: true }).waitFor();
  await gdf.getByText(/not yet tested against their live service/).waitFor();
  ok('GlobalDataFeeds is listed as unverified, with the reason');
  await shot('10-data-connections-empty.png');

  await page.getByRole('link', { name: 'Add connection' }).click();
  const form = page.getByRole('form', { name: 'New data connection' });
  await form.getByRole('radio', { name: /Mock provider/ }).check();
  await form.getByLabel('Name', { exact: true }).fill(feedName);
  await form.getByLabel('API key', { exact: true }).fill(apiKey);
  await form.getByLabel('API secret', { exact: true }).fill(apiSecret);
  if ((await form.getByLabel('API key', { exact: true }).getAttribute('type')) !== 'password') throw new Error('API key input is not masked');
  await shot('11-add-connection.png');
  await form.getByRole('button', { name: 'Save connection' }).click();
  await page.getByText(/Connection saved\. Test it/).waitFor();
  await page.getByText(`Stored (ends ${apiKey.slice(-4)})`).waitFor();
  ok('connection saved; only a masked hint of the key is shown');

  await page.getByRole('button', { name: 'Test connection' }).click();
  await page.getByText(/Test passed in \d+ ms\. The provider reported \d+ entitlements\./).waitFor();
  await page.getByRole('region', { name: 'Entitlements' }).getByText('Option Chain').first().waitFor();
  ok('test passed; entitlements recorded');

  await page.getByRole('button', { name: 'Connect', exact: true }).click();
  const healthCard = page.getByRole('region', { name: 'Session health' });
  await healthCard.locator('.badge', { hasText: 'Connected' }).waitFor({ timeout: 30_000 });
  // Heartbeats from the real worker: the message count must rise above zero.
  await page.waitForFunction(
    () => {
      const dts = [...document.querySelectorAll('dl.kv dt')];
      const dt = dts.find((d) => d.textContent === 'Messages this session');
      return dt && Number((dt.nextElementSibling?.textContent ?? '0').replace(/\D/g, '')) > 0;
    },
    null,
    { timeout: 30_000 },
  );
  ok('the market-data worker opened the session and reports heartbeats');
  await shot('12-connection-connected.png');

  await page.goto(`${BASE_URL}/`);
  await page.getByRole('banner').getByText(`Data: ${feedName} connected`).waitFor();
  await page.getByText(/This list is empty/).waitFor();
  if (/₹\s?\d/.test(await page.locator('main').innerText())) throw new Error('a price is shown without quotes');
  ok('workspace reports the open session and shows no prices until instruments are watched');
  await shot('13-workspace-connected.png');

  await page.goto(`${BASE_URL}/data-connections`);
  await page.getByRole('link', { name: feedName, exact: true }).click();
  await page.getByRole('button', { name: 'Disconnect', exact: true }).click();
  await page.getByRole('region', { name: 'Session health' }).locator('.badge', { hasText: 'Disconnected' }).waitFor({ timeout: 30_000 });
  ok('disconnected');

  await page.getByRole('button', { name: 'Delete…' }).click();
  await page.getByRole('button', { name: `Delete “${feedName}”` }).click();
  await page.getByText('No data connections yet.').waitFor();
  ok('deleted');

  const html = await page.content();
  if (html.includes(apiKey) || html.includes(apiSecret)) throw new Error('a secret is in the page');
  if (leaks.length > 0) throw new Error(`secret returned by: ${[...new Set(leaks)].join(', ')}`);
  ok('no API response and no page ever contained the secrets');
  if (problems.length > 0) throw new Error(problems.join('\n'));
  ok('no browser console errors');
} finally {
  await browser.close();
}
