# Changelog

All notable changes to `syspulse` are documented in this file.
The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and [Semantic Versioning](https://semver.org/).

## [0.1.0] - 2026-12-25

### Added
- **Pure-Rust Linux collector (`agent/syspulse-agent`)**: zero external dependencies, `#![forbid(unsafe_code)]`, `#![deny(missing_docs)]`, real `/proc` and `/sys` collectors (CPU aggregate + per-core, memory + swap + loadavg, disk I/O rates, network RX/TX/errors/drops, thermal hwmon/thermal_zone with graceful degradation, host metadata).
- **Resilient agent transport**: bounded FIFO ring buffer (`VecDeque`, default 120 samples), deterministic `std` JSON serializer (`schema_version: 1`), HTTP/1.1 client over `TcpStream` with timeouts, exponential backoff, and env-only `SYSPULSE_API_KEY`.
- **.NET 9 API & Alert Engine (`backend/`)**: clean 4-project solution (`SysPulse.Domain` with zero NuGet packages, `SysPulse.Infrastructure` with SQLite WAL + retention background service, `SysPulse.Api` Minimal API with SSE broadcasting and rate limiting, `SysPulse.Tests` xUnit + `WebApplicationFactory`).
- **Stateful Alert Engine**: `Ok -> Pending -> Firing -> Resolved` state machine with `ForSeconds` sustained duration and `CooldownSeconds` suppression; seeded with 4 default host rules.
- **Security controls**: constant-time `X-Api-Key` verification via `CryptographicOperations.FixedTimeEquals`, fail-closed write endpoints, parameterized SQL, `256 KB` body cap, security response headers, configurable CORS.
- **Next.js real-time observability console (`web/`)**: industrial dark UI with `tabular-nums`, live SSE feed, window selector (`5m`/`15m`/`1h`/`6h`), custom SVG charts, per-core CPU load matrix, memory breakdown, disk/network I/O panels, thermal sensors, and interactive alert/rule manager.
- **Operations & CI**: multi-stage non-root Dockerfiles, `docker-compose.yml`, single-command `scripts/dev-up.sh`, `scripts/harness-check.mjs`, SDD specs, full docs, and 4-job GitHub Actions workflow.
