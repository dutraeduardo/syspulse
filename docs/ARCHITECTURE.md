# Architecture

`syspulse` splits real-time Linux observability into three decoupled, single-responsibility layers with zero JavaScript/WebView runtime overhead.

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
|  SysPulse.Api (.NET 9 Minimal)   |------>|  SysPulse.Application       |
|  - FixedTimeEquals API key auth  |       |  - MediatR CQRS handlers    |
|  - Fail-closed HTTP 503 writes   |       |  - FluentValidation pipe    |
|  - Rate limiter & 256 KB cap     |       |  - AuditLoggingBehavior     |
|  - Security response headers     |       +--------------+--------------+
+----------------------------------+                      |
                                                          v
                                           +-----------------------------+
                                           |  SysPulse.Infrastructure    |
                                           |  - SQLite WAL repository    |
                                           |  - AlertEngine (stateful)   |
                                           |  - TelemetryBroadcaster     |
                                           |    (atomic SSE cap: 128)    |
                                           |  - RetentionBackgroundSvc   |
                                           +--------------+--------------+
                                                          |
                 GET /api/v1/stream (SSE)                 |
                 REST (/hosts, /metrics/*, /alerts,       |
                       /thresholds, /rules)               |
                 +----------------------------------------+
                 v
+----------------------------------+
|  syspulse-desktop (Rust native)  |
|  - eframe/egui + egui_plot       |
|  - Zero WebView / zero Node.js   |
|  - #![forbid(unsafe_code)]       |
|  - Live SSE plots & per-core bar |
|  - Alert Center (Ack / Resolve)  |
|  - Configurable thresholds       |
|  - JSON / RFC-4180 CSV export    |
+----------------------------------+
```

## Backend Clean Architecture Layers

- **`SysPulse.Domain`**: pure models (`TelemetrySample`, `HostSummary`, `AlertRule`, `AlertEvent`, `AlertThresholds`), enums, metric catalog, and `ITelemetryRepository`. **Zero NuGet packages.**
- **`SysPulse.Application`**: MediatR commands and queries, `CommandResult<T>`, `IAlertEngine`, `ITelemetryBroadcaster`, `ValidationBehavior` (FluentValidation), and `AuditLoggingBehavior`.
- **`SysPulse.Infrastructure`**: `SqliteTelemetryRepository` (WAL mode, `Cache=Private`, `busy_timeout=5000`, `synchronous=NORMAL`, parameterized SQL, ID-only downsampling, anti-ghost retention), `AlertEngine`, `TelemetryBroadcaster`, and `RetentionBackgroundService`.
- **`SysPulse.Api`**: thin Minimal API endpoints forwarding to MediatR `ISender`, pre-binding `ApiKeyEndpointFilter` (`FixedTimeEquals`, fail-closed `503`), per-IP rate limiting, security headers, `256 KB` body limit, and `GET /api/v1/stream` SSE endpoint.

## Data Flow & Timing

1. **Snapshot Acquisition**: `syspulse-agent` reads monotonic kernel counters (`/proc/stat`, `/proc/diskstats`, `/proc/net/dev`) and instantaneous gauges (`/proc/meminfo`, `/proc/loadavg`, `/sys/class/hwmon`, `/sys/class/thermal`) on each tick (`interval_ms`, default `1000 ms`, bounded `250..60000 ms`).
2. **Offline Buffering**: Failed ingest requests enter a bounded `VecDeque<String>` FIFO ring buffer (`default = 120` samples) and drain with exponential backoff (`1s -> 30s`).
3. **CQRS Ingestion**: `POST /api/v1/ingest` validates `X-Api-Key` before JSON deserialization, dispatches `IngestTelemetryCommand` through `ValidationBehavior` and `AuditLoggingBehavior`, persists to SQLite WAL, fans out SSE `telemetry` events, evaluates alert rules, persists transitions, and fans out SSE `alert` events.
4. **Stateful Alert Evaluation**: `AlertEngine` tracks each `(host_id, rule_id)` pair:
   - `Ok -> Pending` when condition holds.
   - `Pending -> Ok` if condition clears before `ForSeconds`.
   - `Pending -> Active` once sustained duration reaches `ForSeconds` and cooldown allows.
   - `Active -> Acknowledged` via `POST /api/v1/alerts/{id}/ack`.
   - `Active|Acknowledged -> Resolved` automatically when condition clears or manually via `POST /api/v1/alerts/{id}/resolve`.
5. **Native Desktop Console**: `syspulse-desktop` hydrates initial state via REST (`GET /health`, `/api/v1/hosts`, `/api/v1/metrics/history`, `/api/v1/alerts`, `/api/v1/thresholds`), then maintains a background reconnecting SSE thread pushing live `telemetry` and `alert` frames over an `mpsc` channel to the `egui` UI loop.

## Failure Isolation

- **Sensor degradation**: Missing thermal zones or denied hwmon files never abort agent collection.
- **Database contention**: SQLite enables `journal_mode=WAL` once on startup with `Cache=Private`, `busy_timeout=5000`, and `synchronous=NORMAL` per connection.
- **Anti-ghost retention**: `RetentionBackgroundService` dispatches `PruneOldTelemetryCommand` every 15 minutes to purge expired samples and resolved `alert_events` while keeping the latest `Active`/`Acknowledged` event per `(rule_id, host_id)`.
- **SSE saturation**: `TelemetryBroadcaster.TrySubscribe` enforces the `128`-subscriber cap atomically via `Interlocked.CompareExchange`, returning `HTTP 429` at capacity.
