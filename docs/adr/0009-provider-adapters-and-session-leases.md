# 0009. Provider adapters, write-only credentials and worker-owned sessions with leases

- Status: Accepted
- Date: 2026-12-13

## Context

Phase 2 (spec §14) needs a provider registry, a credential vault, a capability model, a connection
lifecycle, a mock provider and health and entitlement screens. Spec §0 requires multiple providers
behind interfaces, the customer's own credentials, and no invented vendor details. Spec §5.1
sketches `IMarketDataProvider` and allows refining it; §11.1 asks for reconnects with backoff and
jitter and graceful shutdown.

The API scales horizontally and answers requests; a provider session is long-lived and must run
exactly once per connection, even with several market-data workers.

## Decision

1. **Adapters.** Each provider implements `IMarketDataProvider`:
   `Descriptor` (code, fields, environments, capabilities), `TestConnectionAsync` and
   `ConnectAsync`, which returns an `IMarketDataSession` (subscribe, unsubscribe, read events,
   disconnect, rate-limit status). This refines §5.1: per-connection state lives in the session
   object, so one adapter instance serves every tenant with no shared mutable state, and the
   adapter declares its own fields instead of the core guessing them. Vendor names, endpoints and
   message formats stay inside the adapter.
2. **Catalogue from code.** Registered adapters are written to the `providers` table by
   `migrate` (and API start-up when `MigrateOnStartup` is on). A provider that is known but has no
   verified adapter is listed as `DocumentationRequired`, with no fields and no endpoints:
   GlobalDataFeeds is listed this way until its official documentation and test credentials are
   supplied (spec §5.4).
3. **Write-only credentials.** All secret fields of a connection are one JSON document encrypted
   with AES-256-GCM (ADR 0003). The associated data binds it to the tenant, the connection and the
   provider, so ciphertext copied to another row does not decrypt. Responses carry masked hints
   only (the last four characters of values of 16 or more characters). Unknown field names are
   rejected and never echoed. `rewrap-secrets` re-encrypts stored values with the active key.
4. **Desired state in the API, sessions in the worker.** Connect and disconnect only record the
   desired state. The market-data worker reconciles every two seconds: it claims a connection
   with a conditional `UPDATE` that sets `session_owner` and `lease_expires_at` (30 seconds),
   renews the lease with each heartbeat, and makes every later write conditional on still owning
   it. On shutdown it hands its leases back; after a crash the lease expires and another worker
   takes over.
5. **Reconnects.** Retryable failures reconnect with exponential backoff and equal jitter (1 s
   base, 60 s cap). Non-retryable failures (rejected credentials, invalid configuration,
   credentials that no longer decrypt) set the connection to `Failed` and reset the desired state,
   so the worker does not hammer the provider.
6. **Testing runs in the API request** with a 15-second timeout, rate-limited per workspace
   (20 per minute by default). A successful test replaces the stored entitlements with what the
   provider reported. Connecting needs a successful test of the current credentials.
7. **Health is derived.** The API reports the worker's last heartbeat and flags *waiting for
   worker* (connect requested, nobody claimed it) and *stale* (no heartbeat for 30 seconds).

## Consequences

- One session per connection across any number of workers, without a separate coordinator. If a
  worker pauses for longer than its lease (for example a frozen VM), another worker may open a
  second session; the paused one stops at its next failed heartbeat (within one reconcile
  interval). Providers that allow one session per account may briefly reject one of them.
- Coordination is database polling: cheap for hundreds of connections, but a connect takes up
  to one reconcile interval to start. A Redis notification can shorten this later.
- The API never holds a provider session, so it stays stateless; the worker needs the database
  and the encryption key (Compose maps both to it).
- Phase 3 adds instrument subscriptions and normalised events through the same session object;
  the selected exchanges and segments stored now take effect then.
- Losing or changing the encryption key makes stored credentials unreadable: the connection
  reports `CREDENTIALS_UNREADABLE` and the client enters them again.
