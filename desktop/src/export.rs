//! Deterministic JSON and RFC-4180 CSV export helpers for telemetry and alerts.

use std::fmt::Write;
use std::fs;
use std::path::Path;

use crate::models::{AlertEvent, TelemetrySample};

/// Serializes telemetry samples as pretty-printed JSON.
pub fn samples_to_json(samples: &[TelemetrySample]) -> Result<String, String> {
    serde_json::to_string_pretty(samples).map_err(|e| format!("JSON serialization failed: {e}"))
}

/// Serializes alert events as pretty-printed JSON.
pub fn alerts_to_json(alerts: &[AlertEvent]) -> Result<String, String> {
    serde_json::to_string_pretty(alerts).map_err(|e| format!("JSON serialization failed: {e}"))
}

/// Serializes telemetry samples as RFC-4180 CSV.
pub fn samples_to_csv(samples: &[TelemetrySample]) -> String {
    let mut out = String::from(
        "timestamp_utc,host_id,hostname,cpu_total_percent,cpu_user_percent,cpu_system_percent,cpu_iowait_percent,memory_used_percent,swap_used_percent,load_1m,load_5m,load_15m,disk_read_mb_s,disk_write_mb_s,net_rx_mb_s,net_tx_mb_s,max_temp_celsius,disk_used_percent\n",
    );
    for s in samples {
        let temp = s
            .max_temp_celsius()
            .map(|v| format!("{v:.2}"))
            .unwrap_or_default();
        let disk_pct = s
            .disk_used_percent
            .map(|v| format!("{v:.2}"))
            .unwrap_or_default();
        let _ = writeln!(
            out,
            "{},{},{},{:.2},{:.2},{:.2},{:.2},{:.2},{:.2},{:.2},{:.2},{:.2},{:.3},{:.3},{:.3},{:.3},{},{}",
            csv_escape(&s.timestamp_utc),
            csv_escape(&s.host.host_id),
            csv_escape(&s.host.hostname),
            s.cpu.total_percent,
            s.cpu.user_percent,
            s.cpu.system_percent,
            s.cpu.iowait_percent,
            s.memory.used_percent,
            s.memory.swap_used_percent,
            s.load.one_min,
            s.load.five_min,
            s.load.fifteen_min,
            s.disk_read_mb_s(),
            s.disk_write_mb_s(),
            s.net_rx_mb_s(),
            s.net_tx_mb_s(),
            temp,
            disk_pct,
        );
    }
    out
}

/// Serializes alert events as RFC-4180 CSV.
pub fn alerts_to_csv(alerts: &[AlertEvent]) -> String {
    let mut out = String::from(
        "id,timestamp_utc,host_id,rule_id,rule_name,metric,severity,status,observed_value,threshold,acknowledged_by,acknowledged_at_utc,resolved_at_utc,message\n",
    );
    for a in alerts {
        let _ = writeln!(
            out,
            "{},{},{},{},{},{},{},{},{:.2},{:.2},{},{},{},{}",
            csv_escape(&a.id),
            csv_escape(&a.timestamp_utc),
            csv_escape(&a.host_id),
            csv_escape(&a.rule_id),
            csv_escape(&a.rule_name),
            csv_escape(&a.metric),
            a.severity.as_str(),
            a.status.as_str(),
            a.observed_value,
            a.threshold,
            csv_escape(a.acknowledged_by.as_deref().unwrap_or("")),
            csv_escape(a.acknowledged_at_utc.as_deref().unwrap_or("")),
            csv_escape(a.resolved_at_utc.as_deref().unwrap_or("")),
            csv_escape(&a.message),
        );
    }
    out
}

/// Writes exported content to disk, creating missing parent directories.
pub fn write_export_file(path: &Path, content: &str) -> Result<(), String> {
    if path.as_os_str().is_empty() {
        return Err("export path cannot be empty".to_string());
    }
    if let Some(parent) = path.parent() {
        if !parent.as_os_str().is_empty() {
            fs::create_dir_all(parent)
                .map_err(|e| format!("failed to create directory '{}': {e}", parent.display()))?;
        }
    }
    fs::write(path, content.as_bytes())
        .map_err(|e| format!("failed to write '{}': {e}", path.display()))
}

/// Escapes a CSV field according to RFC-4180 and neutralizes spreadsheet formula prefixes.
pub fn csv_escape(field: &str) -> String {
    let formula_safe = match field.chars().next() {
        Some('=' | '+' | '-' | '@') => format!("'{field}"),
        _ => field.to_string(),
    };
    if formula_safe.contains([',', '"', '\n', '\r']) {
        format!("\"{}\"", formula_safe.replace('"', "\"\""))
    } else {
        formula_safe
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::models::*;

    fn sample_fixture() -> TelemetrySample {
        TelemetrySample {
            schema_version: 1,
            timestamp_utc: "2026-12-25T12:00:00Z".to_string(),
            host: HostMetadata {
                host_id: "node-1".to_string(),
                hostname: "box, \"prod\"".to_string(),
                kernel_release: "7.0".to_string(),
                uptime_seconds: 120.0,
                cpu_count: 8,
            },
            cpu: CpuMetrics {
                total_percent: 42.5,
                user_percent: 30.0,
                system_percent: 10.5,
                iowait_percent: 2.0,
                idle_percent: 57.5,
                cores: vec![],
            },
            memory: MemoryMetrics {
                total_bytes: 1000,
                available_bytes: 400,
                used_bytes: 600,
                cached_bytes: 100,
                buffers_bytes: 50,
                swap_total_bytes: 500,
                swap_used_bytes: 50,
                used_percent: 60.0,
                swap_used_percent: 10.0,
            },
            load: LoadMetrics {
                one_min: 1.2,
                five_min: 0.9,
                fifteen_min: 0.6,
                running_processes: 2,
                total_processes: 200,
            },
            disks: vec![DiskMetric {
                name: "nvme0n1".to_string(),
                read_bytes_per_sec: 1_048_576.0,
                write_bytes_per_sec: 2_097_152.0,
            }],
            networks: vec![NetworkMetric {
                interface: "eth0".to_string(),
                rx_bytes_per_sec: 524_288.0,
                tx_bytes_per_sec: 262_144.0,
                rx_errors: 0,
                tx_errors: 0,
                rx_drops: 0,
                tx_drops: 0,
            }],
            thermals: vec![ThermalMetric {
                label: "coretemp".to_string(),
                temp_celsius: 64.5,
            }],
            disk_used_percent: Some(55.25),
        }
    }

    #[test]
    fn exports_samples_as_valid_json_and_csv() {
        let s = sample_fixture();
        let json = samples_to_json(std::slice::from_ref(&s)).unwrap();
        let parsed: Vec<TelemetrySample> = serde_json::from_str(&json).unwrap();
        assert_eq!(parsed, vec![s.clone()]);

        let csv = samples_to_csv(&[s]);
        assert!(csv.starts_with("timestamp_utc,host_id,hostname,"));
        assert!(csv.contains("\"box, \"\"prod\"\"\""));
        assert!(csv.contains("42.50,30.00,10.50,2.00,60.00,10.00"));
        assert!(csv.contains("1.000,2.000,0.500,0.250,64.50,55.25"));
    }

    #[test]
    fn csv_neutralizes_formula_injection() {
        assert_eq!(csv_escape("=CMD|' /C calc'!A0"), "'=CMD|' /C calc'!A0");
        assert_eq!(csv_escape("plain"), "plain");
    }

    #[test]
    fn exports_alerts_as_json_and_csv() {
        let alert = AlertEvent {
            id: "a1".to_string(),
            rule_id: "default-cpu-high".to_string(),
            rule_name: "High CPU".to_string(),
            host_id: "node-1".to_string(),
            metric: "cpu.total_percent".to_string(),
            severity: AlertSeverity::Warning,
            status: AlertState::Active,
            observed_value: 91.2,
            threshold: 85.0,
            timestamp_utc: "2026-12-25T12:00:00Z".to_string(),
            message: "CPU > 85%".to_string(),
            acknowledged_at_utc: None,
            resolved_at_utc: None,
            acknowledged_by: None,
        };
        let json = alerts_to_json(std::slice::from_ref(&alert)).unwrap();
        assert!(json.contains("\"status\": \"Active\""));
        let csv = alerts_to_csv(&[alert]);
        assert!(csv.contains("a1,2026-12-25T12:00:00Z,node-1,default-cpu-high"));
        assert!(csv.contains("Warning,Active,91.20,85.00"));
    }
}
