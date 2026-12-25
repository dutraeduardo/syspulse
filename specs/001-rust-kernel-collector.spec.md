# Spec 001 — Pure-Rust Linux Kernel Telemetry Collector (`syspulse-agent`)

## Goal
Collect real-time Linux host metrics directly from `/proc` and `/sys` using a zero-dependency pure `std` Rust binary (`#![forbid(unsafe_code)]`, `#![deny(missing_docs)]`) and ship deterministic `schema_version: 1` JSON payloads to `SysPulse.Api` with bounded offline buffering.

## Invariants
- Zero external crates in `agent/syspulse-agent/Cargo.toml` (`[dependencies]` empty).
- `#![forbid(unsafe_code)]` and `#![deny(missing_docs)]` enforced at crate root.
- `SYSPULSE_API_KEY` is read strictly from environment variable; CLI flags never accept credentials.
- Ring buffer memory usage is strictly bounded by configured capacity (`default = 120` samples); oldest sample is evicted on overflow.
- Missing or unreadable thermal sensors degrade gracefully without terminating collection.
- `loop*`, `ram*`, and `lo` interfaces are excluded from disk and network telemetry.

## Contracts
- CLI flags: `--endpoint <url>`, `--interval-ms <250..60000>`, `--buffer-capacity <1..10000>`, `--once`, `--stdout`, `--version`, `--help`.
- Payload format: UTF-8 JSON with `schema_version: 1`, `timestamp_utc` (RFC 3339), `host`, `cpu`, `memory`, `load`, `disks`, `networks`, `thermals`.
- Transport: HTTP/1.1 `POST` over `std::net::TcpStream` with connect/read/write timeouts and `X-Api-Key` header when configured. Accepts HTTP `2xx` as delivered; buffers and retries with exponential backoff otherwise.

## Failure Modes
- API offline or returns `5xx`: sample is enqueued in bounded ring buffer; backoff increases up to 30s and resets on delivery.
- Permission denied or missing `/sys/class/thermal` / `/sys/class/hwmon`: returns empty or partial sensor list without error.
- Counter wrap or hot-unplugged device between ticks: rate deltas clamp cleanly to `>= 0`.
- Invalid `--interval-ms` or malformed URL: exits non-zero with explicit diagnostic to `stderr`.

## Acceptance Criteria
- `AC-01`: CPU parser computes aggregate and per-core deltas (`user`, `system`, `iowait`, `idle`, `total_percent`) from `/proc/stat`.
- `AC-02`: Memory and load parser extracts total/available/used/cached/buffers/swap and 1m/5m/15m load averages from `/proc/meminfo` and `/proc/loadavg`.
- `AC-03`: Disk parser ignores `loop*`/`ram*` and computes `read_bytes_per_sec` and `write_bytes_per_sec` from `/proc/diskstats`.
- `AC-04`: Network parser ignores `lo` and computes `rx_bytes_per_sec`, `tx_bytes_per_sec`, and error/drop counters from `/proc/net/dev`.
- `AC-05`: Thermal parser reads hwmon and thermal_zone files safely and degrades cleanly on missing/unreadable entries.
- `AC-06`: Bounded ring buffer evicts oldest sample on overflow and drains FIFO on reconnection.
- `AC-07`: JSON serializer escapes control characters and emits valid `schema_version: 1` documents.
