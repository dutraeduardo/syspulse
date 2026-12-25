//! Pure-`std` Linux host telemetry collector for `syspulse`.
//!
//! Reads real-time kernel metrics from `/proc` and `/sys`, computes
//! non-negative counter deltas, serializes deterministic `schema_version: 1`
//! JSON payloads, and delivers them over HTTP/1.1 with bounded FIFO buffering.

#![forbid(unsafe_code)]
#![deny(missing_docs)]

pub mod buffer;
pub mod collectors;
pub mod config;
pub mod json;
pub mod model;
pub mod transport;
