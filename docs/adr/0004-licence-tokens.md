# 0004. ES256-signed licence tokens with a public JWKS

- Status: Accepted
- Date: 2026-12-12

## Context

Plans and entitlements must be enforced by the API, and also by the desktop app when it runs a
local install that may be offline for days. A client must be able to verify a licence without
holding a secret.

## Decision

- Licences live in the database with a state machine: Pending, Active, Grace, Suspended, Expired,
  Revoked. Trials get no grace period. Device activations are limited per plan, and a device
  fingerprint must be at least 16 characters.
- On activation and heartbeat the API returns a licence token: a JWS signed with ECDSA P-256
  (ES256), `typ` `licence+jwt`, carrying licence, tenant and activation IDs, a hash of the device
  fingerprint, plan, status, trial flag, features, limits, expiry, grace end and an
  offline-valid-until time. Offline grace defaults to 7 days.
- Public keys are published as a JWKS at `GET /api/v1/licences/signing-keys`, with previous keys
  kept for rotation. A standard JWT library can verify a token (covered by a contract test).
- The API enforces features server-side (`RequireFeature`, 403 `FEATURE_NOT_ENTITLED`). The
  frontend only hides what the API would refuse.

## Consequences

- The private key must be kept and backed up; losing it invalidates every issued token.
- Revocation reaches offline clients only at their next heartbeat, so offline grace is short.
- The desktop client that stores and checks tokens offline is Phase 7 work.
