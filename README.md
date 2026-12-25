# SysPulse

Real-time Linux telemetry and observability platform built with three minimal, production-hardened layers:

- **Pure-Rust kernel collector (`agent/syspulse-agent`)** — zero external crates, `#![forbid(unsafe_code)]`, `#![deny(missing_docs)]`, reading `/proc` and `/sys` directly with a bounded FIFO ring buffer.
- **.NET 9 API & Alert Engine (`backend/`)** — Clean Architecture (`Domain` / `Application` / `Infrastructure` / `Api`), CQRS with MediatR + FluentValidation pipeline behaviors, SQLite WAL persistence, stateful `Ok -> Pending -> Active -> Acknowledged -> Resolved` alert engine, constant-time API key authentication, rate limiting, and Server-Sent Events (SSE).
- **Native pure-Rust desktop console (`desktop/` -> `syspulse-desktop`)** — `eframe`/`egui` + `egui_plot` with **zero WebView / zero Node.js**, `#![forbid(unsafe_code)]`, `#![deny(missing_docs)]`, real-time SSE charts, Alert Center with Ack/Resolve, configurable thresholds, and JSON/CSV export.

## Architecture

```text
/proc & /sys (read-only)
   │
   ▼
syspulse-agent (Rust, pure std, stripped LTO release binary)
   │  HTTP/1.1 POST /api/v1/ingest  (X-Api-Key from env, bounded FIFO ring buffer)
   ▼
SysPulse.Api (.NET 9 Clean Architecture + CQRS + MediatR)
   ├── SysPulse.Domain          (zero NuGet packages, pure models & interfaces)
   ├── SysPulse.Application     (MediatR handlers + FluentValidation + AuditLogging behaviors)
   ├── SysPulse.Infrastructure  (SQLite WAL + AlertEngine + TelemetryBroadcaster + Retention)
   └── SysPulse.Api             (FixedTimeEquals auth + fail-closed 503 + rate limiter + 256 KB cap)
   │
   ▼  GET /api/v1/stream (SSE) + REST (/hosts, /metrics/*, /alerts, /thresholds, /rules)
syspulse-desktop (Rust, eframe/egui + egui_plot, zero WebView)
```

## Quick Start (1 Command)

Prerequisites: Rust (`cargo`), .NET 9 SDK.

```bash
bash scripts/dev-up.sh
```

The runner generates an ephemeral `SYSPULSE_API_KEY` (via `openssl rand -hex 24` when unset), starts:

- API: `http://127.0.0.1:5190`
- Agent: streams real host `/proc` and `/sys` samples every `1000 ms`
- Desktop: launches `syspulse-desktop` connected to the API (SSE live feed)

Press `Ctrl+C` (or close the desktop window) to terminate cleanly.

### Manual Run Commands

```bash
# 1. Start .NET 9 API
export SYSPULSE_API_KEY="$(openssl rand -hex 24)"
ASPNETCORE_URLS="http://127.0.0.1:5190" \
SYSPULSE_DB_PATH="$PWD/.local-data/syspulse.db" \
dotnet run --project backend/src/SysPulse.Api/SysPulse.Api.csproj -c Release --no-launch-profile

# 2. Start Rust kernel collector agent
./agent/syspulse-agent/target/release/syspulse-agent \
  --endpoint http://127.0.0.1:5190/api/v1/ingest --interval-ms 1000

# 3. Start native Rust desktop console
SYSPULSE_API_KEY="$SYSPULSE_API_KEY" \
./desktop/target/release/syspulse-desktop --api-url http://127.0.0.1:5190
```

### Docker Compose (API + Agent)

```bash
export SYSPULSE_API_KEY="$(openssl rand -hex 24)"
docker compose up --build
```

All containers use multi-stage builds and run as non-root users; the agent mounts `/proc` and `/sys` read-only. Run `syspulse-desktop` natively on your workstation against `http://127.0.0.1:5190`.

## Security Model

- `SYSPULSE_API_KEY` is never accepted as a CLI argument in either `syspulse-agent` or `syspulse-desktop` (prevents `ps` exposure) and never committed to git.
- Write routes validate `X-Api-Key` using `CryptographicOperations.FixedTimeEquals` **before** JSON model binding and fail closed when unconfigured (`HTTP 503`).
- All SQLite queries are parameterized; WAL mode (`Cache=Private`, `busy_timeout=5000`, `synchronous=NORMAL`) avoids read/write stalls.
- API sets `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, `256 KB` payload cap, per-client-IP ingest/read rate limiters, and an atomic `128`-subscriber SSE cap (`Interlocked.CompareExchange`, `HTTP 429` on saturation).
- Anti-ghost retention prunes expired resolved `alert_events` while keeping the latest `Active`/`Acknowledged` event per `(rule_id, host_id)`.
- Agent and desktop enforce `#![forbid(unsafe_code)]` and reject CRLF/control characters in endpoints.
- Desktop CSV export escapes RFC-4180 fields and neutralizes formula injection prefixes (`=`, `+`, `-`, `@`).
- Verified with `trufflehog` (`0` verified secrets).

See [docs/SECURITY.md](docs/SECURITY.md) for the full threat model.

## Documentation

- [Architecture](docs/ARCHITECTURE.md)
- [API Reference (`schema_version: 1`)](docs/API.md)
- [Security Model](docs/SECURITY.md)
- [Guia Completo em Português (PT-BR)](docs/GUIDE_PT_BR.md)
- [SDD Specifications](specs/)
- [Changelog](CHANGELOG.md)

## Verification

```bash
# .NET 9 backend
dotnet build backend/SysPulse.sln -c Release
dotnet test backend/SysPulse.sln -c Release

# Rust agent
cd agent/syspulse-agent && cargo test && cargo build --release

# Rust desktop app
cd desktop && cargo test && cargo build --release

# Docker Compose & harness
docker compose config --quiet
bash -n scripts/*.sh
node scripts/harness-check.mjs
trufflehog git file://. --only-verified --fail
```

## License

[MIT](LICENSE)
