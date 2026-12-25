//! Bounded client-side telemetry ring buffer and alert state reconciliation.

use std::collections::VecDeque;

use crate::models::{AlertEvent, AlertState, TelemetrySample};

/// Maximum samples retained in memory for real-time plotting and export.
pub const DEFAULT_MAX_SAMPLES: usize = 600;

/// Bounded FIFO buffer storing chronologically ordered [`TelemetrySample`] records.
#[derive(Debug, Clone)]
pub struct TelemetryStore {
    samples: VecDeque<TelemetrySample>,
    max_len: usize,
}

impl Default for TelemetryStore {
    fn default() -> Self {
        Self::new(DEFAULT_MAX_SAMPLES)
    }
}

impl TelemetryStore {
    /// Creates a new telemetry ring buffer retaining up to `max_len` samples.
    pub fn new(max_len: usize) -> Self {
        Self {
            samples: VecDeque::with_capacity(max_len.min(DEFAULT_MAX_SAMPLES)),
            max_len: max_len.max(1),
        }
    }

    /// Replaces the entire history buffer (used when switching window or host).
    pub fn replace(&mut self, incoming: Vec<TelemetrySample>) {
        self.samples.clear();
        let skip = incoming.len().saturating_sub(self.max_len);
        for sample in incoming.into_iter().skip(skip) {
            self.samples.push_back(sample);
        }
    }

    /// Appends a live sample, evicting the oldest if at capacity.
    pub fn push(&mut self, sample: TelemetrySample) {
        if self.samples.len() >= self.max_len {
            self.samples.pop_front();
        }
        self.samples.push_back(sample);
    }

    /// Returns the newest sample, if any.
    pub fn latest(&self) -> Option<&TelemetrySample> {
        self.samples.back()
    }

    /// Returns the number of stored samples.
    pub fn len(&self) -> usize {
        self.samples.len()
    }

    /// Returns `true` when no samples are buffered.
    pub fn is_empty(&self) -> bool {
        self.samples.is_empty()
    }

    /// Returns an iterator over stored samples in chronological order.
    pub fn iter(&self) -> impl Iterator<Item = &TelemetrySample> {
        self.samples.iter()
    }

    /// Materializes the current buffer as a `Vec` for export.
    pub fn to_vec(&self) -> Vec<TelemetrySample> {
        self.samples.iter().cloned().collect()
    }
}

/// Inserts or updates an alert event by `id`, keeping newest events at index 0.
pub fn upsert_alert(alerts: &mut Vec<AlertEvent>, incoming: AlertEvent) {
    if let Some(existing) = alerts.iter_mut().find(|a| a.id == incoming.id) {
        *existing = incoming;
    } else {
        alerts.insert(0, incoming);
        if alerts.len() > 500 {
            alerts.truncate(500);
        }
    }
}

/// Counts alerts currently in `Active` state (unacknowledged firing alerts).
pub fn count_active_alerts(alerts: &[AlertEvent]) -> usize {
    alerts
        .iter()
        .filter(|a| a.status == AlertState::Active)
        .count()
}

/// Formats bytes into a compact human-readable string (`GiB`, `MiB`, `KiB`, `B`).
pub fn format_bytes(bytes: i64) -> String {
    let b = bytes.max(0) as f64;
    const GIB: f64 = 1024.0 * 1024.0 * 1024.0;
    const MIB: f64 = 1024.0 * 1024.0;
    const KIB: f64 = 1024.0;
    if b >= GIB {
        format!("{:.1} GiB", b / GIB)
    } else if b >= MIB {
        format!("{:.1} MiB", b / MIB)
    } else if b >= KIB {
        format!("{:.1} KiB", b / KIB)
    } else {
        format!("{bytes} B")
    }
}

/// Formats uptime seconds into `Xd Yh Zm` or `Yh Zm Zs`.
pub fn format_uptime(seconds: f64) -> String {
    if !seconds.is_finite() || seconds < 0.0 {
        return "0s".to_string();
    }
    let total = seconds as u64;
    let days = total / 86_400;
    let hours = (total % 86_400) / 3_600;
    let mins = (total % 3_600) / 60;
    let secs = total % 60;
    if days > 0 {
        format!("{days}d {hours}h {mins}m")
    } else if hours > 0 {
        format!("{hours}h {mins}m")
    } else if mins > 0 {
        format!("{mins}m {secs}s")
    } else {
        format!("{secs}s")
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::models::*;

    fn mk_sample(cpu: f64) -> TelemetrySample {
        TelemetrySample {
            schema_version: 1,
            timestamp_utc: "2026-12-25T12:00:00Z".to_string(),
            host: HostMetadata {
                host_id: "h1".to_string(),
                hostname: "h1".to_string(),
                kernel_release: "7.0".to_string(),
                uptime_seconds: 1.0,
                cpu_count: 1,
            },
            cpu: CpuMetrics {
                total_percent: cpu,
                user_percent: cpu,
                system_percent: 0.0,
                iowait_percent: 0.0,
                idle_percent: 100.0 - cpu,
                cores: vec![],
            },
            memory: MemoryMetrics {
                total_bytes: 100,
                available_bytes: 50,
                used_bytes: 50,
                cached_bytes: 0,
                buffers_bytes: 0,
                swap_total_bytes: 0,
                swap_used_bytes: 0,
                used_percent: 50.0,
                swap_used_percent: 0.0,
            },
            load: LoadMetrics {
                one_min: 0.1,
                five_min: 0.1,
                fifteen_min: 0.1,
                running_processes: 1,
                total_processes: 1,
            },
            disks: vec![],
            networks: vec![],
            thermals: vec![],
            disk_used_percent: None,
        }
    }

    #[test]
    fn ring_buffer_evicts_oldest() {
        let mut store = TelemetryStore::new(2);
        store.push(mk_sample(10.0));
        store.push(mk_sample(20.0));
        store.push(mk_sample(30.0));
        let vals: Vec<f64> = store.iter().map(|s| s.cpu.total_percent).collect();
        assert_eq!(vals, vec![20.0, 30.0]);
    }

    #[test]
    fn upsert_alert_replaces_existing_and_counts_active() {
        let a1 = AlertEvent {
            id: "1".to_string(),
            rule_id: "r1".to_string(),
            rule_name: "CPU".to_string(),
            host_id: "h1".to_string(),
            metric: "cpu.total_percent".to_string(),
            severity: AlertSeverity::Warning,
            status: AlertState::Active,
            observed_value: 90.0,
            threshold: 85.0,
            timestamp_utc: "2026-12-25T12:00:00Z".to_string(),
            message: "high".to_string(),
            acknowledged_at_utc: None,
            resolved_at_utc: None,
            acknowledged_by: None,
        };
        let mut list = vec![];
        upsert_alert(&mut list, a1.clone());
        assert_eq!(count_active_alerts(&list), 1);

        let mut ack = a1;
        ack.status = AlertState::Acknowledged;
        upsert_alert(&mut list, ack);
        assert_eq!(list.len(), 1);
        assert_eq!(count_active_alerts(&list), 0);
    }
}
