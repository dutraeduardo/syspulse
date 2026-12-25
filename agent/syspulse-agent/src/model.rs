//! Telemetry data structures matching wire contract `schema_version: 1`.

/// Wire contract schema version emitted by this agent.
pub const SCHEMA_VERSION: u32 = 1;

/// Complete point-in-time host telemetry snapshot.
#[derive(Debug, Clone, PartialEq)]
pub struct TelemetrySample {
    /// Contract version (`1`).
    pub schema_version: u32,
    /// UTC capture timestamp in RFC 3339 format (`YYYY-MM-DDTHH:MM:SS.mmmZ`).
    pub timestamp_utc: String,
    /// Static and uptime metadata identifying the monitored host.
    pub host: HostMetadata,
    /// Aggregate and per-core CPU utilization percentages.
    pub cpu: CpuMetrics,
    /// RAM and swap utilization snapshot.
    pub memory: MemoryMetrics,
    /// Kernel load averages and process counts.
    pub load: LoadMetrics,
    /// Physical disk throughput rates.
    pub disks: Vec<DiskMetric>,
    /// Active non-loopback network interface throughput and error counters.
    pub networks: Vec<NetworkMetric>,
    /// Available thermal sensor readings in degrees Celsius.
    pub thermals: Vec<ThermalMetric>,
}

/// Host identity and kernel runtime metadata.
#[derive(Debug, Clone, PartialEq)]
pub struct HostMetadata {
    /// Stable host identifier derived from hostname.
    pub host_id: String,
    /// System hostname.
    pub hostname: String,
    /// Linux kernel release string from `/proc/sys/kernel/osrelease`.
    pub kernel_release: String,
    /// Host uptime in seconds from `/proc/uptime`.
    pub uptime_seconds: f64,
    /// Number of logical CPU cores detected.
    pub cpu_count: usize,
}

/// Aggregate and per-logical-core CPU utilization breakdown.
#[derive(Debug, Clone, PartialEq)]
pub struct CpuMetrics {
    /// Aggregate busy CPU percentage (`0.0..=100.0`).
    pub total_percent: f64,
    /// Aggregate user-space percentage (user + nice).
    pub user_percent: f64,
    /// Aggregate kernel-space percentage (system + irq + softirq).
    pub system_percent: f64,
    /// Aggregate I/O wait percentage.
    pub iowait_percent: f64,
    /// Aggregate idle percentage.
    pub idle_percent: f64,
    /// Per-logical-core utilization percentages ordered by core index.
    pub cores: Vec<CpuCoreMetric>,
}

/// Utilization percentages for a single logical CPU core.
#[derive(Debug, Clone, PartialEq)]
pub struct CpuCoreMetric {
    /// Logical core index (`0`, `1`, ...).
    pub core: usize,
    /// Total busy percentage (`0.0..=100.0`).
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

/// RAM and swap byte counts and utilization percentages.
#[derive(Debug, Clone, PartialEq)]
pub struct MemoryMetrics {
    /// Total physical RAM in bytes.
    pub total_bytes: u64,
    /// Kernel-estimated immediately available RAM in bytes.
    pub available_bytes: u64,
    /// Actively used RAM (`total - available`) in bytes.
    pub used_bytes: u64,
    /// Page cache memory in bytes.
    pub cached_bytes: u64,
    /// Block buffer memory in bytes.
    pub buffers_bytes: u64,
    /// Total configured swap space in bytes.
    pub swap_total_bytes: u64,
    /// Used swap space in bytes.
    pub swap_used_bytes: u64,
    /// Used RAM percentage (`0.0..=100.0`).
    pub used_percent: f64,
    /// Used swap percentage (`0.0..=100.0`).
    pub swap_used_percent: f64,
}

/// System load averages and runnable/total task counts from `/proc/loadavg`.
#[derive(Debug, Clone, PartialEq)]
pub struct LoadMetrics {
    /// 1-minute load average.
    pub one_min: f64,
    /// 5-minute load average.
    pub five_min: f64,
    /// 15-minute load average.
    pub fifteen_min: f64,
    /// Currently runnable tasks.
    pub running_processes: u64,
    /// Total scheduled entities known to the kernel.
    pub total_processes: u64,
}

/// Read/write throughput for a single physical block device.
#[derive(Debug, Clone, PartialEq)]
pub struct DiskMetric {
    /// Kernel device name (e.g., `nvme0n1`, `sda`).
    pub name: String,
    /// Read throughput in bytes per second.
    pub read_bytes_per_sec: f64,
    /// Write throughput in bytes per second.
    pub write_bytes_per_sec: f64,
}

/// Receive/transmit throughput and cumulative error counters for a network interface.
#[derive(Debug, Clone, PartialEq)]
pub struct NetworkMetric {
    /// Interface name (e.g., `enp5s0`, `wlp4s0`).
    pub interface: String,
    /// Receive throughput in bytes per second.
    pub rx_bytes_per_sec: f64,
    /// Transmit throughput in bytes per second.
    pub tx_bytes_per_sec: f64,
    /// Cumulative receive error count.
    pub rx_errors: u64,
    /// Cumulative transmit error count.
    pub tx_errors: u64,
    /// Cumulative dropped receive packet count.
    pub rx_drops: u64,
    /// Cumulative dropped transmit packet count.
    pub tx_drops: u64,
}

/// Temperature reading from `/sys/class/hwmon` or `/sys/class/thermal`.
#[derive(Debug, Clone, PartialEq)]
pub struct ThermalMetric {
    /// Descriptive sensor label (e.g., `k10temp/Tctl`).
    pub label: String,
    /// Current temperature in degrees Celsius.
    pub temp_celsius: f64,
}
