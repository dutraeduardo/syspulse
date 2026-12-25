# Changelog

All notable changes to `syspulse` are documented in this file.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and [Semantic Versioning](https://semver.org/).

## [1.0.0] - 2026-12-25

### Added
- **Clean Architecture + CQRS + MediatR (`backend/`)**: introduced `SysPulse.Application` with MediatR commands/queries, `ValidationBehavior` (FluentValidation), and `AuditLoggingBehavior`, keeping `SysPulse.Domain` dependency-free (`0` NuGet packages) and moving `AlertEngine` and `TelemetryBroadcaster` into `SysPulse.Infrastructure`.
- **Alert lifecycle & threshold management (`backend/`)**: added `GET /api/v1/hosts`, `POST /api/v1/alerts/{id}/ack`, `POST /api/v1/alerts/{id}/resolve`, `GET /api/v1/thresholds`, `PUT /api/v1/thresholds`, `1m` history window, and `disk.used_percent` metric/default rule (`default-disk-high`).
- **Native pure-Rust desktop console (`desktop/` -> `syspulse-desktop`)**: built with `eframe`/`egui` + `egui_plot` (zero WebView, zero Node.js), `#![forbid(unsafe_code)]`, `#![deny(missing_docs)]`, real-time SSE streaming charts (CPU, Memory/Swap, Disk I/O, Network I/O, Thermal, Load, Per-Core CPU), Alert Center with Ack/Resolve, configurable thresholds UI, host selector, and RFC-4180 CSV / pretty JSON export with formula-injection neutralization.
- **Tests**: added `CqrsHandlersTests.cs` (total 13 xUnit tests), agent unit tests (11), and desktop unit tests (config URL validation, SSE parser, ring buffer, alert upsert/count, JSON/CSV export).

### Changed
- **API & docs**: updated `README.md`, `docs/ARCHITECTURE.md`, `docs/API.md`, `docs/SECURITY.md`, `docker-compose.yml`, `scripts/dev-up.sh`, `scripts/harness-check.mjs`, and `.github/workflows/ci.yml` to target the native Rust desktop app and .NET 9 Clean Architecture stack.

### Removed
- **Next.js / Node.js web console (`web/`)**: removed completely in favor of `desktop/` (`syspulse-desktop`).

### Security & Invariants Preserved
- Constant-time `X-Api-Key` verification (`CryptographicOperations.FixedTimeEquals`) executed **before** JSON model binding.
- Fail-closed `HTTP 503` on protected write endpoints when `SYSPULSE_API_KEY` is unset/empty.
- SQLite WAL mode with `Cache=Private`, `busy_timeout=5000`, `synchronous=NORMAL`, and strictly parameterized SQL.
- Atomic SSE subscriber limit (`128`, `Interlocked.CompareExchange`, `HTTP 429` on saturation) and anti-ghost retention pruning for resolved `alert_events`.

## [0.1.2] - 2026-12-25

### Fixed & Hardened
- **Alert retention (`backend/`)**: added `ITelemetryRepository.PurgeResolvedAlertsOlderThanAsync` using a CTE over latest `(rule_id, host_id)` rows so `RetentionBackgroundService` prunes expired resolved alert history without dropping still-active `Firing` alerts or resurrecting stale firings as ghost active alerts.
- **SQLite WAL & SSE edge cases (`backend/`)**: switched connection pool cache mode from `SqliteCacheMode.Shared` to `SqliteCacheMode.Private` (avoiding intra-process `SQLITE_LOCKED` contention under WAL), implemented `IDisposable` on `SqliteTelemetryRepository`, made `TelemetryBroadcaster` enforce `_maxSubscribers` atomically via `Interlocked.CompareExchange`, caught abrupt `IOException` disconnects on `GET /api/v1/stream`, and tightened `ValidateSample` null checks for host strings and CPU core entries.
- **Web SSE & TSDoc (`web/`)**: cancelled and released SSE stream readers in a `finally` block on reconnect/unmount in `TelemetryDashboard`, completed TSDoc comments across exported interfaces/types in `types.ts`, `sse.ts`, and `chart.ts`, and bumped version badge to `v0.1.2`.
- **Tests**: expanded backend suite to `11/11` xUnit tests covering anti-ghost `alert_events` retention pruning and concurrent `TelemetryBroadcaster` subscriber cap enforcement.

## [0.1.1] - 2026-12-25

### Security & Hardening
- **Rust collector (`agent/syspulse-agent`)**: rejected CRLF/control/whitespace characters in `HttpTarget::parse` and `SYSPULSE_API_KEY` (prevents HTTP header injection), reused `HttpTarget::parse` during CLI validation, redacted `api_key` in `AgentConfig` `Debug` output, fixed IPv6 bracketed `Host` / socket authority formatting, looped response status reads until `\n`, normalized `-0.0` in JSON output, used `CARGO_PKG_VERSION` for `User-Agent`, filtered `mmcblk*boot*`/`rpmb`, used `saturating_add` in CPU delta totals, and rejected non-finite/negative `/proc/loadavg` and `/proc/uptime` values.
- **.NET 9 backend (`backend/`)**: rejected duplicate `X-Api-Key` headers (`401`), enforced `Enum.IsDefined` for `AlertOperator`/`AlertSeverity` (`400`), hardened `ValidateSample` against null sub-objects, future timestamps (`> +5m`), unbounded collection cardinality, and non-finite/negative rates; switched rate limiters to per-client-IP partitions; enforced a bounded SSE subscriber cap (`128` default, `429` on saturation); invalidated stale `AlertEngine` state when `PUT /api/v1/rules/{id}` mutates condition semantics.
- **SQLite repository**: executed `PRAGMA journal_mode=WAL;` once during `InitializeAsync` instead of per connection, enforced `CultureInfo.InvariantCulture` UTC timestamp parsing, and optimized `GetHistoryAsync` to downsample row IDs before fetching/deserializing JSON payloads.
- **Next.js console (`web/`)**: added `X-Content-Type-Options`, `X-Frame-Options`, and `Referrer-Policy` headers in `next.config.ts`, bounded SSE chunk buffering (`512 KB`), guarded per-frame `JSON.parse`, deduplicated live alert events, prevented stale `lastArrivalRef` overwrites on history hydration, aligned client rule validation bounds, and updated version badge to `v0.1.1`.

### Tests
- Expanded Rust unit tests (header injection, IPv6 authority, secret Debug redaction, `mmcblk0boot0`, non-finite loadavg), .NET integration/unit tests (duplicate key, invalid enum, future timestamp, SSE subscriber cap), and Web tests (CRLF/multi-line SSE, invalid clock timestamp).

## [0.1.0] - 2026-12-25

### Added
- **Pure-Rust Linux collector (`agent/syspulse-agent`)**: zero external dependencies, `#![forbid(unsafe_code)]`, `#![deny(missing_docs)]`, real `/proc` and `/sys` collectors (CPU aggregate + per-core, memory + swap + loadavg, disk I/O rates, network RX/TX/errors/drops, thermal hwmon/thermal_zone with graceful degradation, host metadata).
- **Resilient agent transport**: bounded FIFO ring buffer (`VecDeque`, default 120 samples), deterministic `std` JSON serializer (`schema_version: 1`), HTTP/1.1 client over `TcpStream` with timeouts, exponential backoff, and env-only `SYSPULSE_API_KEY`.
- **.NET 9 API & Alert Engine (`backend/`)**: clean 4-project solution (`SysPulse.Domain` with zero NuGet packages, `SysPulse.Infrastructure` with SQLite WAL + retention background service, `SysPulse.Api` Minimal API with SSE broadcasting and rate limiting, `SysPulse.Tests` xUnit + `WebApplicationFactory`).
- **Stateful Alert Engine**: `Ok -> Pending -> Firing -> Resolved` state machine with `ForSeconds` sustained duration and `CooldownSeconds` suppression; seeded with 4 default host rules.
- **Security controls**: constant-time `X-Api-Key` verification via `CryptographicOperations.FixedTimeEquals`, fail-closed write endpoints, parameterized SQL, `256 KB` body cap, security response headers, configurable CORS.
- **Next.js real-time observability console (`web/`)**: industrial dark UI with `tabular-nums`, live SSE feed, window selector (`5m`/`15m`/`1h`/`6h`), custom SVG charts, per-core CPU load matrix, memory breakdown, disk/network I/O panels, thermal sensors, and interactive alert/rule manager.
- **Operations & CI**: multi-stage non-root Dockerfiles, `docker-compose.yml`, single-command `scripts/dev-up.sh`, `scripts/harness-check.mjs`, SDD specs, full docs, and 4-job GitHub Actions workflow.
