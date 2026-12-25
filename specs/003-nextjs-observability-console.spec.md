# Spec 003 — Next.js Real-Time Observability Console (`web/`)

## Goal
Deliver a high-density, Swiss International / industrial engineering observability console built with Next.js App Router, TypeScript (`strict: true`, zero `any`), Tailwind CSS, and lightweight custom SVG charts connected to the live SSE stream and historical REST API.

## Invariants
- Zero mock or hardcoded telemetry series; every figure derives from real API responses or SSE events.
- All numerical readouts, percentages, temperatures, throughput rates, and timestamps use `tabular-nums`.
- No API secret is embedded in the client bundle; write operations (rule CRUD) send the operator-provided session key in `X-Api-Key` only for the active browser session.
- Full-width responsive layout verified cleanly at `1920x1080` and `1280x800` with zero horizontal overflow or dead side margins.
- Technical dark palette (`#09090B` canvas, `#111114` panels, `#222228` borders, `#10B981`/`#F59E0B`/`#EF4444` semantic accents).

## Contracts
- Consumes `GET /api/v1/metrics/latest`, `GET /api/v1/metrics/history`, `GET /api/v1/alerts`, `GET /api/v1/rules`, and `GET /api/v1/stream`.
- Supports window selection (`5m`, `15m`, `1h`, `6h`), automatic SSE reconnection with visual liveness (`Live`, `Reconnecting`, `Agent Stale`), and rule management (`POST/PUT/DELETE /api/v1/rules`).

## Failure Modes
- API unreachable or SSE disconnects: UI keeps last valid snapshot visible, marks status `Reconnecting`, and backs off retries automatically.
- No sample received for >5s: badge switches to `Agent Stale`.
- Empty thermal sensor list (VM/container): renders clean empty-state diagnostic without layout collapse.

## Acceptance Criteria
- `AC-12`: Byte, rate, percentage, duration, and uptime formatters produce deterministic human-readable output.
- `AC-13`: SVG chart scale and polyline path helpers handle empty, single-point, flat, and multi-point series without `NaN`.
- `AC-14`: SSE chunk parser cleanly splits multi-line frames, comments (`: ping`), and partial network chunks.
- `AC-15`: Production build (`tsc --noEmit` + `next build`) succeeds and renders real host metrics at `1920x1080` and `1280x800`.
