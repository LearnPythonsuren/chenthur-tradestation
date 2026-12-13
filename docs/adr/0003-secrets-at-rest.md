# 0003. AES-256-GCM key ring for secrets at rest; keys outside the database

- Status: Accepted
- Date: 2026-12-12

## Context

From Phase 2 each customer stores market-data provider credentials and, separately, broker
credentials. A database backup or SQL injection must not reveal them, and keys must be rotatable.

## Decision

- `ISecretProtector` encrypts with AES-256-GCM. Each ciphertext records the key version that
  produced it, and the associated data binds it to its purpose and owner, so a ciphertext copied to
  another row or tenant fails to decrypt.
- Keys are base64 32-byte values supplied from outside the database (`Secrets:Keys:<version>`,
  environment variables in Docker). `Secrets:KeyVersion` selects the key for new encryptions;
  older versions stay listed so existing data still decrypts after rotation.
- Values that only need to be recognised, not read back, are hashed instead of encrypted:
  high-entropy random values (refresh tokens, e-mail and password-reset tokens, recovery codes,
  licence keys) as SHA-256 digests; low-entropy identifiers (IP addresses, device fingerprints,
  e-mail addresses in audit records) as HMAC-SHA256 with a server-side pepper
  (`Security:HashingPepper`), so they cannot be reversed by guessing.
- Secrets are never returned to the browser.

## Consequences

- Losing the key loses every stored credential: back up `.env` (or the secret manager) with the
  database backups, separately protected.
- Rotation means adding a new version, switching `KeyVersion`, then re-encrypting (a re-encryption
  command arrives with the first stored credentials in Phase 2).
- Planned: a Windows DPAPI key provider for local installs and cloud KMS envelope encryption
  (`KeyProvider` setting). Today only `Configuration` is implemented.
