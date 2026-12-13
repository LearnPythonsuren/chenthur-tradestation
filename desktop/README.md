# Windows desktop app (Tauri 2)

A native Windows window around the same React app the browser uses. It opens the TradeStation
server of a local, hybrid or cloud install, so sign-in, the HttpOnly session cookie and the
Content-Security-Policy work exactly as in a browser. See `docs/adr/0006-desktop-tauri.md`.

**Status: Phase 0 scaffold.** It compiles, its tests pass and `cargo clippy` is clean on Linux.
A Windows installer has not been built or signed yet; that is Phase 7 work, together with secure
token storage, device activation and offline licence checks.

## Choosing the server

In order of precedence:

1. Environment variable `TRADESTATION_SERVER_URL`.
2. `server.json` in the app's configuration folder
   (`%APPDATA%\com.chenthurinfotech.tradestation\server.json`):
   ```json
   { "serverUrl": "https://trade.example.com" }
   ```
3. `http://localhost:8080`, the local Docker Compose install.

Remote servers must use `https://`; plain `http://` is accepted only for this machine. The window
will not navigate away from that server, and no native commands are exposed to the web content.

## Build on Windows

Prerequisites: Rust (stable, via rustup), Node.js 22, Microsoft C++ Build Tools, WebView2 (included
in Windows 11).

```powershell
cd desktop
npm ci
npm run dev     # debug window against the configured server
npm run build   # installers in src-tauri\target\release\bundle (nsis, msi)
```

Before distributing: replace the bundle identifier `com.chenthurinfotech.tradestation` with one
based on a domain you own, and sign the installer with a code-signing certificate.
