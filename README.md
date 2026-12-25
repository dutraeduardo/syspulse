# SysPulse

Real-time Linux telemetry and observability platform built with three minimal, production-hardened layers:

- **Pure-Rust kernel collector (`agent/syspulse-agent`)** — zero external crates, `#![forbid(unsafe_code)]`, `#![deny(missing_docs)]`, reading `/proc` and `/sys` directly with a bounded FIFO ring buffer.
- **.NET 9 API & Alert Engine (`backend/`)** — Minimal API, SQLite WAL persistence, stateful `Ok -> Pending -> Firing -> Resolved` alert engine, constant-time API key authentication, rate limiting, and Server-Sent Events (SSE).
- **Next.js live console (`web/`)** — industrial dark UI (`tabular-nums`), custom zero-dependency SVG charts, per-core CPU load matrix, I/O & thermal views, and interactive rule management.

## Architecture

```text
/proc & /sys (read-only)
   │
   ▼
syspulse-agent (Rust, pure std, 442 KB stripped, ~2.2 MB RSS)
   │  HTTP/1.1 POST /api/v1/ingest  (X-Api-Key from env, bounded FIFO ring buffer)
   ▼
SysPulse.Api (.NET 9 Minimal API)
   ├── FixedTimeEquals auth + rate limiter + 256 KB body cap
   ├── SQLite WAL repository (parameterized SQL + downsampling + retention job)
   ├── AlertEngine (Ok -> Pending -> Firing -> Resolved + ForSeconds + Cooldown)
   └── TelemetryBroadcaster (SSE text/event-stream + 15s heartbeat)
   │
   ▼
web (Next.js 15 + TypeScript strict + Tailwind CSS + SVG charts)
```

## Measured Host Footprint

Measured on Fedora 45 (`x86_64`, Linux `7.3.9`, 16 logical cores):

| Metric | Measured Value |
|--------|----------------|
| Rust agent release binary (stripped, LTO) | **442 KB (452,128 bytes)** |
| Rust agent runtime RSS (`VmRSS` / `VmHWM`) | **2,212 kB (~2.2 MB)** |
| Rust agent external crates | **0** (`std` only) |
| `SysPulse.Domain` NuGet packages | **0** |
| Web First Load JS (`/` route) | **112 kB (9.51 kB route)** |
| Automated tests | **11 Rust + 11 xUnit + 4 Web tests (3 suites, PASS)** |
| Compiler / doc warnings | **0** (`rustdoc`, `dotnet CS1591`, `tsc --noEmit`) |

## Quick Start (1 Command)

Prerequisites: Rust (`cargo`), .NET 9 SDK, Node.js 20+.

```bash
bash scripts/dev-up.sh
```

The runner generates an ephemeral `SYSPULSE_API_KEY` (via `openssl rand -hex 24` when unset), starts:

- API: `http://127.0.0.1:5190`
- Console: `http://127.0.0.1:3190`
- Agent: streams real host `/proc` and `/sys` samples every `1000 ms`

Press `Ctrl+C` to terminate all child processes cleanly.

### Docker Compose

```bash
export SYSPULSE_API_KEY="$(openssl rand -hex 24)"
docker compose up --build
```

All containers use multi-stage builds and run as non-root users; the agent mounts `/proc` and `/sys` read-only.

## Security Model

- `SYSPULSE_API_KEY` is never accepted as a CLI argument (prevents `ps` exposure) and never committed to git.
- Write routes validate `X-Api-Key` using `CryptographicOperations.FixedTimeEquals` **before** JSON model binding and fail closed when unconfigured (`HTTP 503`).
- All SQLite queries are parameterized; WAL mode avoids read/write stalls.
- API sets `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer` (mirrored in `web/next.config.ts`), explicit CORS allowlist, `256 KB` payload cap, per-client-IP ingest/read rate limiters, and a `128`-subscriber SSE cap.
- Agent rejects CRLF/control characters in endpoints and `SYSPULSE_API_KEY`, handles IPv6 authority cleanly, and redacts secrets from `Debug` formatting.
- Verified with `trufflehog` (`0` verified, `0` unverified secrets).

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
# Rust agent
cargo test --manifest-path agent/syspulse-agent/Cargo.toml
RUSTDOCFLAGS="-D warnings" cargo doc --manifest-path agent/syspulse-agent/Cargo.toml --no-deps
cargo build --release --manifest-path agent/syspulse-agent/Cargo.toml

# .NET 9 backend
dotnet build backend/SysPulse.sln -c Release
dotnet test backend/SysPulse.sln -c Release

# Next.js console
npm --prefix web test
npm --prefix web run build

# Repository harness
bash -n scripts/*.sh
node scripts/harness-check.mjs
```

## License

[MIT](LICENSE)
