//! Deterministic pure-`std` JSON serializer for `TelemetrySample`.

use std::fmt::Write;
use std::time::{SystemTime, UNIX_EPOCH};

use crate::model::TelemetrySample;

/// Serializes a [`TelemetrySample`] into a compact, deterministic JSON string.
///
/// Escapes all JSON control characters and normalizes non-finite floats to `0.0`.
pub fn serialize_sample(sample: &TelemetrySample) -> String {
    let mut out = String::with_capacity(1536);
    out.push_str("{\"schema_version\":");
    let _ = write!(out, "{}", sample.schema_version);

    out.push_str(",\"timestamp_utc\":");
    write_json_string(&mut out, &sample.timestamp_utc);

    out.push_str(",\"host\":{");
    out.push_str("\"host_id\":");
    write_json_string(&mut out, &sample.host.host_id);
    out.push_str(",\"hostname\":");
    write_json_string(&mut out, &sample.host.hostname);
    out.push_str(",\"kernel_release\":");
    write_json_string(&mut out, &sample.host.kernel_release);
    out.push_str(",\"uptime_seconds\":");
    write_f64(&mut out, sample.host.uptime_seconds, 2);
    out.push_str(",\"cpu_count\":");
    let _ = write!(out, "{}", sample.host.cpu_count);
    out.push('}');

    out.push_str(",\"cpu\":{");
    out.push_str("\"total_percent\":");
    write_f64(&mut out, sample.cpu.total_percent, 2);
    out.push_str(",\"user_percent\":");
    write_f64(&mut out, sample.cpu.user_percent, 2);
    out.push_str(",\"system_percent\":");
    write_f64(&mut out, sample.cpu.system_percent, 2);
    out.push_str(",\"iowait_percent\":");
    write_f64(&mut out, sample.cpu.iowait_percent, 2);
    out.push_str(",\"idle_percent\":");
    write_f64(&mut out, sample.cpu.idle_percent, 2);
    out.push_str(",\"cores\":[");
    for (idx, core) in sample.cpu.cores.iter().enumerate() {
        if idx > 0 {
            out.push(',');
        }
        out.push_str("{\"core\":");
        let _ = write!(out, "{}", core.core);
        out.push_str(",\"total_percent\":");
        write_f64(&mut out, core.total_percent, 2);
        out.push_str(",\"user_percent\":");
        write_f64(&mut out, core.user_percent, 2);
        out.push_str(",\"system_percent\":");
        write_f64(&mut out, core.system_percent, 2);
        out.push_str(",\"iowait_percent\":");
        write_f64(&mut out, core.iowait_percent, 2);
        out.push_str(",\"idle_percent\":");
        write_f64(&mut out, core.idle_percent, 2);
        out.push('}');
    }
    out.push_str("]}");

    out.push_str(",\"memory\":{");
    let _ = write!(
        out,
        "\"total_bytes\":{},\"available_bytes\":{},\"used_bytes\":{},\"cached_bytes\":{},\"buffers_bytes\":{},\"swap_total_bytes\":{},\"swap_used_bytes\":{}",
        sample.memory.total_bytes,
        sample.memory.available_bytes,
        sample.memory.used_bytes,
        sample.memory.cached_bytes,
        sample.memory.buffers_bytes,
        sample.memory.swap_total_bytes,
        sample.memory.swap_used_bytes
    );
    out.push_str(",\"used_percent\":");
    write_f64(&mut out, sample.memory.used_percent, 2);
    out.push_str(",\"swap_used_percent\":");
    write_f64(&mut out, sample.memory.swap_used_percent, 2);
    out.push('}');

    out.push_str(",\"load\":{");
    out.push_str("\"one_min\":");
    write_f64(&mut out, sample.load.one_min, 2);
    out.push_str(",\"five_min\":");
    write_f64(&mut out, sample.load.five_min, 2);
    out.push_str(",\"fifteen_min\":");
    write_f64(&mut out, sample.load.fifteen_min, 2);
    let _ = write!(
        out,
        ",\"running_processes\":{},\"total_processes\":{}",
        sample.load.running_processes, sample.load.total_processes
    );
    out.push('}');

    out.push_str(",\"disks\":[");
    for (idx, disk) in sample.disks.iter().enumerate() {
        if idx > 0 {
            out.push(',');
        }
        out.push_str("{\"name\":");
        write_json_string(&mut out, &disk.name);
        out.push_str(",\"read_bytes_per_sec\":");
        write_f64(&mut out, disk.read_bytes_per_sec, 2);
        out.push_str(",\"write_bytes_per_sec\":");
        write_f64(&mut out, disk.write_bytes_per_sec, 2);
        out.push('}');
    }
    out.push(']');

    out.push_str(",\"networks\":[");
    for (idx, net) in sample.networks.iter().enumerate() {
        if idx > 0 {
            out.push(',');
        }
        out.push_str("{\"interface\":");
        write_json_string(&mut out, &net.interface);
        out.push_str(",\"rx_bytes_per_sec\":");
        write_f64(&mut out, net.rx_bytes_per_sec, 2);
        out.push_str(",\"tx_bytes_per_sec\":");
        write_f64(&mut out, net.tx_bytes_per_sec, 2);
        let _ = write!(
            out,
            ",\"rx_errors\":{},\"tx_errors\":{},\"rx_drops\":{},\"tx_drops\":{}",
            net.rx_errors, net.tx_errors, net.rx_drops, net.tx_drops
        );
        out.push('}');
    }
    out.push(']');

    out.push_str(",\"thermals\":[");
    for (idx, sensor) in sample.thermals.iter().enumerate() {
        if idx > 0 {
            out.push(',');
        }
        out.push_str("{\"label\":");
        write_json_string(&mut out, &sensor.label);
        out.push_str(",\"temp_celsius\":");
        write_f64(&mut out, sensor.temp_celsius, 2);
        out.push('}');
    }
    out.push_str("]}");

    out
}

/// Formats a [`SystemTime`] as an RFC 3339 UTC timestamp with millisecond precision.
pub fn format_rfc3339_utc(time: SystemTime) -> String {
    let duration = time.duration_since(UNIX_EPOCH).unwrap_or_default();
    let total_secs = duration.as_secs() as i64;
    let millis = duration.subsec_millis();
    let days = total_secs.div_euclid(86_400);
    let secs_of_day = total_secs.rem_euclid(86_400);
    let (year, month, day) = civil_from_days(days);
    let hour = secs_of_day / 3_600;
    let minute = (secs_of_day % 3_600) / 60;
    let second = secs_of_day % 60;
    format!("{year:04}-{month:02}-{day:02}T{hour:02}:{minute:02}:{second:02}.{millis:03}Z")
}

/// Converts days since Unix epoch (1970-01-01) to proleptic Gregorian `(year, month, day)`.
fn civil_from_days(days_since_epoch: i64) -> (i64, u32, u32) {
    let z = days_since_epoch + 719_468;
    let era = if z >= 0 { z } else { z - 146_096 } / 146_097;
    let doe = (z - era * 146_097) as u64;
    let yoe = (doe - doe / 1_460 + doe / 36_524 - doe / 146_096) / 365;
    let y = yoe as i64 + era * 400;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let d = doy - (153 * mp + 2) / 5 + 1;
    let m = if mp < 10 { mp + 3 } else { mp - 9 };
    let year = y + if m <= 2 { 1 } else { 0 };
    (year, m as u32, d as u32)
}

/// Writes a JSON-escaped string including surrounding double quotes.
pub fn write_json_string(out: &mut String, value: &str) {
    out.push('"');
    for ch in value.chars() {
        match ch {
            '"' => out.push_str("\\\""),
            '\\' => out.push_str("\\\\"),
            '\u{08}' => out.push_str("\\b"),
            '\u{0C}' => out.push_str("\\f"),
            '\n' => out.push_str("\\n"),
            '\r' => out.push_str("\\r"),
            '\t' => out.push_str("\\t"),
            c if (c as u32) < 0x20 => {
                let _ = write!(out, "\\u{:04x}", c as u32);
            }
            c => out.push(c),
        }
    }
    out.push('"');
}

fn write_f64(out: &mut String, value: f64, decimals: usize) {
    let safe = if value.is_finite() && value != 0.0 {
        value
    } else {
        0.0
    };
    let _ = write!(out, "{safe:.decimals$}");
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::model::*;
    use std::time::Duration;

    #[test]
    fn escapes_strings_and_emits_schema_v1() {
        let sample = TelemetrySample {
            schema_version: SCHEMA_VERSION,
            timestamp_utc: format_rfc3339_utc(UNIX_EPOCH + Duration::from_millis(1_766_676_310_123)),
            host: HostMetadata {
                host_id: "node\"1\\a\nb".to_string(),
                hostname: "box\t\u{0001}".to_string(),
                kernel_release: "7.3.9".to_string(),
                uptime_seconds: f64::NAN,
                cpu_count: 1,
            },
            cpu: CpuMetrics {
                total_percent: 42.5,
                user_percent: 30.0,
                system_percent: 10.5,
                iowait_percent: 2.0,
                idle_percent: 57.5,
                cores: vec![CpuCoreMetric {
                    core: 0,
                    total_percent: 42.5,
                    user_percent: 30.0,
                    system_percent: 10.5,
                    iowait_percent: 2.0,
                    idle_percent: 57.5,
                }],
            },
            memory: MemoryMetrics {
                total_bytes: 1024,
                available_bytes: 512,
                used_bytes: 512,
                cached_bytes: 128,
                buffers_bytes: 64,
                swap_total_bytes: 256,
                swap_used_bytes: 0,
                used_percent: 50.0,
                swap_used_percent: 0.0,
            },
            load: LoadMetrics {
                one_min: 1.0,
                five_min: 0.8,
                fifteen_min: 0.5,
                running_processes: 2,
                total_processes: 100,
            },
            disks: vec![DiskMetric {
                name: "nvme0n1".to_string(),
                read_bytes_per_sec: 1024.0,
                write_bytes_per_sec: 2048.0,
            }],
            networks: vec![NetworkMetric {
                interface: "eth0".to_string(),
                rx_bytes_per_sec: 512.0,
                tx_bytes_per_sec: 256.0,
                rx_errors: 0,
                tx_errors: 0,
                rx_drops: 1,
                tx_drops: 0,
            }],
            thermals: vec![ThermalMetric {
                label: "k10temp/Tctl".to_string(),
                temp_celsius: 55.75,
            }],
        };

        let json = serialize_sample(&sample);
        assert!(json.contains("\"schema_version\":1"));
        assert!(json.contains("\"host_id\":\"node\\\"1\\\\a\\nb\""));
        assert!(json.contains("\"hostname\":\"box\\t\\u0001\""));
        assert!(json.contains("\"uptime_seconds\":0.00"));
        assert!(json.contains("\"timestamp_utc\":\"2025-12-25T15:25:10.123Z\""));
    }
}
