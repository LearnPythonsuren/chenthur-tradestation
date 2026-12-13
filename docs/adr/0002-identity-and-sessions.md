# 0002. Own identity with Argon2id, short JWT access tokens and rotating refresh tokens

- Status: Accepted
- Date: 2026-12-12

## Context

Users sign in from browsers and from the Windows desktop app, against cloud or local installs that
may be offline from any identity vendor. The spec requires registration, e-mail verification, MFA,
sessions and an audit trail, and forbids storing tokens where scripts can read them.

## Decision

- Passwords: Argon2id (19 MiB, 2 iterations, parallelism 1; PHC string format), at least 12
  characters without composition rules, lockout after 5 failures for 15 minutes.
- Access tokens: HS256 JWT, `typ` `at+jwt`, 10-minute lifetime, carrying user, tenant, tenant role,
  session ID and authentication methods (`amr`). Issuer, audience, type and algorithm are all
  validated.
- Refresh tokens: opaque 256-bit random values, stored only as SHA-256 digests, rotated on every
  use and grouped in families. Presenting a used token revokes the whole family (theft
  detection) and is audited.
- Browsers receive the refresh token only as an `HttpOnly; Secure; SameSite=Strict` cookie scoped
  to `/api/v1/auth`. The access token stays in memory. Desktop and API clients may ask for body
  delivery instead.
- MFA: TOTP (RFC 6238) with replay protection, 10 single-use recovery codes, and a 5-minute
  MFA challenge token with its own audience between the password and code steps.
- Administration requires the PlatformOwner role and an MFA session (`amr` contains `mfa`).

## Consequences

- No dependency on an external identity provider; works offline for local installs.
- We own the security of this code: it is covered by unit, integration and security tests
  (tampered tokens, `alg: none`, wrong key/type/audience, reuse detection, lockout, enumeration).
- An access token stays valid for up to 10 minutes after its session is revoked.
- Social sign-in (Google) and SSO are not included; add them as additional sign-in methods that
  end in the same session model.

## Alternatives considered

- ASP.NET Core Identity with cookies only: does not fit the desktop app or API clients well.
- A hosted identity provider: adds a vendor dependency that local installs cannot rely on.
