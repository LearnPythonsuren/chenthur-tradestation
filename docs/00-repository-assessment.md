# Repository assessment and implementation plan

The spec's required first response: what was in the repository, what can be reused, what is
missing, the implementation sequence, and what is blocked on vendors, credentials or legal review.
Written 12 December 2026, before implementation started; the status column reflects the end of
Phase 0/1.

## 1. Repository at the start

`LearnPythonsuren/chenthur-tradestation` was empty: no commits, no files, no default branch.
There was therefore no existing code, schema, configuration or test to inspect, migrate or keep
compatible with.

## 2. Reusable modules

None inside the repository. Everything reused comes from established libraries, chosen so that
security-critical code is not hand-written where a maintained implementation exists:

| Need | Reused component | Notes |
| --- | --- | --- |
| Web API, DI, config, health checks | ASP.NET Core 8 | Spec mandate; see ADR 0008 on its support status |
| Persistence and migrations | EF Core 8, Npgsql, EFCore.NamingConventions | snake_case PostgreSQL schema |
| Password hashing | Konscious.Security.Cryptography.Argon2 | Argon2id |
| JWT / JWS | Microsoft.IdentityModel (JsonWebTokens) | HS256 access tokens, ES256 licence tokens |
| Authenticated encryption | .NET `AesGcm` | AES-256-GCM key ring (ADR 0003) |
| E-mail | MailKit | SMTP; Mailpit for local installs |
| Validation | FluentValidation | |
| Telemetry | OpenTelemetry .NET | OTLP export, collector profile in Compose |
| Realtime | ASP.NET Core SignalR | |
| Frontend | React 19, React Router 7, TanStack Query 5, Vite 8, TypeScript 6 | |
| Desktop | Tauri 2 | ADR 0006 |
| Tests | xUnit, WebApplicationFactory, Vitest, Testing Library, Playwright | |

## 3. Missing components (by roadmap phase)

| Phase | Component | Status at end of Phase 0/1 |
| --- | --- | --- |
| 0 | Solution, projects, formatting, linting, tests, CI, Compose, health checks, ADRs | Done |
| 1 | Registration, verification, login, MFA, sessions, tenants and roles, refresh rotation, plans and entitlements, licences and devices, audit | Done |
| 2 | Provider connection framework: provider catalogue, encrypted credentials, test/disconnect/delete, entitlements | Not started |
| 3 | Market-data engine: adapter interface, mock adapter, normalisation, canonical events, realtime fan-out, history store | Not started (worker and hub skeletons exist) |
| 4 | Market Watch, charts, options analytics, heatmaps, breadth, screener, alerts | Not started (navigation shows them as planned) |
| 5 | Portfolio, paper trading, strategy builder, backtesting, reports | Not started |
| 6 | Broker adapters, simulated broker, risk limits, kill switch, idempotency, live trading opt-in | Not started; live trading is off and no order routes exist |
| 7 | Windows installer, secure token storage, device fingerprint, offline licence cache, DPAPI keys | Scaffold only |
| 8 | Billing, invoicing, commercial release | Not started |

## 4. Implementation sequence

1. **Phase 0** – monorepo, solution, CI, Compose, ADRs. *(done)*
2. **Phase 1** – identity, tenants, licensing, audit, application shell. *(done)*
3. **Phase 2** – provider connection framework with a mock provider first; credentials encrypted
   with the key ring; secrets never returned to the browser.
4. **Phase 3** – mock adapter streaming normalised events end to end (provider → worker → Redis →
   realtime → dashboard with a DEMO label). This completes the spec's priority vertical slice:
   login → licence → provider connection → normalised quote → dashboard.
5. **Phase 3, real provider** – first real adapter only after official documentation and test
   credentials are supplied (see blockers).
6. **Phases 4–5** – analytics and the trading workspace on top of the canonical event model;
   paper trading before any broker work.
7. **Phase 6** – simulated broker first, then a real broker sandbox; live trading only behind
   explicit opt-in, broker authorisation, per-account risk limits, a kill switch, idempotency and
   an approval trail.
8. **Phase 7–8** – Windows packaging and signing, then commercial release.

Before the first production deployment: move the runtime to .NET 10 LTS (ADR 0008).

## 5. Blockers and decisions needed

| # | Blocker | Needed from | Blocks |
| --- | --- | --- | --- |
| 1 | **.NET 8 is out of support** since 10 Nov 2026 (no security patches). Approve the move to .NET 10 LTS. Sources: https://devblogs.microsoft.com/dotnet/dotnet-8-9-end-of-support/ , https://dotnet.microsoft.com/platform/support/policy | Product owner | Any production deployment |
| 2 | **GlobalDataFeeds (or other provider) official API documentation**, test credentials, and written confirmation that the licence allows the intended use (per-customer credentials, display, storage of history). No endpoints, message formats or symbol tokens will be invented. | Product owner / vendor | Phase 3 real adapter |
| 3 | **Exchange data licensing** (NSE/BSE and international venues): display and redistribution terms, vendor-of-record obligations. Each client contracts their own feed; the product must not redistribute one client's feed. | Legal / vendors | Phase 3 onward |
| 4 | **Broker sandbox access** and API documentation for the first broker. | Product owner / broker | Phase 6 |
| 5 | **Regulatory review of automated trading** (SEBI rules on algorithmic trading by retail clients via brokers, broker approval of algorithms, audit requirements). | Legal / compliance | Phase 6 live execution |
| 6 | **Exchange calendars and holiday data source** (authorised source, not scraped). | Product owner | Phase 3 session states |
| 7 | **Production e-mail (SMTP) provider** and sending domain with SPF/DKIM/DMARC. SMS for MFA is not in scope. | Operations | Cloud go-live |
| 8 | **Domain name and TLS certificates**; the bundle identifier for the desktop app should use the same domain. | Operations | Cloud go-live, Phase 7 |
| 9 | **Windows code-signing certificate** (preferably EV). | Company | Phase 7 installer |
| 10 | **Cloud secret manager / KMS** choice for encryption and signing keys. | Operations | Cloud go-live |
| 11 | **Billing provider** (payment gateway, GST invoicing). Plans and prices are configurable meanwhile. | Product owner | Phase 8 |
