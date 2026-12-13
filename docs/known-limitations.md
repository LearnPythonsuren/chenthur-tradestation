# Known limitations

Status at the end of Phase 0 and Phase 1. Everything here is deliberate or deferred, not
hidden. Each item names where it will be fixed; "Phase n" refers to the roadmap in the master
specification (§14).

## Scope not yet built

| Area | State | Planned |
| --- | --- | --- |
| Market data, providers, instruments, charts | Not started. No provider adapter exists and no price is ever shown. | Phases 2–4 |
| Paper trading, portfolio, orders | Not started. | Phase 5 |
| Broker adapters and live execution | Not started. Live trading is off and cannot be turned on: `system/info` reports `liveTradingAvailable: false`. | Phase 6 |
| Workers (market data, history, analytics, strategy, execution) | Skeletons only: they start, report health and export telemetry, and do nothing else. | Phases 3–6 |
| Python workers | Folder and README only. | When a Python library gives a clear advantage |
| Windows installer | Tauri shell builds and tests on Linux CI; no Windows installer has been built or signed. | Phase 7 |
| Hybrid licence sync | `TS_DEPLOYMENT_MODE=Hybrid` is accepted, but a local install does not yet call a cloud licence server; licences are issued by the local API. | Phase 7 |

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
  `v2` means adding a variable to the API service. Re-encryption of old values is not automated.
- **Redis is only health-checked.** Nothing uses it yet; it is in place for SignalR backplane,
  caching and rate limits.
- **The CSP is strict** (`style-src 'self'`, no inline scripts). Future chart libraries that inject
  inline styles will need a reviewed exception.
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
