# Security Model

## Threat Surface & Controls

| Area | Control |
|------|---------|
| **Memory safety (agent)** | `#![forbid(unsafe_code)]`, pure Rust `std` with zero external crates (minimal supply-chain footprint). |
| **Credential exposure** | `SYSPULSE_API_KEY` is read exclusively from environment variables in both agent and backend. CLI flags never accept secrets (preventing `ps` leakage). No hardcoded keys exist in source control. |
| **Timing side channels** | `ApiKeyEndpointFilter` compares UTF-8 bytes of `X-Api-Key` using `CryptographicOperations.FixedTimeEquals`. |
| **Fail-closed writes** | When `SYSPULSE_API_KEY` is unset or empty, write endpoints (`POST /api/v1/ingest`, `POST/PUT/DELETE /api/v1/rules`) deny access instead of allowing anonymous writes. |
| **SQL injection** | All SQLite commands use bound parameters (`$param`); zero string interpolation in SQL values. |
| **Header & transport hardening** | `syspulse-agent` rejects CRLF/control characters in endpoint URLs and `SYSPULSE_API_KEY`, formats IPv6 literals cleanly (`[::1]:port`), and redacts `api_key` in `Debug` output. |
| **Input & enum validation** | API rejects null sections, invalid enum integers (`Enum.IsDefined`), extreme future timestamps (`> +5m`), non-finite/negative throughput, and oversized collections before storage. |
| **Resource exhaustion** | Bounded ring buffer in agent; `256 KB` `MaxRequestBodySize`, per-client-IP fixed-window ASP.NET Core rate limiters (separate policies for ingest and read), atomic bounded SSE subscriber channels (max `128` concurrent clients), bounded `512 KB` web SSE frame buffer, and automatic retention pruning for both `telemetry_samples` and expired resolved `alert_events`. |
| **Browser hardening** | Both API and Next.js (`next.config.ts`) emit `X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, and `Referrer-Policy: no-referrer`; API enforces explicit CORS allowlist (`SYSPULSE_CORS_ORIGINS`). |
| **UI secret hygiene** | Write API key is never baked into the Next.js bundle (`NEXT_PUBLIC_*` contains only the API base URL). Operators enter a session-scoped key in memory only when mutating alert rules. |
| **Containers** | Multi-stage Dockerfiles run as non-root users; the agent mounts `/proc` and `/sys` read-only (`:ro`). |
| **CI permissions** | GitHub Actions declares least-privilege `permissions: { contents: read }`. |
| **Secret scanning** | Verified with `trufflehog` (`0` verified, `0` unverified secrets). |

## Operational Recommendations

- Generate strong random keys (`openssl rand -hex 24` or longer) and rotate them periodically.
- Place `SysPulse.Api` behind a TLS-terminating reverse proxy (Caddy, nginx, Traefik) before exposing it beyond loopback or a private network.
- Restrict `SYSPULSE_CORS_ORIGINS` strictly to your console origin(s).
- Mount the SQLite data directory on persistent storage with owner-only permissions (`0700`).
