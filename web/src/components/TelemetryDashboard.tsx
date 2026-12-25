"use client";

import React, { useCallback, useEffect, useRef, useState } from "react";
import { fetchAlerts, fetchHistory, fetchRules, getApiBaseUrl } from "@/lib/api";
import { parseSseChunk } from "@/lib/sse";
import type {
  AlertEvent,
  AlertRule,
  HistoryWindow,
  StreamStatus,
  TelemetrySample,
} from "@/lib/types";
import { AlertsPanel } from "./AlertsPanel";
import { CpuPanel } from "./CpuPanel";
import { IoPanel } from "./IoPanel";
import { KpiStrip } from "./KpiStrip";
import { MemoryPanel } from "./MemoryPanel";
import { ThermalPanel } from "./ThermalPanel";
import { TopBar } from "./TopBar";

const MAX_CLIENT_POINTS = 180;
const STALE_THRESHOLD_MS = 5000;
const MAX_SSE_BUFFER_CHARS = 512 * 1024;

/**
 * Primary real-time telemetry workspace coordinating initial REST hydration,
 * resilient SSE streaming, stale-agent detection, and interactive rule updates.
 */
export function TelemetryDashboard(): React.JSX.Element {
  const [windowKey, setWindowKey] = useState<HistoryWindow>("5m");
  const [series, setSeries] = useState<TelemetrySample[]>([]);
  const [alerts, setAlerts] = useState<AlertEvent[]>([]);
  const [activeAlerts, setActiveAlerts] = useState<AlertEvent[]>([]);
  const [rules, setRules] = useState<AlertRule[]>([]);
  const [streamStatus, setStreamStatus] = useState<StreamStatus>("connecting");
  const [intervalMs, setIntervalMs] = useState<number | null>(null);
  const [apiError, setApiError] = useState<string | null>(null);

  const lastArrivalRef = useRef<number>(0);

  const refreshAlertsAndRules = useCallback(async (signal?: AbortSignal): Promise<void> => {
    const [allAlerts, active, loadedRules] = await Promise.all([
      fetchAlerts("all", 50, signal),
      fetchAlerts("active", 50, signal),
      fetchRules(signal),
    ]);
    setAlerts(allAlerts);
    setActiveAlerts(active);
    setRules(loadedRules);
  }, []);

  // Hydrate history, alerts, and rules whenever the selected window changes.
  useEffect(() => {
    const controller = new AbortController();
    let mounted = true;

    const hydrate = async (): Promise<void> => {
      try {
        const history = await fetchHistory(windowKey, MAX_CLIENT_POINTS, controller.signal);
        if (!mounted) {
          return;
        }
        setSeries(history);
        setApiError(null);
        if (history.length > 0) {
          const latestTs = new Date(history[history.length - 1].timestamp_utc).getTime();
          if (Number.isFinite(latestTs)) {
            lastArrivalRef.current = Math.max(lastArrivalRef.current, latestTs);
            if (Date.now() - latestTs <= STALE_THRESHOLD_MS) {
              setStreamStatus("live");
            }
          }
        }
        await refreshAlertsAndRules(controller.signal);
      } catch (err) {
        if (!mounted || controller.signal.aborted) {
          return;
        }
        setApiError(err instanceof Error ? err.message : "Unable to reach SysPulse API");
      }
    };

    void hydrate();
    return () => {
      mounted = false;
      controller.abort();
    };
  }, [windowKey, refreshAlertsAndRules]);

  // Attach resilient SSE stream using fetch + Incremental SSE frame parser.
  useEffect(() => {
    let active = true;
    let controller: AbortController | null = null;
    let retryTimer: ReturnType<typeof setTimeout> | null = null;
    let attempt = 0;

    const connect = async (): Promise<void> => {
      if (!active) {
        return;
      }
      controller = new AbortController();
      setStreamStatus((prev) => (prev === "live" ? "live" : "connecting"));

      try {
        const res = await fetch(`${getApiBaseUrl()}/api/v1/stream`, {
          headers: { Accept: "text/event-stream" },
          cache: "no-store",
          signal: controller.signal,
        });
        if (!res.ok || !res.body) {
          throw new Error(`SSE stream failed (HTTP ${res.status})`);
        }

        attempt = 0;
        setApiError(null);
        const reader = res.body.getReader();
        const decoder = new TextDecoder();
        let buffer = "";

        try {
          while (active) {
            const { done, value } = await reader.read();
            if (done) {
              throw new Error("SSE stream closed by server");
            }
            buffer += decoder.decode(value, { stream: true });
            if (buffer.length > MAX_SSE_BUFFER_CHARS) {
              throw new Error("SSE buffer exceeded safety limit");
            }
            const parsed = parseSseChunk(buffer);
            buffer = parsed.remainder;

            for (const frame of parsed.frames) {
              if (frame.event === "telemetry") {
                let sample: TelemetrySample;
                try {
                  sample = JSON.parse(frame.data) as TelemetrySample;
                } catch {
                  continue;
                }
                if (typeof sample?.cpu?.total_percent !== "number") {
                  continue;
                }
                const now = Date.now();
                if (lastArrivalRef.current > 0) {
                  const delta = now - lastArrivalRef.current;
                  if (delta >= 200 && delta <= 60000) {
                    setIntervalMs(delta);
                  }
                }
                lastArrivalRef.current = now;
                setStreamStatus("live");
                setSeries((prev) => {
                  const next = [...prev, sample];
                  return next.length > MAX_CLIENT_POINTS
                    ? next.slice(next.length - MAX_CLIENT_POINTS)
                    : next;
                });
              } else if (frame.event === "alert") {
                let alert: AlertEvent;
                try {
                  alert = JSON.parse(frame.data) as AlertEvent;
                } catch {
                  continue;
                }
                if (typeof alert?.id !== "string") {
                  continue;
                }
                setAlerts((prev) =>
                  [alert, ...prev.filter((item) => item.id !== alert.id)].slice(0, 50),
                );
                void refreshAlertsAndRules(controller.signal).catch(() => {});
              }
            }
          }
        } finally {
          await reader.cancel().catch(() => {});
          reader.releaseLock();
        }
      } catch {
        if (!active) {
          return;
        }
        setStreamStatus("reconnecting");
        const delayMs = Math.min(1000 * 2 ** attempt, 10000);
        attempt += 1;
        retryTimer = setTimeout(() => {
          void connect();
        }, delayMs);
      }
    };

    void connect();

    return () => {
      active = false;
      controller?.abort();
      if (retryTimer) {
        clearTimeout(retryTimer);
      }
    };
  }, [refreshAlertsAndRules]);

  // Mark stream stale if no sample arrived within 5 seconds.
  useEffect(() => {
    const timer = setInterval(() => {
      if (
        lastArrivalRef.current > 0 &&
        Date.now() - lastArrivalRef.current > STALE_THRESHOLD_MS
      ) {
        setStreamStatus((prev) => (prev === "reconnecting" ? prev : "stale"));
      }
    }, 1000);
    return () => clearInterval(timer);
  }, []);

  const latest = series.length > 0 ? series[series.length - 1] : null;

  return (
    <div className="min-h-screen w-full bg-[#09090B] text-[#ECECF1]">
      <TopBar
        latest={latest}
        streamStatus={streamStatus}
        window={windowKey}
        onWindowChange={setWindowKey}
        activeAlertCount={activeAlerts.length}
        intervalMs={intervalMs}
      />

      <main className="flex w-full flex-col gap-3 px-4 py-4 lg:px-6">
        {apiError && (
          <div className="rounded border border-[#EF4444]/40 bg-[#EF4444]/10 px-4 py-2 text-xs font-mono-tech text-[#FCA5A5]">
            API unreachable ({apiError}). Retrying stream against {getApiBaseUrl()}...
          </div>
        )}

        <KpiStrip latest={latest} />

        <div className="grid grid-cols-1 gap-3 xl:grid-cols-12">
          <div className="xl:col-span-8">
            <CpuPanel series={series} latest={latest} />
          </div>
          <div className="xl:col-span-4">
            <MemoryPanel series={series} latest={latest} />
          </div>
        </div>

        <IoPanel series={series} latest={latest} />

        <div className="grid grid-cols-1 gap-3 xl:grid-cols-12">
          <div className="xl:col-span-4">
            <ThermalPanel latest={latest} />
          </div>
          <div className="xl:col-span-8">
            <AlertsPanel
              alerts={alerts}
              rules={rules}
              onRulesChanged={() => refreshAlertsAndRules()}
            />
          </div>
        </div>
      </main>
    </div>
  );
}
