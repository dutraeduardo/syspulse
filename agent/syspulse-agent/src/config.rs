//! Command-line and environment configuration parsing for `syspulse-agent`.

use std::env;
use std::fmt;

/// Default ingestion endpoint URL on the local loopback port.
pub const DEFAULT_ENDPOINT: &str = "http://127.0.0.1:5190/api/v1/ingest";
/// Default sampling interval in milliseconds.
pub const DEFAULT_INTERVAL_MS: u64 = 1000;
/// Minimum permitted sampling interval in milliseconds.
pub const MIN_INTERVAL_MS: u64 = 250;
/// Maximum permitted sampling interval in milliseconds.
pub const MAX_INTERVAL_MS: u64 = 60_000;
/// Default bounded ring buffer capacity (number of snapshots).
pub const DEFAULT_BUFFER_CAPACITY: usize = 120;
/// Minimum permitted ring buffer capacity.
pub const MIN_BUFFER_CAPACITY: usize = 1;
/// Maximum permitted ring buffer capacity.
pub const MAX_BUFFER_CAPACITY: usize = 10_000;
/// Environment variable name carrying the ingestion API key.
pub const API_KEY_ENV: &str = "SYSPULSE_API_KEY";

/// Runtime configuration resolved from CLI arguments and environment variables.
#[derive(Clone, PartialEq, Eq)]
pub struct AgentConfig {
    /// Target HTTP endpoint URL (`http://host[:port]/path`).
    pub endpoint: String,
    /// Collection cadence in milliseconds (`250..=60000`).
    pub interval_ms: u64,
    /// Maximum number of unsent snapshots kept in memory.
    pub buffer_capacity: usize,
    /// Collect a single delta snapshot (after a 250 ms warm-up) and exit.
    pub once: bool,
    /// Print newline-delimited JSON snapshots to stdout instead of HTTP POST.
    pub stdout: bool,
    /// Optional API key loaded exclusively from `SYSPULSE_API_KEY`.
    pub api_key: Option<String>,
}

impl fmt::Debug for AgentConfig {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.debug_struct("AgentConfig")
            .field("endpoint", &self.endpoint)
            .field("interval_ms", &self.interval_ms)
            .field("buffer_capacity", &self.buffer_capacity)
            .field("once", &self.once)
            .field("stdout", &self.stdout)
            .field("api_key", &self.api_key.as_ref().map(|_| "[REDACTED]"))
            .finish()
    }
}

/// Action requested by command-line parsing.
#[derive(Debug, Clone, PartialEq, Eq)]
pub enum CliAction {
    /// Run the telemetry agent with the resolved configuration.
    Run(AgentConfig),
    /// Print version text and exit successfully.
    PrintVersion,
    /// Print usage help text and exit successfully.
    PrintHelp,
}

/// Error returned when CLI arguments or environment values are invalid.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct ConfigError(pub String);

impl fmt::Display for ConfigError {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        f.write_str(&self.0)
    }
}

impl std::error::Error for ConfigError {}

impl AgentConfig {
    /// Parses CLI arguments (excluding `argv[0]`) and reads `SYSPULSE_API_KEY`.
    pub fn from_args<I, S>(args: I) -> Result<CliAction, ConfigError>
    where
        I: IntoIterator<Item = S>,
        S: Into<String>,
    {
        let api_key = env::var(API_KEY_ENV)
            .ok()
            .map(|v| v.trim().to_string())
            .filter(|v| !v.is_empty());
        Self::from_args_with_key(args, api_key)
    }

    /// Parses CLI arguments using an explicitly provided optional API key.
    ///
    /// Rejects credential flags so secrets never leak through process listings.
    pub fn from_args_with_key<I, S>(
        args: I,
        api_key: Option<String>,
    ) -> Result<CliAction, ConfigError>
    where
        I: IntoIterator<Item = S>,
        S: Into<String>,
    {
        let mut endpoint = DEFAULT_ENDPOINT.to_string();
        let mut interval_ms = DEFAULT_INTERVAL_MS;
        let mut buffer_capacity = DEFAULT_BUFFER_CAPACITY;
        let mut once = false;
        let mut stdout = false;

        let mut iter = args.into_iter().map(Into::into);
        while let Some(arg) = iter.next() {
            match arg.as_str() {
                "-h" | "--help" => return Ok(CliAction::PrintHelp),
                "-V" | "--version" => return Ok(CliAction::PrintVersion),
                "--once" => once = true,
                "--stdout" => stdout = true,
                "--endpoint" => {
                    let val = iter
                        .next()
                        .ok_or_else(|| ConfigError("missing value for --endpoint".to_string()))?;
                    validate_endpoint(&val)?;
                    endpoint = val;
                }
                "--interval-ms" => {
                    let val = iter.next().ok_or_else(|| {
                        ConfigError("missing value for --interval-ms".to_string())
                    })?;
                    let parsed: u64 = val.parse().map_err(|_| {
                        ConfigError(format!("invalid --interval-ms value '{val}': expected integer"))
                    })?;
                    if !(MIN_INTERVAL_MS..=MAX_INTERVAL_MS).contains(&parsed) {
                        return Err(ConfigError(format!(
                            "--interval-ms must be between {MIN_INTERVAL_MS} and {MAX_INTERVAL_MS}"
                        )));
                    }
                    interval_ms = parsed;
                }
                "--buffer-capacity" => {
                    let val = iter.next().ok_or_else(|| {
                        ConfigError("missing value for --buffer-capacity".to_string())
                    })?;
                    let parsed: usize = val.parse().map_err(|_| {
                        ConfigError(format!(
                            "invalid --buffer-capacity value '{val}': expected integer"
                        ))
                    })?;
                    if !(MIN_BUFFER_CAPACITY..=MAX_BUFFER_CAPACITY).contains(&parsed) {
                        return Err(ConfigError(format!(
                            "--buffer-capacity must be between {MIN_BUFFER_CAPACITY} and {MAX_BUFFER_CAPACITY}"
                        )));
                    }
                    buffer_capacity = parsed;
                }
                "--api-key" => {
                    return Err(ConfigError(format!(
                        "--api-key is disallowed for security; set {API_KEY_ENV} instead"
                    )));
                }
                other => {
                    return Err(ConfigError(format!("unknown argument '{other}'")));
                }
            }
        }

        validate_endpoint(&endpoint)?;

        Ok(CliAction::Run(AgentConfig {
            endpoint,
            interval_ms,
            buffer_capacity,
            once,
            stdout,
            api_key,
        }))
    }
}

/// Validates that an endpoint parses as a safe `http://host[:port]/path` URL.
fn validate_endpoint(url: &str) -> Result<(), ConfigError> {
    crate::transport::HttpTarget::parse(url)
        .map(|_| ())
        .map_err(|e| ConfigError(format!("invalid endpoint URL: {e}")))
}

/// Returns human-readable CLI usage documentation.
pub fn help_text() -> &'static str {
    "syspulse-agent - pure-Rust Linux telemetry collector\n\n\
     USAGE:\n  syspulse-agent [OPTIONS]\n\n\
     OPTIONS:\n\
       --endpoint <URL>            Ingestion endpoint (default: http://127.0.0.1:5190/api/v1/ingest)\n\
       --interval-ms <MS>          Sampling interval in 250..60000 ms (default: 1000)\n\
       --buffer-capacity <COUNT>   Bounded offline ring buffer size (default: 120)\n\
       --once                      Collect one delta snapshot (250ms warm-up) and exit\n\
       --stdout                    Emit NDJSON snapshots to stdout instead of HTTP POST\n\
       -V, --version               Print version information\n\
       -h, --help                  Print this help message\n\n\
     ENVIRONMENT:\n\
       SYSPULSE_API_KEY            API key sent as X-Api-Key header (never pass via CLI)\n"
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn rejects_api_key_flag_and_invalid_intervals() {
        let key_err = AgentConfig::from_args_with_key(["--api-key", "secret"], None);
        assert!(key_err.is_err());

        let low_err = AgentConfig::from_args_with_key(["--interval-ms", "100"], None);
        assert!(low_err.is_err());

        let high_err = AgentConfig::from_args_with_key(["--interval-ms", "90000"], None);
        assert!(high_err.is_err());
    }

    #[test]
    fn parses_valid_options_and_flags() {
        let action = AgentConfig::from_args_with_key(
            [
                "--endpoint",
                "http://127.0.0.1:5190/api/v1/ingest",
                "--interval-ms",
                "500",
                "--buffer-capacity",
                "64",
                "--once",
                "--stdout",
            ],
            Some("test-key".to_string()),
        )
        .expect("expected valid config");

        match action {
            CliAction::Run(cfg) => {
                assert_eq!(cfg.interval_ms, 500);
                assert_eq!(cfg.buffer_capacity, 64);
                assert!(cfg.once);
                assert!(cfg.stdout);
                assert_eq!(cfg.api_key.as_deref(), Some("test-key"));
                assert!(!format!("{cfg:?}").contains("test-key"));
                assert!(format!("{cfg:?}").contains("[REDACTED]"));
            }
            _ => panic!("expected Run action"),
        }
    }

    #[test]
    fn rejects_invalid_port_and_header_injection_in_endpoint() {
        assert!(AgentConfig::from_args_with_key(["--endpoint", "http://127.0.0.1:99999/x"], None).is_err());
        assert!(AgentConfig::from_args_with_key(["--endpoint", "http://127.0.0.1:5190/x\r\nEvil: 1"], None).is_err());
    }
}
