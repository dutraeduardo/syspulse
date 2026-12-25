# Architecture

`syspulse` splits real-time Linux observability into three decoupled, single-responsibility layers designed for low overhead, deterministic contracts, and zero hidden magic.

```text
+----------------------------------+
|  Linux Kernel (/proc & /sys)     |
|  stat, meminfo, loadavg,         |
|  diskstats, net/dev, hwmon,      |
|  thermal_zone, uptime, osrelease |
+----------------+-----------------+
                 | read-only
                 v
+----------------------------------+
|  syspulse-agent (Rust, pure std) |
|  - #![forbid(unsafe_code)]       |
|  - Delta collectors              |
|  - Bounded FIFO ring buffer      |
|  - Deterministic JSON (v1)       |
|  - HTTP/1.1 + backoff + timeouts |
+----------------+-----------------+
                 | POST /api/v1/ingest
                 | X-Api-Key (env only)
                 v
+----------------------------------+       +-----------------------------+
|  SysPulse.Api (.NET 9 Minimal)   |------>|  SQLite WAL Repository      |
|  - FixedTimeEquals API key auth  |       |  - journal_mode=WAL         |
|  - Rate limiter & 256 KB cap     |       |  - Parameterized SQL        |
|  - AlertEngine (Ok->Pending->    |       |  - Deterministic downsample |
|    Firing->Resolved)             |       |  - Retention background job |
|  - TelemetryBroadcaster (SSE)    |       +-----------------------------+
+----------------+-----------------+
                 | GET /api/v1/stream (SSE)
                 | GET /api/v1/metrics/*, /alerts, /rules
                 v
+----------------------------------+
|  web (Next.js + TS + Tailwind)   |
|  - Swiss industrial dark UI      |
|  - Custom SVG charts             |
|  - tabular-nums live metrics     |
|  - Alert & rule console          |
+----------------------------------+
```

## Data Flow & Timing

1. **Snapshot Acquisition**: `syspulse-agent` takes a baseline reading of monotonic kernel counters (`/proc/stat`, `/proc/diskstats`, `/proc/net/dev`). On each tick (`interval_ms`, default `1000 ms`, bounded `250..60000 ms`), it computes non-negative deltas against the previous sample and combines them with instantaneous gauges (`/proc/meminfo`, `/proc/loadavg`, `/sys/class/hwmon`, `/sys/class/thermal`).
2. **Offline Buffering**: If `POST /api/v1/ingest` fails (connection refused, timeout, or non-`2xx`), the serialized payload enters a bounded `VecDeque<String>` ring buffer (`default = 120` samples). On recovery, queued samples drain FIFO while respecting exponential backoff (`1s -> 2s -> 4s -> ... -> 30s`).
3. **Ingestion & Storage**: `SysPulse.Api` authenticates a single `X-Api-Key` header in constant time, enforces per-client-IP rate limiting, body size (`256 KB`), and strict schema/enum bounds (`schema_version == 1`, finite non-negative rates, `timestamp_utc <= now + 5m`), persists the sample inside SQLite WAL mode (`journal_mode=WAL` set once at initialization) with composite index `(host_id, timestamp_utc)`, and broadcasts the snapshot through a bounded channel to up to `128` concurrent SSE clients.
4. **Stateful Alert Evaluation**: `AlertEngine` tracks each `(host_id, rule_id)` pair independently:
   - `Ok -> Pending` when threshold condition holds.
   - `Pending -> Ok` if condition clears before `ForSeconds` elapses (absorbs brief spikes).
   - `Pending -> Firing` once sustained duration reaches `ForSeconds` and cooldown permits; emits an `alert` event and stores a firing record.
   - `Firing -> Resolved` when condition clears; emits a resolution event and starts cooldown.
5. **Streaming UI**: The Next.js console hydrates initial history from `/api/v1/metrics/history`, then attaches to `/api/v1/stream` (`text/event-stream`). Each `telemetry` event appends smoothly to the bounded client series window; `: ping` heartbeats every `15s` keep intermediaries alive.

## Failure Isolation

- **Sensor degradation**: Missing thermal zones or denied hwmon files never abort agent collection.
- **Database contention**: SQLite enables `journal_mode=WAL` once on startup, with `Cache=Private`, `busy_timeout=5000`, and `synchronous=NORMAL` per connection. `GetHistoryAsync` downsamples row IDs before reading JSON payloads to minimize RAM usage on `6h` windows.
- **Retention**: `RetentionBackgroundService` periodically deletes telemetry samples and expired resolved `alert_events` older than `SYSPULSE_RETENTION_HOURS` (default `24h`) while preserving still-active `Firing` alerts and avoiding ghost active-alert resurrection.
- **Stale host detection**: UI marks the feed `Agent Stale` if no telemetry frame arrives within `5` seconds while the SSE stream remains open.
