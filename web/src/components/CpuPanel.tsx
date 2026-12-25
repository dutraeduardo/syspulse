"use client";

import React from "react";
import { formatPercent } from "@/lib/format";
import type { TelemetrySample } from "@/lib/types";
import { SparkChart } from "./SparkChart";

interface CpuPanelProps {
  series: readonly TelemetrySample[];
  latest: TelemetrySample | null;
}

/** Real-time aggregate CPU chart paired with a compact per-logical-core load matrix. */
export function CpuPanel({ series, latest }: CpuPanelProps): React.JSX.Element {
  const totalSeries = series.map((s) => s.cpu.total_percent);
  const sysSeries = series.map((s) => s.cpu.system_percent);
  const cores = latest?.cpu.cores ?? [];

  return (
    <section className="panel flex flex-col">
      <div className="panel-header flex flex-wrap items-center justify-between gap-2 px-4 py-2.5">
        <div className="flex items-center gap-3">
          <h2 className="text-xs font-semibold uppercase tracking-wider text-[#ECECF1]">
            CPU Execution &amp; Per-Core Matrix
          </h2>
          <span className="text-[11px] font-mono-tech tabular text-[#71717A]">
            {series.length} pts
          </span>
        </div>
        <div className="flex items-center gap-4 text-[11px] font-mono-tech tabular">
          <span className="inline-flex items-center gap-1.5 text-[#A1A1AA]">
            <span className="h-2 w-2 rounded-xs bg-[#10B981]" />
            total {latest ? formatPercent(latest.cpu.total_percent) : "--"}
          </span>
          <span className="inline-flex items-center gap-1.5 text-[#A1A1AA]">
            <span className="h-2 w-2 rounded-xs bg-[#F59E0B]" />
            kernel {latest ? formatPercent(latest.cpu.system_percent) : "--"}
          </span>
        </div>
      </div>

      <div className="p-4">
        <SparkChart
          primaryValues={totalSeries}
          primaryColor="#10B981"
          secondaryValues={sysSeries}
          secondaryColor="#F59E0B"
          fixedMin={0}
          fixedMax={100}
          height={156}
          formatTick={(v) => `${Math.round(v)}%`}
        />

        <div className="mt-4 border-t border-[#222228] pt-3">
          <div className="mb-2 flex items-center justify-between text-[10px] font-mono-tech uppercase tracking-wider text-[#71717A]">
            <span>Logical Cores ({cores.length})</span>
            <span>0 — 100%</span>
          </div>
          {cores.length > 0 ? (
            <div className="grid grid-cols-2 gap-x-3 gap-y-2 sm:grid-cols-4 lg:grid-cols-4 xl:grid-cols-8">
              {cores.map((core) => {
                const color =
                  core.total_percent >= 90
                    ? "#EF4444"
                    : core.total_percent >= 70
                      ? "#F59E0B"
                      : "#10B981";
                return (
                  <div
                    key={core.core}
                    className="rounded border border-[#1E1E25] bg-[#141418] px-2 py-1.5"
                  >
                    <div className="flex items-center justify-between text-[10px] font-mono-tech tabular">
                      <span className="text-[#71717A]">C{String(core.core).padStart(2, "0")}</span>
                      <span className="text-[#ECECF1]">{core.total_percent.toFixed(0)}%</span>
                    </div>
                    <div className="mt-1 h-1.5 w-full overflow-hidden rounded-xs bg-[#222228]">
                      <div
                        className="h-full transition-all duration-300"
                        style={{
                          width: `${Math.max(1, Math.min(100, core.total_percent))}%`,
                          backgroundColor: color,
                        }}
                      />
                    </div>
                  </div>
                );
              })}
            </div>
          ) : (
            <p className="text-xs text-[#71717A]">Waiting for per-core CPU counters...</p>
          )}
        </div>
      </div>
    </section>
  );
}
