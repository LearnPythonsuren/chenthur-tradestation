# Architecture decision records

Each record states one decision, why it was made and what it costs. Supersede a record with a new
one rather than editing history.

| # | Decision | Status |
| --- | --- | --- |
| [0001](0001-modular-monolith.md) | Modular monolith API plus separate realtime service and workers | Accepted |
| [0002](0002-identity-and-sessions.md) | Own identity with Argon2id, short JWT access tokens and rotating refresh tokens | Accepted |
| [0003](0003-secrets-at-rest.md) | AES-256-GCM key ring for secrets at rest; keys outside the database | Accepted |
| [0004](0004-licence-tokens.md) | ES256-signed licence tokens with a public JWKS | Accepted |
| [0005](0005-tenant-isolation.md) | Tenant isolation with EF Core query filters that fail closed | Accepted |
| [0006](0006-desktop-tauri.md) | Windows desktop app with Tauri 2 around the web app | Accepted |
| [0007](0007-money-and-time.md) | Decimal for money and quantities; UTC storage, user timezone display | Accepted |
| [0008](0008-runtime-version.md) | Stay on .NET 8 as specified; plan the move to .NET 10 LTS | Accepted, review due |
| [0009](0009-provider-adapters-and-session-leases.md) | Provider adapters, write-only credentials, worker-owned sessions with leases | Accepted |
| [0010](0010-market-data-engine.md) | Shared instrument master scoped by entitlement, per-tenant quote fan-out, GlobalDataFeeds adapter (unverified) | Accepted |
