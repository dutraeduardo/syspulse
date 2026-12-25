"use client";

import React from "react";
import { formatRate } from "@/lib/format";
import type { TelemetrySample } from "@/lib/types";
import { SparkChart } from "./SparkChart";

interface IoPanelProps {
  series: readonly TelemetrySample[];
  latest: TelemetrySample | null;
}

/** Dual real-time Disk I/O and Network RX/TX throughput panel with device tables. */
export function IoPanel({ series, latest }: IoPanelProps): React.JSX.Element {
  const diskReadSeries = series.map((s) =>
    s.disks.reduce((acc, d) => acc + d.read_bytes_per_sec, 0),
  );
  const diskWriteSeries = series.map((s) =>
    s.disks.reduce((acc, d) => acc + d.write_bytes_per_sec, 0),
  );
  const netRxSeries = series.map((s) =>
    s.networks.reduce((acc, n) => acc + n.rx_bytes_per_sec, 0),
  );
  const netTxSeries = series.map((s) =>
    s.networks.reduce((acc, n) => acc + n.tx_bytes_per_sec, 0),
  );

  const curDiskR = diskReadSeries.at(-1) ?? 0;
  const curDiskW = diskWriteSeries.at(-1) ?? 0;
  const curNetRx = netRxSeries.at(-1) ?? 0;
  const curNetTx = netTxSeries.at(-1) ?? 0;

  return (
    <section className="grid grid-cols-1 gap-3 lg:grid-cols-2">
      {/* Disk I/O */}
      <div className="panel flex flex-col">
        <div className="panel-header flex flex-wrap items-center justify-between gap-2 px-4 py-2.5">
          <h2 className="text-xs font-semibold uppercase tracking-wider text-[#ECECF1]">
            Disk Block I/O
          </h2>
          <div className="flex items-center gap-3 text-[11px] font-mono-tech tabular">
            <span className="inline-flex items-center gap-1.5 text-[#38BDF8]">
              <span className="h-2 w-2 rounded-xs bg-[#38BDF8]" />
              R {formatRate(curDiskR)}
            </span>
            <span className="inline-flex items-center gap-1.5 text-[#F59E0B]">
              <span className="h-2 w-2 rounded-xs bg-[#F59E0B]" />
              W {formatRate(curDiskW)}
            </span>
          </div>
        </div>
        <div className="p-4 flex flex-col gap-3">
          <SparkChart
            primaryValues={diskWriteSeries}
            primaryColor="#F59E0B"
            secondaryValues={diskReadSeries}
            secondaryColor="#38BDF8"
            fixedMin={0}
            height={132}
            formatTick={(v) => formatRate(v)}
          />
          <div className="border-t border-[#222228] pt-2">
            <table className="w-full text-left text-xs font-mono-tech tabular">
              <thead>
                <tr className="text-[10px] uppercase text-[#71717A]">
                  <th className="py-1 font-medium">Device</th>
                  <th className="py-1 text-right font-medium">Read</th>
                  <th className="py-1 text-right font-medium">Write</th>
                </tr>
              </thead>
              <tbody>
                {latest && latest.disks.length > 0 ? (
                  latest.disks.map((d) => (
                    <tr key={d.name} className="border-t border-[#1A1A21]">
                      <td className="py-1.5 text-[#ECECF1]">{d.name}</td>
                      <td className="py-1.5 text-right text-[#38BDF8]">
                        {formatRate(d.read_bytes_per_sec)}
                      </td>
                      <td className="py-1.5 text-right text-[#F59E0B]">
                        {formatRate(d.write_bytes_per_sec)}
                      </td>
                    </tr>
                  ))
                ) : (
                  <tr>
                    <td colSpan={3} className="py-2 text-center text-[#71717A]">
                      No physical block devices reported.
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </div>
      </div>

      {/* Network I/O */}
      <div className="panel flex flex-col">
        <div className="panel-header flex flex-wrap items-center justify-between gap-2 px-4 py-2.5">
          <h2 className="text-xs font-semibold uppercase tracking-wider text-[#ECECF1]">
            Network Interfaces
          </h2>
          <div className="flex items-center gap-3 text-[11px] font-mono-tech tabular">
            <span className="inline-flex items-center gap-1.5 text-[#10B981]">
              <span className="h-2 w-2 rounded-xs bg-[#10B981]" />
              RX {formatRate(curNetRx)}
            </span>
            <span className="inline-flex items-center gap-1.5 text-[#ECECF1]">
              <span className="h-2 w-2 rounded-xs bg-[#A1A1AA]" />
              TX {formatRate(curNetTx)}
            </span>
          </div>
        </div>
        <div className="p-4 flex flex-col gap-3">
          <SparkChart
            primaryValues={netRxSeries}
            primaryColor="#10B981"
            secondaryValues={netTxSeries}
            secondaryColor="#A1A1AA"
            fixedMin={0}
            height={132}
            formatTick={(v) => formatRate(v)}
          />
          <div className="border-t border-[#222228] pt-2">
            <table className="w-full text-left text-xs font-mono-tech tabular">
              <thead>
                <tr className="text-[10px] uppercase text-[#71717A]">
                  <th className="py-1 font-medium">Iface</th>
                  <th className="py-1 text-right font-medium">RX</th>
                  <th className="py-1 text-right font-medium">TX</th>
                  <th className="py-1 text-right font-medium">Err/Drop</th>
                </tr>
              </thead>
              <tbody>
                {latest && latest.networks.length > 0 ? (
                  latest.networks.map((n) => (
                    <tr key={n.interface} className="border-t border-[#1A1A21]">
                      <td className="py-1.5 text-[#ECECF1]">{n.interface}</td>
                      <td className="py-1.5 text-right text-[#10B981]">
                        {formatRate(n.rx_bytes_per_sec)}
                      </td>
                      <td className="py-1.5 text-right text-[#ECECF1]">
                        {formatRate(n.tx_bytes_per_sec)}
                      </td>
                      <td className="py-1.5 text-right text-[#71717A]">
                        {n.rx_errors + n.tx_errors}/{n.rx_drops + n.tx_drops}
                      </td>
                    </tr>
                  ))
                ) : (
                  <tr>
                    <td colSpan={4} className="py-2 text-center text-[#71717A]">
                      No non-loopback interfaces active in current namespace.
                    </td>
                  </tr>
                )}
              </tbody>
            </table>
          </div>
        </div>
      </div>
    </section>
  );
}
