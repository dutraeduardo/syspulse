"use client";

import React from "react";
import { formatUptime } from "@/lib/format";
import type { HistoryWindow, StreamStatus, TelemetrySample } from "@/lib/types";

interface TopBarProps {
  latest: TelemetrySample | null;
  streamStatus: StreamStatus;
  window: HistoryWindow;
  onWindowChange: (window: HistoryWindow) => void;
  activeAlertCount: number;
  intervalMs: number | null;
}

const WINDOWS: readonly HistoryWindow[] = ["5m", "15m", "1h", "6h"];

/** Top telemetry status bar with host identity, SSE liveness indicator, and time window switcher. */
export function TopBar({
  latest,
  streamStatus,
  window: selectedWindow,
  onWindowChange,
  activeAlertCount,
  intervalMs,
}: TopBarProps): React.JSX.Element {
  const statusMeta = getStatusMeta(streamStatus, intervalMs);

  return (
    <header className="sticky top-0 z-30 border-b border-[#222228] bg-[#09090B]/95 backdrop-blur-sm">
      <div className="flex w-full flex-wrap items-center justify-between gap-3 px-4 py-2.5 lg:px-6">
        <div className="flex flex-wrap items-center gap-4 min-w-0">
          <div className="flex items-center gap-2.5">
            <span className="inline-flex h-6 w-6 items-center justify-center rounded border border-[#2E2E36] bg-[#111114]">
              <svg width="14" height="14" viewBox="0 0 16 16" fill="none" aria-hidden="true">
                <path
                  d="M1 8.5H4L6 3L9.2 13L11.5 6.5L13 8.5H15"
                  stroke="#10B981"
                  strokeWidth="1.6"
                  strokeLinecap="round"
                  strokeLinejoin="round"
                />
              </svg>
            </span>
            <span className="text-sm font-semibold tracking-tight text-[#ECECF1]">
              SysPulse
            </span>
            <span className="hidden sm:inline-block rounded border border-[#222228] bg-[#111114] px-1.5 py-0.5 text-[10px] font-mono-tech text-[#71717A]">
              v0.1.0
            </span>
          </div>

          <div className="hidden md:block h-4 w-px bg-[#222228]" />

          {latest ? (
            <div className="flex flex-wrap items-center gap-x-4 gap-y-1 text-xs font-mono-tech tabular text-[#A1A1AA]">
              <span>
                <span className="text-[#71717A]">HOST </span>
                <span className="text-[#ECECF1] font-medium">{latest.host.hostname}</span>
              </span>
              <span className="hidden sm:inline">
                <span className="text-[#71717A]">KERNEL </span>
                <span>{latest.host.kernel_release}</span>
              </span>
              <span className="hidden lg:inline">
                <span className="text-[#71717A]">CORES </span>
                <span>{latest.host.cpu_count}</span>
              </span>
              <span>
                <span className="text-[#71717A]">UP </span>
                <span>{formatUptime(latest.host.uptime_seconds)}</span>
              </span>
            </div>
          ) : (
            <span className="text-xs font-mono-tech text-[#71717A]">
              Waiting for host telemetry...
            </span>
          )}
        </div>

        <div className="flex items-center gap-2.5">
          <div className="flex items-center gap-1 rounded border border-[#222228] bg-[#111114] p-0.5">
            {WINDOWS.map((w) => {
              const active = w === selectedWindow;
              return (
                <button
                  key={w}
                  type="button"
                  onClick={() => onWindowChange(w)}
                  className={`rounded px-2 py-1 text-[11px] font-mono-tech tabular transition-colors cursor-pointer ${
                    active
                      ? "bg-[#222228] text-[#ECECF1] font-medium"
                      : "text-[#71717A] hover:text-[#ECECF1]"
                  }`}
                >
                  {w}
                </button>
              );
            })}
          </div>

          <div
            className={`inline-flex items-center gap-1.5 rounded border px-2.5 py-1 text-[11px] font-mono-tech tabular ${
              activeAlertCount > 0
                ? "border-[#EF4444]/40 bg-[#EF4444]/10 text-[#FCA5A5]"
                : "border-[#222228] bg-[#111114] text-[#A1A1AA]"
            }`}
          >
            <span
              className={`h-1.5 w-1.5 rounded-full ${
                activeAlertCount > 0 ? "bg-[#EF4444]" : "bg-[#10B981]"
              }`}
            />
            {activeAlertCount} {activeAlertCount === 1 ? "alert" : "alerts"}
          </div>

          <div
            className={`inline-flex items-center gap-1.5 rounded border px-2.5 py-1 text-[11px] font-mono-tech tabular ${statusMeta.badgeClass}`}
          >
            <span className={`h-1.5 w-1.5 rounded-full ${statusMeta.dotClass}`} />
            {statusMeta.label}
          </div>
        </div>
      </div>
    </header>
  );
}

function getStatusMeta(
  status: StreamStatus,
  intervalMs: number | null,
): { label: string; dotClass: string; badgeClass: string } {
  const cadence =
    intervalMs !== null && intervalMs > 0
      ? ` · ${(intervalMs / 1000).toFixed(1)}s`
      : "";
  switch (status) {
    case "live":
      return {
        label: `Live${cadence}`,
        dotClass: "bg-[#10B981]",
        badgeClass: "border-[#10B981]/35 bg-[#10B981]/10 text-[#6EE7B7]",
      };
    case "stale":
      return {
        label: "Agent Stale",
        dotClass: "bg-[#F59E0B]",
        badgeClass: "border-[#F59E0B]/35 bg-[#F59E0B]/10 text-[#FCD34D]",
      };
    case "reconnecting":
      return {
        label: "Reconnecting",
        dotClass: "bg-[#EF4444]",
        badgeClass: "border-[#EF4444]/35 bg-[#EF4444]/10 text-[#FCA5A5]",
      };
    default:
      return {
        label: "Connecting",
        dotClass: "bg-[#71717A]",
        badgeClass: "border-[#222228] bg-[#111114] text-[#A1A1AA]",
      };
  }
}
