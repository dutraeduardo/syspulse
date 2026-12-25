# Spec 003: Native Pure-Rust Desktop Observability Console (`syspulse-desktop`)

## Goal
Provide a native, zero-WebView, zero-Node.js desktop observability console built with `eframe`/`egui` and `egui_plot` that consumes live SSE telemetry, visualizes host metrics in real time, manages alerts (`Ack`/`Resolve`), edits alert thresholds, and exports telemetry/alerts to JSON and RFC-4180 CSV.

## Invariants
- `#![forbid(unsafe_code)]` and `#![deny(missing_docs)]` enforced in `desktop/src/lib.rs`.
- Zero WebView/JS/Electron/Tauri/WebKit dependencies.
- `SYSPULSE_API_KEY` is never accepted via CLI arguments and never logged or persisted to disk.
- Client-side telemetry history buffer is strictly bounded (`DEFAULT_MAX_SAMPLES = 600`).
- CSV exports escape RFC-4180 delimiters and neutralize leading formula characters (`=`, `+`, `-`, `@`).

## Contracts
- `AC-12`: `config.rs` validates HTTP/HTTPS URLs, rejects CRLF/control chars, and rejects `--api-key`.
- `AC-13`: `client.rs` parses `text/event-stream` heartbeats, single/multi-line `data:` frames, and reconnects with bounded exponential backoff.
- `AC-14`: `state.rs` maintains a bounded FIFO ring buffer, reconciles live alert events by `id`, and counts active unacknowledged alerts.
- `AC-15`: `export.rs` produces valid pretty JSON and RFC-4180 CSV for both telemetry samples and alert events.

## Failure Modes
- API unreachable or SSE disconnected: background thread retries with exponential backoff (`500ms -> 5s`) without blocking the UI thread.
- Missing/invalid `X-Api-Key`: write calls (`Ack`, `Resolve`, `PUT /api/v1/thresholds`) surface the HTTP `401`/`503` error in the status banner without crashing.
- Out-of-bounds thresholds: validated client-side before sending (`CPU/RAM/Disk: 1..100`, `Temp: 20..130`).
