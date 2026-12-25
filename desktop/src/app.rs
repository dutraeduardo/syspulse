//! Main `eframe::App` implementation for `syspulse-desktop`.

use std::path::PathBuf;
use std::sync::mpsc::{self, Receiver};
use std::time::{Duration, Instant};

use egui::{Align, Color32, Frame, Layout, Margin, RichText, Stroke, Ui};
use egui_plot::{Legend, Line, Plot, PlotPoints};

use crate::client::{ApiClient, SseHandle, StreamEvent};
use crate::config::{validate_api_url, DesktopConfig};
use crate::export::{
    alerts_to_csv, alerts_to_json, samples_to_csv, samples_to_json, write_export_file,
};
use crate::models::{
    AlertEvent, AlertSeverity, AlertState, AlertThresholds, HealthResponse, HostSummary,
};
use crate::state::{
    count_active_alerts, format_bytes, format_uptime, upsert_alert, TelemetryStore,
};
use crate::theme;

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum Tab {
    Overview,
    Alerts,
    Settings,
    Hosts,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum AlertFilter {
    All,
    Active,
    Acknowledged,
    Resolved,
}

impl AlertFilter {
    fn query_value(self) -> &'static str {
        match self {
            Self::All => "all",
            Self::Active => "active",
            Self::Acknowledged => "acknowledged",
            Self::Resolved => "resolved",
        }
    }

    fn label(self) -> &'static str {
        match self {
            Self::All => "All",
            Self::Active => "Active",
            Self::Acknowledged => "Acknowledged",
            Self::Resolved => "Resolved",
        }
    }
}

/// Interactive desktop observability console application state.
pub struct SysPulseApp {
    api_url: String,
    api_url_draft: String,
    api_key: String,
    operator_name: String,
    window: String,
    selected_host: String,
    client: ApiClient,

    sse_rx: Receiver<StreamEvent>,
    sse_tx: mpsc::Sender<StreamEvent>,
    sse_handle: Option<SseHandle>,
    sse_connected: bool,
    sse_status: String,

    health: Option<HealthResponse>,
    hosts: Vec<HostSummary>,
    store: TelemetryStore,
    alerts: Vec<AlertEvent>,
    alert_filter: AlertFilter,
    thresholds: AlertThresholds,
    export_path: String,

    tab: Tab,
    status_banner: Option<(String, bool)>,
    last_refresh: Instant,
    last_error: Option<String>,
}

impl SysPulseApp {
    /// Initializes the application, theme, REST snapshot, and live SSE listener.
    pub fn new(cc: &eframe::CreationContext<'_>, config: DesktopConfig) -> Self {
        theme::apply_theme(&cc.egui_ctx);
        let (sse_tx, sse_rx) = mpsc::channel();
        let client = ApiClient::new(config.api_url.clone(), config.api_key.clone());

        let mut app = Self {
            api_url_draft: config.api_url.clone(),
            api_url: config.api_url,
            api_key: config.api_key,
            operator_name: "desktop-operator".to_string(),
            window: config.window,
            selected_host: String::new(),
            client,
            sse_rx,
            sse_tx,
            sse_handle: None,
            sse_connected: false,
            sse_status: "connecting...".to_string(),
            health: None,
            hosts: Vec::new(),
            store: TelemetryStore::default(),
            alerts: Vec::new(),
            alert_filter: AlertFilter::All,
            thresholds: AlertThresholds::default(),
            export_path: "./syspulse-export".to_string(),
            tab: Tab::Overview,
            status_banner: None,
            last_refresh: Instant::now() - Duration::from_secs(60),
            last_error: None,
        };

        app.refresh_all();
        app.restart_sse(&cc.egui_ctx);
        app
    }

    fn restart_sse(&mut self, ctx: &egui::Context) {
        if let Some(handle) = self.sse_handle.take() {
            handle.signal_stop();
        }
        let host_filter = (!self.selected_host.is_empty()).then(|| self.selected_host.clone());
        self.sse_connected = false;
        self.sse_status = "connecting...".to_string();
        self.sse_handle = Some(SseHandle::spawn(
            self.api_url.clone(),
            host_filter,
            self.sse_tx.clone(),
            ctx.clone(),
        ));
    }

    fn refresh_all(&mut self) {
        self.last_refresh = Instant::now();
        self.last_error = None;

        match self.client.get_health() {
            Ok(h) => self.health = Some(h),
            Err(e) => self.last_error = Some(format!("Health check failed: {e}")),
        }
        if let Ok(hosts) = self.client.get_hosts() {
            self.hosts = hosts;
        }
        let host_opt = (!self.selected_host.is_empty()).then_some(self.selected_host.as_str());
        match self.client.get_history(&self.window, 300, host_opt) {
            Ok(history) => self.store.replace(history),
            Err(e) => {
                if self.last_error.is_none() {
                    self.last_error = Some(format!("History load failed: {e}"));
                }
            }
        }
        if let Ok(alerts) = self.client.get_alerts(self.alert_filter.query_value(), 100) {
            self.alerts = alerts;
        }
        if let Ok(thresholds) = self.client.get_thresholds() {
            self.thresholds = thresholds;
        }
    }

    fn refresh_metadata_light(&mut self) {
        self.last_refresh = Instant::now();
        if let Ok(h) = self.client.get_health() {
            self.health = Some(h);
        }
        if let Ok(hosts) = self.client.get_hosts() {
            self.hosts = hosts;
        }
        if let Ok(alerts) = self.client.get_alerts(self.alert_filter.query_value(), 100) {
            self.alerts = alerts;
        }
    }

    fn drain_sse_events(&mut self) {
        while let Ok(ev) = self.sse_rx.try_recv() {
            match ev {
                StreamEvent::Connected => {
                    self.sse_connected = true;
                    self.sse_status = "SSE live".to_string();
                }
                StreamEvent::Disconnected(msg) => {
                    self.sse_connected = false;
                    self.sse_status = msg;
                }
                StreamEvent::Telemetry(sample) => {
                    if self.selected_host.is_empty() || sample.host.host_id == self.selected_host {
                        self.store.push(sample);
                    }
                }
                StreamEvent::Alert(alert) => {
                    upsert_alert(&mut self.alerts, alert);
                }
            }
        }
    }

    fn set_banner(&mut self, msg: impl Into<String>, is_error: bool) {
        self.status_banner = Some((msg.into(), is_error));
    }

    fn render_top_bar(&mut self, ui: &mut Ui, ctx: &egui::Context) {
        let active_count = count_active_alerts(&self.alerts);
        ui.horizontal_wrapped(|ui| {
            ui.label(
                RichText::new("SYSPULSE")
                    .strong()
                    .size(18.0)
                    .color(theme::TEXT_PRIMARY),
            );
            ui.label(
                RichText::new("v1.0.0")
                    .monospace()
                    .size(11.0)
                    .color(theme::TEXT_MUTED),
            );
            ui.separator();

            let sse_color = if self.sse_connected {
                theme::ACCENT_OK
            } else {
                theme::ACCENT_WARN
            };
            ui.colored_label(
                sse_color,
                if self.sse_connected {
                    "● LIVE SSE"
                } else {
                    "○ RECONNECTING"
                },
            );

            if let Some(ref h) = self.health {
                let agent_color = match h.agent_status.as_str() {
                    "live" => theme::ACCENT_OK,
                    "stale" => theme::ACCENT_WARN,
                    _ => theme::TEXT_MUTED,
                };
                ui.separator();
                ui.colored_label(
                    agent_color,
                    format!(
                        "agent: {} | hosts: {}",
                        h.agent_status, h.active_hosts
                    ),
                );
            }

            ui.separator();
            ui.selectable_value(&mut self.tab, Tab::Overview, "Overview");
            let alerts_label = if active_count > 0 {
                format!("Alerts ({active_count})")
            } else {
                "Alerts".to_string()
            };
            ui.selectable_value(&mut self.tab, Tab::Alerts, alerts_label);
            ui.selectable_value(&mut self.tab, Tab::Settings, "Thresholds & Export");
            ui.selectable_value(&mut self.tab, Tab::Hosts, "Hosts & Raw");

            ui.with_layout(Layout::right_to_left(Align::Center), |ui| {
                if ui.button("Refresh").clicked() {
                    self.refresh_all();
                }
                for win in ["6h", "1h", "15m", "5m", "1m"] {
                    let selected = self.window == win;
                    if ui.selectable_label(selected, win).clicked() && !selected {
                        self.window = win.to_string();
                        self.refresh_all();
                    }
                }
                ui.label(RichText::new("Window:").color(theme::TEXT_MUTED).size(12.0));
            });
        });

        if !self.hosts.is_empty() {
            ui.add_space(4.0);
            ui.horizontal(|ui| {
                ui.label(RichText::new("Host:").color(theme::TEXT_MUTED).size(12.0));
                let mut changed = false;
                let selected_label = if self.selected_host.is_empty() {
                    "All hosts".to_string()
                } else {
                    self.selected_host.clone()
                };
                egui::ComboBox::from_id_salt("host_selector")
                    .selected_text(selected_label)
                    .show_ui(ui, |ui| {
                        if ui
                            .selectable_value(&mut self.selected_host, String::new(), "All hosts")
                            .clicked()
                        {
                            changed = true;
                        }
                        for host in &self.hosts {
                            let label = format!(
                                "{} ({})",
                                host.hostname,
                                if host.is_live { "live" } else { "stale" }
                            );
                            if ui
                                .selectable_value(
                                    &mut self.selected_host,
                                    host.host_id.clone(),
                                    label,
                                )
                                .clicked()
                            {
                                changed = true;
                            }
                        }
                    });
                if changed {
                    self.refresh_all();
                    self.restart_sse(ctx);
                }
            });
        }
    }

    fn render_overview(&mut self, ui: &mut Ui) {
        let latest = self.store.latest().cloned();

        if let Some(ref s) = latest {
            ui.columns(5, |cols| {
                kpi_card(
                    &mut cols[0],
                    "CPU TOTAL",
                    &format!("{:.1}%", s.cpu.total_percent),
                    &format!("usr {:.1}% · sys {:.1}% · io {:.1}%", s.cpu.user_percent, s.cpu.system_percent, s.cpu.iowait_percent),
                    metric_color(s.cpu.total_percent, self.thresholds.cpu_percent),
                );
                kpi_card(
                    &mut cols[1],
                    "MEMORY",
                    &format!("{:.1}%", s.memory.used_percent),
                    &format!("{} / {}", format_bytes(s.memory.used_bytes), format_bytes(s.memory.total_bytes)),
                    metric_color(s.memory.used_percent, self.thresholds.memory_percent),
                );
                let temp_str = s
                    .max_temp_celsius()
                    .map(|t| format!("{t:.1}°C"))
                    .unwrap_or_else(|| "n/a".to_string());
                let temp_color = s
                    .max_temp_celsius()
                    .map(|t| metric_color(t, self.thresholds.temp_celsius))
                    .unwrap_or(theme::TEXT_MUTED);
                kpi_card(
                    &mut cols[2],
                    "MAX THERMAL",
                    &temp_str,
                    &format!("{} sensor(s)", s.thermals.len()),
                    temp_color,
                );
                kpi_card(
                    &mut cols[3],
                    "LOAD AVG (1/5/15m)",
                    &format!("{:.2}", s.load.one_min),
                    &format!("{:.2} / {:.2} · {} run", s.load.five_min, s.load.fifteen_min, s.load.running_processes),
                    theme::ACCENT_CYAN,
                );
                kpi_card(
                    &mut cols[4],
                    "UPTIME / BUFFER",
                    &format_uptime(s.host.uptime_seconds),
                    &format!("{} samples · {} cores", self.store.len(), s.host.cpu_count),
                    theme::TEXT_PRIMARY,
                );
            });
        } else {
            panel_frame(ui, |ui| {
                ui.label(
                    RichText::new("Waiting for telemetry samples from syspulse-agent...")
                        .color(theme::TEXT_SECONDARY),
                );
                ui.label(
                    RichText::new(format!("API: {} ({})", self.api_url, self.sse_status))
                        .monospace()
                        .size(11.0)
                        .color(theme::TEXT_MUTED),
                );
            });
        }

        ui.add_space(10.0);

        let cpu_total: Vec<[f64; 2]> = self
            .store
            .iter()
            .enumerate()
            .map(|(i, s)| [i as f64, s.cpu.total_percent])
            .collect();
        let cpu_user: Vec<[f64; 2]> = self
            .store
            .iter()
            .enumerate()
            .map(|(i, s)| [i as f64, s.cpu.user_percent])
            .collect();
        let cpu_sys: Vec<[f64; 2]> = self
            .store
            .iter()
            .enumerate()
            .map(|(i, s)| [i as f64, s.cpu.system_percent])
            .collect();
        let mem_used: Vec<[f64; 2]> = self
            .store
            .iter()
            .enumerate()
            .map(|(i, s)| [i as f64, s.memory.used_percent])
            .collect();
        let swap_used: Vec<[f64; 2]> = self
            .store
            .iter()
            .enumerate()
            .map(|(i, s)| [i as f64, s.memory.swap_used_percent])
            .collect();
        let disk_read: Vec<[f64; 2]> = self
            .store
            .iter()
            .enumerate()
            .map(|(i, s)| [i as f64, s.disk_read_mb_s()])
            .collect();
        let disk_write: Vec<[f64; 2]> = self
            .store
            .iter()
            .enumerate()
            .map(|(i, s)| [i as f64, s.disk_write_mb_s()])
            .collect();
        let net_rx: Vec<[f64; 2]> = self
            .store
            .iter()
            .enumerate()
            .map(|(i, s)| [i as f64, s.net_rx_mb_s()])
            .collect();
        let net_tx: Vec<[f64; 2]> = self
            .store
            .iter()
            .enumerate()
            .map(|(i, s)| [i as f64, s.net_tx_mb_s()])
            .collect();
        let thermals: Vec<[f64; 2]> = self
            .store
            .iter()
            .enumerate()
            .filter_map(|(i, s)| s.max_temp_celsius().map(|t| [i as f64, t]))
            .collect();
        let load_1: Vec<[f64; 2]> = self
            .store
            .iter()
            .enumerate()
            .map(|(i, s)| [i as f64, s.load.one_min])
            .collect();
        let load_5: Vec<[f64; 2]> = self
            .store
            .iter()
            .enumerate()
            .map(|(i, s)| [i as f64, s.load.five_min])
            .collect();

        ui.columns(2, |cols| {
            panel_frame(&mut cols[0], |ui| {
                ui.label(RichText::new("CPU Utilization (%)").strong());
                Plot::new("plot_cpu")
                    .height(175.0)
                    .include_y(0.0)
                    .include_y(100.0)
                    .legend(Legend::default())
                    .show(ui, |plot_ui| {
                        plot_ui.line(Line::new(PlotPoints::from(cpu_total)).name("Total %").color(theme::ACCENT_CYAN).width(2.0_f32));
                        plot_ui.line(Line::new(PlotPoints::from(cpu_user)).name("User %").color(theme::ACCENT_OK));
                        plot_ui.line(Line::new(PlotPoints::from(cpu_sys)).name("System %").color(theme::ACCENT_WARN));
                    });
            });

            panel_frame(&mut cols[1], |ui| {
                ui.label(RichText::new("Memory & Swap (%)").strong());
                Plot::new("plot_memory")
                    .height(175.0)
                    .include_y(0.0)
                    .include_y(100.0)
                    .legend(Legend::default())
                    .show(ui, |plot_ui| {
                        plot_ui.line(Line::new(PlotPoints::from(mem_used)).name("RAM %").color(theme::ACCENT_OK).width(2.0_f32));
                        plot_ui.line(Line::new(PlotPoints::from(swap_used)).name("Swap %").color(theme::ACCENT_VIOLET));
                    });
            });
        });

        ui.add_space(8.0);

        ui.columns(2, |cols| {
            panel_frame(&mut cols[0], |ui| {
                ui.label(RichText::new("Disk I/O Throughput (MiB/s)").strong());
                Plot::new("plot_disk")
                    .height(165.0)
                    .include_y(0.0)
                    .legend(Legend::default())
                    .show(ui, |plot_ui| {
                        plot_ui.line(Line::new(PlotPoints::from(disk_read)).name("Read").color(theme::ACCENT_CYAN).width(1.8_f32));
                        plot_ui.line(Line::new(PlotPoints::from(disk_write)).name("Write").color(theme::ACCENT_WARN).width(1.8_f32));
                    });
            });

            panel_frame(&mut cols[1], |ui| {
                ui.label(RichText::new("Network Throughput (MiB/s)").strong());
                Plot::new("plot_net")
                    .height(165.0)
                    .include_y(0.0)
                    .legend(Legend::default())
                    .show(ui, |plot_ui| {
                        plot_ui.line(Line::new(PlotPoints::from(net_rx)).name("RX").color(theme::ACCENT_OK).width(1.8_f32));
                        plot_ui.line(Line::new(PlotPoints::from(net_tx)).name("TX").color(theme::ACCENT_VIOLET).width(1.8_f32));
                    });
            });
        });

        ui.add_space(8.0);

        ui.columns(2, |cols| {
            panel_frame(&mut cols[0], |ui| {
                ui.label(RichText::new("Thermal Max (°C)").strong());
                Plot::new("plot_thermal")
                    .height(150.0)
                    .include_y(20.0)
                    .legend(Legend::default())
                    .show(ui, |plot_ui| {
                        plot_ui.line(Line::new(PlotPoints::from(thermals)).name("Max °C").color(theme::ACCENT_CRIT).width(1.8_f32));
                    });
            });

            panel_frame(&mut cols[1], |ui| {
                ui.label(RichText::new("Load Average").strong());
                Plot::new("plot_load")
                    .height(150.0)
                    .include_y(0.0)
                    .legend(Legend::default())
                    .show(ui, |plot_ui| {
                        plot_ui.line(Line::new(PlotPoints::from(load_1)).name("1m").color(theme::ACCENT_CYAN).width(1.8_f32));
                        plot_ui.line(Line::new(PlotPoints::from(load_5)).name("5m").color(theme::ACCENT_OK));
                    });
            });
        });

        if let Some(ref s) = latest {
            if !s.cpu.cores.is_empty() {
                ui.add_space(8.0);
                panel_frame(ui, |ui| {
                    ui.label(RichText::new("Per-Core CPU Load").strong());
                    ui.add_space(4.0);
                    ui.horizontal_wrapped(|ui| {
                        for core in &s.cpu.cores {
                            let pct = (core.total_percent / 100.0).clamp(0.0, 1.0) as f32;
                            let color = metric_color(core.total_percent, self.thresholds.cpu_percent);
                            ui.vertical(|ui| {
                                ui.set_width(72.0);
                                ui.label(
                                    RichText::new(format!("C{} {:.0}%", core.core, core.total_percent))
                                        .monospace()
                                        .size(11.0)
                                        .color(color),
                                );
                                ui.add(egui::ProgressBar::new(pct).fill(color).desired_height(6.0));
                            });
                        }
                    });
                });
            }
        }
    }

    fn render_alerts(&mut self, ui: &mut Ui) {
        panel_frame(ui, |ui| {
            ui.horizontal_wrapped(|ui| {
                ui.label(RichText::new("Alert Center").strong().size(15.0));
                ui.separator();
                let mut filter_changed = false;
                for filter in [
                    AlertFilter::All,
                    AlertFilter::Active,
                    AlertFilter::Acknowledged,
                    AlertFilter::Resolved,
                ] {
                    if ui
                        .selectable_value(&mut self.alert_filter, filter, filter.label())
                        .clicked()
                    {
                        filter_changed = true;
                    }
                }
                if filter_changed {
                    match self.client.get_alerts(self.alert_filter.query_value(), 100) {
                        Ok(list) => self.alerts = list,
                        Err(e) => self.set_banner(format!("Alert query failed: {e}"), true),
                    }
                }
                ui.with_layout(Layout::right_to_left(Align::Center), |ui| {
                    if ui.button("Reload Alerts").clicked() {
                        match self.client.get_alerts(self.alert_filter.query_value(), 100) {
                            Ok(list) => {
                                self.alerts = list;
                                self.set_banner("Alerts reloaded.", false);
                            }
                            Err(e) => self.set_banner(format!("Alert query failed: {e}"), true),
                        }
                    }
                });
            });

            ui.add_space(6.0);
            ui.horizontal(|ui| {
                ui.label(RichText::new("Operator:").color(theme::TEXT_MUTED));
                ui.add(egui::TextEdit::singleline(&mut self.operator_name).desired_width(180.0));
                if self.api_key.is_empty() {
                    ui.colored_label(
                        theme::ACCENT_WARN,
                        "Set X-Api-Key in 'Thresholds & Export' to Ack/Resolve alerts.",
                    );
                }
            });
        });

        ui.add_space(8.0);

        let mut pending_ack: Option<String> = None;
        let mut pending_resolve: Option<String> = None;

        if self.alerts.is_empty() {
            panel_frame(ui, |ui| {
                ui.label(
                    RichText::new("No alerts match the current filter.")
                        .color(theme::TEXT_MUTED),
                );
            });
        } else {
            egui::ScrollArea::vertical().show(ui, |ui| {
                for alert in &self.alerts {
                    panel_frame(ui, |ui| {
                        ui.horizontal(|ui| {
                            let sev_color = match alert.severity {
                                AlertSeverity::Critical => theme::ACCENT_CRIT,
                                AlertSeverity::Warning => theme::ACCENT_WARN,
                                AlertSeverity::Info => theme::ACCENT_CYAN,
                            };
                            let state_color = match alert.status {
                                AlertState::Active => theme::ACCENT_CRIT,
                                AlertState::Acknowledged => theme::ACCENT_WARN,
                                AlertState::Resolved => theme::ACCENT_OK,
                                _ => theme::TEXT_MUTED,
                            };
                            ui.colored_label(sev_color, format!("[{}]", alert.severity.as_str()));
                            ui.label(RichText::new(&alert.rule_name).strong());
                            ui.colored_label(state_color, alert.status.as_str());
                            ui.label(
                                RichText::new(&alert.host_id)
                                    .monospace()
                                    .size(11.0)
                                    .color(theme::TEXT_MUTED),
                            );
                            ui.with_layout(Layout::right_to_left(Align::Center), |ui| {
                                if alert.status != AlertState::Resolved
                                    && ui.button("Resolve").clicked()
                                {
                                    pending_resolve = Some(alert.id.clone());
                                }
                                if alert.status == AlertState::Active
                                    && ui.button("Ack").clicked()
                                {
                                    pending_ack = Some(alert.id.clone());
                                }
                            });
                        });
                        ui.label(RichText::new(&alert.message).color(theme::TEXT_SECONDARY));
                        ui.label(
                            RichText::new(format!(
                                "{} · {} = {:.2} (threshold {:.2}){}",
                                alert.timestamp_utc,
                                alert.metric,
                                alert.observed_value,
                                alert.threshold,
                                alert
                                    .acknowledged_by
                                    .as_deref()
                                    .map(|by| format!(" · ack by {by}"))
                                    .unwrap_or_default()
                            ))
                            .monospace()
                            .size(11.0)
                            .color(theme::TEXT_MUTED),
                        );
                    });
                    ui.add_space(6.0);
                }
            });
        }

        if let Some(id) = pending_ack {
            let op = self.operator_name.clone();
            match self.client.acknowledge_alert(&id, Some(&op)) {
                Ok(updated) => {
                    upsert_alert(&mut self.alerts, updated);
                    self.set_banner(format!("Alert {id} acknowledged."), false);
                }
                Err(e) => self.set_banner(format!("Ack failed: {e}"), true),
            }
        }
        if let Some(id) = pending_resolve {
            match self.client.resolve_alert(&id) {
                Ok(updated) => {
                    upsert_alert(&mut self.alerts, updated);
                    self.set_banner(format!("Alert {id} resolved."), false);
                }
                Err(e) => self.set_banner(format!("Resolve failed: {e}"), true),
            }
        }
    }

    fn render_settings(&mut self, ui: &mut Ui, ctx: &egui::Context) {
        panel_frame(ui, |ui| {
            ui.label(RichText::new("Connection & Authentication").strong().size(15.0));
            ui.add_space(4.0);
            ui.horizontal(|ui| {
                ui.label("API Base URL:");
                ui.add(egui::TextEdit::singleline(&mut self.api_url_draft).desired_width(280.0));
                if ui.button("Apply").clicked() {
                    match validate_api_url(&self.api_url_draft) {
                        Ok(valid) => {
                            self.api_url = valid.clone();
                            self.api_url_draft = valid;
                            self.client = ApiClient::new(self.api_url.clone(), self.api_key.clone());
                            self.refresh_all();
                            self.restart_sse(ctx);
                            self.set_banner("Updated API endpoint and reconnected SSE.", false);
                        }
                        Err(e) => self.set_banner(e, true),
                    }
                }
            });
            ui.horizontal(|ui| {
                ui.label("X-Api-Key (write ops):");
                let changed = ui
                    .add(
                        egui::TextEdit::singleline(&mut self.api_key)
                            .password(true)
                            .desired_width(280.0),
                    )
                    .changed();
                if changed {
                    self.client = ApiClient::new(self.api_url.clone(), self.api_key.clone());
                }
                ui.label(
                    RichText::new("Never logged or persisted to disk.")
                        .size(11.0)
                        .color(theme::TEXT_MUTED),
                );
            });
        });

        ui.add_space(8.0);

        panel_frame(ui, |ui| {
            ui.label(RichText::new("Configurable Alert Thresholds").strong().size(15.0));
            ui.add_space(6.0);
            egui::Grid::new("thresholds_grid")
                .num_columns(2)
                .spacing([18.0, 8.0])
                .show(ui, |ui| {
                    ui.label("CPU High Threshold (%)");
                    ui.add(egui::DragValue::new(&mut self.thresholds.cpu_percent).range(1.0..=100.0).speed(0.5).suffix("%"));
                    ui.end_row();

                    ui.label("Memory High Threshold (%)");
                    ui.add(egui::DragValue::new(&mut self.thresholds.memory_percent).range(1.0..=100.0).speed(0.5).suffix("%"));
                    ui.end_row();

                    ui.label("Max Thermal Threshold (°C)");
                    ui.add(egui::DragValue::new(&mut self.thresholds.temp_celsius).range(20.0..=130.0).speed(0.5).suffix("°C"));
                    ui.end_row();

                    ui.label("Root Disk Threshold (%)");
                    ui.add(egui::DragValue::new(&mut self.thresholds.disk_percent).range(1.0..=100.0).speed(0.5).suffix("%"));
                    ui.end_row();
                });

            ui.add_space(8.0);
            ui.horizontal(|ui| {
                if ui.button("Save Thresholds").clicked() {
                    match self.client.update_thresholds(&self.thresholds) {
                        Ok(saved) => {
                            self.thresholds = saved;
                            self.set_banner("Alert thresholds saved to backend.", false);
                        }
                        Err(e) => self.set_banner(format!("Save failed: {e}"), true),
                    }
                }
                if ui.button("Reload from API").clicked() {
                    match self.client.get_thresholds() {
                        Ok(loaded) => {
                            self.thresholds = loaded;
                            self.set_banner("Loaded current thresholds from API.", false);
                        }
                        Err(e) => self.set_banner(format!("Reload failed: {e}"), true),
                    }
                }
            });
        });

        ui.add_space(8.0);

        panel_frame(ui, |ui| {
            ui.label(RichText::new("Export Telemetry & Alerts (JSON / CSV)").strong().size(15.0));
            ui.add_space(6.0);
            ui.horizontal(|ui| {
                ui.label("Output prefix:");
                ui.add(egui::TextEdit::singleline(&mut self.export_path).desired_width(300.0));
            });
            ui.add_space(6.0);
            ui.horizontal_wrapped(|ui| {
                if ui.button("Export Telemetry JSON").clicked() {
                    let path = PathBuf::from(format!("{}-telemetry.json", self.export_path.trim()));
                    let res = samples_to_json(&self.store.to_vec())
                        .and_then(|body| write_export_file(&path, &body));
                    match res {
                        Ok(()) => self.set_banner(format!("Exported {} samples to {}", self.store.len(), path.display()), false),
                        Err(e) => self.set_banner(e, true),
                    }
                }
                if ui.button("Export Telemetry CSV").clicked() {
                    let path = PathBuf::from(format!("{}-telemetry.csv", self.export_path.trim()));
                    let body = samples_to_csv(&self.store.to_vec());
                    match write_export_file(&path, &body) {
                        Ok(()) => self.set_banner(format!("Exported {} samples to {}", self.store.len(), path.display()), false),
                        Err(e) => self.set_banner(e, true),
                    }
                }
                if ui.button("Export Alerts JSON").clicked() {
                    let path = PathBuf::from(format!("{}-alerts.json", self.export_path.trim()));
                    let res = alerts_to_json(&self.alerts)
                        .and_then(|body| write_export_file(&path, &body));
                    match res {
                        Ok(()) => self.set_banner(format!("Exported {} alerts to {}", self.alerts.len(), path.display()), false),
                        Err(e) => self.set_banner(e, true),
                    }
                }
                if ui.button("Export Alerts CSV").clicked() {
                    let path = PathBuf::from(format!("{}-alerts.csv", self.export_path.trim()));
                    let body = alerts_to_csv(&self.alerts);
                    match write_export_file(&path, &body) {
                        Ok(()) => self.set_banner(format!("Exported {} alerts to {}", self.alerts.len(), path.display()), false),
                        Err(e) => self.set_banner(e, true),
                    }
                }
            });
        });
    }

    fn render_hosts_and_raw(&self, ui: &mut Ui) {
        panel_frame(ui, |ui| {
            ui.label(RichText::new("Known Hosts").strong().size(15.0));
            ui.add_space(4.0);
            if self.hosts.is_empty() {
                ui.label(RichText::new("No hosts reported yet.").color(theme::TEXT_MUTED));
            } else {
                egui::Grid::new("hosts_grid")
                    .striped(true)
                    .spacing([16.0, 6.0])
                    .show(ui, |ui| {
                        for h in ["Host ID", "Hostname", "Kernel", "Cores", "Uptime", "Status"] {
                            ui.label(RichText::new(h).strong().color(theme::TEXT_SECONDARY));
                        }
                        ui.end_row();
                        for host in &self.hosts {
                            ui.label(RichText::new(&host.host_id).monospace());
                            ui.label(&host.hostname);
                            ui.label(RichText::new(&host.kernel_release).monospace());
                            ui.label(host.cpu_count.to_string());
                            ui.label(format_uptime(host.uptime_seconds));
                            ui.colored_label(
                                if host.is_live {
                                    theme::ACCENT_OK
                                } else {
                                    theme::ACCENT_WARN
                                },
                                if host.is_live { "live" } else { "stale" },
                            );
                            ui.end_row();
                        }
                    });
            }
        });

        ui.add_space(8.0);

        panel_frame(ui, |ui| {
            ui.label(RichText::new("Latest Sample JSON Snapshot").strong().size(15.0));
            ui.add_space(4.0);
            if let Some(latest) = self.store.latest() {
                let raw = serde_json::to_string_pretty(latest).unwrap_or_default();
                egui::ScrollArea::vertical().max_height(360.0).show(ui, |ui| {
                    ui.label(RichText::new(raw).monospace().size(11.0).color(theme::TEXT_SECONDARY));
                });
            } else {
                ui.label(RichText::new("No sample available yet.").color(theme::TEXT_MUTED));
            }
        });
    }
}

impl eframe::App for SysPulseApp {
    fn update(&mut self, ctx: &egui::Context, _frame: &mut eframe::Frame) {
        self.drain_sse_events();

        if self.last_refresh.elapsed() >= Duration::from_secs(10) {
            self.refresh_metadata_light();
        }

        egui::TopBottomPanel::top("top_bar")
            .frame(
                Frame::new()
                    .fill(theme::BG_PANEL)
                    .inner_margin(Margin::symmetric(12, 8))
                    .stroke(Stroke::new(1.0_f32, theme::BORDER_SUBTLE)),
            )
            .show(ctx, |ui| {
                self.render_top_bar(ui, ctx);
            });

        egui::TopBottomPanel::bottom("status_bar")
            .frame(
                Frame::new()
                    .fill(theme::BG_PANEL)
                    .inner_margin(Margin::symmetric(12, 5))
                    .stroke(Stroke::new(1.0_f32, theme::BORDER_SUBTLE)),
            )
            .show(ctx, |ui| {
                ui.horizontal(|ui| {
                    if let Some((ref msg, is_err)) = self.status_banner {
                        ui.colored_label(
                            if is_err {
                                theme::ACCENT_CRIT
                            } else {
                                theme::ACCENT_OK
                            },
                            msg,
                        );
                    } else if let Some(ref err) = self.last_error {
                        ui.colored_label(theme::ACCENT_WARN, err);
                    } else {
                        ui.label(
                            RichText::new(format!(
                                "API: {} · {} · {} samples buffered",
                                self.api_url,
                                self.sse_status,
                                self.store.len()
                            ))
                            .size(11.0)
                            .color(theme::TEXT_MUTED),
                        );
                    }
                });
            });

        egui::CentralPanel::default()
            .frame(
                Frame::new()
                    .fill(theme::BG_CANVAS)
                    .inner_margin(Margin::same(12)),
            )
            .show(ctx, |ui| {
                egui::ScrollArea::vertical().show(ui, |ui| match self.tab {
                    Tab::Overview => self.render_overview(ui),
                    Tab::Alerts => self.render_alerts(ui),
                    Tab::Settings => self.render_settings(ui, ctx),
                    Tab::Hosts => self.render_hosts_and_raw(ui),
                });
            });

        ctx.request_repaint_after(Duration::from_millis(1000));
    }
}

fn panel_frame(ui: &mut Ui, add_contents: impl FnOnce(&mut Ui)) {
    Frame::new()
        .fill(theme::BG_PANEL)
        .stroke(Stroke::new(1.0_f32, theme::BORDER_SUBTLE))
        .corner_radius(egui::CornerRadius::same(6))
        .inner_margin(Margin::same(10))
        .show(ui, add_contents);
}

fn kpi_card(ui: &mut Ui, label: &str, value: &str, subtitle: &str, accent: Color32) {
    panel_frame(ui, |ui| {
        ui.set_min_height(66.0);
        ui.label(
            RichText::new(label)
                .size(10.5)
                .color(theme::TEXT_MUTED)
                .strong(),
        );
        ui.label(RichText::new(value).size(22.0).monospace().strong().color(accent));
        ui.label(RichText::new(subtitle).size(10.5).color(theme::TEXT_SECONDARY));
    });
}

fn metric_color(value: f64, threshold: f64) -> Color32 {
    if value >= threshold {
        theme::ACCENT_CRIT
    } else if value >= threshold * 0.85 {
        theme::ACCENT_WARN
    } else {
        theme::ACCENT_OK
    }
}
