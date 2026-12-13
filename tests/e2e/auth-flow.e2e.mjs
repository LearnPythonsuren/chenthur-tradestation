// Browser journey through Phase 1: register, verify e-mail, sign in, session restore, MFA
// enrolment and MFA sign-in, licence, audit log, theme and a planned module page.
// Fails on any browser console error (CSP violations included) or unexpected 401.
import path from 'node:path';
import { chromium } from 'playwright';
import { BASE_URL, PASSWORD, currentStep, findMailLink, ok, submitPastRateLimit, totp, uniqueEmail } from './lib.mjs';

const screenshots = process.env.E2E_SCREENSHOTS; // optional folder for screenshots
const email = uniqueEmail('e2e');
const name = 'Asha Iyer';

const browser = await chromium.launch();
const problems = [];
try {
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 } });
  const page = await context.newPage();
  const unauthorized = [];
  page.on('response', (r) => r.status() === 401 && unauthorized.push(new URL(r.url()).pathname));
  // Chromium logs each failed fetch as a console error; 401s are checked separately below.
  page.on('console', (m) => m.type() === 'error' && !/status of (401|429)/.test(m.text()) && problems.push(`console: ${m.text()}`));
  page.on('pageerror', (e) => problems.push(`page error: ${e.message}`));
  const shot = async (file) => screenshots && page.screenshot({ path: path.join(screenshots, file) });

  await page.goto(`${BASE_URL}/register`);
  await page.getByLabel('Your name').fill(name);
  await page.getByLabel('E-mail').fill(email);
  await page.getByLabel('Password').fill(PASSWORD);
  await page.getByLabel('Workspace name (optional)').fill('Iyer Capital');
  await page.getByRole('checkbox').check();
  await submitPastRateLimit(
    page,
    page.getByRole('button', { name: 'Create account' }),
    page.getByRole('heading', { name: 'Check your e-mail' }),
  );
  ok('registered');

  const link = await findMailLink(email, 'verify-email');
  await submitPastRateLimit(
    page,
    () => page.goto(`${BASE_URL}${link.pathname}${link.search}`),
    page.getByText('Your e-mail is verified'),
  );
  ok(`verification link accepted (e-mail pointed at ${link.host})`);

  await page.goto(`${BASE_URL}/login`);
  await page.getByLabel('E-mail').fill(email);
  await page.getByLabel('Password').fill(PASSWORD);
  await submitPastRateLimit(page, page.getByRole('button', { name: 'Sign in' }), page.getByRole('tab', { name: 'Trading board' }));
  await page.getByText('Server connected').waitFor();
  await page.getByText('Professional').first().waitFor();
  ok('signed in to the trading workspace; trial licence shown');
  const demo = await page.getByRole('banner').getByText('DEMO', { exact: true }).isVisible();
  if (demo) {
    await page.getByText('Simulated values. Not market data.').waitFor();
    ok('demo mode: simulated panels carry DEMO labels');
  } else {
    await page.getByText('Order entry is unavailable').waitFor();
    const text = await page.locator('main').innerText();
    if (/\u20b9\s?\d/.test(text)) throw new Error('a rupee amount is shown without any account or data connection');
    ok('no data connection: panels say so and show no prices or balances');
  }
  await shot('01-workspace.png');

  // The access token lives in memory only; a reload must restore the session from the cookie.
  await page.reload();
  await page.getByRole('tab', { name: 'Trading board' }).waitFor();
  const cookie = (await context.cookies()).find((c) => c.name === 'ts_rt');
  if (!cookie?.httpOnly || cookie.sameSite !== 'Strict' || cookie.path !== '/api/v1/auth') {
    throw new Error(`refresh cookie is not hardened: ${JSON.stringify(cookie)}`);
  }
  const storage = await page.evaluate(() => JSON.stringify({ ...localStorage }) + JSON.stringify({ ...sessionStorage }));
  if (/eyJ|access|refresh/i.test(storage)) throw new Error(`token-like value in web storage: ${storage}`);
  ok('reload restored the session from the HttpOnly SameSite=Strict cookie; no tokens in web storage');

  await page.goto(`${BASE_URL}/settings/security`);
  await page.getByRole('button', { name: 'Set up' }).click();
  const secret = (await page.locator('[aria-label="Setup key"]').textContent()).replace(/\s/g, '');
  const enrolledStep = currentStep();
  await page.getByLabel('Authentication code').fill(totp(secret, enrolledStep));
  await page.getByRole('button', { name: 'Verify and turn on' }).click();
  await page.getByRole('heading', { name: 'Save your recovery codes' }).waitFor();
  const codes = await page.locator('[aria-label="Recovery codes"] span').count();
  if (codes !== 10) throw new Error(`expected 10 recovery codes, saw ${codes}`);
  ok('MFA enrolled; 10 recovery codes shown once');
  await shot('02-mfa-recovery-codes.png');
  await page.getByRole('button', { name: 'I have saved them' }).click();
  await page.getByText('On', { exact: true }).waitFor();

  await page.getByRole('button', { name }).click();
  await page.getByRole('menuitem', { name: 'Sign out' }).click();
  await page.getByRole('heading', { name: 'Sign in' }).waitFor();
  ok('signed out');

  await page.getByLabel('E-mail').fill(email);
  await page.getByLabel('Password').fill(PASSWORD);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await page.getByRole('heading', { name: 'Two-step verification' }).waitFor();
  // A code is accepted once per 30-second step, so wait for the next step.
  while (currentStep() <= enrolledStep) await page.waitForTimeout(1000);
  await page.getByLabel('Authentication code').fill(totp(secret));
  await page.getByRole('button', { name: 'Verify' }).click();
  await page.getByRole('tab', { name: 'Trading board' }).waitFor();
  ok('signed in with password and authenticator code');

  await page.goto(`${BASE_URL}/settings/licence`);
  await page.getByRole('heading', { name: 'Current licence' }).waitFor();
  await page.goto(`${BASE_URL}/settings/audit`);
  await page.getByText('auth.mfa.enabled').first().waitFor();
  ok('audit log records MFA enrolment');
  await page.getByRole('button', { name: /Switch to (dark|light) theme/ }).click();
  await shot('03-audit-other-theme.png');

  await page.goto(`${BASE_URL}/orders`);
  await page.getByRole('heading', { name: 'Planned for Phase 5' }).waitFor();
  ok('planned module page renders without inventing data');

  const unexpected = unauthorized.filter((p) => p !== '/api/v1/auth/refresh');
  if (unexpected.length) problems.push(`unexpected 401 responses: ${unexpected.join(', ')}`);
} finally {
  await browser.close();
}

if (problems.length) {
  console.error(`FAILED\n${problems.join('\n')}`);
  process.exit(1);
}
ok('no browser console errors');
