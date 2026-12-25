//! Memory, swap, and load-average collectors reading `/proc/meminfo` and `/proc/loadavg`.

use std::fs;
use std::io;

use crate::model::{LoadMetrics, MemoryMetrics};

/// Reads live RAM and swap utilization from `/proc/meminfo`.
pub fn read_memory_metrics() -> io::Result<MemoryMetrics> {
    let contents = fs::read_to_string("/proc/meminfo")?;
    parse_proc_meminfo(&contents)
}

/// Parses raw `/proc/meminfo` text (values in KiB) into byte metrics.
pub fn parse_proc_meminfo(contents: &str) -> io::Result<MemoryMetrics> {
    let mut mem_total_kb = 0u64;
    let mut mem_free_kb = 0u64;
    let mut mem_available_kb: Option<u64> = None;
    let mut buffers_kb = 0u64;
    let mut cached_kb = 0u64;
    let mut swap_total_kb = 0u64;
    let mut swap_free_kb = 0u64;

    for line in contents.lines() {
        let Some((key, rest)) = line.split_once(':') else {
            continue;
        };
        let value = rest
            .split_whitespace()
            .next()
            .and_then(|v| v.parse::<u64>().ok())
            .unwrap_or(0);
        match key.trim() {
            "MemTotal" => mem_total_kb = value,
            "MemFree" => mem_free_kb = value,
            "MemAvailable" => mem_available_kb = Some(value),
            "Buffers" => buffers_kb = value,
            "Cached" => cached_kb = value,
            "SwapTotal" => swap_total_kb = value,
            "SwapFree" => swap_free_kb = value,
            _ => {}
        }
    }

    if mem_total_kb == 0 {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            "missing MemTotal in /proc/meminfo",
        ));
    }

    let available_kb = mem_available_kb.unwrap_or_else(|| mem_free_kb.saturating_add(buffers_kb).saturating_add(cached_kb));
    let total_bytes = mem_total_kb.saturating_mul(1024);
    let available_bytes = available_kb.saturating_mul(1024).min(total_bytes);
    let used_bytes = total_bytes.saturating_sub(available_bytes);
    let cached_bytes = cached_kb.saturating_mul(1024);
    let buffers_bytes = buffers_kb.saturating_mul(1024);
    let swap_total_bytes = swap_total_kb.saturating_mul(1024);
    let swap_free_bytes = swap_free_kb.saturating_mul(1024).min(swap_total_bytes);
    let swap_used_bytes = swap_total_bytes.saturating_sub(swap_free_bytes);

    let used_percent = (used_bytes as f64 / total_bytes as f64) * 100.0;
    let swap_used_percent = if swap_total_bytes > 0 {
        (swap_used_bytes as f64 / swap_total_bytes as f64) * 100.0
    } else {
        0.0
    };

    Ok(MemoryMetrics {
        total_bytes,
        available_bytes,
        used_bytes,
        cached_bytes,
        buffers_bytes,
        swap_total_bytes,
        swap_used_bytes,
        used_percent,
        swap_used_percent,
    })
}

/// Reads live load averages and process counts from `/proc/loadavg`.
pub fn read_load_metrics() -> io::Result<LoadMetrics> {
    let contents = fs::read_to_string("/proc/loadavg")?;
    parse_proc_loadavg(&contents)
}

/// Parses raw `/proc/loadavg` content into [`LoadMetrics`].
pub fn parse_proc_loadavg(contents: &str) -> io::Result<LoadMetrics> {
    let mut parts = contents.split_whitespace();
    let one_min = parse_f64_token(parts.next(), "1m load")?;
    let five_min = parse_f64_token(parts.next(), "5m load")?;
    let fifteen_min = parse_f64_token(parts.next(), "15m load")?;
    let procs = parts.next().unwrap_or("0/0");
    let (running, total) = procs
        .split_once('/')
        .map(|(r, t)| (r.parse::<u64>().unwrap_or(0), t.parse::<u64>().unwrap_or(0)))
        .unwrap_or((0, 0));

    Ok(LoadMetrics {
        one_min,
        five_min,
        fifteen_min,
        running_processes: running,
        total_processes: total,
    })
}

fn parse_f64_token(token: Option<&str>, label: &str) -> io::Result<f64> {
    let raw = token.ok_or_else(|| {
        io::Error::new(io::ErrorKind::InvalidData, format!("missing {label} in /proc/loadavg"))
    })?;
    let val = raw.parse::<f64>().map_err(|_| {
        io::Error::new(io::ErrorKind::InvalidData, format!("invalid {label} '{raw}'"))
    })?;
    if !val.is_finite() || val < 0.0 {
        return Err(io::Error::new(
            io::ErrorKind::InvalidData,
            format!("out-of-range {label} '{raw}'"),
        ));
    }
    Ok(val)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn parses_meminfo_and_loadavg() {
        let meminfo = "\
MemTotal:       32000000 kB
MemFree:          400000 kB
MemAvailable:    8000000 kB
Buffers:          200000 kB
Cached:          6000000 kB
SwapTotal:       8000000 kB
SwapFree:        6000000 kB
";
        let mem = parse_proc_meminfo(meminfo).expect("parse meminfo");
        assert_eq!(mem.total_bytes, 32_000_000 * 1024);
        assert_eq!(mem.used_bytes, 24_000_000 * 1024);
        assert!((mem.used_percent - 75.0).abs() < 0.01);
        assert_eq!(mem.swap_used_bytes, 2_000_000 * 1024);
        assert!((mem.swap_used_percent - 25.0).abs() < 0.01);

        let load = parse_proc_loadavg("1.75 1.07 0.85 3/1807 69\n").expect("parse loadavg");
        assert!((load.one_min - 1.75).abs() < 0.001);
        assert!((load.five_min - 1.07).abs() < 0.001);
        assert!((load.fifteen_min - 0.85).abs() < 0.001);
        assert_eq!(load.running_processes, 3);
        assert_eq!(load.total_processes, 1807);
        assert!(parse_proc_loadavg("NaN 1.0 0.5 1/10 1").is_err());
        assert!(parse_proc_loadavg("-1.0 1.0 0.5 1/10 1").is_err());
    }
}
