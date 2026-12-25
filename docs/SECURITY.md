# Security Model

## Threat Surface & Controls

| Area | Control |
|------|---------|
| **Memory safety (Rust)** | Both `agent/syspulse-agent` and `desktop/` (`syspulse-desktop`) enforce `#![forbid(unsafe_code)]` and `#![deny(missing_docs)]`. The agent uses zero external crates (`std` only); the desktop app renders natively via `eframe`/`egui` with zero WebView / zero JS engine. |
| **Credential exposure** | `SYSPULSE_API_KEY` is read exclusively from environment variables (or password-masked runtime UI input in `syspulse-desktop`). CLI flags strictly reject `--api-key` in both Rust binaries (preventing `ps` leakage). No hardcoded keys exist in source control. |
| **Timing side channels** | `ApiKeyEndpointFilter` compares UTF-8 bytes of `X-Api-Key` using `CryptographicOperations.FixedTimeEquals`. |
| **Fail-closed writes** | When `SYSPULSE_API_KEY` is unset or empty, write endpoints (`POST /api/v1/ingest`, `POST /api/v1/alerts/{id}/ack|resolve`, `PUT /api/v1/thresholds`, `POST/PUT/DELETE /api/v1/rules`) fail closed with `HTTP 503` **before** JSON model binding. |
| **SQL injection** | All SQLite commands use strictly bound parameters (`$param`); zero string interpolation in SQL values. |
| **Header & transport hardening** | Both `syspulse-agent` and `syspulse-desktop` reject CRLF/control characters in URLs; agent also rejects them in `SYSPULSE_API_KEY`, handles IPv6 authority cleanly, and redacts `api_key` in `Debug` output. |
| **Input & enum validation** | FluentValidation pipeline (`ValidationBehavior`) rejects null sections, invalid enums, future timestamps (`> +5m`), non-finite/negative throughput, out-of-range thresholds, and oversized collections before persistence. |
| **CSV formula injection** | `syspulse-desktop` escapes all RFC-4180 CSV fields and prefixes leading `=`, `+`, `-`, `@` with `'` before writing exports to disk. |
| **Resource exhaustion** | Bounded FIFO ring buffer in agent (`120`) and desktop (`600`); `256 KB` `MaxRequestBodySize`; per-client-IP fixed-window rate limiters; atomic `128`-subscriber SSE cap (`Interlocked.CompareExchange`, `HTTP 429` on saturation); anti-ghost retention pruning for both `telemetry_samples` and expired resolved `alert_events`. |
| **Response headers** | API sets `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, and `Referrer-Policy: no-referrer`. |
| **Containers** | Multi-stage Dockerfiles run as non-root users; the agent mounts `/proc` and `/sys` read-only (`:ro`). |
| **CI permissions** | GitHub Actions declares least-privilege `permissions: { contents: read }`. |
| **Secret scanning** | Verified with `trufflehog git file://. --only-verified --fail`. |

## Operational Recommendations

- Generate strong random keys (`openssl rand -hex 24` or longer) and rotate them periodically.
- Place `SysPulse.Api` behind a TLS-terminating reverse proxy (Caddy, nginx, Traefik) before exposing it beyond loopback or a private network.
- Mount the SQLite data directory on persistent storage with owner-only permissions (`0700`).
