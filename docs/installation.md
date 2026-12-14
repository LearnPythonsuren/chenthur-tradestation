# Installation, configuration, backup and restore

Three ways to run the same code:

| Mode | Who | Compose files | Reachable from |
| --- | --- | --- | --- |
| **Local** | One trader or office on one PC or server | `docker-compose.yml` + `docker-compose.local.yml` | That machine only (127.0.0.1) |
| **Hybrid** | Local install that will sync licences with the cloud | as Local, `TS_DEPLOYMENT_MODE=Hybrid` | That machine only; cloud licence sync is Phase 7 |
| **Cloud** | Hosted service for many customers | `docker-compose.yml` + `docker-compose.cloud.yml` | The internet, through your TLS proxy |

## 1. Requirements

Measured on the Phase 3 stack with one Mock data connection streaming to a browser: about 740 MB
RAM in containers (API ~225 MB, market-data worker ~130 MB, realtime ~125 MB). Real feeds with many
instruments and users need more; size the worker and realtime service by load.

| | Minimum | Recommended |
| --- | --- | --- |
| OS | Windows 10/11 x64 with WSL 2, Ubuntu 22.04+/Debian 12, or macOS 13+ | Windows 11 / Ubuntu 24.04 |
| CPU | 2 cores | 4 cores |
| RAM | 8 GB (Docker Desktop itself needs ~2 GB) | 16 GB |
| Disk | 15 GB free (images ~1.5 GB, build cache ~2.5 GB, data) | 40 GB SSD |
| Software | Docker Desktop 4.x or Docker Engine 24+ with Compose v2, Git | |

## 2. Local install on Windows

1. Install **Docker Desktop** (https://docs.docker.com/desktop/) with the WSL 2 backend, start it
   and wait for "Engine running".
2. Install **Git** and clone the repository:
   ```powershell
   git clone https://github.com/LearnPythonsuren/chenthur-tradestation.git
   cd chenthur-tradestation
   ```
3. Run the setup script (if PowerShell blocks scripts, run
   `Set-ExecutionPolicy -Scope Process Bypass` first):
   ```powershell
   .\scripts\setup.ps1
   ```
   It creates `.env`, generates every secret, builds the images (the first build takes several
   minutes) and starts the stack. It is safe to run again; existing secrets are never replaced.
4. Open **http://localhost:8080** and register. The verification e-mail arrives in Mailpit at
   **http://localhost:8025**.
5. Make your account the platform owner, then enable two-step verification under
   *Settings → Security* (the admin area requires an MFA sign-in):
   ```powershell
   docker compose run --rm api bootstrap-platform-owner --email you@example.com
   ```
   Sign out and in again with your authenticator code to see the **Admin** menu.

## 3. Local install on Linux or macOS

```bash
git clone https://github.com/LearnPythonsuren/chenthur-tradestation.git
cd chenthur-tradestation
scripts/setup.sh
```

Then follow steps 4–5 above.

Behind a TLS-inspecting corporate proxy, pass its CA certificate so package downloads during the
build succeed (it is used only during the build and never stored in an image):
`TS_BUILD_CA_FILE=/path/to/ca.pem scripts/setup.sh` or `.\scripts\setup.ps1 -BuildCaFile C:\path\ca.pem`.

## 4. Cloud install

Prerequisites: a Linux VM or container host, a domain name, a TLS certificate, an SMTP service,
and a firewall that exposes only your TLS proxy.

1. Clone the repository and run `scripts/setup.sh --cloud --no-start`.
2. Edit `.env`:
   - `TS_PUBLIC_URL=https://trade.example.com` (used in e-mail links)
   - `SMTP_HOST`, `SMTP_PORT`, `SMTP_SECURITY` (`StartTls` or `SslOnConnect`), `SMTP_USERNAME`,
     `SMTP_PASSWORD`, `EMAIL_FROM`
   - `TS_TRUSTED_PROXY_CIDR` = the address range of your TLS proxy or load balancer, so the real
     client address is used for rate limiting and audit.
   - Optionally `TS_BIND_ADDRESS=127.0.0.1` when the TLS proxy runs on the same host.
3. `docker compose up -d --build --wait`
4. Put a TLS-terminating reverse proxy (cloud load balancer, Caddy, nginx, Traefik) in front of
   port `TS_HTTP_PORT` (8080). It must forward `X-Forwarded-For` and `X-Forwarded-Proto`, and pass
   WebSocket upgrades for `/hubs/`.
5. Store a copy of `.env` in your secret manager; see section 7.

PostgreSQL and Redis are never published. The cloud overlay refuses to start without
`TS_PUBLIC_URL` and `SMTP_HOST`.

**Do not run a production service on .NET 8** (out of support since November 2026); see
`docs/adr/0008-runtime-version.md`.

## 5. Configuration reference

`.env` is read by Docker Compose, which maps each value only to the services that need it: the
workers get the Redis and telemetry settings, the realtime service also the JWT key and the database
password (it checks entitlements before streaming quotes), the API and the market-data worker get
the database password and the data-encryption key (the worker opens provider sessions with stored
credentials), and only the API gets the hashing and licence keys.

| `.env` variable | Service setting | Purpose |
| --- | --- | --- |
| `COMPOSE_FILE`, `COMPOSE_PROFILES` | – | Which overlay and optional profiles (`monitoring`, `timescale`) to run |
| `TS_VERSION`, `TS_IMAGE_PREFIX` | – | Image tags; point the prefix at your registry to use prebuilt images |
| `TS_DEPLOYMENT_MODE` | `Tenancy__DeploymentMode` | `Local`, `Hybrid` or `Cloud`, recorded on new workspaces |
| `TS_DEMO_MODE` | `Product__DemoMode` | Shows a DEMO badge everywhere; never enables live data or trading |
| `TS_MOCK_PROVIDER_ENABLED` | `MarketData__MockProviderEnabled` | Lists the synthetic Mock data provider (default `true`, for trying Data Connections). Set `false` in production |
| `TS_GDF_ENABLED` | `MarketData__GlobalDataFeeds__Enabled` | Lists the GlobalDataFeeds adapter (default `true`; marked *Unverified*, see below). Set `false` to hide it |
| `TS_PUBLIC_URL` | `Frontend__BaseUrl` | Address in e-mail links |
| `TS_HTTP_PORT`, `TS_BIND_ADDRESS` | – | Published web port and interface |
| `TS_TRUSTED_PROXY_CIDR` | nginx `set_real_ip_from` | Proxies allowed to report the client address |
| `TS_REFRESH_COOKIE_SECURE` | `Auth__RefreshCookieSecure` | Keep `true`; browsers accept Secure cookies on `http://localhost` |
| `POSTGRES_PASSWORD` | postgres superuser | Used only by the database container and backups |
| `APP_DB_PASSWORD` | `ConnectionStrings__Default` | The application's own non-superuser role |
| `REDIS_PASSWORD` | `Redis__ConnectionString` | Redis requires a password |
| `JWT_SIGNING_KEY` | `Jwt__SigningKey` | Signs access tokens (API and realtime) |
| `SECRETS_KEY_VERSION`, `SECRETS_KEY_V1` | `Secrets__KeyVersion`, `Secrets__Keys__v1` | Encrypts stored credentials (ADR 0003) |
| `HASHING_PEPPER` | `Security__HashingPepper` | Keyed hashes of IPs, device IDs, e-mails |
| `LICENCE_SIGNING_KEY_ID`, `LICENCE_SIGNING_PRIVATE_KEY` | `LicenceSigning__*` | Signs licence tokens (ADR 0004) |
| `EMAIL_FROM`, `SMTP_*` | `Email__*` | Outgoing e-mail |
| `OTEL_EXPORTER_OTLP_ENDPOINT` | same | Telemetry export, e.g. `http://otel-collector:4317` |
| `GRAFANA_ADMIN_PASSWORD` | Grafana | Monitoring profile only |

### Market data and GlobalDataFeeds

Each client connects their own provider account under **Data Connections**; nothing in `.env`
holds a vendor key. For GlobalDataFeeds the client enters the WebSocket address and API key that
the vendor issued to them, tests the connection (this reads their plan: exchanges, expiry, delayed
exchanges) and connects. Quotes then appear in the workspace watchlist for instruments they add.

- The adapter is **unverified**: it follows the vendor's public documentation and has not run
  against their live service yet. Check the first session against the vendor's own terminal.
- A GlobalDataFeeds key allows **one session at a time**. Do not use the same key in two
  connections or in another application while connected; testing is disabled while connected.
- The vendor documents `ws://` addresses, which are not encrypted. Ask for a `wss://` address. To
  refuse `ws://` altogether, set `MarketData__GlobalDataFeeds__RequireEncryptedEndpoint=true` on
  the `api` and `marketdata-worker` services.
- Endpoints that resolve to private, loopback or reserved addresses are refused, so a connection
  cannot reach services inside your network.
- Instrument lists are downloaded after a session connects and refreshed at most every 12 hours
  (`MarketData__InstrumentRefreshHours`).

Realtime limits (`realtime` service): `Realtime__MaxSubscriptionsPerClient` (200),
`Realtime__MaxInstrumentsPerCall` (50), `Realtime__FlushIntervalMilliseconds` (200). Per data
connection: `MarketData__MaxSubscriptionsPerConnection` (500) on the market-data worker.

Plans, prices, features, limits, trial length and grace periods are in
`backend/src/TradeStation.Api/appsettings.json` (`Licensing` section) and can be overridden with
environment variables such as `Licensing__TrialDays=30`.

## 6. Monitoring

Set `COMPOSE_PROFILES=monitoring` and `OTEL_EXPORTER_OTLP_ENDPOINT=http://otel-collector:4317` in
`.env`, then `docker compose up -d`. Grafana is at http://localhost:3000 (user `admin`, password
`GRAFANA_ADMIN_PASSWORD`) with Prometheus pre-configured; every service reports metrics under its own
`job` label. Traces and logs reach the collector; point its exporters at your tracing and log
backend in `deploy/monitoring/otel-collector.yaml`.

Every container has a health check: `docker compose ps` shows `healthy` when a service and its
dependencies are working.

## 7. Backup and restore

What to back up:

1. **The database**: `scripts/backup.sh` or `.\scripts\backup.ps1` writes
   `backups/tradestation-<UTC time>.dump` (PostgreSQL custom format) from the running stack.
2. **`.env`**: it holds the keys that decrypt stored credentials and sign licences. Without the
   matching `.env` a restored database is unreadable. Store it separately and encrypted.

Restore (replaces all current data; asks for confirmation unless `--yes`/`-Yes`):

```bash
scripts/restore.sh backups/tradestation-20261213T043846Z.dump
```
```powershell
.\scripts\restore.ps1 backups\tradestation-20261213T043846Z.dump
```

The restore stops the application services, restores in a single transaction (a failure leaves
the database unchanged) and starts the stack again. Test a restore regularly.

Schedule backups with Task Scheduler (Windows) or cron (Linux), and copy the files off the machine.

### Rotating the data-encryption key

Stored provider credentials and MFA secrets are encrypted with the key named by
`SECRETS_KEY_VERSION` (ADR 0003). To rotate it:

1. Back up the database and `.env`.
2. Generate a key: `openssl rand -base64 32` (or `docker compose run --rm migrate generate-secrets`
   and take the `Secrets__Keys__v1` value from its output).
3. Add `SECRETS_KEY_V2=<new key>` to `.env`, set `SECRETS_KEY_VERSION=v2`, and map
   `Secrets__Keys__v2: ${SECRETS_KEY_V2}` for the `api`, `migrate` and `marketdata-worker`
   services in a `docker-compose.override.yml`, keeping `Secrets__Keys__v1`.
4. `docker compose up -d`, then re-encrypt everything with the new key:
   `docker compose run --rm migrate rewrap-secrets`. It logs how many records it re-encrypted and
   writes a `secrets.rewrapped` audit event.
5. Keep `SECRETS_KEY_V1` until every backup taken before the rotation has expired; a restored old
   backup needs it.

## 8. Upgrading

```bash
scripts/backup.sh
git pull
docker compose up -d --build --wait
```

The `migrate` service applies database migrations before the API starts; if a migration fails the
API does not start and the previous data is untouched (restore the backup to roll back the code).

## 9. Uninstalling

`docker compose down` stops the stack and keeps data. `docker compose down -v` also **deletes all
data volumes** (database, Redis, monitoring).

## 10. Troubleshooting

| Symptom | Cause and fix |
| --- | --- |
| `required variable ... is missing a value: Run scripts/setup to create .env` | `.env` is missing or a secret is empty. Run the setup script. |
| `Docker is installed but not running` | Start Docker Desktop and wait for "Engine running". |
| Port 8080 already in use | Set `TS_HTTP_PORT=8081` (and `TS_PUBLIC_URL`) in `.env`, then `docker compose up -d`. |
| No verification e-mail | Local: open http://localhost:8025. Cloud: check `docker compose logs api` for SMTP errors. |
| "Too many requests" when signing in | Sign-in endpoints allow 10 requests per minute per address. Wait a minute. |
| Signed out immediately when opening the app from another PC over plain http | The session cookie is `Secure`. Use https, or on a private network only set `TS_REFRESH_COOKIE_SECURE=false`. |
| A service is `unhealthy` | `docker compose logs <service>`; the API refuses to start on missing or malformed keys and says which. |
| A data connection stays *Waiting for the market-data worker* | `docker compose ps marketdata-worker` should be `healthy`; see `docker compose logs marketdata-worker`. |
| The watchlist says *Connecting to live quotes…* or *Offline, retrying* | The browser cannot reach `/hubs/market`: `docker compose ps realtime` should be `healthy`; a proxy in front of nginx must pass WebSocket upgrades. |
| A watchlist tile says the instrument cannot be served | The reason is shown: no licence, the data connection is not connected, or the provider account is not entitled to that exchange segment. Test the connection again to refresh its entitlements. |
| GlobalDataFeeds: *closed this session because the same API key was used to open another one* | The vendor reported "Key already in use by other session": the key is open elsewhere (another connection, terminal or program). Close that session, then connect again; the platform does not retry this error on its own. |
| A data connection reports `CREDENTIALS_UNREADABLE` | The stored credentials were encrypted with a key this installation no longer has (for example a database restored with a different `.env`). Replace the credentials on the connection's page. |

## 11. Developer setup (without Docker for the app)

Prerequisites: .NET SDK 8.0.4xx, Node.js 22, PostgreSQL 16 (for example
`docker run -d -p 127.0.0.1:5432:5432 -e POSTGRES_PASSWORD=postgres postgres:16-alpine`).

```bash
cd backend
dotnet tool restore
# one-time: development secrets into user-secrets (never into files in the repository)
dotnet run --project src/TradeStation.Api -- generate-secrets | grep -vE '^(#|POSTGRES)' |
  while IFS= read -r line; do key="${line%%=*}"; dotnet user-secrets --project src/TradeStation.Api set "${key//__/:}" "${line#*=}"; done
dotnet user-secrets --project src/TradeStation.Api set "ConnectionStrings:Default" \
  "Host=localhost;Port=5432;Database=tradestation_dev;Username=postgres;Password=postgres"
dotnet run --project src/TradeStation.Api        # http://localhost:5080, Swagger at /swagger
dotnet run --project src/TradeStation.Realtime   # second terminal: http://localhost:5090 (SignalR hub)
```

The realtime service shares the API's user-secrets in Development, so both use the same token key.

PowerShell equivalent of the secrets step:

```powershell
dotnet run --project src/TradeStation.Api -- generate-secrets |
  Where-Object { $_ -and -not $_.StartsWith('#') -and -not $_.StartsWith('POSTGRES') } |
  ForEach-Object { $k, $v = $_ -split '=', 2; dotnet user-secrets --project src/TradeStation.Api set ($k -replace '__', ':') $v }
```

In Development the API migrates the database on start and writes e-mails as `.eml` files to
`data/mail` at the repository root instead of sending them.

```bash
cd frontend
npm ci
npm run dev        # http://localhost:5173, proxies /api to :5080 and /hubs to :5090
```

Tests: see `docs/milestones/phase-0-1.md` for every command.
