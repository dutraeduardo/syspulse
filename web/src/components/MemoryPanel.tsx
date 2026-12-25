"use client";

import React from "react";
import { formatBytes, formatPercent } from "@/lib/format";
import type { TelemetrySample } from "@/lib/types";
import { SparkChart } from "./SparkChart";

interface MemoryPanelProps {
  series: readonly TelemetrySample[];
  latest: TelemetrySample | null;
}

/** Live RAM and swap trend chart with crisp kernel memory allocation table. */
export function MemoryPanel({ series, latest }: MemoryPanelProps): React.JSX.Element {
  const ramSeries = series.map((s) => s.memory.used_percent);
  const swapSeries = series.map((s) => s.memory.swap_used_percent);
  const mem = latest?.memory;

  const rows: Array<{ label: string; value: string; note: string }> = mem
    ? [
        { label: "Total RAM", value: formatBytes(mem.total_bytes), note: "MemTotal" },
        { label: "Used", value: formatBytes(mem.used_bytes), note: formatPercent(mem.used_percent) },
        { label: "Available", value: formatBytes(mem.available_bytes), note: "MemAvailable" },
        { label: "Page Cache", value: formatBytes(mem.cached_bytes), note: "Cached" },
        { label: "Buffers", value: formatBytes(mem.buffers_bytes), note: "Buffers" },
        {
          label: "Swap Used",
          value: `${formatBytes(mem.swap_used_bytes)} / ${formatBytes(mem.swap_total_bytes)}`,
          note: formatPercent(mem.swap_used_percent),
        },
      ]
    : [];

  return (
    <section className="panel flex flex-col">
      <div className="panel-header flex flex-wrap items-center justify-between gap-2 px-4 py-2.5">
        <h2 className="text-xs font-semibold uppercase tracking-wider text-[#ECECF1]">
          Memory &amp; Swap Utilization
        </h2>
        <div className="flex items-center gap-4 text-[11px] font-mono-tech tabular">
          <span className="inline-flex items-center gap-1.5 text-[#A1A1AA]">
            <span className="h-2 w-2 rounded-xs bg-[#38BDF8]" />
            ram {mem ? formatPercent(mem.used_percent) : "--"}
          </span>
          <span className="inline-flex items-center gap-1.5 text-[#A1A1AA]">
            <span className="h-2 w-2 rounded-xs bg-[#F59E0B]" />
            swap {mem ? formatPercent(mem.swap_used_percent) : "--"}
          </span>
        </div>
      </div>

      <div className="p-4 flex flex-col gap-4">
        <SparkChart
          primaryValues={ramSeries}
          primaryColor="#38BDF8"
          secondaryValues={swapSeries}
          secondaryColor="#F59E0B"
          fixedMin={0}
          fixedMax={100}
          height={156}
          formatTick={(v) => `${Math.round(v)}%`}
        />

        <div className="overflow-x-auto border-t border-[#222228] pt-2">
          <table className="w-full text-left text-xs font-mono-tech tabular">
            <tbody>
              {rows.map((row) => (
                <tr key={row.label} className="border-b border-[#1A1A21] last:border-b-0">
                  <td className="py-1.5 text-[#A1A1AA]">{row.label}</td>
                  <td className="py-1.5 text-right text-[#ECECF1] font-medium">{row.value}</td>
                  <td className="py-1.5 pl-3 text-right text-[11px] text-[#71717A] w-24">
                    {row.note}
                  </td>
                </tr>
              ))}
              {rows.length === 0 && (
                <tr>
                  <td colSpan={3} className="py-3 text-center text-[#71717A]">
                    No memory snapshot received yet.
                  </td>
                </tr>
              )}
            </tbody>
          </table>
        </div>
      </div>
    </section>
  );
}
