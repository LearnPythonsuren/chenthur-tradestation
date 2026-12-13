# Production readiness checklist

Use this before running a cloud deployment for real customers, and before every release.
**Done** means verified in this repository (by a test, CI or a documented manual check). **Open**
means an operator or a later phase must do it. Nothing in this repository is yet ready to handle
real market data or orders; those checks are listed so they are not forgotten.

## Secrets and keys

| Check | State |
| --- | --- |
| No secret in git history (gitleaks over full history in CI) | Done |
| `.env.example` holds placeholders only; secrets generated per install | Done (`DeploymentSecretsTests`) |
| `.env` file permissions owner-only | Done on Linux (mode 600) and Windows (ACL) by the setup scripts |
| API refuses to start with missing, short or malformed keys | Done |
| Keys held in a vault or KMS rather than `.env` | Open: only the configuration key provider exists |
| Data-key rotation: re-encrypt stored credentials with the new key | Done: `rewrap-secrets` command (unit-tested v1 → v2); procedure in installation.md §7 |
| Key rotation procedure rehearsed (JWT, data key, licence key, pepper) | Open |
| Provider credentials encrypted, bound to tenant and connection, never returned or logged | Done (`ProviderSecurityTests`, browser e2e checks every API response) |
| `.env` backed up separately from database dumps, encrypted | Open (operator) |

## Network and transport

| Check | State |
| --- | --- |
| Only the web container is published; database, Redis and services are on an internal network | Done |
| Local mode binds 127.0.0.1 only | Done |
| TLS terminated in front of nginx for cloud, HSTS on | Open (operator): cloud overlay expects your TLS proxy |
| `TS_TRUSTED_PROXY_CIDR` set to the TLS proxy's address range | Open (operator) |
| Health endpoints not reachable from outside (`/health/*` returns 404 through nginx) | Done |
| Security headers and strict CSP; source maps not served | Done |
| SMTP over TLS with a real provider | Open: verified with Mailpit only |

## Identity and access

| Check | State |
| --- | --- |
| Argon2id password hashing, minimum length, lockout | Done |
| Refresh-token rotation with reuse detection; HttpOnly Secure SameSite=Strict cookie | Done |
| MFA required for the admin area | Done |
| No anonymous access except an allowlist (tested for every endpoint) | Done (`AccessControlTests`) |
| Tenant isolation tests | Done (`AccessControlTests`, `LeakageTests`, `ProviderSecurityTests`: every data-connection route returns 404 across tenants) |
| Only owners and individual clients manage data connections; other roles read only | Done (`ProviderSecurityTests`) |
| Database-level isolation (row-level security) | Open |
| Rate limits shared across replicas | Open: in-memory per instance |
| Platform owner bootstrapped by CLI only; no public admin endpoint | Done |

## Data

| Check | State |
| --- | --- |
| Migrations apply on a clean database and match the model | Done (CI) |
| App connects as a non-superuser role | Done |
| Backup and restore scripts, round-trip tested | Done (manual round trip, bash and PowerShell) |
| Scheduled backups copied off the machine; restore rehearsed | Open (operator) |
| Money and quantities stored as decimals; times in UTC | Done (ADR 0007) |
| Data export and account deletion workflow | Open (deferred) |

## Operations

| Check | State |
| --- | --- |
| Health checks on every container; stack waits for healthy | Done |
| Structured logs with correlation IDs; OpenTelemetry metrics and traces | Done |
| Metrics reach Prometheus; Grafana provisioned | Done (monitoring profile) |
| Alerting rules and on-call routing | Open |
| Containers non-root with read-only file systems | Done |
| Dependency vulnerability scans fail CI (NuGet, npm) | Done |
| Supported runtime (.NET 8 support ended 10 Nov 2026) | Open: upgrade to .NET 10 LTS (ADR 0008) |
| Load test against the §11.3 performance targets | Open (Phase 3 onward) |
| Signed Windows installer | Open (Phase 7) |

## Trading safety (before any market data or order feature ships)

| Check | State |
| --- | --- |
| Automated execution off by default; live trading unavailable | Done (nothing can place an order) |
| Each provider and broker integration tested against the vendor's real API, and its terms permit the use | Open: only the synthetic Mock adapter exists. GlobalDataFeeds needs official documentation, test credentials and confirmation of the data agreement (Phase 2 follow-up) |
| Provider sessions run once per connection across workers; reconnect with backoff and jitter | Done (lease and reconnect integration tests); not yet load-tested |
| DEMO label on simulated data; no fabricated live price | Done: every simulated panel, the top bar and the index strip carry DEMO; outside demo mode panels say *No data connection* (unit and browser tests). Re-check when a real feed arrives |
| Per-account risk limits, kill switch, idempotency, approval trail | Open (Phase 6) |
| One customer's feed never served to another | Open (Phase 3 tests) |
| Exchange time and receive time kept separate | Open (Phase 3) |
