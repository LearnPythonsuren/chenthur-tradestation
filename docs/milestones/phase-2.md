# Phase 2 acceptance report: provider connection framework

Date: 2026-12-13. Branch `claude/phase-2-provider-connections` (from `claude/phase-0-1-foundation`).

## Result

The Phase 2 deliverable, *a client can securely connect and test an authorized provider*, works
end to end with the synthetic **Mock** provider: in a real browser against the Docker stack, a
client adds a connection with their own credentials, tests it, connects through the market-data
worker, watches heartbeats arrive, disconnects and deletes it, and no API response or page ever
contains the secrets.

**No real provider is integrated.** GlobalDataFeeds is listed as *not available yet*. Building its
adapter needs its current official API documentation, test credentials, and confirmation that the
data agreement allows this use (spec §0 rules 8 and 15, §5.4); no endpoint, field or message format
was guessed. Gaps are listed in [known-limitations.md](../known-limitations.md#data-connections).

## Roadmap items (spec §14, Phase 2)

| Item | Delivered | Evidence |
| --- | --- | --- |
| Provider registry | Adapters register in code; `migrate` syncs the catalogue to `providers`; `GET /providers`, `GET /providers/{code}/capabilities` | Integration test `The_catalogue_lists_…`; registry unit tests |
| Credential vault | AES-256-GCM, one document per connection, associated data binds tenant, connection and provider; write-only fields, masked hints; `rewrap-secrets` for key rotation | `ProviderSupportTests` (vault, rewrap v1 → v2, hints, redaction); `ProviderSecurityTests` (no clear text in database, logs, responses; copied ciphertext fails) |
| Capability model | Data types, exchanges and segments, limits, exchange-timestamp and sequence-number flags; account capabilities from the last test | Unit and integration tests; capabilities card |
| Connection lifecycle | Create, update, replace credentials, test, connect, disconnect, delete; desired state in the API, sessions in the worker with leases; reconnect with backoff and jitter; graceful lease hand-back ([ADR 0009](../adr/0009-provider-adapters-and-session-leases.md)) | `ProviderConnectionTests` (lifecycle, reconnect, non-retryable failure, two workers, orphaned session, plan limit) |
| Mock provider | Sandbox only, synthetic heartbeats, special keys for each failure path | `MockProviderTests`; integration and browser tests |
| GlobalDataFeeds adapter | **Not built**: waits for official documentation and credentials | Listed as `DocumentationRequired`, cannot be selected |
| Health and entitlement screens | Data Connections list, add form, detail page with session health (waiting for worker, stale), last test, credentials, segments, capabilities, entitlements; workspace top bar and panels report the connection truthfully | 11 frontend tests; browser e2e with screenshots |

Spec §3.3 checklist: add provider ✔, sandbox/live environment choice ✔ (each adapter declares
which it supports; Mock is Sandbox only), required fields ✔, test ✔, health and capabilities ✔,
exchanges and segments ✔, refresh credentials ✔, disconnect and securely delete ✔, last
connection, error state and rate-limit status ✔, AES-256-GCM with keys outside the database and a
versioned key id ✔, never returned, masked only ✔.

Spec §7.3 endpoints: all 13 are implemented and listed in [`openapi.json`](../api/openapi.json)
(contract test `OpenApi_documents_required_operation`).

## Commands and results

Run on 2026-12-13 in a Linux container (.NET SDK 8.0.428, Node 22, PostgreSQL 16, Docker).

| Command | Result |
| --- | --- |
| `scripts/test-backend.sh` (build with warnings as errors, unit, integration, security, contract, `dotnet format --verify-no-changes`, EF drift) | Pass: 129 unit, 55 integration, 37 security, 45 contract tests (266); format clean; *No changes have been made to the model since the last migration* |
| `cd frontend && npm run format:check && npm run lint && npm run typecheck && npm test && npm run build` | Pass: 57 tests in 9 files; production build 446 kB JS (133 kB gzip) |
| `docker build` api, marketdata-worker, web; `docker compose up -d` on the existing volume | Pass: `migrate` applied `20261213095645_ProviderConnections` and synced 2 providers; all 11 services `healthy` |
| `cd tests/e2e && npm test` | Pass: 24 checks (auth flow 11, realtime hub 3, data connections 10), run back to back |
| gitleaks on all changed files | No leaks found |

The integration and security tests drive a real `ConnectionSupervisor` against PostgreSQL with a
controllable clock, so leases, reconnect backoff and timeouts are tested without waiting.

## Security checks added

- Every data-connection route answers 404 to another tenant (no existence leak) and changes nothing.
- ReadOnly, Trader and StrategyOperator members can read but get 403 on every change.
- A `tenantId` smuggled into a request body is ignored.
- Secret values never appear in any response, log line, audit record or database column; the
  ciphertext is present and tagged with the key version.
- Ciphertext copied into another tenant's connection fails to decrypt (`CREDENTIALS_UNREADABLE`).
- An unknown field name is not echoed back (a pasted secret can end up as a key).
- Test and connect are rate-limited per workspace; vendor exception messages are never logged.
- The browser keeps no submitted secrets after the form closes (mutations use `gcTime: 0`).

## Hardening found by these checks

- Unknown credential field names were echoed in validation errors; they are now never repeated.
- Endpoints returning 201 and 202 lacked response schemas in OpenAPI; they now declare them.
- Shared-database integration tests showed that a stopping worker correctly hands its lease back,
  so tests now disconnect their connections before stopping a worker.
- The end-to-end scripts now wait out the sign-in rate limit once instead of failing when run back
  to back.

## Known gaps

See [known-limitations.md](../known-limitations.md#data-connections). The main ones:

1. No real provider adapter. GlobalDataFeeds needs official docs, test credentials and licence confirmation.
2. No instrument subscriptions, quotes or normalised event storage until Phase 3; a session carries heartbeats only.
3. Encryption keys come from configuration only (no DPAPI or KMS); rotation needs a Compose override plus `rewrap-secrets`.
4. Deleted credentials can remain in PostgreSQL dead tuples until vacuum, and in older backups.
5. Entitlements are not re-verified on a schedule; no alerts on connection failure (Phase 4).

## Screenshots

The browser e2e writes them when `E2E_SCREENSHOTS` is set: `10-data-connections-empty.png`,
`11-add-connection.png`, `12-connection-connected.png`, `13-workspace-connected.png`. CI uploads
them as the `e2e-screenshots` artifact.
