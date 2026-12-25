/**
 * Deterministic numeric and temporal formatters for industrial telemetry displays.
 */

/** Formats raw byte counts using binary units (`B`, `KiB`, `MiB`, `GiB`, `TiB`). */
export function formatBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) {
    return "0 B";
  }
  const units = ["B", "KiB", "MiB", "GiB", "TiB"];
  const idx = Math.min(
    Math.floor(Math.log(bytes) / Math.log(1024)),
    units.length - 1,
  );
  const value = bytes / 1024 ** idx;
  return `${value.toFixed(idx === 0 ? 0 : value >= 100 ? 0 : 1)} ${units[idx]}`;
}

/** Formats byte-per-second throughput rates (`B/s`, `KB/s`, `MB/s`, `GB/s`). */
export function formatRate(bytesPerSec: number): string {
  if (!Number.isFinite(bytesPerSec) || bytesPerSec <= 0) {
    return "0 B/s";
  }
  const units = ["B/s", "KB/s", "MB/s", "GB/s"];
  const idx = Math.min(
    Math.floor(Math.log(bytesPerSec) / Math.log(1024)),
    units.length - 1,
  );
  const value = bytesPerSec / 1024 ** idx;
  return `${value.toFixed(idx === 0 ? 0 : value >= 100 ? 0 : value >= 10 ? 1 : 2)} ${units[idx]}`;
}

/** Formats a percentage clamped to `0..100` with fixed decimal precision. */
export function formatPercent(value: number, decimals = 1): string {
  if (!Number.isFinite(value)) {
    return `0.${"0".repeat(decimals)}%`;
  }
  const clamped = Math.max(0, Math.min(100, value));
  return `${clamped.toFixed(decimals)}%`;
}

/** Formats host uptime seconds into compact `Xd Xh Xm` or `Xh Xm Xs`. */
export function formatUptime(seconds: number): string {
  if (!Number.isFinite(seconds) || seconds <= 0) {
    return "0m";
  }
  const total = Math.floor(seconds);
  const days = Math.floor(total / 86400);
  const hours = Math.floor((total % 86400) / 3600);
  const mins = Math.floor((total % 3600) / 60);
  if (days > 0) {
    return `${days}d ${hours}h ${mins}m`;
  }
  if (hours > 0) {
    return `${hours}h ${mins}m`;
  }
  const secs = total % 60;
  return `${mins}m ${secs}s`;
}

/** Formats an ISO timestamp string as `HH:MM:SS` in UTC or local time. */
export function formatClockTime(iso: string): string {
  const date = new Date(iso);
  if (Number.isNaN(date.getTime())) {
    return "--:--:--";
  }
  const hh = String(date.getHours()).padStart(2, "0");
  const mm = String(date.getMinutes()).padStart(2, "0");
  const ss = String(date.getSeconds()).padStart(2, "0");
  return `${hh}:${mm}:${ss}`;
}

/** Formats temperature readings with one decimal place. */
export function formatCelsius(value: number): string {
  if (!Number.isFinite(value)) {
    return "--";
  }
  return `${value.toFixed(1)} °C`;
}
