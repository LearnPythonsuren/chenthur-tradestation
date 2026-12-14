// Realtime path: a token issued by the API must open the SignalR hub through the web front end,
// and the hub must refuse a connection without one.
import { BASE_URL, PASSWORD, findMailLink, ok, uniqueEmail } from './lib.mjs';

const email = uniqueEmail('hub');
const send = (route, body, headers) =>
  fetch(BASE_URL + route, { method: 'POST', headers: { 'content-type': 'application/json', ...headers }, body: JSON.stringify(body) });
// Sign-in requests are limited per address; after back-to-back scripts, wait out the window once.
const post = async (route, body, headers = {}) => {
  const response = await send(route, body, headers);
  if (response.status !== 429) return response;
  const seconds = Number(response.headers.get('retry-after')) || 60;
  console.log(`..  rate limited on ${route}; waiting ${seconds} s`);
  await new Promise((resolve) => setTimeout(resolve, (seconds + 1) * 1000));
  return send(route, body, headers);
};
const expect = (response, status, what) => {
  if (response.status !== status) throw new Error(`${what}: expected HTTP ${status}, got ${response.status}`);
};

expect(await post('/api/v1/auth/register', {
  email, password: PASSWORD, displayName: 'Hub Check', organizationName: 'Hub Check', timezone: 'Asia/Kolkata', acceptTerms: true,
}), 202, 'register');
const link = await findMailLink(email, 'verify-email');
expect(await post('/api/v1/auth/verify-email', { token: link.searchParams.get('token') }), 204, 'verify e-mail');
const login = await post('/api/v1/auth/login', { email, password: PASSWORD, tokenDelivery: 'body', deviceName: 'e2e hub check' });
expect(login, 200, 'login');
const accessToken = (await login.json()).tokens.accessToken;
ok('signed in through the API');

expect(await post('/hubs/market/negotiate?negotiateVersion=1', {}), 401, 'hub without a token');
const negotiate = await post('/hubs/market/negotiate?negotiateVersion=1', {}, { authorization: `Bearer ${accessToken}` });
expect(negotiate, 200, 'hub negotiate');
const { connectionToken } = await negotiate.json();
ok('hub refuses anonymous clients and accepts the API token');

const separator = '\x1e';
const wsUrl = `${BASE_URL.replace(/^http/, 'ws')}/hubs/market?id=${connectionToken}&access_token=${encodeURIComponent(accessToken)}`;
const result = await new Promise((resolve, reject) => {
  const socket = new WebSocket(wsUrl);
  const timer = setTimeout(() => reject(new Error('hub did not answer within 10 s')), 10000);
  socket.onopen = () => socket.send(JSON.stringify({ protocol: 'json', version: 1 }) + separator);
  socket.onerror = () => reject(new Error('WebSocket error'));
  socket.onmessage = (event) => {
    for (const frame of String(event.data).split(separator).filter(Boolean)) {
      const message = JSON.parse(frame);
      if (Object.keys(message).length === 0) {
        socket.send(JSON.stringify({ type: 1, invocationId: '1', target: 'Ping', arguments: [] }) + separator);
      } else if (message.type === 3) {
        clearTimeout(timer);
        socket.close();
        message.error ? reject(new Error(message.error)) : resolve(message.result);
      }
    }
  };
});
if (!result?.serverTimeUtc) throw new Error(`unexpected Ping result: ${JSON.stringify(result)}`);
ok(`WebSocket through the front end works; Ping answered (${result.subscriptions} of ${result.limit} subscriptions)`);
