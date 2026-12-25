//! Thermal sensor collector reading `/sys/class/hwmon` and `/sys/class/thermal`.
//!
//! Degrades gracefully whenever sensors are absent or unreadable (such as inside
//! virtual machines or unprivileged containers).

use std::fs;
use std::path::Path;

use crate::model::ThermalMetric;

/// Reads all accessible temperature sensors from Linux `/sys` roots.
pub fn read_thermal_metrics() -> Vec<ThermalMetric> {
    read_thermal_from_roots(Path::new("/sys/class/hwmon"), Path::new("/sys/class/thermal"))
}

/// Reads temperature sensors from caller-supplied sysfs directories (testable without hardware).
pub fn read_thermal_from_roots(hwmon_root: &Path, thermal_root: &Path) -> Vec<ThermalMetric> {
    let mut sensors = Vec::new();
    collect_hwmon(hwmon_root, &mut sensors);
    collect_thermal_zones(thermal_root, &mut sensors);
    sensors.sort_by(|a, b| a.label.cmp(&b.label));
    sensors
}

fn collect_hwmon(root: &Path, out: &mut Vec<ThermalMetric>) {
    let Ok(entries) = fs::read_dir(root) else {
        return;
    };

    for entry in entries.flatten() {
        let dir = entry.path();
        let chip_name = read_trimmed(&dir.join("name"))
            .unwrap_or_else(|| entry.file_name().to_string_lossy().into_owned());

        let Ok(files) = fs::read_dir(&dir) else {
            continue;
        };

        for file in files.flatten() {
            let fname = file.file_name().to_string_lossy().into_owned();
            if !(fname.starts_with("temp") && fname.ends_with("_input")) {
                continue;
            }
            let Some(temp_c) = read_millidegrees(&file.path()) else {
                continue;
            };
            let prefix = fname.trim_end_matches("_input");
            let sensor_label = read_trimmed(&dir.join(format!("{prefix}_label")))
                .unwrap_or_else(|| prefix.to_string());
            out.push(ThermalMetric {
                label: format!("{chip_name}/{sensor_label}"),
                temp_celsius: temp_c,
            });
        }
    }
}

fn collect_thermal_zones(root: &Path, out: &mut Vec<ThermalMetric>) {
    let Ok(entries) = fs::read_dir(root) else {
        return;
    };

    for entry in entries.flatten() {
        let zone_name = entry.file_name().to_string_lossy().into_owned();
        if !zone_name.starts_with("thermal_zone") {
            continue;
        }
        let dir = entry.path();
        let Some(temp_c) = read_millidegrees(&dir.join("temp")) else {
            continue;
        };
        let zone_type = read_trimmed(&dir.join("type")).unwrap_or_else(|| zone_name.clone());
        out.push(ThermalMetric {
            label: format!("{zone_name}/{zone_type}"),
            temp_celsius: temp_c,
        });
    }
}

fn read_millidegrees(path: &Path) -> Option<f64> {
    let raw = read_trimmed(path)?;
    let value: i64 = raw.parse().ok()?;
    let celsius = value as f64 / 1000.0;
    if (-50.0..=200.0).contains(&celsius) {
        Some(celsius)
    } else {
        None
    }
}

fn read_trimmed(path: &Path) -> Option<String> {
    let s = fs::read_to_string(path).ok()?;
    let trimmed = s.trim();
    if trimmed.is_empty() {
        None
    } else {
        Some(trimmed.to_string())
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::time::{SystemTime, UNIX_EPOCH};

    #[test]
    fn degrades_gracefully_for_missing_or_invalid_sensors() {
        let nonce = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .expect("clock")
            .as_nanos();
        let base = std::env::temp_dir().join(format!("syspulse_thermal_test_{nonce}"));
        let hwmon = base.join("hwmon");
        let thermal = base.join("thermal");
        fs::create_dir_all(hwmon.join("hwmon0")).expect("mkdir hwmon0");
        fs::create_dir_all(thermal.join("thermal_zone0")).expect("mkdir tz0");
        fs::create_dir_all(thermal.join("thermal_zone1")).expect("mkdir tz1");

        fs::write(hwmon.join("hwmon0/name"), "k10temp\n").expect("write name");
        fs::write(hwmon.join("hwmon0/temp1_input"), "55750\n").expect("write temp");
        fs::write(hwmon.join("hwmon0/temp1_label"), "Tctl\n").expect("write label");
        fs::write(hwmon.join("hwmon0/temp2_input"), "not-a-number\n").expect("write bad temp");
        fs::write(thermal.join("thermal_zone0/type"), "acpitz\n").expect("write type");
        fs::write(thermal.join("thermal_zone0/temp"), "42000\n").expect("write tz temp");
        fs::write(thermal.join("thermal_zone1/temp"), "999999\n").expect("write out of range");

        let sensors = read_thermal_from_roots(&hwmon, &thermal);
        assert_eq!(sensors.len(), 2);
        assert_eq!(sensors[0].label, "k10temp/Tctl");
        assert!((sensors[0].temp_celsius - 55.75).abs() < 0.01);
        assert_eq!(sensors[1].label, "thermal_zone0/acpitz");
        assert!((sensors[1].temp_celsius - 42.0).abs() < 0.01);

        let missing = read_thermal_from_roots(
            &base.join("does_not_exist_1"),
            &base.join("does_not_exist_2"),
        );
        assert!(missing.is_empty());

        let _ = fs::remove_dir_all(&base);
    }
}
