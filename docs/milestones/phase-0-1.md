# Phase 0 and Phase 1 acceptance report

Date: 2026-12-13. Branch `claude/phase-0-1-foundation`.

## Result

Both phases meet every acceptance gate in spec §13.5. The deliverables are a clean, buildable
monorepo (Phase 0) and a secure multi-tenant application shell (Phase 1). Gaps are listed in
[known-limitations.md](../known-limitations.md).

## Acceptance gates (spec §13.5)

| Gate | Evidence | Result |
| --- | --- | --- |
| Build succeeds | `dotnet build -c Release` with warnings as errors; `npm run build`; `cargo clippy -D warnings`; all 8 Docker images build | Pass |
| Migrations apply on a clean database | Integration tests migrate an empty PostgreSQL 16; the Compose `migrate` service on a fresh volume; `dotnet ef migrations has-pending-model-changes` reports no drift | Pass |
| Unit and integration tests pass | 93 unit, 43 integration, 30 security and 28 contract tests (194); 21 frontend tests; 1 Rust test; 13 end-to-end checks | Pass |
| Docker health checks pass | `docker compose up --wait` brings all 11 long-running local-mode containers to `healthy` after the one-shot `migrate` service exits 0; the monitoring profile adds 3 more | Pass |
| Secrets are not committed | gitleaks over the full git history in CI; `.env` is gitignored and generated per install | Pass |
| Tenant isolation tests pass | `AccessControlTests` (cross-tenant device, licence, session and read checks) and `LeakageTests` | Pass |
| README setup instructions work | CI `compose` job runs `scripts/setup.sh` from a clean checkout and then the browser tests; `setup.ps1` checked with PowerShell 7 | Pass |
| Known limitations documented | [known-limitations.md](../known-limitations.md) | Pass |

## Roadmap items (spec §14)

**Phase 0: repository and engineering foundation**

| Item | Where |
| --- | --- |
| Inspect repository | [00-repository-assessment.md](../00-repository-assessment.md) (the repository was empty) |
| Solution and frontend workspace | `backend/TradeStation.sln`, `frontend/`, `desktop/` |
| Formatting, linting, test projects, CI | `.editorconfig`, `dotnet format`, ESLint, Prettier, rustfmt/clippy; 4 .NET test projects, Vitest, e2e; `.github/workflows/ci.yml` |
| Docker Compose and health checks | `docker-compose*.yml`, `deploy/`; `/health/live`, `/health/ready` on every service |
| Architecture decision records | [docs/adr](../adr/README.md), 8 records |

**Phase 1: identity, tenants and licence service**

| Item | Where |
| --- | --- |
| Registration, login, MFA | `/api/v1/auth/*`: e-mail verification, password reset, lockout, TOTP with recovery codes, new-device e-mail |
| Tenant and role model | Workspace per registration; roles TenantOwner, IndividualClient, Trader, StrategyOperator, ReadOnly (spec §1.4); platform owner via CLI; admin requires an MFA sign-in |
| Refresh token rotation | Opaque tokens hashed at rest, rotation per use, family revocation on reuse, session list and revoke |
| Plan and feature entitlements | Configurable plans (Starter, Professional, Ultimate) with features and limits; admin plan editing; `/api/v1/licences/features` |
| Licence activation and device management | Trial on registration; licence keys; ES256 licence tokens with offline validity; device limit, heartbeat, deactivation; status Pending/Active/Grace/Suspended/Expired/Revoked |
| Audit logging | Tenant and platform audit logs in UTC, keyed hashes for IPs and devices, no secrets |

Spec §3.1 items deferred to later work: Google sign-in, data export and account deletion,
member invitations.

## Commands and results

Run on 2026-12-13 in the development container (Linux x64, .NET SDK 8.0.428, Node 22).

```bash
scripts/test-backend.sh --start-postgres
```
```
PASS  Restore local tools (dotnet-ef)
PASS  Build, Release, warnings as errors
PASS  Unit tests                      93 passed
PASS  Integration tests (PostgreSQL)  43 passed
PASS  Security tests (PostgreSQL)     30 passed
PASS  Contract tests (PostgreSQL)     28 passed
PASS  Formatting (dotnet format --verify-no-changes)
PASS  EF Core model matches migrations
```

```bash
cd frontend && npm run format:check && npm run lint && npm run typecheck && npm test && npm run build
```
Prettier clean, ESLint 0 warnings, TypeScript clean, 21/21 tests, build succeeds (hidden source
maps, removed from the image).

```bash
cd desktop/src-tauri && cargo fmt --check && cargo clippy --locked --all-targets -- -D warnings && cargo test --locked
```
Clean; 1/1 test (server URL validation).

```bash
scripts/setup.sh            # fresh install: .env generated, images built, stack healthy
cd tests/e2e && npm ci && npm test
```
13/13 checks: register; verify e-mail; sign in with the trial licence shown; session restored
on reload from the HttpOnly cookie with no tokens in web storage; MFA enrolment with 10 recovery
codes; sign out; sign in with password and authenticator code; MFA enrolment in the audit log; a
planned module page shows no invented data; no browser console errors; the realtime hub refuses
anonymous clients, accepts the API token and works over WebSocket through the front end.
Also passed against the development setup (Vite, API and realtime run with `dotnet run`).

```bash
scripts/backup.sh && scripts/restore.sh backups/<file>.dump --yes
```
Round trip restores the earlier state (4 users → backup → 5 → restore → 4) and the stack is
healthy afterwards. Same result with `backup.ps1` and `restore.ps1`.

Dependency checks: `dotnet list package --vulnerable --include-transitive` reports none (after
pinning `Microsoft.Bcl.Cryptography` 10.0.16 for GHSA-jhxf-6qff-p2jg); `npm audit --omit=dev`
reports none.

CI: run 49067291606 passed all five jobs (backend, frontend, desktop, security, compose with
browser tests). Each later push runs the same pipeline.

## Measured footprint (local mode, idle)

About 310 MB of RAM across containers (API 79 MiB, PostgreSQL 47, realtime 36, each worker ~26,
Mailpit 10, nginx 5, Redis 4). .NET images 324–354 MB each on a shared base; web image 91 MB.

## Hardening found by these checks

Testing the full install found and fixed: base64 padding lost when writing `.env`; nginx unable
to write its tmpfs as a non-root user; a duplicate nginx timeout; an OpenTelemetry option removed
in the current collector; Prometheus relabelling the service name; a vulnerable transitive
cryptography package; and the realtime service listening on the wrong port in development.

## Addendum: trading workspace screen

Added after the gate, at the product owner's request, so the home screen matches the intended
terminal layout. It adds no server feature and changes no gate above.

- **Home screen:** workspace tabs (add, rename, close), top bar with account figures, index strip
  and panels for watchlist, order ticket, market depth, two charts (candles and area), positions,
  orders and closed trades, funds and margin, news, and account and connection status. Panels
  resize with splitters (mouse or keyboard), maximise, close and add; layouts are saved per user.
  Layout and trading can each be locked.
- **No data connection (default):** every market panel says so and shows no price or balance; the
  order ticket says order entry is unavailable.
- **Demo mode:** a seeded simulator in the browser drives fictional `DEMO` instruments, and a
  browser-side order simulator fills market, limit and stop orders and keeps positions and
  margin. Every such panel, the top bar and the index strip carry DEMO.
- **Money and quantities** use `Dec`, a BigInt fixed-point decimal (8 places, half-even rounding);
  binary floating point is used only to place chart pixels.
- **Accessibility:** panels are labelled regions, splitters are keyboard-operable separators,
  charts have a table view and keyboard crosshair, rising and falling values carry ▲/▼ and a sign
  as well as colour, and both themes' colours were contrast- and colour-blind-checked.

Checks: `npm run format:check && npm run lint && npm run typecheck && npm test && npm run build`
pass with 46 frontend tests (decimal maths, simulator, order simulator, layout model and the
workspace page). `tests/e2e` now has 14 checks; the new one confirms that market panels show
*No data connection* and no prices or balances, or DEMO labels in demo mode. It passed against
the development setup in demo mode and against the Docker stack, where the strict
Content-Security-Policy reported no violations in either mode.
