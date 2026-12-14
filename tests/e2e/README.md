# End-to-end checks

Run against a live stack; nothing is mocked. They take about a minute.

| Script | What it proves |
| --- | --- |
| `auth-flow.e2e.mjs` | In a real browser: register, verify the e-mail link, sign in to the trading workspace, check that market panels either say *No data connection* with no prices or balances, or (in demo mode) carry DEMO labels, session restored after reload from the HttpOnly `SameSite=Strict` cookie with no tokens in web storage, MFA enrolment with 10 recovery codes, sign-in with an authenticator code, licence and audit pages, theme switch, a planned-module page. Fails on any browser console error, which includes Content-Security-Policy violations. |
| `realtime-hub.e2e.mjs` | An API access token opens the SignalR hub through the web front end (WebSocket upgrade via nginx); a request without a token is refused. |
| `data-connections.e2e.mjs` | Phase 2 deliverable in a real browser: GlobalDataFeeds is listed as unverified, a Mock connection is added (masked inputs, masked hint afterwards), tested (entitlements recorded), connected through the real market-data worker until heartbeats arrive, shown in the workspace top bar without any price until instruments are watched, disconnected and deleted. Every API response is checked for the secrets. Needs `TS_MOCK_PROVIDER_ENABLED=true` (the default). |
| `market-data.e2e.mjs` | Phase 3 deliverable in a real browser: with no connection the watchlist offers nothing to price; a Mock connection is connected, ALPHA is found in the instrument master and added, its quotes stream over the realtime WebSocket (labelled SYNTHETIC, receive time shown, no exchange time invented, no order buttons), an index shows in the index strip, the status panel reports the feed, the list survives a reload, and after disconnecting no price remains. Needs `TS_MOCK_PROVIDER_ENABLED=true`. |

## Run

Start the stack first (`scripts/setup.sh` or `scripts/setup.ps1`), then:

```bash
cd tests/e2e
npm ci
npx playwright install chromium   # once per machine
npm test
```

Settings (environment variables):

| Variable | Default | Meaning |
| --- | --- | --- |
| `E2E_BASE_URL` | `http://localhost:8080` | Web address of the stack. Use `http://localhost:5173` for the Vite dev server. |
| `E2E_MAIL` | `http://localhost:8025` | Mailpit URL, or the API's mail pickup folder when running `dotnet run` in Development. |
| `E2E_SCREENSHOTS` | not set | Folder to write screenshots to. |

Each run creates new throwaway accounts (`*@example.test`). The checks hit the real sign-in rate limit
(10 requests per minute per address); when a script is refused it waits out the minute once and
retries, so a full run can take about three minutes.
