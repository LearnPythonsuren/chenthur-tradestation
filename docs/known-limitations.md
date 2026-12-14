# Known limitations

Status at the end of Phase 3 (and Phases 0–2 and the trading workspace screen). Everything here is deliberate or deferred, not
hidden. Each item names where it will be fixed; "Phase n" refers to the roadmap in the master
specification (§14).

## Scope not yet built

| Area | State | Planned |
| --- | --- | --- |
| Market-data providers | Two adapters: the synthetic **Mock** provider and **GlobalDataFeeds**, which is marked **Unverified**: it was built from the vendor's public WebSocket documentation and has never run against their live service, because no test credentials were available. Message shapes, entitlement semantics and the exchange mapping may need correcting once it has (ADR 0010). | Verification with a customer's real GlobalDataFeeds key and confirmation that their agreement permits the use |
| Quotes | Live top-of-book quotes (last, bid/ask with quantities, OHLC, volume, open interest) stream to the workspace watchlist. No depth beyond best bid/ask, no tick history, no candles. | Depth: when a provider supplies it; history and candles: Phase 4 |
| Charts and analytics | The chart panel draws candles or an area line from whatever feed is present; today that is only the demo simulator. | Phase 4 |
| Paper trading, portfolio, orders | Not started on the server. The demo order ticket is a simulator in the browser, not paper trading. | Phase 5 |
| Broker adapters and live execution | Not started. Live trading is off and cannot be turned on: `system/info` reports `liveTradingAvailable: false`. | Phase 6 |
| Workers (history, analytics, strategy, execution) | Skeletons only: they start, report health and export telemetry, and do nothing else. The market-data worker runs provider sessions (Phase 2) and the quote pipeline (Phase 3). | Phases 4–6 |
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
  Phase 4. Live watchlists store instrument ids only; names and prices always come from the server.
- **With a live connection, only the watchlist and the index strip show market data.** Charts say
  they arrive in Phase 4, depth says no provider supplies an order book yet, and the order ticket,
  positions and funds say paper trading arrives in Phase 5. Live tiles have no Buy or Sell buttons.
- **Only the open watchlist tab is subscribed.** Switching tabs unsubscribes the old list; the
  index strip shows index instruments from the open list only.
- **Every panel follows one selected instrument.** Chart panels have no symbol of their own, no
  interval choice (one minute only), no pan or zoom, no indicators and no drawing tools yet
  (Phase 4).
- **Panels can be resized** (drag a splitter, or focus it and use the arrow keys), maximised,
  closed and added, but not dragged to another column. Below 1100 px wide the panels stack.
- **Planned panels** (market breadth, gainers and losers, sector heatmap, option chain) appear in
  *Add widget* as disabled items.
- **The news panel has no source.** In demo mode it shows sample text marked "Not news".
- **Market session status shows "unavailable"** because there is no authorised exchange calendar
  yet. Quotes outside market hours simply stop changing; tiles then say "No update for …".

## Data connections

- **The Mock provider is a simulator.** It (Sandbox only) exists so the whole flow can be used and
  tested; its instruments are on a `MOCK` exchange and its quotes are labelled SYNTHETIC. Its API key field
  accepts special values (`mock_bad_key`, `mock_rate_limited`, `mock_timeout`, `mock_no_derivatives`,
  `mock_flaky`, `mock_connect_rejected`) that show each failure path. Turn it off in production with
  `TS_MOCK_PROVIDER_ENABLED=false`.
- **GlobalDataFeeds specifics.** One session per key: testing while connected is refused, and two
  connections with the same key knock each other off. The vendor documents `ws://` endpoints, so the
  key and data may travel unencrypted unless the customer has a `wss://` address
  (`MarketData:GlobalDataFeeds:RequireEncryptedEndpoint=true` refuses `ws://`). Endpoints must
  resolve to public addresses. The vendor sends no sequence numbers, so gaps cannot be detected for
  it. Delayed exchanges (per `GetLimitation`) are labelled DELAYED. Set `TS_GDF_ENABLED=false` to
  hide the adapter.
- **Entitlements are what the provider reported at the last successful test.** They are not
  re-checked on a schedule, and manually declared entitlements are not supported yet.
- **Exchange and segment selection is stored but not yet used to narrow subscriptions**: what a
  connection serves follows its reported entitlements.
- **The instrument master is refreshed at most every 12 hours** per vendor list, after a session
  connects. An instrument listed in the meantime is not searchable until the next refresh.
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
- **Ticks are not stored.** Quotes go through Redis pub/sub (fire-and-forget) with the last quote per
  instrument kept for 12 hours; a realtime gateway that is down misses quotes until clients
  resubscribe. Tick and candle storage arrive in Phase 4.
- **Realtime limits are fixed per gateway**: 200 instruments per browser connection, 50 per call,
  500 subscriptions per data connection. They are configuration, not per-plan entitlements yet.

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
- **Redis carries market data only.** Quotes, last quotes and subscription interest use it; rate
  limits do not yet, and the realtime service does not use a SignalR backplane (each gateway serves
  its own clients from the shared Redis channels, which is enough for horizontal scaling).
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
- **The TimescaleDB profile is unused.** It is available for Phase 4 candle storage.
- **Local images may lag the source.** CI always builds from source; after pulling new code, rebuild as
  described in [installation.md §8](installation.md#8-upgrading).
