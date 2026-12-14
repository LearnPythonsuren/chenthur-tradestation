# Chenthur TradeStation

A multi-market trading terminal for Indian and international markets, for the web and for Windows
desktop, that runs in the cloud, on a customer's own PC, or both. Each customer brings their own
market-data and broker accounts; the platform never shares one customer's feed or credentials with
another.

> **Status: Phases 0–3 complete, plus the trading workspace screen.** The secure multi-tenant
> shell works: registration, sign-in with two-step verification, workspaces, plans and licences,
> device activation and an audit log. Under **Data Connections** a client adds their own
> market-data provider (credentials encrypted, write-only), tests it and connects. The workspace
> watchlist then searches the instruments that connection is entitled to and streams **live quotes**
> through the realtime hub, with receive time shown and exchange time only when the provider sends
> it. Adapters: a synthetic **Mock** provider (labelled SYNTHETIC) and **GlobalDataFeeds**, built
> from the vendor's public documentation and marked **Unverified** until it has run against their
> live service with a client's own key. Charts arrive in Phase 4; nothing can place a real order.
> See [known limitations](docs/known-limitations.md).

| Phase | Scope | State |
| --- | --- | --- |
| 0 | Repository, build, tests, CI, Docker Compose, ADRs | Done |
| 1 | Identity, MFA, tenants, roles, licences, devices, audit | Done |
| – | Trading workspace screen: panels, saved layouts, browser-side demo simulator | Done (live quotes since Phase 3; charts and trading in Phases 4–5) |
| 2 | Provider connection framework: registry, credential vault, capabilities, lifecycle, Mock provider, health and entitlement screens | Done |
| 3 | Market-data engine: instrument master, provider mappings, normalised quotes, Redis distribution, realtime hub, stale and gap detection, live watchlist; GlobalDataFeeds adapter | Done (GlobalDataFeeds unverified: no live test credentials yet) |
| 4 | Charts and market analytics | Next |
| 5 | Portfolio and paper trading | Planned |
| 6 | Broker integrations and controlled live execution | Planned |
| 7 | Windows installer and hybrid deployment | Planned |

## Quick start

You need Docker Desktop (Windows, macOS) or Docker Engine with Compose v2 (Linux), and Git.
Full instructions, requirements and troubleshooting: [docs/installation.md](docs/installation.md).

**Windows (PowerShell):**

```powershell
git clone https://github.com/LearnPythonsuren/chenthur-tradestation.git
cd chenthur-tradestation
.\scripts\setup.ps1
```

**Linux or macOS:**

```bash
git clone https://github.com/LearnPythonsuren/chenthur-tradestation.git
cd chenthur-tradestation
scripts/setup.sh
```

The script creates `.env`, generates every secret, builds the images and starts the stack. Then:

1. Open http://localhost:8080 and register.
2. Read the verification e-mail in Mailpit at http://localhost:8025.
3. Optional, for the admin area: make yourself platform owner, then turn on two-step
   verification under *Settings → Security*:
   `docker compose run --rm api bootstrap-platform-owner --email you@example.com`

To look around the workspace with simulated data, set `TS_DEMO_MODE=true` in `.env` and run
`docker compose up -d`. Every simulated panel is then labelled **DEMO**.

Back up with `scripts/backup.sh` (or `.\scripts\backup.ps1`); restore with `scripts/restore.sh`.

## Safety defaults

- Automated and live trading are **off** and cannot be turned on in this release.
- A market-data key never grants permission to place orders; broker credentials are separate.
- Secrets live only in `.env` (created per install, never committed) and are never sent to the
  browser. Stored credentials are encrypted with AES-256-GCM.
- Without a market-data connection, every market panel says **No data connection** and shows no
  price or balance. With one, quotes come only from that connection, only for instruments it is
  entitled to, and are never sent to another workspace. Demo mode (`TS_DEMO_MODE=true`) fills the panels with fictional instruments
  (`DEMO50`, `DEMOBANK`, …) from a simulator in the browser, labels each one **DEMO**, and
  simulates orders in the browser only. Nothing is sent to a broker, and no made-up price is ever
  shown as live.
- Times are stored in UTC and shown in each workspace's timezone (default `Asia/Kolkata`). Money
  and quantities use decimals.

## Development

Prerequisites: .NET SDK 8.0.4xx, Node.js 22, Docker (for PostgreSQL in tests). Developer setup
without containers for the app: [installation.md §11](docs/installation.md#11-developer-setup-without-docker-for-the-app).

```bash
# Backend: build (warnings are errors), unit, integration, security and contract tests,
# format check and EF migration drift check
scripts/test-backend.sh --start-postgres

# Frontend
cd frontend && npm ci
npm run format:check && npm run lint && npm run typecheck && npm test && npm run build

# Desktop shell (Rust, Tauri 2)
cd desktop/src-tauri && cargo fmt --check && cargo clippy --locked --all-targets -- -D warnings && cargo test --locked

# End-to-end against a running stack
cd tests/e2e && npm ci && npm test
```

CI ([.github/workflows/ci.yml](.github/workflows/ci.yml)) runs all of the above, plus secret
scanning over the full git history, dependency vulnerability checks, and a full Docker Compose
install with browser tests.

## Repository layout

| Path | Contents |
| --- | --- |
| `backend/` | .NET 8 solution: API, realtime (SignalR), workers, domain, application, infrastructure, tests |
| `frontend/` | React + TypeScript web app (Vite) |
| `desktop/` | Tauri 2 Windows shell around the web app |
| `python-workers/` | Reserved for analytics where Python has a clear advantage |
| `database/` | Seed data notes (schema is in EF Core migrations under `backend/`) |
| `deploy/` | Dockerfiles, nginx, PostgreSQL init, monitoring configuration |
| `scripts/` | Setup, backup, restore and test scripts (bash and PowerShell) |
| `tests/e2e/` | Browser and realtime end-to-end checks |
| `docs/` | Installation, architecture, API, ADRs, limitations, milestone reports |

## Documentation

- [Installation, configuration, backup and restore](docs/installation.md)
- [Architecture](docs/architecture.md) and [API (OpenAPI)](docs/api/openapi.json)
- [Architecture decision records](docs/adr/README.md)
- [Known limitations](docs/known-limitations.md)
- [Production readiness checklist](docs/production-readiness.md)
- [Phase 0 and 1 acceptance report](docs/milestones/phase-0-1.md)
- [Phase 2 acceptance report](docs/milestones/phase-2.md)
- [Phase 3 acceptance report](docs/milestones/phase-3.md)
- [Repository assessment](docs/00-repository-assessment.md)
