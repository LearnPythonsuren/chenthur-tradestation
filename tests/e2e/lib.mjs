// Shared helpers for the end-to-end checks. They run against a live stack and never mock the API.
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';

/** Web address of the stack under test (the nginx front end in Docker, or Vite in development). */
export const BASE_URL = (process.env.E2E_BASE_URL ?? 'http://localhost:8080').replace(/\/$/, '');

/** Where registration e-mails land: the Mailpit URL (Docker) or the API's pickup folder (development). */
export const MAIL_SOURCE = process.env.E2E_MAIL ?? 'http://localhost:8025';

export const PASSWORD = 'Correct-Horse-Battery-42';
export const uniqueEmail = (prefix) => `${prefix}.${Date.now()}@example.test`;

export const ok = (message) => console.log(`ok  ${message}`);

function base32Decode(text) {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  let bits = '';
  for (const c of text.replace(/[\s=]/g, '').toUpperCase()) bits += alphabet.indexOf(c).toString(2).padStart(5, '0');
  const bytes = [];
  for (let i = 0; i + 8 <= bits.length; i += 8) bytes.push(parseInt(bits.slice(i, i + 8), 2));
  return Buffer.from(bytes);
}

/** RFC 6238 TOTP (SHA-1, 6 digits, 30 s), as produced by authenticator apps. */
export function totp(secret, step = currentStep()) {
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(step));
  const hmac = crypto.createHmac('sha1', base32Decode(secret)).update(counter).digest();
  const offset = hmac[hmac.length - 1] & 15;
  return String((hmac.readUInt32BE(offset) & 0x7fffffff) % 1e6).padStart(6, '0');
}

export const currentStep = () => Math.floor(Date.now() / 30000);

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

/** Finds the newest link of the given kind (e.g. "verify-email") in mail sent to the address. */
export async function findMailLink(address, kind) {
  const pattern = new RegExp(`https?://[^\\s"<]*/${kind}\\?token=[A-Za-z0-9_-]+`);
  for (let attempt = 0; attempt < 30; attempt++) {
    if (/^https?:/.test(MAIL_SOURCE)) {
      const search = await fetch(`${MAIL_SOURCE}/api/v1/search?query=${encodeURIComponent('to:' + address)}`);
      for (const message of (await search.json()).messages ?? []) {
        const full = await (await fetch(`${MAIL_SOURCE}/api/v1/message/${message.ID}`)).json();
        const match = (full.Text ?? '').match(pattern);
        if (match) return new URL(match[0]);
      }
    } else {
      const files = fs.readdirSync(MAIL_SOURCE).map((f) => path.join(MAIL_SOURCE, f));
      files.sort((a, b) => fs.statSync(b).mtimeMs - fs.statSync(a).mtimeMs);
      for (const file of files) {
        // Undo quoted-printable soft line breaks and escapes.
        const raw = fs.readFileSync(file, 'utf8').replace(/=\r?\n/g, '').replace(/=([0-9A-F]{2})/g, (_, h) => String.fromCharCode(parseInt(h, 16)));
        if (!raw.includes(address)) continue;
        const match = raw.match(pattern);
        if (match) return new URL(match[0]);
      }
    }
    await sleep(500);
  }
  throw new Error(`No ${kind} e-mail for ${address} in ${MAIL_SOURCE}`);
}

/**
 * Runs a sign-in, registration or verification step and waits for the next screen. The API allows 10
 * such requests per minute per address, so back-to-back scripts can hit the limit: then wait out the
 * window once and repeat the step. `action` is a function, or a button locator to click.
 */
export async function submitPastRateLimit(page, action, next) {
  const run = typeof action === 'function' ? action : () => action.click();
  for (let attempt = 0; attempt < 2; attempt++) {
    await run();
    const limited = page.getByText('Too many requests', { exact: false });
    const outcome = await Promise.race([
      next.waitFor({ timeout: 30_000 }).then(() => 'next'),
      limited.waitFor({ timeout: 30_000 }).then(() => 'limited'),
    ]);
    if (outcome === 'next') return;
    console.log('..  sign-in rate limit reached; waiting a minute');
    await sleep(61_000);
  }
  await next.waitFor({ timeout: 30_000 });
}

/** Registers a new account, follows the verification e-mail and signs in. Returns the e-mail address. */
export async function registerAndSignIn(page, prefix, name = 'Asha Iyer') {
  const email = uniqueEmail(prefix);
  await page.goto(`${BASE_URL}/register`);
  await page.getByLabel('Your name').fill(name);
  await page.getByLabel('E-mail').fill(email);
  await page.getByLabel('Password').fill(PASSWORD);
  await page.getByRole('checkbox').check();
  await submitPastRateLimit(
    page,
    page.getByRole('button', { name: 'Create account' }),
    page.getByRole('heading', { name: 'Check your e-mail' }),
  );
  const link = await findMailLink(email, 'verify-email');
  await submitPastRateLimit(
    page,
    () => page.goto(`${BASE_URL}${link.pathname}${link.search}`),
    page.getByText('Your e-mail is verified'),
  );
  await page.goto(`${BASE_URL}/login`);
  await page.getByLabel('E-mail').fill(email);
  await page.getByLabel('Password').fill(PASSWORD);
  await submitPastRateLimit(
    page,
    page.getByRole('button', { name: 'Sign in' }),
    page.getByRole('tab', { name: 'Trading board' }),
  );
  return email;
}
