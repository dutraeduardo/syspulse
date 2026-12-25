/**
 * Wire contract types matching `schema_version = 1` across Rust, .NET 9, and Next.js.
 */

/** Host identity and kernel runtime metadata. */
export interface HostMetadata {
  host_id: string;
  hostname: string;
  kernel_release: string;
  uptime_seconds: number;
  cpu_count: number;
}

/** Per-logical-core CPU utilization breakdown. */
export interface CpuCoreMetric {
  core: number;
  total_percent: number;
  user_percent: number;
  system_percent: number;
  iowait_percent: number;
  idle_percent: number;
}

/** Aggregate and per-core CPU utilization percentages. */
export interface CpuMetrics {
  total_percent: number;
  user_percent: number;
  system_percent: number;
  iowait_percent: number;
  idle_percent: number;
  cores: CpuCoreMetric[];
}

/** Physical RAM and swap usage counters in bytes and percentages. */
export interface MemoryMetrics {
  total_bytes: number;
  available_bytes: number;
  used_bytes: number;
  cached_bytes: number;
  buffers_bytes: number;
  swap_total_bytes: number;
  swap_used_bytes: number;
  used_percent: number;
  swap_used_percent: number;
}

/** System load averages and kernel task counts. */
export interface LoadMetrics {
  one_min: number;
  five_min: number;
  fifteen_min: number;
  running_processes: number;
  total_processes: number;
}

/** Block device read/write throughput rates in bytes per second. */
export interface DiskMetric {
  name: string;
  read_bytes_per_sec: number;
  write_bytes_per_sec: number;
}

/** Network interface throughput and cumulative error/drop counters. */
export interface NetworkMetric {
  interface: string;
  rx_bytes_per_sec: number;
  tx_bytes_per_sec: number;
  rx_errors: number;
  tx_errors: number;
  rx_drops: number;
  tx_drops: number;
}

/** Hardware or thermal zone temperature reading in degrees Celsius. */
export interface ThermalMetric {
  label: string;
  temp_celsius: number;
}

/** Complete host telemetry snapshot matching wire contract `schema_version = 1`. */
export interface TelemetrySample {
  schema_version: number;
  timestamp_utc: string;
  host: HostMetadata;
  cpu: CpuMetrics;
  memory: MemoryMetrics;
  load: LoadMetrics;
  disks: DiskMetric[];
  networks: NetworkMetric[];
  thermals: ThermalMetric[];
}

/** Comparison operator for alert threshold rules. */
export type AlertOperator = "Gt" | "Lt";
/** Severity classification for alert rules and events. */
export type AlertSeverity = "Info" | "Warning" | "Critical";
/** Lifecycle state of an evaluated alert condition. */
export type AlertStatus = "Ok" | "Pending" | "Firing" | "Resolved";

/** Persisted alert rule configuration returned by the API. */
export interface AlertRule {
  id: string;
  name: string;
  metric: string;
  operator: AlertOperator;
  threshold: number;
  severity: AlertSeverity;
  for_seconds: number;
  cooldown_seconds: number;
  enabled: boolean;
}

/** Request payload for creating or updating an alert rule. */
export interface UpsertRulePayload {
  name: string;
  metric: string;
  operator: AlertOperator;
  threshold: number;
  severity: AlertSeverity;
  for_seconds: number;
  cooldown_seconds: number;
  enabled: boolean;
}

/** Alert state transition event emitted by the backend alert engine. */
export interface AlertEvent {
  id: string;
  rule_id: string;
  rule_name: string;
  host_id: string;
  metric: string;
  severity: AlertSeverity;
  status: AlertStatus;
  observed_value: number;
  threshold: number;
  timestamp_utc: string;
  message: string;
}

/** Supported history lookback windows for telemetry queries. */
export type HistoryWindow = "5m" | "15m" | "1h" | "6h";

/** Connection and freshness state of the live SSE dashboard stream. */
export type StreamStatus = "connecting" | "live" | "reconnecting" | "stale";

/** Metric selector keys accepted by the alert rule engine. */
export const SUPPORTED_ALERT_METRICS = [
  "cpu.total_percent",
  "memory.used_percent",
  "swap.used_percent",
  "load.one_min",
  "thermal.max_celsius",
  "disk.write_mb_per_sec",
  "net.rx_mb_per_sec",
] as const;
