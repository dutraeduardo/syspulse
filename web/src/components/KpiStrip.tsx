"use client";

import React from "react";
import { formatBytes, formatCelsius, formatPercent, formatRate } from "@/lib/format";
import type { TelemetrySample } from "@/lib/types";

interface KpiStripProps {
  latest: TelemetrySample | null;
}

/** Four high-density primary KPI cards: CPU+Load, Memory+Swap, Peak Thermal, and Combined I/O. */
export function KpiStrip({ latest }: KpiStripProps): React.JSX.Element {
  const cpuPct = latest?.cpu.total_percent ?? 0;
  const memPct = latest?.memory.used_percent ?? 0;
  const peakThermal =
    latest && latest.thermals.length > 0
      ? latest.thermals.reduce((best, item) =>
          item.temp_celsius > best.temp_celsius ? item : best,
        )
      : null;

  const diskRead = latest?.disks.reduce((s, d) => s + d.read_bytes_per_sec, 0) ?? 0;
  const diskWrite = latest?.disks.reduce((s, d) => s + d.write_bytes_per_sec, 0) ?? 0;
  const netRx = latest?.networks.reduce((s, n) => s + n.rx_bytes_per_sec, 0) ?? 0;
  const netTx = latest?.networks.reduce((s, n) => s + n.tx_bytes_per_sec, 0) ?? 0;

  const totalMem = latest?.memory.total_bytes ?? 1;
  const usedShare = Math.max(0, Math.min(100, ((latest?.memory.used_bytes ?? 0) / totalMem) * 100));
  const cachedShare = Math.max(
    0,
    Math.min(100 - usedShare, ((latest?.memory.cached_bytes ?? 0) / totalMem) * 100),
  );

  const cpuTone = toneColor(cpuPct, 75, 90);
  const memTone = toneColor(memPct, 78, 90);
  const tempTone = peakThermal ? toneColor(peakThermal.temp_celsius, 70, 85) : "#71717A";

  return (
    <section className="grid grid-cols-1 gap-3 sm:grid-cols-2 xl:grid-cols-4">
      {/* CPU + Load */}
      <div className="panel flex flex-col justify-between p-4">
        <div className="flex items-center justify-between">
          <span className="text-[11px] font-medium uppercase tracking-wider text-[#A1A1AA]">
            CPU Aggregate
          </span>
          <span className="text-[11px] font-mono-tech tabular text-[#71717A]">
            {latest ? `${latest.load.running_processes}/${latest.load.total_processes} tasks` : "--"}
          </span>
        </div>
        <div className="mt-2 flex items-baseline justify-between gap-2">
          <span
            className="text-3xl font-semibold tracking-tight font-mono-tech tabular"
            style={{ color: latest ? cpuTone : "#71717A" }}
          >
            {latest ? formatPercent(cpuPct) : "--"}
          </span>
          <span className="text-xs font-mono-tech tabular text-[#A1A1AA]">
            {latest
              ? `${latest.load.one_min.toFixed(2)} / ${latest.load.five_min.toFixed(2)} / ${latest.load.fifteen_min.toFixed(2)}`
              : "load --"}
          </span>
        </div>
        <div className="mt-3 h-1.5 w-full overflow-hidden rounded-sm bg-[#1C1C22]">
          <div
            className="h-full transition-all duration-300"
            style={{ width: `${Math.min(100, cpuPct)}%`, backgroundColor: cpuTone }}
          />
        </div>
        <div className="mt-2 flex items-center justify-between text-[11px] font-mono-tech tabular text-[#71717A]">
          <span>usr {latest ? formatPercent(latest.cpu.user_percent) : "--"}</span>
          <span>sys {latest ? formatPercent(latest.cpu.system_percent) : "--"}</span>
          <span>iow {latest ? formatPercent(latest.cpu.iowait_percent) : "--"}</span>
        </div>
      </div>

      {/* Memory + Swap */}
      <div className="panel flex flex-col justify-between p-4">
        <div className="flex items-center justify-between">
          <span className="text-[11px] font-medium uppercase tracking-wider text-[#A1A1AA]">
            Memory &amp; Swap
          </span>
          <span className="text-[11px] font-mono-tech tabular text-[#71717A]">
            {latest ? `${formatBytes(latest.memory.used_bytes)} / ${formatBytes(latest.memory.total_bytes)}` : "--"}
          </span>
        </div>
        <div className="mt-2 flex items-baseline justify-between gap-2">
          <span
            className="text-3xl font-semibold tracking-tight font-mono-tech tabular"
            style={{ color: latest ? memTone : "#71717A" }}
          >
            {latest ? formatPercent(memPct) : "--"}
          </span>
          <span className="text-xs font-mono-tech tabular text-[#A1A1AA]">
            swap {latest ? formatPercent(latest.memory.swap_used_percent) : "--"}
          </span>
        </div>
        <div className="mt-3 flex h-1.5 w-full overflow-hidden rounded-sm bg-[#1C1C22]">
          <div
            className="h-full transition-all duration-300"
            style={{ width: `${usedShare}%`, backgroundColor: memTone }}
          />
          <div
            className="h-full bg-[#38BDF8]/55 transition-all duration-300"
            style={{ width: `${cachedShare}%` }}
          />
        </div>
        <div className="mt-2 flex items-center justify-between text-[11px] font-mono-tech tabular text-[#71717A]">
          <span>cache {latest ? formatBytes(latest.memory.cached_bytes) : "--"}</span>
          <span>avail {latest ? formatBytes(latest.memory.available_bytes) : "--"}</span>
        </div>
      </div>

      {/* Thermal Peak */}
      <div className="panel flex flex-col justify-between p-4">
        <div className="flex items-center justify-between">
          <span className="text-[11px] font-medium uppercase tracking-wider text-[#A1A1AA]">
            Peak Thermal
          </span>
          <span className="text-[11px] font-mono-tech tabular text-[#71717A]">
            {latest ? `${latest.thermals.length} sensors` : "--"}
          </span>
        </div>
        <div className="mt-2 flex items-baseline justify-between gap-2">
          <span
            className="text-3xl font-semibold tracking-tight font-mono-tech tabular"
            style={{ color: peakThermal ? tempTone : "#71717A" }}
          >
            {peakThermal ? formatCelsius(peakThermal.temp_celsius) : "N/A"}
          </span>
          <span className="max-w-[140px] truncate text-xs font-mono-tech text-[#A1A1AA]">
            {peakThermal ? peakThermal.label : "no sensor"}
          </span>
        </div>
        <div className="mt-3 h-1.5 w-full overflow-hidden rounded-sm bg-[#1C1C22]">
          <div
            className="h-full transition-all duration-300"
            style={{
              width: peakThermal ? `${Math.min(100, (peakThermal.temp_celsius / 100) * 100)}%` : "0%",
              backgroundColor: tempTone,
            }}
          />
        </div>
        <div className="mt-2 flex items-center justify-between text-[11px] font-mono-tech tabular text-[#71717A]">
          <span>warn 70.0 °C</span>
          <span>crit 85.0 °C</span>
        </div>
      </div>

      {/* I/O Throughput */}
      <div className="panel flex flex-col justify-between p-4">
        <div className="flex items-center justify-between">
          <span className="text-[11px] font-medium uppercase tracking-wider text-[#A1A1AA]">
            I/O Throughput
          </span>
          <span className="text-[11px] font-mono-tech tabular text-[#71717A]">
            {latest ? `${latest.disks.length} disk · ${latest.networks.length} nic` : "--"}
          </span>
        </div>
        <div className="mt-2 grid grid-cols-2 gap-x-3 gap-y-1.5 font-mono-tech tabular">
          <div>
            <div className="text-[10px] uppercase text-[#71717A]">Disk R</div>
            <div className="text-sm font-semibold text-[#38BDF8]">{formatRate(diskRead)}</div>
          </div>
          <div>
            <div className="text-[10px] uppercase text-[#71717A]">Disk W</div>
            <div className="text-sm font-semibold text-[#F59E0B]">{formatRate(diskWrite)}</div>
          </div>
          <div>
            <div className="text-[10px] uppercase text-[#71717A]">Net RX</div>
            <div className="text-sm font-semibold text-[#10B981]">{formatRate(netRx)}</div>
          </div>
          <div>
            <div className="text-[10px] uppercase text-[#71717A]">Net TX</div>
            <div className="text-sm font-semibold text-[#ECECF1]">{formatRate(netTx)}</div>
          </div>
        </div>
      </div>
    </section>
  );
}

function toneColor(value: number, warnAt: number, critAt: number): string {
  if (value >= critAt) {
    return "#EF4444";
  }
  if (value >= warnAt) {
    return "#F59E0B";
  }
  return "#10B981";
}
