# End-to-end checks

Run against a live stack; nothing is mocked. They take about a minute.

| Script | What it proves |
| --- | --- |
| `auth-flow.e2e.mjs` | In a real browser: register, verify the e-mail link, sign in to the trading workspace, check that market panels either say *No data connection* with no prices or balances, or (in demo mode) carry DEMO labels, session restored after reload from the HttpOnly `SameSite=Strict` cookie with no tokens in web storage, MFA enrolment with 10 recovery codes, sign-in with an authenticator code, licence and audit pages, theme switch, a planned-module page. Fails on any browser console error, which includes Content-Security-Policy violations. |
| `realtime-hub.e2e.mjs` | An API access token opens the SignalR hub through the web front end (WebSocket upgrade via nginx); a request without a token is refused. |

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
(10 requests per minute per address), so wait a minute between back-to-back runs.
