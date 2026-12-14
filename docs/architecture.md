# Architecture

Decisions and their reasons are in [`adr/`](adr/README.md). The OpenAPI document of the API is in
[`api/openapi.json`](api/openapi.json) (58 operations; regenerate from a Development API at
`/swagger/v1/swagger.json`; Swagger UI is served at `/swagger` in Development only).

## Deployment view (Docker Compose)

```mermaid
flowchart LR
  user([Browser / Windows app]) -->|"https (TLS proxy, cloud) or http://localhost:8080"| web
  subgraph edge [edge network]
    web["frontend<br/>nginx: React app,<br/>/api → api, /hubs → realtime"]
  end
  subgraph data [data network - internal, no internet route]
    api["api<br/>ASP.NET Core 8"]
    rt["realtime<br/>SignalR hub /hubs/market<br/>(per-tenant quote fan-out)"]
    mdw["marketdata-worker<br/>provider sessions (leases),<br/>subscriptions, quote pipeline"]
    w["workers ×4<br/>(skeletons until their phase)"]
    pg[("postgres 16<br/>app role, not superuser")]
    redis[("redis 7<br/>password required")]
    otel["otel-collector<br/>(monitoring profile)"]
  end
  web --> api
  web --> rt
  api --> pg
  api --> redis
  rt --> redis
  rt --> pg
  w --> redis
  mdw --> pg
  mdw --> redis
  api -.OTLP.-> otel
  rt -.OTLP.-> otel
  w -.OTLP.-> otel
  mdw -.OTLP.-> otel
  migrate["migrate (one-shot)"] --> pg
  api -. starts after .-> migrate
```

- Only `frontend` publishes a port. The API, realtime service and workers are also on the `edge`
  network for outbound calls (SMTP, and market-data provider APIs from the API's connection test
  and the market-data worker's sessions; broker APIs later).
- Every container runs as a non-root user; the .NET and nginx containers have read-only file
  systems, drop all Linux capabilities and set `no-new-privileges`.

## Request path and security controls

```mermaid
sequenceDiagram
  participant B as Browser
  participant N as nginx (frontend)
  participant A as API
  participant D as PostgreSQL
  B->>N: POST /api/v1/auth/login
  N->>A: X-Forwarded-For (real client), X-Correlation-Id
  A->>A: rate limit (10/min per IP), Argon2id verify, lockout
  A->>D: session + refresh token (SHA-256), audit event
  A-->>B: access token (body, memory only) + refresh cookie (HttpOnly, Secure, SameSite=Strict)
  B->>N: GET /api/v1/tenant (Bearer)
  N->>A: forward
  A->>A: validate JWT (alg, typ, iss, aud, key), feature entitlement
  A->>D: query with tenant filter from the token (fails closed)
  A-->>B: data, or {error:{code,message,correlationId}}
```

## Code structure

```
backend/
  src/
    TradeStation.Domain           entities, state machines, rules; no dependencies
    TradeStation.Contracts        request/response DTOs shared with tests
    TradeStation.Application      use cases: auth, MFA, tenants, licensing, audit
    TradeStation.Infrastructure   EF Core + migrations, crypto, JWT/JWS, e-mail, Redis
    TradeStation.ServiceDefaults  logging, OpenTelemetry, health, security headers, correlation IDs
    TradeStation.Api              HTTP endpoints, auth policies, rate limits, CLI commands
    TradeStation.Realtime         SignalR hub (tenant-scoped groups)
    TradeStation.*.Worker         market data, history, analytics, strategy, execution (skeletons)
  tests/  Unit, Integration, Security, Contract (+ shared Testing fixture)
frontend/src/
  app/ routes, guards, navigation    components/ shell and UI kit
  features/ auth, dashboard, settings, admin, planned modules
  features/workspace/  trading workspace: layout model, panels, splitters, widgets, SVG charts
    market/   MarketFeed interface; demo simulator (only when system/info reports demo mode)
    trading/  demo order simulator (browser only; never reaches a broker)
  services/ http client (in-memory token, single-flight refresh)
  utils/    time and formatting; Dec (BigInt fixed-point decimal for prices, quantities, money)
desktop/   Tauri 2 shell (ADR 0006)
deploy/    Dockerfiles, nginx, PostgreSQL init, monitoring
tests/e2e  browser and realtime checks against a running stack
```

## Data model (Phases 1–3)

| Table | Holds | Tenant-scoped |
| --- | --- | --- |
| `tenants` | Workspaces: name, type, deployment mode, timezone | itself |
| `users` | Accounts: e-mail, Argon2id hash, MFA secret (encrypted), lockout, platform role | – |
| `tenant_users` | Membership and tenant role (TenantOwner, IndividualClient, Trader, StrategyOperator, ReadOnly) | yes |
| `refresh_tokens` | Sessions: token hash, family, rotation chain, device, IP hash | via user |
| `user_tokens` | E-mail verification and password-reset token hashes | via user |
| `mfa_recovery_codes` | Recovery code hashes, single use | via user |
| `plans` | Plan code, price (`numeric`), currency, tax, features, limits | – (platform) |
| `licences` | Licence state machine, key hash, validity, grace, device activations | yes |
| `audit_events` | Who did what, when, from which IP hash, with correlation ID | yes (platform events have none) |
| `providers` | Provider catalogue synced from the registered adapters: code, availability, field schema | – (platform) |
| `provider_connections` | A workspace's connection: provider, environment, settings, encrypted credentials (ciphertext, nonce, tag, key version), masked hints, selected segments, test result, desired state and status, session lease, health counters | yes |
| `provider_entitlements` | Exchange, segment and data type the provider reported for the account at the last successful test, with validity | yes |
| `exchanges` | Exchange code, name, country, timezone, segments; `MOCK` is marked synthetic | – (reference) |
| `instruments` | Instrument master: stable UUID, exchange, segment, canonical symbol, name, type, expiry, strike, option type, lot and tick size, ISIN, `pg_trgm` search text | – (reference, read scoped by entitlement) |
| `provider_instrument_mappings` | Provider's own exchange code, symbol and token for an instrument, with validity dates | – (reference) |
| `instrument_master_syncs` | Per provider list: last download, row counts, sync lease | – (system) |

Times are `timestamptz` in UTC; money is `numeric` (ADR 0007).

## API surface (v1)

| Group | Endpoints |
| --- | --- |
| `/api/v1/auth` | register, verify-email, resend-verification, login, refresh, logout, forgot-password, reset-password, change-password, me, sessions (list, revoke), mfa (enroll, enroll/confirm, verify, disable) |
| `/api/v1/tenant` | get, update, members, audit-events |
| `/api/v1/licences` | list, current, features, devices, activate, deactivate-device, heartbeat, signing-keys (JWKS) |
| `/api/v1/admin` | plans (list, create, update), tenants, tenant licences, licences (issue, suspend, reinstate, revoke, extend), audit-events — PlatformOwner with MFA only |
| `/api/v1/system/info` | product, version, deployment mode, demo mode, trading availability (both false) |
| `/api/v1/providers` | list, `{code}/capabilities` — any workspace member |
| `/api/v1/provider-connections` | list, get, health, entitlements (members); create, update, credentials (replace), test, connect, disconnect, delete (TenantOwner and IndividualClient). Secret fields are write-only |
| `/api/v1/exchanges`, `/api/v1/instruments` | exchanges with the tenant's entitled segments; instrument search (`q`, exchange, segment, type, limit ≤ 50), lookup by id or up to 200 ids — only instruments the tenant's own connections are entitled to |
| `/api/v1/market/quote/{instrumentId}` | last known quote, same entitlement checks (404 `NO_QUOTE_YET` before the first) |
| `/hubs/market` (realtime) | SignalR: `Subscribe` (1–50 ids, 200 per client), `Unsubscribe`, `Ping`; pushes `quote` and `feedStatus`. Tenant from the token only |

Errors always use `{"error":{"code","message","correlationId","details"}}`.

## Data connections (Phase 2)

Decision record: [ADR 0009](adr/0009-provider-adapters-and-session-leases.md).

```mermaid
sequenceDiagram
  participant B as Browser
  participant A as API
  participant D as PostgreSQL
  participant W as marketdata-worker
  participant P as Provider (adapter)
  B->>A: POST /provider-connections (settings, secrets)
  A->>D: credentials encrypted (AES-256-GCM, bound to tenant + connection)
  B->>A: POST /{id}/test
  A->>P: TestConnectionAsync (15 s timeout)
  A->>D: test result, entitlements
  B->>A: POST /{id}/connect
  A->>D: desired state = Connected
  loop every 2 s
    W->>D: claim lease (conditional UPDATE), renew with heartbeat
  end
  W->>P: ConnectAsync, read events
  W->>D: status, heartbeat, counters (only while it owns the lease)
  B->>A: GET /{id}/health (polled)
```

Adapters live in `TradeStation.Infrastructure/MarketData`: the synthetic `MOCK` adapter and, since
Phase 3, GlobalDataFeeds (unverified; see below).

## Market-data engine (Phase 3)

Decision record: [ADR 0010](adr/0010-market-data-engine.md).

```mermaid
sequenceDiagram
  participant B as Browser (watchlist)
  participant R as realtime (hub)
  participant X as Redis
  participant W as marketdata-worker
  participant P as Provider session
  B->>R: Subscribe([instrument ids]) over WebSocket
  R->>R: licence, entitled connection, mapping, quota (per instrument)
  R->>X: interest (gateway, connection → instruments), TTL 45 s
  R-->>B: accepted, last quotes, refusals with reasons
  X-->>W: interest changed
  W->>P: subscribe union of interest (provider symbols)
  P-->>W: vendor messages
  W->>W: normalise, sequence/duplicate checks, quality flags
  W->>X: publish ts:md:t:{tenant}; keep last quote
  X-->>R: tenant channel
  R-->>B: quote (conflated every 200 ms) to group q:{tenant}:{connection}:{instrument}
  W->>X: feed status every 5 s → tenant group
```

Adapters: `MockMarketDataProvider` (synthetic, `MOCK` exchange) and `GlobalDataFeedsProvider`
(`MarketData/GlobalDataFeeds/`: protocol, endpoint guard, client), marked **Unverified** until it
has run against the vendor's live service with a customer's own key.
