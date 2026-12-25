//! HTTP API client and background Server-Sent Events (SSE) listener thread.

use std::io::{BufRead, BufReader};
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::mpsc::Sender;
use std::sync::Arc;
use std::thread::{self, JoinHandle};
use std::time::Duration;

use crate::models::{
    AcknowledgeAlertRequest, AlertEvent, AlertThresholds, HealthResponse, HostSummary,
    TelemetrySample,
};

/// Events pushed from the background SSE listener thread to the UI thread.
#[derive(Debug)]
pub enum StreamEvent {
    /// SSE connection established.
    Connected,
    /// SSE connection dropped with diagnostic message.
    Disconnected(String),
    /// Live telemetry sample received via `event: telemetry`.
    Telemetry(TelemetrySample),
    /// Live alert transition received via `event: alert`.
    Alert(AlertEvent),
}

/// Incremental parser for `text/event-stream` lines.
#[derive(Debug, Default)]
pub struct SseParser {
    event_type: Option<String>,
    data_lines: Vec<String>,
}

impl SseParser {
    /// Feeds one decoded line (without trailing `\n`) into the parser.
    ///
    /// Returns `Some((event_type, data))` whenever a blank line terminates an event frame.
    pub fn push_line(&mut self, line: &str) -> Option<(String, String)> {
        let clean = line.trim_end_matches('\r');
        if clean.is_empty() {
            if self.data_lines.is_empty() {
                self.event_type = None;
                return None;
            }
            let event = self
                .event_type
                .take()
                .unwrap_or_else(|| "message".to_string());
            let data = self.data_lines.join("\n");
            self.data_lines.clear();
            return Some((event, data));
        }

        if clean.starts_with(':') {
            return None;
        }
        if let Some(rest) = clean.strip_prefix("event:") {
            self.event_type = Some(rest.trim_start().to_string());
        } else if let Some(rest) = clean.strip_prefix("data:") {
            self.data_lines.push(rest.trim_start().to_string());
        }
        None
    }
}

/// Handle controlling a running SSE listener thread.
pub struct SseHandle {
    stop: Arc<AtomicBool>,
    join: Option<JoinHandle<()>>,
}

impl SseHandle {
    /// Spawns a reconnecting SSE listener targeting `{api_url}/api/v1/stream`.
    pub fn spawn(
        api_url: String,
        host_filter: Option<String>,
        tx: Sender<StreamEvent>,
        ctx: egui::Context,
    ) -> Self {
        let stop = Arc::new(AtomicBool::new(false));
        let stop_flag = Arc::clone(&stop);

        let join = thread::spawn(move || {
            let mut url = format!("{api_url}/api/v1/stream");
            if let Some(ref host) = host_filter {
                if !host.is_empty() {
                    url.push_str("?hostId=");
                    url.push_str(&percent_encode(host));
                }
            }

            let agent: ureq::Agent = ureq::Agent::config_builder()
                .timeout_connect(Some(Duration::from_secs(5)))
                .timeout_recv_response(Some(Duration::from_secs(20)))
                .http_status_as_error(false)
                .build()
                .into();

            let mut backoff_ms = 500u64;
            while !stop_flag.load(Ordering::Relaxed) {
                match agent
                    .get(&url)
                    .header("Accept", "text/event-stream")
                    .call()
                {
                    Ok(resp) => {
                        let status = resp.status().as_u16();
                        if status != 200 {
                            let _ = tx.send(StreamEvent::Disconnected(format!(
                                "SSE returned HTTP {status}"
                            )));
                            ctx.request_repaint();
                        } else {
                            backoff_ms = 500;
                            let _ = tx.send(StreamEvent::Connected);
                            ctx.request_repaint();

                            let reader = BufReader::new(resp.into_body().into_reader());
                            let mut parser = SseParser::default();
                            for line_res in reader.lines() {
                                if stop_flag.load(Ordering::Relaxed) {
                                    break;
                                }
                                match line_res {
                                    Ok(line) => {
                                        if let Some((ev, data)) = parser.push_line(&line) {
                                            match ev.as_str() {
                                                "telemetry" => {
                                                    if let Ok(sample) =
                                                        serde_json::from_str::<TelemetrySample>(
                                                            &data,
                                                        )
                                                    {
                                                        let _ = tx
                                                            .send(StreamEvent::Telemetry(sample));
                                                        ctx.request_repaint();
                                                    }
                                                }
                                                "alert" => {
                                                    if let Ok(alert) =
                                                        serde_json::from_str::<AlertEvent>(&data)
                                                    {
                                                        let _ = tx.send(StreamEvent::Alert(alert));
                                                        ctx.request_repaint();
                                                    }
                                                }
                                                _ => {}
                                            }
                                        }
                                    }
                                    Err(err) => {
                                        let _ = tx.send(StreamEvent::Disconnected(format!(
                                            "SSE read interrupted: {err}"
                                        )));
                                        ctx.request_repaint();
                                        break;
                                    }
                                }
                            }
                        }
                    }
                    Err(err) => {
                        let _ = tx.send(StreamEvent::Disconnected(format!(
                            "SSE connect error: {err}"
                        )));
                        ctx.request_repaint();
                    }
                }

                if stop_flag.load(Ordering::Relaxed) {
                    break;
                }
                let mut waited = 0u64;
                while waited < backoff_ms && !stop_flag.load(Ordering::Relaxed) {
                    thread::sleep(Duration::from_millis(100));
                    waited += 100;
                }
                backoff_ms = (backoff_ms * 2).min(5_000);
            }
        });

        Self {
            stop,
            join: Some(join),
        }
    }

    /// Signals the background SSE thread to stop (non-blocking drop).
    pub fn signal_stop(&self) {
        self.stop.store(true, Ordering::Relaxed);
    }
}

impl Drop for SseHandle {
    fn drop(&mut self) {
        self.stop.store(true, Ordering::Relaxed);
        let _ = self.join.take();
    }
}

/// Synchronous REST client for `SysPulse.Api`.
#[derive(Clone)]
pub struct ApiClient {
    agent: ureq::Agent,
    base_url: String,
    api_key: String,
}

impl ApiClient {
    /// Creates a new API client targeting `base_url` with optional `X-Api-Key`.
    pub fn new(base_url: String, api_key: String) -> Self {
        let agent: ureq::Agent = ureq::Agent::config_builder()
            .timeout_global(Some(Duration::from_secs(6)))
            .http_status_as_error(false)
            .build()
            .into();
        Self {
            agent,
            base_url: base_url.trim_end_matches('/').to_string(),
            api_key,
        }
    }

    /// Checks `GET /health`.
    pub fn get_health(&self) -> Result<HealthResponse, String> {
        self.get_json(&format!("{}/health", self.base_url))
    }

    /// Lists known hosts via `GET /api/v1/hosts`.
    pub fn get_hosts(&self) -> Result<Vec<HostSummary>, String> {
        self.get_json(&format!("{}/api/v1/hosts", self.base_url))
    }

    /// Fetches downsampled history via `GET /api/v1/metrics/history`.
    pub fn get_history(
        &self,
        window: &str,
        max_points: usize,
        host_id: Option<&str>,
    ) -> Result<Vec<TelemetrySample>, String> {
        let mut url = format!(
            "{}/api/v1/metrics/history?window={}&maxPoints={max_points}",
            self.base_url,
            percent_encode(window)
        );
        if let Some(host) = host_id {
            if !host.is_empty() {
                url.push_str("&hostId=");
                url.push_str(&percent_encode(host));
            }
        }
        self.get_json(&url)
    }

    /// Lists alert events via `GET /api/v1/alerts`.
    pub fn get_alerts(&self, status: &str, limit: usize) -> Result<Vec<AlertEvent>, String> {
        let url = format!(
            "{}/api/v1/alerts?status={}&limit={limit}",
            self.base_url,
            percent_encode(status)
        );
        self.get_json(&url)
    }

    /// Acknowledges an active alert via `POST /api/v1/alerts/{id}/ack`.
    pub fn acknowledge_alert(
        &self,
        alert_id: &str,
        operator: Option<&str>,
    ) -> Result<AlertEvent, String> {
        let url = format!(
            "{}/api/v1/alerts/{}/ack",
            self.base_url,
            percent_encode(alert_id)
        );
        let body = AcknowledgeAlertRequest {
            acknowledged_by: operator
                .map(str::trim)
                .filter(|s| !s.is_empty())
                .map(str::to_string),
        };
        let mut req = self.agent.post(&url);
        if !self.api_key.is_empty() {
            req = req.header("X-Api-Key", &self.api_key);
        }
        let resp = req
            .send_json(&body)
            .map_err(|e| format!("ack request failed: {e}"))?;
        parse_response_json(resp)
    }

    /// Resolves an active or acknowledged alert via `POST /api/v1/alerts/{id}/resolve`.
    pub fn resolve_alert(&self, alert_id: &str) -> Result<AlertEvent, String> {
        let url = format!(
            "{}/api/v1/alerts/{}/resolve",
            self.base_url,
            percent_encode(alert_id)
        );
        let mut req = self.agent.post(&url);
        if !self.api_key.is_empty() {
            req = req.header("X-Api-Key", &self.api_key);
        }
        let resp = req
            .send_empty()
            .map_err(|e| format!("resolve request failed: {e}"))?;
        parse_response_json(resp)
    }

    /// Reads core alert thresholds via `GET /api/v1/thresholds`.
    pub fn get_thresholds(&self) -> Result<AlertThresholds, String> {
        self.get_json(&format!("{}/api/v1/thresholds", self.base_url))
    }

    /// Updates core alert thresholds via `PUT /api/v1/thresholds`.
    pub fn update_thresholds(
        &self,
        thresholds: &AlertThresholds,
    ) -> Result<AlertThresholds, String> {
        thresholds.validate()?;
        let url = format!("{}/api/v1/thresholds", self.base_url);
        let mut req = self.agent.put(&url);
        if !self.api_key.is_empty() {
            req = req.header("X-Api-Key", &self.api_key);
        }
        let resp = req
            .send_json(thresholds)
            .map_err(|e| format!("threshold update failed: {e}"))?;
        parse_response_json(resp)
    }

    fn get_json<T: serde::de::DeserializeOwned>(&self, url: &str) -> Result<T, String> {
        let resp = self
            .agent
            .get(url)
            .call()
            .map_err(|e| format!("request failed: {e}"))?;
        parse_response_json(resp)
    }
}

fn parse_response_json<T: serde::de::DeserializeOwned>(
    mut resp: ureq::http::Response<ureq::Body>,
) -> Result<T, String> {
    let status = resp.status().as_u16();
    let text = resp
        .body_mut()
        .read_to_string()
        .map_err(|e| format!("failed to read HTTP body: {e}"))?;
    if !(200..300).contains(&status) {
        if let Ok(val) = serde_json::from_str::<serde_json::Value>(&text) {
            if let Some(msg) = val.get("error").and_then(|v| v.as_str()) {
                return Err(format!("HTTP {status}: {msg}"));
            }
        }
        return Err(format!("HTTP {status}"));
    }
    serde_json::from_str(&text).map_err(|e| format!("invalid JSON response: {e}"))
}

fn percent_encode(input: &str) -> String {
    let mut out = String::with_capacity(input.len());
    for byte in input.bytes() {
        match byte {
            b'A'..=b'Z' | b'a'..=b'z' | b'0'..=b'9' | b'-' | b'_' | b'.' | b'~' => {
                out.push(byte as char);
            }
            other => {
                out.push('%');
                out.push(hex_digit(other >> 4));
                out.push(hex_digit(other & 0x0F));
            }
        }
    }
    out
}

fn hex_digit(nibble: u8) -> char {
    match nibble {
        0..=9 => (b'0' + nibble) as char,
        10..=15 => (b'A' + (nibble - 10)) as char,
        _ => '0',
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn sse_parser_handles_heartbeats_events_and_multiline_data() {
        let mut p = SseParser::default();
        assert_eq!(p.push_line(": connected"), None);
        assert_eq!(p.push_line(""), None);
        assert_eq!(p.push_line("event: telemetry"), None);
        assert_eq!(p.push_line("data: {\"a\":1,"), None);
        assert_eq!(p.push_line("data: \"b\":2}"), None);
        assert_eq!(
            p.push_line(""),
            Some(("telemetry".to_string(), "{\"a\":1,\n\"b\":2}".to_string()))
        );
        assert_eq!(p.push_line(": ping"), None);
        assert_eq!(p.push_line(""), None);
    }

    #[test]
    fn percent_encodes_reserved_chars() {
        assert_eq!(percent_encode("host 1/a&b"), "host%201%2Fa%26b");
        assert_eq!(percent_encode("node-01.local"), "node-01.local");
    }
}
