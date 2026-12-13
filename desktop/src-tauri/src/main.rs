//! Chenthur TradeStation desktop shell for Windows.
//!
//! Phase 0 scaffold: a native window around the TradeStation web app served by a local, hybrid or
//! cloud deployment. The web app runs exactly as in a browser: same origin, HttpOnly refresh
//! cookie, same CSP. No Tauri commands are exposed to web content. Secure token storage, device
//! activation and offline licence checks arrive in Phase 7.

// Release builds are GUI applications without a console window on Windows.
#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

use std::{fs, path::Path};

use serde::Deserialize;
use tauri::{Manager, WebviewUrl, WebviewWindowBuilder};
use url::Url;

/// The local Docker Compose install listens here.
const DEFAULT_SERVER_URL: &str = "http://localhost:8080";

/// `server.json` in the app's configuration folder,
/// e.g. `%APPDATA%\com.chenthurinfotech.tradestation\server.json`.
#[derive(Deserialize)]
#[serde(rename_all = "camelCase")]
struct ServerConfig {
    server_url: String,
}

/// Plain http is accepted only for this machine; anything remote must use https.
fn validate(raw: &str) -> Result<Url, String> {
    let url = Url::parse(raw.trim()).map_err(|e| format!("'{raw}' is not a valid URL: {e}"))?;
    let loopback = matches!(url.host_str(), Some("localhost" | "127.0.0.1" | "[::1]"));
    match url.scheme() {
        "https" => Ok(url),
        "http" if loopback => Ok(url),
        _ => Err(format!(
            "'{raw}' is not allowed: use https:// for a remote server (plain http only for localhost)."
        )),
    }
}

/// TRADESTATION_SERVER_URL, then server.json, then the local default.
fn server_url(config_dir: &Path) -> Result<Url, String> {
    if let Ok(raw) = std::env::var("TRADESTATION_SERVER_URL") {
        return validate(&raw);
    }
    let file = config_dir.join("server.json");
    if file.exists() {
        let text = fs::read_to_string(&file)
            .map_err(|e| format!("Cannot read {}: {e}", file.display()))?;
        let config: ServerConfig = serde_json::from_str(&text)
            .map_err(|e| format!("{} is not valid: {e}", file.display()))?;
        return validate(&config.server_url);
    }
    validate(DEFAULT_SERVER_URL)
}

fn main() {
    tauri::Builder::default()
        .setup(|app| {
            let config_dir = app.path().app_config_dir()?;
            let server = server_url(&config_dir)?;
            let origin = server.origin();
            WebviewWindowBuilder::new(app, "main", WebviewUrl::External(server))
                .title("Chenthur TradeStation")
                .inner_size(1440.0, 900.0)
                .min_inner_size(1024.0, 640.0)
                // Stay on the TradeStation server: other origins are not loaded inside the app.
                .on_navigation(move |url| url.origin() == origin)
                .build()?;
            Ok(())
        })
        .run(tauri::generate_context!())
        .expect("Chenthur TradeStation failed to start");
}

#[cfg(test)]
mod tests {
    use super::validate;

    #[test]
    fn accepts_https_and_local_http_only() {
        assert!(validate("https://trade.example.com").is_ok());
        assert!(validate("http://localhost:8080").is_ok());
        assert!(validate("http://127.0.0.1:8080").is_ok());
        assert!(validate("http://trade.example.com").is_err());
        assert!(validate("file:///C:/app/index.html").is_err());
        assert!(validate("not a url").is_err());
    }
}
