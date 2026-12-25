"use client";

import React, { useState } from "react";
import { createRule, deleteRule, updateRule } from "@/lib/api";
import { formatClockTime } from "@/lib/format";
import {
  SUPPORTED_ALERT_METRICS,
  type AlertEvent,
  type AlertOperator,
  type AlertRule,
  type AlertSeverity,
} from "@/lib/types";

interface AlertsPanelProps {
  alerts: readonly AlertEvent[];
  rules: readonly AlertRule[];
  onRulesChanged: () => Promise<void>;
}

/**
 * Real-time alert feed paired with an interactive rule manager.
 * Write API keys stay strictly in transient component state (never bundled or persisted).
 */
export function AlertsPanel({
  alerts,
  rules,
  onRulesChanged,
}: AlertsPanelProps): React.JSX.Element {
  const [tab, setTab] = useState<"events" | "rules">("events");
  const [sessionKey, setSessionKey] = useState("");
  const [name, setName] = useState("");
  const [metric, setMetric] = useState<string>(SUPPORTED_ALERT_METRICS[0]);
  const [operator, setOperator] = useState<AlertOperator>("Gt");
  const [threshold, setThreshold] = useState("80");
  const [severity, setSeverity] = useState<AlertSeverity>("Warning");
  const [forSeconds, setForSeconds] = useState("15");
  const [feedback, setFeedback] = useState<{ kind: "ok" | "err"; text: string } | null>(null);
  const [busy, setBusy] = useState(false);

  const handleCreate = async (event: React.FormEvent<HTMLFormElement>): Promise<void> => {
    event.preventDefault();
    setFeedback(null);
    if (!sessionKey.trim()) {
      setFeedback({ kind: "err", text: "Provide the session SYSPULSE_API_KEY to mutate rules." });
      return;
    }
    const parsedThreshold = Number(threshold);
    const parsedFor = Number.parseInt(forSeconds, 10);
    if (
      !name.trim() ||
      name.trim().length > 120 ||
      !Number.isFinite(parsedThreshold) ||
      Number.isNaN(parsedFor) ||
      parsedFor < 0 ||
      parsedFor > 86400
    ) {
      setFeedback({
        kind: "err",
        text: "Enter a valid rule name (1..120 chars), finite threshold, and duration (0..86400s).",
      });
      return;
    }

    setBusy(true);
    try {
      await createRule(
        {
          name: name.trim(),
          metric,
          operator,
          threshold: parsedThreshold,
          severity,
          for_seconds: Math.max(0, parsedFor),
          cooldown_seconds: 60,
          enabled: true,
        },
        sessionKey.trim(),
      );
      setName("");
      setFeedback({ kind: "ok", text: "Rule created." });
      await onRulesChanged();
    } catch (err) {
      setFeedback({
        kind: "err",
        text: err instanceof Error ? err.message : "Failed to create rule.",
      });
    } finally {
      setBusy(false);
    }
  };

  const handleToggle = async (rule: AlertRule): Promise<void> => {
    setFeedback(null);
    if (!sessionKey.trim()) {
      setFeedback({ kind: "err", text: "Provide the session SYSPULSE_API_KEY first." });
      return;
    }
    setBusy(true);
    try {
      await updateRule(
        rule.id,
        {
          name: rule.name,
          metric: rule.metric,
          operator: rule.operator,
          threshold: rule.threshold,
          severity: rule.severity,
          for_seconds: rule.for_seconds,
          cooldown_seconds: rule.cooldown_seconds,
          enabled: !rule.enabled,
        },
        sessionKey.trim(),
      );
      await onRulesChanged();
    } catch (err) {
      setFeedback({
        kind: "err",
        text: err instanceof Error ? err.message : "Failed to update rule.",
      });
    } finally {
      setBusy(false);
    }
  };

  const handleDelete = async (id: string): Promise<void> => {
    setFeedback(null);
    if (!sessionKey.trim()) {
      setFeedback({ kind: "err", text: "Provide the session SYSPULSE_API_KEY first." });
      return;
    }
    setBusy(true);
    try {
      await deleteRule(id, sessionKey.trim());
      setFeedback({ kind: "ok", text: "Rule deleted." });
      await onRulesChanged();
    } catch (err) {
      setFeedback({
        kind: "err",
        text: err instanceof Error ? err.message : "Failed to delete rule.",
      });
    } finally {
      setBusy(false);
    }
  };

  return (
    <section className="panel flex flex-col">
      <div className="panel-header flex flex-wrap items-center justify-between gap-2 px-4 py-2.5">
        <div className="flex items-center gap-3">
          <h2 className="text-xs font-semibold uppercase tracking-wider text-[#ECECF1]">
            Alerts &amp; Threshold Rules
          </h2>
          <div className="flex items-center gap-1 rounded border border-[#222228] bg-[#09090B] p-0.5">
            <button
              type="button"
              onClick={() => setTab("events")}
              className={`rounded px-2 py-0.5 text-[11px] font-mono-tech tabular cursor-pointer ${
                tab === "events"
                  ? "bg-[#222228] text-[#ECECF1]"
                  : "text-[#71717A] hover:text-[#ECECF1]"
              }`}
            >
              Events ({alerts.length})
            </button>
            <button
              type="button"
              onClick={() => setTab("rules")}
              className={`rounded px-2 py-0.5 text-[11px] font-mono-tech tabular cursor-pointer ${
                tab === "rules"
                  ? "bg-[#222228] text-[#ECECF1]"
                  : "text-[#71717A] hover:text-[#ECECF1]"
              }`}
            >
              Rules ({rules.length})
            </button>
          </div>
        </div>
      </div>

      <div className="p-4">
        {tab === "events" ? (
          alerts.length > 0 ? (
            <div className="overflow-x-auto max-h-[320px] overflow-y-auto">
              <table className="w-full text-left text-xs font-mono-tech tabular">
                <thead>
                  <tr className="border-b border-[#222228] text-[10px] uppercase text-[#71717A]">
                    <th className="py-1.5 pr-3 font-medium">Time</th>
                    <th className="py-1.5 pr-3 font-medium">State</th>
                    <th className="py-1.5 pr-3 font-medium">Severity</th>
                    <th className="py-1.5 pr-3 font-medium">Metric</th>
                    <th className="py-1.5 text-right font-medium">Observed</th>
                    <th className="py-1.5 pl-4 font-medium">Message</th>
                  </tr>
                </thead>
                <tbody>
                  {alerts.map((alert) => (
                    <tr key={alert.id} className="border-b border-[#1A1A21] last:border-b-0">
                      <td className="py-2 pr-3 text-[#71717A] whitespace-nowrap">
                        {formatClockTime(alert.timestamp_utc)}
                      </td>
                      <td className="py-2 pr-3 whitespace-nowrap">
                        <span
                          className={`rounded border px-1.5 py-0.5 text-[10px] ${
                            alert.status === "Firing"
                              ? "border-[#EF4444]/40 bg-[#EF4444]/10 text-[#FCA5A5]"
                              : "border-[#10B981]/35 bg-[#10B981]/10 text-[#6EE7B7]"
                          }`}
                        >
                          {alert.status}
                        </span>
                      </td>
                      <td className="py-2 pr-3 text-[#A1A1AA] whitespace-nowrap">
                        {alert.severity}
                      </td>
                      <td className="py-2 pr-3 text-[#ECECF1] whitespace-nowrap">{alert.metric}</td>
                      <td className="py-2 text-right text-[#ECECF1] whitespace-nowrap">
                        {alert.observed_value.toFixed(2)}
                      </td>
                      <td className="py-2 pl-4 text-[#A1A1AA]">{alert.message}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          ) : (
            <div className="flex items-center justify-between rounded border border-[#1E1E25] bg-[#141418] px-4 py-3 text-xs text-[#A1A1AA]">
              <span>All monitored thresholds are nominal. Zero alert transitions recorded.</span>
              <span className="font-mono-tech text-[#10B981]">OK</span>
            </div>
          )
        ) : (
          <div className="flex flex-col gap-4">
            <div className="flex flex-wrap items-center gap-2 rounded border border-[#222228] bg-[#0D0D10] px-3 py-2">
              <label
                htmlFor="session-api-key"
                className="text-[11px] font-mono-tech uppercase text-[#71717A]"
              >
                Session Write Key
              </label>
              <input
                id="session-api-key"
                type="password"
                value={sessionKey}
                onChange={(e) => setSessionKey(e.target.value)}
                placeholder="Enter SYSPULSE_API_KEY (memory only)"
                autoComplete="off"
                className="min-w-[240px] flex-1 rounded border border-[#222228] bg-[#111114] px-2.5 py-1 text-xs font-mono-tech text-[#ECECF1] outline-none focus:border-[#10B981]"
              />
            </div>

            {feedback && (
              <div
                className={`rounded border px-3 py-1.5 text-xs font-mono-tech ${
                  feedback.kind === "ok"
                    ? "border-[#10B981]/35 bg-[#10B981]/10 text-[#6EE7B7]"
                    : "border-[#EF4444]/35 bg-[#EF4444]/10 text-[#FCA5A5]"
                }`}
              >
                {feedback.text}
              </div>
            )}

            <div className="overflow-x-auto">
              <table className="w-full text-left text-xs font-mono-tech tabular">
                <thead>
                  <tr className="border-b border-[#222228] text-[10px] uppercase text-[#71717A]">
                    <th className="py-1.5 pr-3 font-medium">Name</th>
                    <th className="py-1.5 pr-3 font-medium">Condition</th>
                    <th className="py-1.5 pr-3 font-medium">For</th>
                    <th className="py-1.5 pr-3 font-medium">Severity</th>
                    <th className="py-1.5 text-right font-medium">Actions</th>
                  </tr>
                </thead>
                <tbody>
                  {rules.map((rule) => (
                    <tr key={rule.id} className="border-b border-[#1A1A21] last:border-b-0">
                      <td className="py-2 pr-3 text-[#ECECF1]">{rule.name}</td>
                      <td className="py-2 pr-3 text-[#A1A1AA]">
                        {rule.metric} {rule.operator === "Gt" ? ">" : "<"} {rule.threshold}
                      </td>
                      <td className="py-2 pr-3 text-[#71717A]">{rule.for_seconds}s</td>
                      <td className="py-2 pr-3 text-[#A1A1AA]">{rule.severity}</td>
                      <td className="py-2 text-right whitespace-nowrap">
                        <button
                          type="button"
                          disabled={busy}
                          onClick={() => void handleToggle(rule)}
                          className={`mr-2 rounded border px-2 py-0.5 text-[10px] cursor-pointer ${
                            rule.enabled
                              ? "border-[#10B981]/35 bg-[#10B981]/10 text-[#6EE7B7]"
                              : "border-[#2E2E36] bg-[#17171C] text-[#71717A]"
                          }`}
                        >
                          {rule.enabled ? "Enabled" : "Paused"}
                        </button>
                        <button
                          type="button"
                          disabled={busy}
                          onClick={() => void handleDelete(rule.id)}
                          className="rounded border border-[#2E2E36] bg-[#17171C] px-2 py-0.5 text-[10px] text-[#FCA5A5] hover:border-[#EF4444]/50 cursor-pointer"
                        >
                          Delete
                        </button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>

            <form
              onSubmit={(e) => void handleCreate(e)}
              className="grid grid-cols-1 gap-2 border-t border-[#222228] pt-3 sm:grid-cols-2 lg:grid-cols-7"
            >
              <input
                type="text"
                value={name}
                onChange={(e) => setName(e.target.value)}
                placeholder="Rule name"
                className="rounded border border-[#222228] bg-[#09090B] px-2.5 py-1.5 text-xs text-[#ECECF1] outline-none focus:border-[#10B981] lg:col-span-2"
              />
              <select
                value={metric}
                onChange={(e) => setMetric(e.target.value)}
                className="rounded border border-[#222228] bg-[#09090B] px-2 py-1.5 text-xs font-mono-tech text-[#ECECF1] outline-none focus:border-[#10B981]"
              >
                {SUPPORTED_ALERT_METRICS.map((m) => (
                  <option key={m} value={m}>
                    {m}
                  </option>
                ))}
              </select>
              <div className="flex gap-1.5">
                <select
                  value={operator}
                  onChange={(e) => setOperator(e.target.value as AlertOperator)}
                  className="w-16 rounded border border-[#222228] bg-[#09090B] px-1.5 py-1.5 text-xs font-mono-tech text-[#ECECF1] outline-none focus:border-[#10B981]"
                >
                  <option value="Gt">&gt;</option>
                  <option value="Lt">&lt;</option>
                </select>
                <input
                  type="number"
                  step="any"
                  value={threshold}
                  onChange={(e) => setThreshold(e.target.value)}
                  className="w-full rounded border border-[#222228] bg-[#09090B] px-2 py-1.5 text-xs font-mono-tech tabular text-[#ECECF1] outline-none focus:border-[#10B981]"
                />
              </div>
              <select
                value={severity}
                onChange={(e) => setSeverity(e.target.value as AlertSeverity)}
                className="rounded border border-[#222228] bg-[#09090B] px-2 py-1.5 text-xs text-[#ECECF1] outline-none focus:border-[#10B981]"
              >
                <option value="Info">Info</option>
                <option value="Warning">Warning</option>
                <option value="Critical">Critical</option>
              </select>
              <input
                type="number"
                min={0}
                value={forSeconds}
                onChange={(e) => setForSeconds(e.target.value)}
                placeholder="For (s)"
                className="rounded border border-[#222228] bg-[#09090B] px-2 py-1.5 text-xs font-mono-tech tabular text-[#ECECF1] outline-none focus:border-[#10B981]"
              />
              <button
                type="submit"
                disabled={busy}
                className="rounded border border-[#10B981]/50 bg-[#10B981]/15 px-3 py-1.5 text-xs font-medium text-[#6EE7B7] hover:bg-[#10B981]/25 disabled:opacity-50 cursor-pointer"
              >
                Add Rule
              </button>
            </form>
          </div>
        )}
      </div>
    </section>
  );
}
