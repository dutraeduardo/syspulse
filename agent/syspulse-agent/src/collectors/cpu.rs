//! Aggregate and per-logical-core CPU collector reading `/proc/stat`.

use std::fs;
use std::io;

use crate::model::{CpuCoreMetric, CpuMetrics};

/// Raw cumulative CPU jiffies read from one line of `/proc/stat`.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct CpuCounters {
    /// Normal processes executing in user mode.
    pub user: u64,
    /// Niced processes executing in user mode.
    pub nice: u64,
    /// Processes executing in kernel mode.
    pub system: u64,
    /// Idle task time.
    pub idle: u64,
    /// Waiting for I/O to complete.
    pub iowait: u64,
    /// Servicing hardware interrupts.
    pub irq: u64,
    /// Servicing software interrupts.
    pub softirq: u64,
    /// Stolen time in virtualized environments.
    pub steal: u64,
}

impl CpuCounters {
    /// Total jiffies across all accounted CPU states.
    pub fn total(self) -> u64 {
        self.user
            .saturating_add(self.nice)
            .saturating_add(self.system)
            .saturating_add(self.idle)
            .saturating_add(self.iowait)
            .saturating_add(self.irq)
            .saturating_add(self.softirq)
            .saturating_add(self.steal)
    }
}

/// Snapshot of aggregate and per-core raw counters from `/proc/stat`.
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct CpuSnapshot {
    /// Aggregate `cpu` line counters.
    pub aggregate: CpuCounters,
    /// Per-core `cpuN` counters sorted by logical core index.
    pub cores: Vec<(usize, CpuCounters)>,
}

/// Reads the live `/proc/stat` file into a [`CpuSnapshot`].
pub fn read_cpu_snapshot() -> io::Result<CpuSnapshot> {
    let contents = fs::read_to_string("/proc/stat")?;
    parse_proc_stat(&contents)
}

/// Parses raw `/proc/stat` contents into a [`CpuSnapshot`].
pub fn parse_proc_stat(contents: &str) -> io::Result<CpuSnapshot> {
    let mut aggregate: Option<CpuCounters> = None;
    let mut cores = Vec::new();

    for line in contents.lines() {
        let mut parts = line.split_whitespace();
        let Some(label) = parts.next() else {
            continue;
        };
        if label == "cpu" {
            aggregate = Some(parse_counters(parts)?);
        } else if let Some(idx_str) = label.strip_prefix("cpu") {
            if let Ok(core_idx) = idx_str.parse::<usize>() {
                cores.push((core_idx, parse_counters(parts)?));
            }
        }
    }

    cores.sort_by_key(|(idx, _)| *idx);

    let aggregate = aggregate.ok_or_else(|| {
        io::Error::new(io::ErrorKind::InvalidData, "missing aggregate cpu line in /proc/stat")
    })?;

    Ok(CpuSnapshot { aggregate, cores })
}

fn parse_counters<'a>(mut parts: impl Iterator<Item = &'a str>) -> io::Result<CpuCounters> {
    let next_u64 = |it: &mut dyn Iterator<Item = &'a str>, required: bool| -> io::Result<u64> {
        match it.next() {
            Some(tok) => tok.parse::<u64>().map_err(|_| {
                io::Error::new(io::ErrorKind::InvalidData, format!("invalid cpu counter '{tok}'"))
            }),
            None if required => Err(io::Error::new(
                io::ErrorKind::InvalidData,
                "truncated cpu line in /proc/stat",
            )),
            None => Ok(0),
        }
    };

    Ok(CpuCounters {
        user: next_u64(&mut parts, true)?,
        nice: next_u64(&mut parts, true)?,
        system: next_u64(&mut parts, true)?,
        idle: next_u64(&mut parts, true)?,
        iowait: next_u64(&mut parts, false)?,
        irq: next_u64(&mut parts, false)?,
        softirq: next_u64(&mut parts, false)?,
        steal: next_u64(&mut parts, false)?,
    })
}

/// Computes utilization percentages between two sequential [`CpuSnapshot`] readings.
pub fn compute_cpu_metrics(prev: &CpuSnapshot, curr: &CpuSnapshot) -> CpuMetrics {
    let (total, user, system, iowait, idle) = compute_percent(prev.aggregate, curr.aggregate);
    let mut cores = Vec::with_capacity(curr.cores.len());

    for (core_idx, cur_counters) in &curr.cores {
        let prev_counters = prev
            .cores
            .iter()
            .find(|(idx, _)| idx == core_idx)
            .map(|(_, c)| *c)
            .unwrap_or(*cur_counters);
        let (ct, cu, cs, ciw, ci) = compute_percent(prev_counters, *cur_counters);
        cores.push(CpuCoreMetric {
            core: *core_idx,
            total_percent: ct,
            user_percent: cu,
            system_percent: cs,
            iowait_percent: ciw,
            idle_percent: ci,
        });
    }

    CpuMetrics {
        total_percent: total,
        user_percent: user,
        system_percent: system,
        iowait_percent: iowait,
        idle_percent: idle,
        cores,
    }
}

fn compute_percent(prev: CpuCounters, curr: CpuCounters) -> (f64, f64, f64, f64, f64) {
    let d_user = curr
        .user
        .saturating_sub(prev.user)
        .saturating_add(curr.nice.saturating_sub(prev.nice));
    let d_system = curr
        .system
        .saturating_sub(prev.system)
        .saturating_add(curr.irq.saturating_sub(prev.irq))
        .saturating_add(curr.softirq.saturating_sub(prev.softirq));
    let d_iowait = curr.iowait.saturating_sub(prev.iowait);
    let d_idle = curr.idle.saturating_sub(prev.idle);
    let d_steal = curr.steal.saturating_sub(prev.steal);

    let d_total = d_user
        .saturating_add(d_system)
        .saturating_add(d_iowait)
        .saturating_add(d_idle)
        .saturating_add(d_steal);
    if d_total == 0 {
        return (0.0, 0.0, 0.0, 0.0, 100.0);
    }

    let denom = d_total as f64;
    let user_pct = (d_user as f64 / denom) * 100.0;
    let sys_pct = (d_system as f64 / denom) * 100.0;
    let iowait_pct = (d_iowait as f64 / denom) * 100.0;
    let idle_pct = (d_idle as f64 / denom) * 100.0;
    let busy = d_total.saturating_sub(d_idle).saturating_sub(d_iowait);
    let total_pct = ((busy as f64 / denom) * 100.0).clamp(0.0, 100.0);

    (total_pct, user_pct, sys_pct, iowait_pct, idle_pct)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn computes_aggregate_and_per_core_deltas() {
        let s1 = "\
cpu  1000 100 200 3000 50 10 20 0 0 0
cpu0 500 50 100 1500 25 5 10 0 0 0
cpu1 500 50 100 1500 25 5 10 0 0 0
intr 1234
";
        let s2 = "\
cpu  1050 100 230 3100 70 10 20 0 0 0
cpu0 540 50 120 1530 35 5 10 0 0 0
cpu1 510 50 110 1570 35 5 10 0 0 0
";
        let p = parse_proc_stat(s1).expect("parse s1");
        let c = parse_proc_stat(s2).expect("parse s2");
        let m = compute_cpu_metrics(&p, &c);

        // delta: user=50, sys=30, iowait=20, idle=100, total=200
        assert!((m.total_percent - 40.0).abs() < 0.01);
        assert!((m.user_percent - 25.0).abs() < 0.01);
        assert!((m.system_percent - 15.0).abs() < 0.01);
        assert!((m.iowait_percent - 10.0).abs() < 0.01);
        assert!((m.idle_percent - 50.0).abs() < 0.01);
        assert_eq!(m.cores.len(), 2);
        // core0: user=40, sys=20, iowait=10, idle=30, total=100 => busy=60%
        assert!((m.cores[0].total_percent - 60.0).abs() < 0.01);
        // core1: user=10, sys=10, iowait=10, idle=70, total=100 => busy=20%
        assert!((m.cores[1].total_percent - 20.0).abs() < 0.01);
    }
}
