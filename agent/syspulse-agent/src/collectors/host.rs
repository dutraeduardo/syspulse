//! Host identity, kernel release, and uptime metadata collector.

use std::env;
use std::fs;
use std::thread;

use crate::model::HostMetadata;

/// Reads host identity and uptime metadata from `/proc` with safe fallbacks.
pub fn read_host_metadata(detected_cores: usize) -> HostMetadata {
    let hostname = read_hostname();
    let kernel_release = fs::read_to_string("/proc/sys/kernel/osrelease")
        .ok()
        .map(|s| s.trim().to_string())
        .filter(|s| !s.is_empty())
        .unwrap_or_else(|| "unknown".to_string());
    let uptime_seconds = fs::read_to_string("/proc/uptime")
        .ok()
        .and_then(|s| parse_uptime_seconds(&s))
        .unwrap_or(0.0);
    let cpu_count = if detected_cores > 0 {
        detected_cores
    } else {
        thread::available_parallelism().map(|n| n.get()).unwrap_or(1)
    };

    HostMetadata {
        host_id: sanitize_host_id(&hostname),
        hostname,
        kernel_release,
        uptime_seconds,
        cpu_count,
    }
}

/// Parses the first numeric field (total uptime seconds) from `/proc/uptime`.
pub fn parse_uptime_seconds(contents: &str) -> Option<f64> {
    let val = contents.split_whitespace().next()?.parse::<f64>().ok()?;
    (val.is_finite() && val >= 0.0).then_some(val)
}

fn read_hostname() -> String {
    if let Ok(name) = fs::read_to_string("/proc/sys/kernel/hostname") {
        let trimmed = name.trim();
        if !trimmed.is_empty() {
            return trimmed.to_string();
        }
    }
    if let Ok(name) = fs::read_to_string("/etc/hostname") {
        let trimmed = name.trim();
        if !trimmed.is_empty() {
            return trimmed.to_string();
        }
    }
    env::var("HOSTNAME")
        .ok()
        .map(|s| s.trim().to_string())
        .filter(|s| !s.is_empty())
        .unwrap_or_else(|| "linux-host".to_string())
}

fn sanitize_host_id(hostname: &str) -> String {
    let cleaned: String = hostname
        .chars()
        .map(|c| {
            if c.is_ascii_alphanumeric() || c == '-' || c == '_' || c == '.' {
                c.to_ascii_lowercase()
            } else {
                '-'
            }
        })
        .collect();
    if cleaned.is_empty() {
        "linux-host".to_string()
    } else {
        cleaned
    }
}
