//! Physical disk I/O throughput collector reading `/proc/diskstats`.

use std::collections::BTreeMap;
use std::fs;
use std::io;

use crate::model::DiskMetric;

/// Standard Linux block-device sector size used by `/proc/diskstats`.
const SECTOR_BYTES: u64 = 512;

/// Cumulative sector counters for a single block device.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct DiskCounters {
    /// Total 512-byte sectors read.
    pub sectors_read: u64,
    /// Total 512-byte sectors written.
    pub sectors_written: u64,
}

/// Snapshot mapping filtered physical device names to cumulative sector counts.
pub type DiskSnapshot = BTreeMap<String, DiskCounters>;

/// Reads physical block-device counters from `/proc/diskstats`.
pub fn read_disk_snapshot() -> io::Result<DiskSnapshot> {
    let contents = fs::read_to_string("/proc/diskstats")?;
    Ok(parse_proc_diskstats(&contents))
}

/// Parses `/proc/diskstats`, excluding `loop*`, `ram*`, `zram*`, `dm-*`, and partition nodes.
pub fn parse_proc_diskstats(contents: &str) -> DiskSnapshot {
    let mut map = BTreeMap::new();
    for line in contents.lines() {
        let fields: Vec<&str> = line.split_whitespace().collect();
        if fields.len() < 10 {
            continue;
        }
        let name = fields[2];
        if !is_physical_disk_name(name) {
            continue;
        }
        let sectors_read = fields[5].parse::<u64>().unwrap_or(0);
        let sectors_written = fields[9].parse::<u64>().unwrap_or(0);
        map.insert(
            name.to_string(),
            DiskCounters {
                sectors_read,
                sectors_written,
            },
        );
    }
    map
}

/// Computes read and write byte rates between two [`DiskSnapshot`] readings.
pub fn compute_disk_metrics(
    prev: &DiskSnapshot,
    curr: &DiskSnapshot,
    elapsed_secs: f64,
) -> Vec<DiskMetric> {
    let dt = elapsed_secs.max(0.001);
    let mut metrics = Vec::with_capacity(curr.len());

    for (name, cur) in curr {
        let (read_bps, write_bps) = match prev.get(name) {
            Some(old) => {
                let d_read = cur.sectors_read.saturating_sub(old.sectors_read) as f64 * SECTOR_BYTES as f64;
                let d_write = cur.sectors_written.saturating_sub(old.sectors_written) as f64 * SECTOR_BYTES as f64;
                (d_read / dt, d_write / dt)
            }
            None => (0.0, 0.0),
        };
        metrics.push(DiskMetric {
            name: name.clone(),
            read_bytes_per_sec: read_bps,
            write_bytes_per_sec: write_bps,
        });
    }

    metrics
}

/// Returns `true` for whole physical block devices (NVMe, SATA/SCSI, virtio, MMC).
pub fn is_physical_disk_name(name: &str) -> bool {
    if name.starts_with("loop")
        || name.starts_with("ram")
        || name.starts_with("zram")
        || name.starts_with("dm-")
        || name.starts_with("sr")
    {
        return false;
    }

    if let Some(rest) = name.strip_prefix("nvme") {
        // Match nvme0n1, exclude partitions like nvme0n1p1
        return !rest.contains('p') && rest.contains('n');
    }

    if name.starts_with("mmcblk") {
        return !name.contains('p') && !name.contains("boot") && !name.contains("rpmb");
    }

    if name.starts_with("sd") || name.starts_with("vd") || name.starts_with("hd") || name.starts_with("xvd") {
        // Exclude partition digits (e.g., sda1)
        return name.bytes().all(|b| b.is_ascii_alphabetic());
    }

    false
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn filters_virtual_devices_and_computes_rates() {
        let s1 = "\
   7       0 loop0 100 0 800 0 0 0 0 0 0 0 0
   1       0 ram0 10 0 80 0 0 0 0 0 0 0 0
 251       0 zram0 500 0 4000 0 1000 0 8000 0 0 0 0
 259       0 nvme0n1 100 0 1000 10 200 0 2000 20 0 0 0
 259       1 nvme0n1p1 100 0 1000 10 200 0 2000 20 0 0 0
   8       0 sda 10 0 200 5 10 0 400 5 0 0 0
   8       1 sda1 10 0 200 5 10 0 400 5 0 0 0
";
        let s2 = "\
 259       0 nvme0n1 100 0 1400 10 200 0 2800 20 0 0 0
   8       0 sda 10 0 200 5 10 0 400 5 0 0 0
";
        let prev = parse_proc_diskstats(s1);
        let curr = parse_proc_diskstats(s2);
        assert_eq!(prev.len(), 2);
        assert!(prev.contains_key("nvme0n1"));
        assert!(prev.contains_key("sda"));
        assert!(!prev.contains_key("loop0"));
        assert!(!prev.contains_key("ram0"));
        assert!(!prev.contains_key("nvme0n1p1"));
        assert!(!prev.contains_key("sda1"));
        assert!(!is_physical_disk_name("mmcblk0boot0"));
        assert!(is_physical_disk_name("mmcblk0"));

        let metrics = compute_disk_metrics(&prev, &curr, 2.0);
        let nvme = metrics.iter().find(|d| d.name == "nvme0n1").expect("nvme");
        // 400 sectors * 512 bytes / 2s = 102400 B/s
        assert!((nvme.read_bytes_per_sec - 102_400.0).abs() < 0.01);
        // 800 sectors * 512 bytes / 2s = 204800 B/s
        assert!((nvme.write_bytes_per_sec - 204_800.0).abs() < 0.01);
    }
}
