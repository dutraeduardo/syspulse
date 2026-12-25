"use client";

import React from "react";
import { formatCelsius } from "@/lib/format";
import type { TelemetrySample } from "@/lib/types";

interface ThermalPanelProps {
  latest: TelemetrySample | null;
}

/** Thermal sensors panel with proximity bars relative to critical threshold (85 °C / 100 °C scale). */
export function ThermalPanel({ latest }: ThermalPanelProps): React.JSX.Element {
  const sensors = latest
    ? [...latest.thermals].sort((a, b) => b.temp_celsius - a.temp_celsius)
    : [];

  return (
    <section className="panel flex flex-col">
      <div className="panel-header flex items-center justify-between px-4 py-2.5">
        <h2 className="text-xs font-semibold uppercase tracking-wider text-[#ECECF1]">
          Thermal Sensors (/sys)
        </h2>
        <span className="text-[11px] font-mono-tech tabular text-[#71717A]">
          {sensors.length} active
        </span>
      </div>

      <div className="p-4">
        {sensors.length > 0 ? (
          <div className="flex flex-col gap-2.5 max-h-[360px] overflow-y-auto pr-1">
            {sensors.map((sensor) => {
              const color =
                sensor.temp_celsius >= 85
                  ? "#EF4444"
                  : sensor.temp_celsius >= 70
                    ? "#F59E0B"
                    : "#10B981";
              const widthPct = Math.max(2, Math.min(100, sensor.temp_celsius));
              return (
                <div key={sensor.label} className="flex flex-col gap-1">
                  <div className="flex items-center justify-between gap-2 text-xs font-mono-tech tabular">
                    <span className="truncate text-[#A1A1AA]">{sensor.label}</span>
                    <span className="shrink-0 font-medium" style={{ color }}>
                      {formatCelsius(sensor.temp_celsius)}
                    </span>
                  </div>
                  <div className="relative h-1.5 w-full overflow-hidden rounded-xs bg-[#1C1C22]">
                    <div
                      className="h-full transition-all duration-300"
                      style={{ width: `${widthPct}%`, backgroundColor: color }}
                    />
                    <div
                      className="pointer-events-none absolute top-0 bottom-0 w-px bg-[#EF4444]/60"
                      style={{ left: "85%" }}
                      title="85 °C critical threshold"
                    />
                  </div>
                </div>
              );
            })}
          </div>
        ) : (
          <div className="rounded border border-dashed border-[#2A2A33] bg-[#141418] p-4 text-xs text-[#71717A]">
            No accessible thermal sensors detected under{" "}
            <code className="font-mono-tech text-[#A1A1AA]">/sys/class/hwmon</code> or{" "}
            <code className="font-mono-tech text-[#A1A1AA]">/sys/class/thermal</code>.
            This is expected inside minimal containers or virtual machines.
          </div>
        )}
      </div>
    </section>
  );
}
