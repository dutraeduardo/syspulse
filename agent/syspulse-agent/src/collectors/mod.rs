//! Linux `/proc` and `/sys` metric collectors.

pub mod cpu;
pub mod disk;
pub mod host;
pub mod memory;
pub mod network;
pub mod thermal;

use std::io;
use std::time::{Instant, SystemTime};

use crate::json::format_rfc3339_utc;
use crate::model::{TelemetrySample, SCHEMA_VERSION};

/// Stateful collector retaining baseline monotonic counters for delta rates.
#[derive(Debug)]
pub struct SystemCollector {
    prev_cpu: cpu::CpuSnapshot,
    prev_disks: disk::DiskSnapshot,
    prev_networks: network::NetworkSnapshot,
    prev_instant: Instant,
}

impl SystemCollector {
    /// Captures an initial baseline snapshot from `/proc`.
    pub fn new() -> io::Result<Self> {
        let prev_cpu = cpu::read_cpu_snapshot()?;
        let prev_disks = disk::read_disk_snapshot()?;
        let prev_networks = network::read_network_snapshot()?;
        Ok(Self {
            prev_cpu,
            prev_disks,
            prev_networks,
            prev_instant: Instant::now(),
        })
    }

    /// Reads current counters, computes rates against the previous snapshot, and advances state.
    pub fn sample(&mut self) -> io::Result<TelemetrySample> {
        let now_instant = Instant::now();
        let elapsed_secs = now_instant
            .duration_since(self.prev_instant)
            .as_secs_f64()
            .max(0.001);

        let cur_cpu = cpu::read_cpu_snapshot()?;
        let cur_disks = disk::read_disk_snapshot()?;
        let cur_networks = network::read_network_snapshot()?;

        let cpu_metrics = cpu::compute_cpu_metrics(&self.prev_cpu, &cur_cpu);
        let disk_metrics = disk::compute_disk_metrics(&self.prev_disks, &cur_disks, elapsed_secs);
        let network_metrics =
            network::compute_network_metrics(&self.prev_networks, &cur_networks, elapsed_secs);

        self.prev_cpu = cur_cpu;
        self.prev_disks = cur_disks;
        self.prev_networks = cur_networks;
        self.prev_instant = now_instant;

        let memory = memory::read_memory_metrics()?;
        let load = memory::read_load_metrics()?;
        let thermals = thermal::read_thermal_metrics();
        let host = host::read_host_metadata(cpu_metrics.cores.len());

        Ok(TelemetrySample {
            schema_version: SCHEMA_VERSION,
            timestamp_utc: format_rfc3339_utc(SystemTime::now()),
            host,
            cpu: cpu_metrics,
            memory,
            load,
            disks: disk_metrics,
            networks: network_metrics,
            thermals,
        })
    }
}
