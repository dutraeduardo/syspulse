/**
 * Wire contract types matching `schema_version = 1` across Rust, .NET 9, and Next.js.
 */

export interface HostMetadata {
  host_id: string;
  hostname: string;
  kernel_release: string;
  uptime_seconds: number;
  cpu_count: number;
}

export interface CpuCoreMetric {
  core: number;
  total_percent: number;
  user_percent: number;
  system_percent: number;
  iowait_percent: number;
  idle_percent: number;
}

export interface CpuMetrics {
  total_percent: number;
  user_percent: number;
  system_percent: number;
  iowait_percent: number;
  idle_percent: number;
  cores: CpuCoreMetric[];
}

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

export interface LoadMetrics {
  one_min: number;
  five_min: number;
  fifteen_min: number;
  running_processes: number;
  total_processes: number;
}

export interface DiskMetric {
  name: string;
  read_bytes_per_sec: number;
  write_bytes_per_sec: number;
}

export interface NetworkMetric {
  interface: string;
  rx_bytes_per_sec: number;
  tx_bytes_per_sec: number;
  rx_errors: number;
  tx_errors: number;
  rx_drops: number;
  tx_drops: number;
}

export interface ThermalMetric {
  label: string;
  temp_celsius: number;
}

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

export type AlertOperator = "Gt" | "Lt";
export type AlertSeverity = "Info" | "Warning" | "Critical";
export type AlertStatus = "Ok" | "Pending" | "Firing" | "Resolved";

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

export type HistoryWindow = "5m" | "15m" | "1h" | "6h";

export type StreamStatus = "connecting" | "live" | "reconnecting" | "stale";

export const SUPPORTED_ALERT_METRICS = [
  "cpu.total_percent",
  "memory.used_percent",
  "swap.used_percent",
  "load.one_min",
  "thermal.max_celsius",
  "disk.write_mb_per_sec",
  "net.rx_mb_per_sec",
] as const;
