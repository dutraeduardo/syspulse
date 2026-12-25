//! Network interface throughput and error collector reading `/proc/net/dev`.

use std::collections::BTreeMap;
use std::fs;
use std::io;

use crate::model::NetworkMetric;

/// Cumulative byte, error, and drop counters for a network interface.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct NetworkCounters {
    /// Total bytes received.
    pub rx_bytes: u64,
    /// Total receive errors.
    pub rx_errors: u64,
    /// Total dropped received packets.
    pub rx_drops: u64,
    /// Total bytes transmitted.
    pub tx_bytes: u64,
    /// Total transmit errors.
    pub tx_errors: u64,
    /// Total dropped transmitted packets.
    pub tx_drops: u64,
}

/// Snapshot mapping non-loopback interface names to cumulative counters.
pub type NetworkSnapshot = BTreeMap<String, NetworkCounters>;

/// Reads network interface counters from `/proc/net/dev`.
pub fn read_network_snapshot() -> io::Result<NetworkSnapshot> {
    let contents = fs::read_to_string("/proc/net/dev")?;
    Ok(parse_proc_net_dev(&contents))
}

/// Parses `/proc/net/dev` while skipping the loopback interface `lo`.
pub fn parse_proc_net_dev(contents: &str) -> NetworkSnapshot {
    let mut map = BTreeMap::new();
    for line in contents.lines().skip(2) {
        let Some((iface_raw, rest)) = line.split_once(':') else {
            continue;
        };
        let iface = iface_raw.trim();
        if iface.is_empty() || iface == "lo" {
            continue;
        }
        let cols: Vec<&str> = rest.split_whitespace().collect();
        if cols.len() < 12 {
            continue;
        }
        map.insert(
            iface.to_string(),
            NetworkCounters {
                rx_bytes: cols[0].parse::<u64>().unwrap_or(0),
                rx_errors: cols[2].parse::<u64>().unwrap_or(0),
                rx_drops: cols[3].parse::<u64>().unwrap_or(0),
                tx_bytes: cols[8].parse::<u64>().unwrap_or(0),
                tx_errors: cols[10].parse::<u64>().unwrap_or(0),
                tx_drops: cols[11].parse::<u64>().unwrap_or(0),
            },
        );
    }
    map
}

/// Computes RX/TX byte-per-second rates between two [`NetworkSnapshot`] readings.
pub fn compute_network_metrics(
    prev: &NetworkSnapshot,
    curr: &NetworkSnapshot,
    elapsed_secs: f64,
) -> Vec<NetworkMetric> {
    let dt = elapsed_secs.max(0.001);
    let mut metrics = Vec::with_capacity(curr.len());

    for (iface, cur) in curr {
        let (rx_bps, tx_bps) = match prev.get(iface) {
            Some(old) => (
                cur.rx_bytes.saturating_sub(old.rx_bytes) as f64 / dt,
                cur.tx_bytes.saturating_sub(old.tx_bytes) as f64 / dt,
            ),
            None => (0.0, 0.0),
        };
        metrics.push(NetworkMetric {
            interface: iface.clone(),
            rx_bytes_per_sec: rx_bps,
            tx_bytes_per_sec: tx_bps,
            rx_errors: cur.rx_errors,
            tx_errors: cur.tx_errors,
            rx_drops: cur.rx_drops,
            tx_drops: cur.tx_drops,
        });
    }

    metrics
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn filters_loopback_and_computes_rates() {
        let s1 = "\
Inter-|   Receive                                                |  Transmit
 face |bytes    packets errs drop fifo frame compressed multicast|bytes    packets errs drop fifo colls carrier compressed
    lo: 10000 100 0 0 0 0 0 0 10000 100 0 0 0 0 0 0
enp5s0: 1000 10 1 2 0 0 0 0 2000 20 3 4 0 0 0 0
";
        let s2 = "\
Inter-|   Receive                                                |  Transmit
 face |bytes    packets errs drop fifo frame compressed multicast|bytes    packets errs drop fifo colls carrier compressed
    lo: 20000 200 0 0 0 0 0 0 20000 200 0 0 0 0 0 0
enp5s0: 3000 30 1 2 0 0 0 0 5000 50 3 5 0 0 0 0
";
        let prev = parse_proc_net_dev(s1);
        let curr = parse_proc_net_dev(s2);
        assert!(!prev.contains_key("lo"));
        assert!(prev.contains_key("enp5s0"));

        let metrics = compute_network_metrics(&prev, &curr, 2.0);
        assert_eq!(metrics.len(), 1);
        assert!((metrics[0].rx_bytes_per_sec - 1000.0).abs() < 0.01);
        assert!((metrics[0].tx_bytes_per_sec - 1500.0).abs() < 0.01);
        assert_eq!(metrics[0].rx_errors, 1);
        assert_eq!(metrics[0].rx_drops, 2);
        assert_eq!(metrics[0].tx_errors, 3);
        assert_eq!(metrics[0].tx_drops, 5);
    }
}
