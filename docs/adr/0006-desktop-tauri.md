# 0006. Windows desktop app with Tauri 2 around the web app

- Status: Accepted
- Date: 2026-12-12

## Context

The spec requires web and Windows desktop from a shared React frontend, packaged with Tauri unless
a documented constraint requires otherwise.

## Decision

- `desktop/` is a Tauri 2 application. It opens the TradeStation server of the chosen install
  (`http://localhost:8080` for the local Docker install, or a cloud `https://` address) in a native
  window. It does not bundle its own copy of the frontend.
- Remote servers must use https; plain http is accepted only for localhost. The window cannot
  navigate to other origins, and no Tauri commands are exposed to web content.

## Why open the server instead of bundling the frontend

The browser session uses an `HttpOnly; SameSite=Strict` refresh cookie on the server's own origin.
A bundled frontend would run on a `tauri://` origin, which would need cross-origin cookies or
tokens stored by the app. Loading the server keeps one security model, one CSP and one release
train for web and desktop. No technical constraint forced a different packager.

## Consequences

- The desktop app needs its server reachable: the local install for offline use, or the cloud.
- Phase 7 adds what only a native app can do: secure token storage in the Windows credential
  store, device fingerprinting for licence activation, offline licence checks, auto-update and
  code signing. Those will need narrowly scoped Tauri commands with explicit capabilities.
- The Windows installer has not been built yet. The scaffold is checked on Linux in CI
  (rustfmt, clippy, tests).
