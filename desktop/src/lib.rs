//! Native pure-Rust desktop observability console for `syspulse`.
//!
//! Connects to the .NET 9 `SysPulse.Api` over HTTP and Server-Sent Events (SSE),
//! renders real-time telemetry charts via `egui_plot` without any WebView, manages
//! alert acknowledgement/resolution, updates alert thresholds, and exports
//! telemetry or alert snapshots to JSON and RFC-4180 CSV.

#![forbid(unsafe_code)]
#![deny(missing_docs)]

pub mod app;
pub mod client;
pub mod config;
pub mod export;
pub mod models;
pub mod state;
pub mod theme;
