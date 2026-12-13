# Known limitations

Status at the end of Phase 2 (and Phases 0–1 and the trading workspace screen). Everything here is deliberate or deferred, not
hidden. Each item names where it will be fixed; "Phase n" refers to the roadmap in the master
specification (§14).

## Scope not yet built

| Area | State | Planned |
| --- | --- | --- |
| Market-data providers | The connection framework is built (Phase 2): catalogue, credential vault, test, connect, health, entitlements. The only adapter is the synthetic **Mock** provider. **GlobalDataFeeds** is listed as *not available yet*: no field, endpoint or message format has been guessed. | GlobalDataFeeds once its official documentation, test credentials and data-agreement confirmation are supplied |
| Instruments, subscriptions, quotes | Not started. An open provider session carries only control and heartbeat messages; no price is shown anywhere outside demo mode. | Phase 3 |
| Charts and analytics | The chart panel draws candles or an area line from whatever feed is present; today that is only the demo simulator. | Phase 4 |
| Paper trading, portfolio, orders | Not started on the server. The demo order ticket is a simulator in the browser, not paper trading. | Phase 5 |
| Broker adapters and live execution | Not started. Live trading is off and cannot be turned on: `system/info` reports `liveTradingAvailable: false`. | Phase 6 |
| Workers (history, analytics, strategy, execution) | Skeletons only: they start, report health and export telemetry, and do nothing else. The market-data worker runs provider sessions (Phase 2). | Phases 3–6 |
| Python workers | Folder and README only. | When a Python library gives a clear advantage |
| Windows installer | Tauri shell builds and tests on Linux CI; no Windows installer has been built or signed. | Phase 7 |
| Hybrid licence sync | `TS_DEPLOYMENT_MODE=Hybrid` is accepted, but a local install does not yet call a cloud licence server; licences are issued by the local API. | Phase 7 |

## Trading workspace

- **The demo simulator runs in the browser.** In demo mode, prices, depth, candles, orders,
  positions and balances come from a seeded simulator in the page. They are fictional, start again
  on every reload, are not stored on the server and are not audited. Phase 5 paper trading
  replaces the order side with a server-side engine and an audit trail.
- **The simulator uses one fixed seed**, so every user sees the same simulated prices. It is for
  looking around the screens, never for testing a strategy.
- **Simulated instruments are fictional** (`DEMO50`, `DEMOBANK`, `DEMOBANK-FUT`, …) on a `DEMO`
  exchange. Their tick sizes, lot sizes and margin rates are invented for the simulator and say
  nothing about any real contract.
- **Layouts and watchlists are saved in the browser** (localStorage, per user), so they do not
  follow a user to another browser or to the desktop app. Server-side saving is planned with
  Phase 4.
- **Every panel follows one selected instrument.** Chart panels have no symbol of their own, no
  interval choice (one minute only), no pan or zoom, no indicators and no drawing tools yet
  (Phase 4).
- **Panels can be resized** (drag a splitter, or focus it and use the arrow keys), maximised,
  closed and added, but not dragged to another column. Below 1100 px wide the panels stack.
- **Planned panels** (market breadth, gainers and losers, sector heatmap, option chain) appear in
  *Add widget* as disabled items.
- **The news panel has no source.** In demo mode it shows sample text marked "Not news".
- **Market session status shows "unavailable"** because there is no exchange calendar yet; it
  will come from the data connection (Phase 3).

## Data connections

- **Only a simulator to connect to.** The Mock provider (Sandbox only) exists so the whole flow can
  be used and tested; its sessions send synthetic heartbeats, never market data. Its API key field
  accepts special values (`mock_bad_key`, `mock_rate_limited`, `mock_timeout`, `mock_no_derivatives`,
  `mock_flaky`, `mock_connect_rejected`) that show each failure path. Turn it off in production with
  `TS_MOCK_PROVIDER_ENABLED=false`.
- **No Live environment is offered** by any adapter yet.
- **Entitlements are what the provider reported at the last successful test.** They are not
  re-checked on a schedule, and manually declared entitlements are not supported yet.
- **Exchange and segment selection is stored but not used** until subscriptions arrive (Phase 3).
- **A connect takes up to two seconds to start**: the worker polls the database (ADR 0009). If no
  market-data worker runs, the screen says it is waiting for one.
- **A worker paused past its 30-second lease** can overlap with the worker that took over until its
  next heartbeat fails (ADR 0009).
- **Testing runs inside the API request**: a slow provider holds the request for up to 15 seconds.
  Tests and connects are limited to 20 per minute per workspace.
- **No notification when a connection fails.** The status shows on the Data Connections page, the
  top bar and the workspace; alerts arrive in Phase 4.
- **Deleting a connection erases its credentials from the live tables**, but PostgreSQL keeps old
  row versions until vacuum, and earlier backups keep the encrypted copy until they expire.
- **Restoring a database with a different `.env`** leaves stored credentials unreadable; such
  connections report `CREDENTIALS_UNREADABLE` and the client enters them again.
- **Session counters are not stored per message.** The worker counts messages and records the time
  of the last one; nothing is persisted or streamed to browsers before Phase 3.

## Identity and tenants

- **No member invitations.** Each registration creates its own workspace with the user as owner.
  The `Invited` membership status exists in the model but has no endpoint yet.
- **Deferred from spec §3.1:** Google sign-in, data export, account deletion and admin
  impersonation.
- **Access tokens outlive revocation by up to 10 minutes.** Signing out, revoking a session or
  changing a password revokes the refresh token at once, but an access token already issued
  stays valid until it expires (10 minutes). There is no deny-list.
- **E-mail delivery** has been tested with Mailpit and a pickup folder only, not with a real SMTP
  provider or its TLS settings.
- A browser opening the app while signed out makes one refresh call that returns 401. That
  console entry is expected.

## Security and infrastructure

- **Rate limits are per API instance and kept in memory.** Running several API replicas
  multiplies the limits; they should move to Redis before horizontal scaling.
- **Forwarded headers are trusted from any proxy** (one hop). The API must only be reachable
  through the bundled nginx on the private Docker network, as the Compose files arrange. Set
  `ForwardedHeaders` known networks if the API is ever exposed another way.
- **Tenant isolation is enforced in the application** (EF Core query filters that fail closed,
  plus tests). PostgreSQL row-level security is not enabled.
- **Encryption keys come from configuration only.** The key ring supports versions, but DPAPI
  (Windows) and cloud KMS providers are not implemented.
- **Data-key rotation needs a Compose override.** Compose maps only `Secrets__Keys__v1`; adding
  `v2` means adding a variable to the API, `migrate` and market-data worker services. Re-encrypting
  old values is one command, `rewrap-secrets` ([installation.md §7](installation.md#7-backup-and-restore)),
  but it is not run automatically.
- **Redis is only health-checked.** Nothing uses it yet; it is in place for SignalR backplane,
  caching and rate limits.
- **The CSP is strict** (`style-src 'self'`, no inline scripts). The workspace charts are plain SVG
  and set sizes through the DOM, which the policy allows; a third-party chart library that injects
  `<style>` elements would need a reviewed exception.
- **Environment variable names differ from spec §12.5.** `.env` uses Compose names (for example
  `JWT_SIGNING_KEY`), which Compose maps to the .NET settings (`Jwt__SigningKey`). The full map is
  in [installation.md](installation.md#5-configuration-reference).

## Platform

- **.NET 8 is out of support** since 10 November 2026. The spec requires .NET 8, so the code
  targets it; moving to .NET 10 LTS is recommended and recorded in
  [ADR 0008](adr/0008-runtime-version.md).
- **Windows PowerShell 5.1** compatibility of `setup.ps1`, `backup.ps1` and `restore.ps1` was
  written for and checked with PowerShell 7 on Linux only; they have not run on a real Windows
  machine.
- **The TimescaleDB profile is unused.** It is available for Phase 3 candle storage.
- **Local images may lag the source.** CI always builds from source; after pulling new code, rebuild as
  described in [installation.md §8](installation.md#8-upgrading).
