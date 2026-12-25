# Spec 002 — .NET 9 API, Alert Engine & SQLite WAL Storage

## Goal
Provide a clean, zero-warning ASP.NET Core .NET 9 backend (`SysPulse.Domain`, `SysPulse.Infrastructure`, `SysPulse.Api`, `SysPulse.Tests`) that authenticates telemetry ingestion, persists samples in SQLite WAL mode, evaluates stateful alert rules, and streams live updates over Server-Sent Events (SSE).

## Invariants
- `SysPulse.Domain` has zero NuGet package references.
- All three production assemblies compile with `<Nullable>enable</Nullable>`, `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, and `<GenerateDocumentationFile>true</GenerateDocumentationFile>` (zero `CS1591`).
- Write endpoints (`POST /api/v1/ingest`, `POST/PUT/DELETE /api/v1/rules`) require `X-Api-Key` compared in constant time via `CryptographicOperations.FixedTimeEquals`; missing/empty configured key fails closed (`401`/`503` protection).
- All SQL queries are strictly parameterized.
- SQLite initializes with `journal_mode=WAL`, `Cache=Private`, `synchronous=NORMAL`, and `busy_timeout=5000`.
- Request bodies are capped at `256 KB` and protected by ASP.NET Core fixed-window rate limiters.

## Contracts
- `GET /health`: database status, active host count, last sample UTC timestamp, agent liveness.
- `POST /api/v1/ingest`: validates `schema_version == 1` sample, stores in SQLite, evaluates `AlertEngine`, publishes `telemetry` and `alert` SSE events, returns `202 Accepted`.
- `GET /api/v1/stream`: `text/event-stream` emitting `event: telemetry`, `event: alert`, and `: ping` heartbeat every 15s.
- `GET /api/v1/metrics/latest?hostId=...`: latest snapshot for requested or most recent host.
- `GET /api/v1/metrics/history?window=5m|15m|1h|6h&maxPoints=180&hostId=...`: deterministically downsampled time series.
- `GET /api/v1/alerts?status=active|all&limit=50`: active or historical alert events.
- `GET/POST/PUT/DELETE /api/v1/rules`: CRUD for alert rules seeded with 4 sensible host defaults on empty DB.

## Failure Modes
- Missing or invalid `X-Api-Key`: HTTP `401 Unauthorized` without revealing expected length/value.
- Oversized payload (`> 256 KB`) or invalid metric values (`NaN`, `Infinity`, unsupported `schema_version`): HTTP `400 Bad Request` / `413 Payload Too Large`.
- Transient spike shorter than `ForSeconds`: transitions `Pending -> Ok` without firing false alert.
- Old samples and expired resolved `alert_events` beyond `SYSPULSE_RETENTION_HOURS` (default 24h): pruned by `RetentionBackgroundService` without dropping active `Firing` alerts.

## Acceptance Criteria
- `AC-08`: `AlertEngine` enforces `Ok -> Pending -> Firing -> Resolved` state machine with `ForSeconds` and `CooldownSeconds`.
- `AC-09`: `SqliteTelemetryRepository` activates WAL mode, persists samples/rules/alerts, performs deterministic downsampling, and purges expired samples.
- `AC-10`: `SysPulse.Api` rejects unauthenticated/wrong-key writes with `401`, ingests valid samples with `202`, triggers queryable alerts, supports rules CRUD, and emits SSE events.
- `AC-11`: Security headers (`X-Content-Type-Options: nosniff`, `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`) are present on responses.
