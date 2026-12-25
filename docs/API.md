# API Reference (`schema_version: 1`)

Base URL (local dev default): `http://127.0.0.1:5190`

Write endpoints require header:

```http
X-Api-Key: <SYSPULSE_API_KEY>
```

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
Accepts a single host telemetry snapshot from `syspulse-agent`. Max payload: `256 KB`. Enforces a single `X-Api-Key` header (duplicate headers return `401`), finite non-negative rates, bounded collection cardinality, and `timestamp_utc <= now + 5m`.

```json
{
  "schema_version": 1,
  "timestamp_utc": "2026-12-25T15:45:10.123Z",
  "host": {
    "host_id": "fedora-workstation",
    "hostname": "fedora-workstation",
    "kernel_release": "7.3.9-300.fc45.x86_64",
    "uptime_seconds": 170168.5,
    "cpu_count": 16
  },
  "cpu": {
    "total_percent": 14.2,
    "user_percent": 10.8,
    "system_percent": 2.9,
    "iowait_percent": 0.5,
    "idle_percent": 85.8,
    "cores": [
      { "core": 0, "total_percent": 18.4, "user_percent": 13.0, "system_percent": 4.9, "iowait_percent": 0.5, "idle_percent": 81.6 }
    ]
  },
  "memory": {
    "total_bytes": 32967630848,
    "available_bytes": 6343532544,
    "used_bytes": 26624098304,
    "cached_bytes": 6003625984,
    "buffers_bytes": 565248,
    "swap_total_bytes": 8589930496,
    "swap_used_bytes": 1245184,
    "used_percent": 80.76,
    "swap_used_percent": 0.01
  },
  "load": {
    "one_min": 1.42,
    "five_min": 1.07,
    "fifteen_min": 0.85,
    "running_processes": 2,
    "total_processes": 1805
  },
  "disks": [
    { "name": "nvme0n1", "read_bytes_per_sec": 102400.0, "write_bytes_per_sec": 524288.0 }
  ],
  "networks": [
    { "interface": "enp5s0", "rx_bytes_per_sec": 81920.0, "tx_bytes_per_sec": 16384.0, "rx_errors": 0, "tx_errors": 0, "rx_drops": 0, "tx_drops": 0 }
  ],
  "thermals": [
    { "label": "k10temp/Tctl", "temp_celsius": 55.75 }
  ]
}
```

Response: `202 Accepted`

```json
{ "accepted": true, "alerts_emitted": 0 }
```

## Real-Time Streaming

### `GET /api/v1/stream`
Server-Sent Events (`text/event-stream`). Optional query `?hostId=<id>`. Enforces a default cap of `128` concurrent subscribers (`429 Too Many Requests` when saturated).

- `event: telemetry` — JSON payload matching the latest ingested `TelemetrySample`.
- `event: alert` — JSON payload for newly fired or resolved `AlertEvent`.
- `: ping` — comment heartbeat emitted every 15 seconds.

## Metrics Queries

- `GET /api/v1/metrics/latest?hostId=<optional>` — returns the latest `TelemetrySample` (or `404` when empty).
- `GET /api/v1/metrics/history?window=5m|15m|1h|6h&maxPoints=180&hostId=<optional>` — returns deterministically downsampled historical samples ordered chronologically.

## Alerts & Rules

- `GET /api/v1/alerts?status=active|all&limit=50` — returns active or recent alert transitions.
- `GET /api/v1/rules` — lists all configured alert rules.
- `POST /api/v1/rules` *(auth required)* — creates a rule (`metric`, `operator`: `Gt|Lt`, `threshold`, `severity`: `Info|Warning|Critical`, `for_seconds`, `cooldown_seconds`, `enabled`, `name`).
- `PUT /api/v1/rules/{id}` *(auth required)* — updates an existing rule (resets alert state if `metric`, `operator`, `threshold`, or `enabled` changes).
- `DELETE /api/v1/rules/{id}` *(auth required)* — deletes a rule.

Supported alert metrics:
- `cpu.total_percent`
- `memory.used_percent`
- `swap.used_percent`
- `load.one_min`
- `thermal.max_celsius`
- `disk.write_mb_per_sec`
- `net.rx_mb_per_sec`
