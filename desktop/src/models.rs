//! Wire-contract models matching `SysPulse.Api` JSON payloads (`snake_case` fields).

use serde::{Deserialize, Serialize};

/// Complete telemetry snapshot (`schema_version = 1`).
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
pub struct TelemetrySample {
    /// Wire contract version (`1`).
    pub schema_version: i32,
    /// UTC capture timestamp in RFC 3339 format.
    pub timestamp_utc: String,
    /// Host metadata.
    pub host: HostMetadata,
    /// Aggregate and per-core CPU metrics.
    pub cpu: CpuMetrics,
    /// RAM and swap metrics.
    pub memory: MemoryMetrics,
    /// Kernel load averages and process counts.
    pub load: LoadMetrics,
    /// Physical block device throughput metrics.
    #[serde(default)]
    pub disks: Vec<DiskMetric>,
    /// Network interface throughput and error counters.
    #[serde(default)]
    pub networks: Vec<NetworkMetric>,
    /// Thermal sensor readings in degrees Celsius.
    #[serde(default)]
    pub thermals: Vec<ThermalMetric>,
    /// Optional root filesystem utilization percentage.
    #[serde(default)]
    pub disk_used_percent: Option<f64>,
}

impl TelemetrySample {
    /// Returns the highest thermal reading in degrees Celsius, if any sensor is present.
    pub fn max_temp_celsius(&self) -> Option<f64> {
        self.thermals
            .iter()
            .map(|t| t.temp_celsius)
            .filter(|v| v.is_finite())
            .reduce(f64::max)
    }

    /// Returns summed disk read throughput in MiB/s.
    pub fn disk_read_mb_s(&self) -> f64 {
        self.disks
            .iter()
            .map(|d| d.read_bytes_per_sec)
            .filter(|v| v.is_finite() && *v >= 0.0)
            .sum::<f64>()
            / (1024.0 * 1024.0)
    }

    /// Returns summed disk write throughput in MiB/s.
    pub fn disk_write_mb_s(&self) -> f64 {
        self.disks
            .iter()
            .map(|d| d.write_bytes_per_sec)
            .filter(|v| v.is_finite() && *v >= 0.0)
            .sum::<f64>()
            / (1024.0 * 1024.0)
    }

    /// Returns summed network receive throughput in MiB/s.
    pub fn net_rx_mb_s(&self) -> f64 {
        self.networks
            .iter()
            .map(|n| n.rx_bytes_per_sec)
            .filter(|v| v.is_finite() && *v >= 0.0)
            .sum::<f64>()
            / (1024.0 * 1024.0)
    }

    /// Returns summed network transmit throughput in MiB/s.
    pub fn net_tx_mb_s(&self) -> f64 {
        self.networks
            .iter()
            .map(|n| n.tx_bytes_per_sec)
            .filter(|v| v.is_finite() && *v >= 0.0)
            .sum::<f64>()
            / (1024.0 * 1024.0)
    }
}

/// Host identity and kernel runtime metadata.
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
pub struct HostMetadata {
    /// Stable host identifier.
    pub host_id: String,
    /// OS hostname.
    pub hostname: String,
    /// Kernel release string.
    pub kernel_release: String,
    /// Uptime in seconds.
    pub uptime_seconds: f64,
    /// Logical CPU core count.
    pub cpu_count: i32,
}

/// Summary returned by `GET /api/v1/hosts`.
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
pub struct HostSummary {
    /// Stable host identifier.
    pub host_id: String,
    /// OS hostname.
    pub hostname: String,
    /// Kernel release string.
    pub kernel_release: String,
    /// Logical CPU core count.
    pub cpu_count: i32,
    /// Last reported uptime in seconds.
    pub uptime_seconds: f64,
    /// Last telemetry timestamp.
    pub last_seen_utc: String,
    /// Whether the host reported within the last 5 seconds.
    pub is_live: bool,
}

/// Aggregate and per-core CPU utilization percentages.
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
pub struct CpuMetrics {
    /// Aggregate busy percentage.
    pub total_percent: f64,
    /// Aggregate user-space percentage.
    pub user_percent: f64,
    /// Aggregate kernel-space percentage.
    pub system_percent: f64,
    /// Aggregate I/O wait percentage.
    pub iowait_percent: f64,
    /// Aggregate idle percentage.
    pub idle_percent: f64,
    /// Per-logical-core utilization.
    #[serde(default)]
    pub cores: Vec<CpuCoreMetric>,
}

/// Utilization percentages for one logical CPU core.
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
pub struct CpuCoreMetric {
    /// Zero-based core index.
    pub core: i32,
    /// Total busy percentage.
    pub total_percent: f64,
    /// User-space percentage.
    pub user_percent: f64,
    /// Kernel-space percentage.
    pub system_percent: f64,
    /// I/O wait percentage.
    pub iowait_percent: f64,
    /// Idle percentage.
    pub idle_percent: f64,
}

/// RAM and swap byte counts and percentages.
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
pub struct MemoryMetrics {
    /// Total installed RAM in bytes.
    pub total_bytes: i64,
    /// Available RAM in bytes.
    pub available_bytes: i64,
    /// Used RAM in bytes.
    pub used_bytes: i64,
    /// Page cache bytes.
    pub cached_bytes: i64,
    /// Buffer cache bytes.
    pub buffers_bytes: i64,
    /// Total swap bytes.
    pub swap_total_bytes: i64,
    /// Used swap bytes.
    pub swap_used_bytes: i64,
    /// RAM utilization percentage.
    pub used_percent: f64,
    /// Swap utilization percentage.
    pub swap_used_percent: f64,
}

/// Load averages and task counts.
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
pub struct LoadMetrics {
    /// 1-minute load average.
    pub one_min: f64,
    /// 5-minute load average.
    pub five_min: f64,
    /// 15-minute load average.
    pub fifteen_min: f64,
    /// Runnable process count.
    pub running_processes: i64,
    /// Total process count.
    pub total_processes: i64,
}

/// Throughput metric for a physical block device.
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
pub struct DiskMetric {
    /// Block device name.
    pub name: String,
    /// Read throughput in bytes/s.
    pub read_bytes_per_sec: f64,
    /// Write throughput in bytes/s.
    pub write_bytes_per_sec: f64,
}

/// Throughput and error counters for a network interface.
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
pub struct NetworkMetric {
    /// Interface name.
    pub interface: String,
    /// Receive throughput in bytes/s.
    pub rx_bytes_per_sec: f64,
    /// Transmit throughput in bytes/s.
    pub tx_bytes_per_sec: f64,
    /// Cumulative receive errors.
    pub rx_errors: i64,
    /// Cumulative transmit errors.
    pub tx_errors: i64,
    /// Cumulative receive drops.
    pub rx_drops: i64,
    /// Cumulative transmit drops.
    pub tx_drops: i64,
}

/// Thermal sensor reading in degrees Celsius.
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
pub struct ThermalMetric {
    /// Sensor label.
    pub label: String,
    /// Observed temperature in °C.
    pub temp_celsius: f64,
}

/// Health payload returned by `GET /health`.
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
pub struct HealthResponse {
    /// Overall API status.
    pub status: String,
    /// SQLite database status.
    pub database: String,
    /// Hosts seen within the last 5 minutes.
    pub active_hosts: i32,
    /// Most recent sample UTC timestamp.
    pub last_sample_utc: Option<String>,
    /// Agent liveness (`live`, `stale`, or `waiting`).
    pub agent_status: String,
    /// Wire schema version.
    pub schema_version: i32,
}

/// Alert severity emitted by the backend.
#[derive(Debug, Clone, Copy, Serialize, Deserialize, PartialEq, Eq)]
pub enum AlertSeverity {
    /// Informational event.
    Info,
    /// Warning condition.
    Warning,
    /// Critical condition.
    Critical,
}

impl AlertSeverity {
    /// Short display label.
    pub fn as_str(self) -> &'static str {
        match self {
            Self::Info => "Info",
            Self::Warning => "Warning",
            Self::Critical => "Critical",
        }
    }
}

/// Alert lifecycle state emitted by the backend.
#[derive(Debug, Clone, Copy, Serialize, Deserialize, PartialEq, Eq)]
pub enum AlertState {
    /// Within bounds.
    Ok,
    /// Breached, waiting for `for_seconds`.
    Pending,
    /// Actively firing.
    Active,
    /// Acknowledged by operator.
    Acknowledged,
    /// Resolved.
    Resolved,
}

impl AlertState {
    /// Short display label.
    pub fn as_str(self) -> &'static str {
        match self {
            Self::Ok => "Ok",
            Self::Pending => "Pending",
            Self::Active => "Active",
            Self::Acknowledged => "Acknowledged",
            Self::Resolved => "Resolved",
        }
    }
}

/// Persisted alert event returned by `GET /api/v1/alerts` and SSE `alert` events.
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
pub struct AlertEvent {
    /// Unique alert event identifier.
    pub id: String,
    /// Originating rule identifier.
    pub rule_id: String,
    /// Rule name snapshot.
    pub rule_name: String,
    /// Host identifier.
    pub host_id: String,
    /// Metric selector key.
    pub metric: String,
    /// Alert severity.
    pub severity: AlertSeverity,
    /// Lifecycle status.
    pub status: AlertState,
    /// Metric value observed at transition time.
    pub observed_value: f64,
    /// Configured threshold value.
    pub threshold: f64,
    /// Transition timestamp in UTC.
    pub timestamp_utc: String,
    /// Human-readable alert message.
    pub message: String,
    /// Optional acknowledgment timestamp.
    #[serde(default)]
    pub acknowledged_at_utc: Option<String>,
    /// Optional resolution timestamp.
    #[serde(default)]
    pub resolved_at_utc: Option<String>,
    /// Optional operator name who acknowledged the alert.
    #[serde(default)]
    pub acknowledged_by: Option<String>,
}

/// Core alert thresholds returned by `GET /api/v1/thresholds` and updated via `PUT`.
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq)]
pub struct AlertThresholds {
    /// CPU utilization alert threshold percentage (1..100).
    pub cpu_percent: f64,
    /// RAM utilization alert threshold percentage (1..100).
    pub memory_percent: f64,
    /// Maximum thermal sensor threshold in °C (20..130).
    pub temp_celsius: f64,
    /// Root disk utilization alert threshold percentage (1..100).
    pub disk_percent: f64,
}

impl Default for AlertThresholds {
    fn default() -> Self {
        Self {
            cpu_percent: 85.0,
            memory_percent: 85.0,
            temp_celsius: 85.0,
            disk_percent: 90.0,
        }
    }
}

impl AlertThresholds {
    /// Validates threshold bounds matching the backend FluentValidation rules.
    pub fn validate(&self) -> Result<(), String> {
        if !self.cpu_percent.is_finite() || !(1.0..=100.0).contains(&self.cpu_percent) {
            return Err("CPU threshold must be between 1 and 100%".to_string());
        }
        if !self.memory_percent.is_finite() || !(1.0..=100.0).contains(&self.memory_percent) {
            return Err("RAM threshold must be between 1 and 100%".to_string());
        }
        if !self.temp_celsius.is_finite() || !(20.0..=130.0).contains(&self.temp_celsius) {
            return Err("Temperature threshold must be between 20 and 130 °C".to_string());
        }
        if !self.disk_percent.is_finite() || !(1.0..=100.0).contains(&self.disk_percent) {
            return Err("Disk threshold must be between 1 and 100%".to_string());
        }
        Ok(())
    }
}

/// Optional body for `POST /api/v1/alerts/{id}/ack`.
#[derive(Debug, Clone, Serialize)]
pub struct AcknowledgeAlertRequest {
    /// Optional operator handle.
    pub acknowledged_by: Option<String>,
}
