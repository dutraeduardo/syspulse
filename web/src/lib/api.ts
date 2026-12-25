import type {
  AlertEvent,
  AlertRule,
  HistoryWindow,
  TelemetrySample,
  UpsertRulePayload,
} from "./types";

/**
 * Resolves the SysPulse API base URL from `NEXT_PUBLIC_API_BASE_URL` or defaults to loopback `:5190`.
 */
export function getApiBaseUrl(): string {
  const configured = process.env.NEXT_PUBLIC_API_BASE_URL?.trim();
  if (configured) {
    return configured.replace(/\/+$/, "");
  }
  return "http://127.0.0.1:5190";
}

/** Fetches the latest telemetry sample, returning `null` if no host has ingested yet. */
export async function fetchLatestSample(
  signal?: AbortSignal,
): Promise<TelemetrySample | null> {
  const res = await fetch(`${getApiBaseUrl()}/api/v1/metrics/latest`, {
    cache: "no-store",
    signal,
  });
  if (res.status === 404) {
    return null;
  }
  if (!res.ok) {
    throw new Error(`latest metrics failed (HTTP ${res.status})`);
  }
  return (await res.json()) as TelemetrySample;
}

/** Fetches downsampled historical samples for the chosen time window. */
export async function fetchHistory(
  window: HistoryWindow,
  maxPoints = 180,
  signal?: AbortSignal,
): Promise<TelemetrySample[]> {
  const params = new URLSearchParams({
    window,
    maxPoints: String(maxPoints),
  });
  const res = await fetch(`${getApiBaseUrl()}/api/v1/metrics/history?${params}`, {
    cache: "no-store",
    signal,
  });
  if (!res.ok) {
    throw new Error(`history failed (HTTP ${res.status})`);
  }
  return (await res.json()) as TelemetrySample[];
}

/** Fetches active or historical alert transition events. */
export async function fetchAlerts(
  status: "active" | "all",
  limit = 50,
  signal?: AbortSignal,
): Promise<AlertEvent[]> {
  const params = new URLSearchParams({ status, limit: String(limit) });
  const res = await fetch(`${getApiBaseUrl()}/api/v1/alerts?${params}`, {
    cache: "no-store",
    signal,
  });
  if (!res.ok) {
    throw new Error(`alerts failed (HTTP ${res.status})`);
  }
  return (await res.json()) as AlertEvent[];
}

/** Fetches all configured alert rules. */
export async function fetchRules(signal?: AbortSignal): Promise<AlertRule[]> {
  const res = await fetch(`${getApiBaseUrl()}/api/v1/rules`, {
    cache: "no-store",
    signal,
  });
  if (!res.ok) {
    throw new Error(`rules failed (HTTP ${res.status})`);
  }
  return (await res.json()) as AlertRule[];
}

/** Creates a new alert rule using an operator-supplied session API key. */
export async function createRule(
  payload: UpsertRulePayload,
  apiKey: string,
): Promise<AlertRule> {
  const res = await fetch(`${getApiBaseUrl()}/api/v1/rules`, {
    method: "POST",
    headers: {
      "Content-Type": "application/json",
      "X-Api-Key": apiKey,
    },
    body: JSON.stringify(payload),
  });
  if (!res.ok) {
    const body = (await res.json().catch(() => ({}))) as { error?: string };
    throw new Error(body.error ?? `create rule failed (HTTP ${res.status})`);
  }
  return (await res.json()) as AlertRule;
}

/** Updates an existing alert rule using an operator-supplied session API key. */
export async function updateRule(
  id: string,
  payload: UpsertRulePayload,
  apiKey: string,
): Promise<AlertRule> {
  const res = await fetch(
    `${getApiBaseUrl()}/api/v1/rules/${encodeURIComponent(id)}`,
    {
      method: "PUT",
      headers: {
        "Content-Type": "application/json",
        "X-Api-Key": apiKey,
      },
      body: JSON.stringify(payload),
    },
  );
  if (!res.ok) {
    const body = (await res.json().catch(() => ({}))) as { error?: string };
    throw new Error(body.error ?? `update rule failed (HTTP ${res.status})`);
  }
  return (await res.json()) as AlertRule;
}

/** Deletes an existing alert rule using an operator-supplied session API key. */
export async function deleteRule(id: string, apiKey: string): Promise<void> {
  const res = await fetch(
    `${getApiBaseUrl()}/api/v1/rules/${encodeURIComponent(id)}`,
    {
      method: "DELETE",
      headers: {
        "X-Api-Key": apiKey,
      },
    },
  );
  if (!res.ok) {
    const body = (await res.json().catch(() => ({}))) as { error?: string };
    throw new Error(body.error ?? `delete rule failed (HTTP ${res.status})`);
  }
}
