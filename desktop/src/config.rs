//! Configuration parsing and endpoint validation for `syspulse-desktop`.

use std::env;

/// Default local API base URL used when neither CLI nor environment overrides it.
pub const DEFAULT_API_URL: &str = "http://127.0.0.1:5190";

/// Default telemetry history window requested on startup.
pub const DEFAULT_WINDOW: &str = "5m";

/// Runtime configuration loaded from environment variables and CLI arguments.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct DesktopConfig {
    /// Base URL of the `SysPulse.Api` server (no trailing slash).
    pub api_url: String,
    /// Optional API key read from `SYSPULSE_API_KEY` (never accepted as a CLI flag).
    pub api_key: String,
    /// Initial history window (`1m`, `5m`, `15m`, `1h`, or `6h`).
    pub window: String,
}

impl Default for DesktopConfig {
    fn default() -> Self {
        Self {
            api_url: DEFAULT_API_URL.to_string(),
            api_key: String::new(),
            window: DEFAULT_WINDOW.to_string(),
        }
    }
}

impl DesktopConfig {
    /// Loads configuration from process environment variables and command-line arguments.
    ///
    /// Rejects `--api-key` flags to prevent leaking secrets via process listings (`ps`).
    pub fn from_env_and_args<I, S>(args: I) -> Result<Self, String>
    where
        I: IntoIterator<Item = S>,
        S: AsRef<str>,
    {
        let mut cfg = Self::default();
        if let Ok(env_url) = env::var("SYSPULSE_API_URL") {
            let trimmed = env_url.trim();
            if !trimmed.is_empty() {
                cfg.api_url = validate_api_url(trimmed)?;
            }
        }
        if let Ok(env_key) = env::var("SYSPULSE_API_KEY") {
            cfg.api_key = env_key.trim().to_string();
        }

        let mut iter = args.into_iter().map(|s| s.as_ref().to_string());
        let _bin = iter.next();
        while let Some(arg) = iter.next() {
            match arg.as_str() {
                "--api-url" => {
                    let val = iter
                        .next()
                        .ok_or_else(|| "missing value after --api-url".to_string())?;
                    cfg.api_url = validate_api_url(&val)?;
                }
                "--window" => {
                    let val = iter
                        .next()
                        .ok_or_else(|| "missing value after --window".to_string())?;
                    cfg.window = validate_window(&val)?;
                }
                "--api-key" => {
                    return Err(
                        "passing --api-key on the command line is disallowed; use SYSPULSE_API_KEY or the UI input"
                            .to_string(),
                    );
                }
                other => {
                    return Err(format!("unknown argument: {other}"));
                }
            }
        }

        Ok(cfg)
    }
}

/// Validates an HTTP/HTTPS API base URL and strips any trailing slash.
pub fn validate_api_url(raw: &str) -> Result<String, String> {
    let trimmed = raw.trim().trim_end_matches('/');
    if trimmed.is_empty() {
        return Err("API URL cannot be empty".to_string());
    }
    if trimmed.chars().any(|c| c.is_control() || c.is_whitespace()) {
        return Err("API URL cannot contain whitespace or control characters".to_string());
    }
    let has_valid_scheme =
        trimmed.starts_with("http://") || trimmed.starts_with("https://");
    if !has_valid_scheme {
        return Err("API URL must start with http:// or https://".to_string());
    }
    let after_scheme = trimmed
        .strip_prefix("http://")
        .or_else(|| trimmed.strip_prefix("https://"))
        .unwrap_or("");
    if after_scheme.is_empty() || after_scheme.starts_with('/') {
        return Err("API URL must include a host".to_string());
    }
    Ok(trimmed.to_string())
}

/// Validates a telemetry history window selector.
pub fn validate_window(raw: &str) -> Result<String, String> {
    match raw.trim().to_ascii_lowercase().as_str() {
        "1m" | "5m" | "15m" | "1h" | "6h" => Ok(raw.trim().to_ascii_lowercase()),
        other => Err(format!(
            "invalid window '{other}' (expected 1m, 5m, 15m, 1h, or 6h)"
        )),
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn validates_urls_and_strips_trailing_slash() {
        assert_eq!(
            validate_api_url("http://127.0.0.1:5190/").unwrap(),
            "http://127.0.0.1:5190"
        );
        assert_eq!(
            validate_api_url("https://metrics.example.com").unwrap(),
            "https://metrics.example.com"
        );
        assert!(validate_api_url("ftp://localhost:5190").is_err());
        assert!(validate_api_url("http://127.0.0.1:5190\r\nX-Bad: 1").is_err());
        assert!(validate_api_url("http://").is_err());
    }

    #[test]
    fn rejects_api_key_flag_and_parses_valid_args() {
        let err = DesktopConfig::from_env_and_args(["syspulse-desktop", "--api-key", "secret"]);
        assert!(err.is_err());

        let cfg = DesktopConfig::from_env_and_args([
            "syspulse-desktop",
            "--api-url",
            "http://localhost:5190/",
            "--window",
            "15m",
        ])
        .unwrap();
        assert_eq!(cfg.api_url, "http://localhost:5190");
        assert_eq!(cfg.window, "15m");
    }
}
