# 0005. Tenant isolation with EF Core query filters that fail closed

- Status: Accepted
- Date: 2026-12-12

## Context

Tenant data (members, licences, audit events, and later provider and broker connections,
watchlists, strategies, orders and fills) must never leak across tenants. A missing filter in one
query must not become a breach.

## Decision

- Every tenant-owned entity has a global query filter comparing its tenant ID with the tenant ID of
  the authenticated request. With no tenant in context the comparison is with null, so queries
  return nothing: they fail closed.
- The tenant ID comes only from the validated access token, never from a URL or request body.
  The realtime hub likewise derives the group from the token.
- Platform administration bypasses filters explicitly (`IgnoreQueryFilters`) in admin-only code
  paths that require PlatformOwner and MFA.
- Security tests prove that one tenant cannot read or change another's data and that every
  non-public route requires authentication.

## Consequences

- Isolation depends on application code; a raw SQL query would bypass it. Raw SQL is avoided and
  reviewed.
- Planned defence in depth: PostgreSQL row-level security keyed on a per-connection tenant
  setting, before the first broker credentials are stored (Phase 6 at the latest).
