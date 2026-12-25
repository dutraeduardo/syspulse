# API Reference (`schema_version: 1`)

Base URL (local dev default): `http://127.0.0.1:5190`

Write endpoints require header:

```http
X-Api-Key: <SYSPULSE_API_KEY>
```

Authentication runs **before** JSON deserialization. Unconfigured `SYSPULSE_API_KEY` fails closed with `HTTP 503`; missing, duplicate, or invalid headers return `HTTP 401`.

## Health

### `GET /health`
Public readiness/liveness endpoint.

```json
{
  "status": "ok",
  "database": "ok",
  "active_hosts": 1,
  "last_sample_utc": "2026-12-25T15:45:10.1234567Z",
  "agent_status": "live",
  "schema_version": 1
}
```

## Ingestion

### `POST /api/v1/ingest` *(auth required)*
Accepts a single host telemetry snapshot (`schema_version = 1`) from `syspulse-agent`. Max payload: `256 KB`. Enforces finite non-negative rates, bounded collection cardinality, and `timestamp_utc <= now + 5m`.

Response: `202 Accepted`

```json
{ "accepted": true, "alerts_emitted": 0 }
```

## Real-Time Streaming

### `GET /api/v1/stream`
Server-Sent Events (`text/event-stream`). Optional query `?hostId=<id>`. Enforces an atomic cap of `128` concurrent subscribers (`429 Too Many Requests` when saturated).

- `event: telemetry` — JSON payload matching the latest ingested `TelemetrySample`.
- `event: alert` — JSON payload for emitted/acknowledged/resolved `AlertEvent`.
- `: ping` — comment heartbeat emitted every 15 seconds.

## Hosts & Metrics Queries

- `GET /api/v1/hosts` — lists known hosts (`host_id`, `hostname`, `kernel_release`, `cpu_count`, `uptime_seconds`, `last_seen_utc`, `is_live`).
- `GET /api/v1/metrics/latest?hostId=<optional>` — returns the latest `TelemetrySample` (or `404` when empty).
- `GET /api/v1/metrics/history?window=1m|5m|15m|1h|6h&maxPoints=180&hostId=<optional>` — returns deterministically downsampled historical samples ordered chronologically (`maxPoints` clamped `1..1000`).

## Alerts, Thresholds & Rules

- `GET /api/v1/alerts?status=active|acknowledged|resolved|all&limit=50` — lists alert events (`limit` clamped `1..500`).
- `POST /api/v1/alerts/{id}/ack` *(auth required)* — transitions an `Active` alert to `Acknowledged`. Optional body `{ "acknowledged_by": "operator" }`. Returns `404` if missing, `409` if already resolved.
- `POST /api/v1/alerts/{id}/resolve` *(auth required)* — transitions an `Active` or `Acknowledged` alert to `Resolved` and resets rule state in `AlertEngine`. Returns `404` if missing.
- `GET /api/v1/thresholds` — returns core alert thresholds (`cpu_percent`, `memory_percent`, `temp_celsius`, `disk_percent`).
- `PUT /api/v1/thresholds` *(auth required)* — updates core alert thresholds (`cpu_percent`, `memory_percent`, `disk_percent` in `1..100`; `temp_celsius` in `20..130`).
- `GET /api/v1/rules` — lists all configured alert rules.
- `POST /api/v1/rules` *(auth required)* — creates a rule (`name`, `metric`, `operator`: `Gt|Lt`, `threshold`, `severity`: `Info|Warning|Critical`, `for_seconds`, `cooldown_seconds`, `enabled`).
- `PUT /api/v1/rules/{id}` *(auth required)* — updates an existing rule (resets alert state if semantics change).
- `DELETE /api/v1/rules/{id}` *(auth required)* — deletes a rule (`204 No Content`).

Supported alert metrics:
- `cpu.total_percent`
- `memory.used_percent`
- `swap.used_percent`
- `load.one_min`
- `thermal.max_celsius`
- `disk.used_percent`
- `disk.write_mb_per_sec`
- `net.rx_mb_per_sec`
