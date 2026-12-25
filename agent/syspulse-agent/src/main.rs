//! CLI entry point for the `syspulse-agent` Linux telemetry collector.

use std::env;
use std::io::{self, Write};
use std::process::ExitCode;
use std::thread;
use std::time::{Duration, Instant};

use syspulse_agent::buffer::RingBuffer;
use syspulse_agent::collectors::SystemCollector;
use syspulse_agent::config::{help_text, AgentConfig, CliAction};
use syspulse_agent::json::serialize_sample;
use syspulse_agent::transport::{next_backoff, post_json, HttpTarget};

const VERSION: &str = env!("CARGO_PKG_VERSION");

fn main() -> ExitCode {
    let action = match AgentConfig::from_args(env::args().skip(1)) {
        Ok(a) => a,
        Err(err) => {
            eprintln!("syspulse-agent error: {err}");
            eprintln!("Run with --help for usage.");
            return ExitCode::from(2);
        }
    };

    match action {
        CliAction::PrintHelp => {
            print!("{}", help_text());
            ExitCode::SUCCESS
        }
        CliAction::PrintVersion => {
            println!("syspulse-agent {VERSION}");
            ExitCode::SUCCESS
        }
        CliAction::Run(cfg) => match run_agent(cfg) {
            Ok(()) => ExitCode::SUCCESS,
            Err(err) => {
                eprintln!("syspulse-agent fatal: {err}");
                ExitCode::FAILURE
            }
        },
    }
}

fn run_agent(cfg: AgentConfig) -> Result<(), String> {
    let target = if cfg.stdout {
        None
    } else {
        Some(HttpTarget::parse(&cfg.endpoint).map_err(|e| e.to_string())?)
    };

    let mut collector = SystemCollector::new().map_err(|e| format!("init collector: {e}"))?;
    let mut ring: RingBuffer<String> = RingBuffer::new(cfg.buffer_capacity);
    let mut backoff = Duration::from_secs(1);
    let mut next_retry_at: Option<Instant> = None;

    let initial_sleep = if cfg.once {
        Duration::from_millis(250)
    } else {
        Duration::from_millis(cfg.interval_ms)
    };
    thread::sleep(initial_sleep);

    loop {
        let tick_start = Instant::now();
        let sample = collector
            .sample()
            .map_err(|e| format!("collect sample: {e}"))?;
        let payload = serialize_sample(&sample);

        if cfg.stdout {
            let mut stdout = io::stdout().lock();
            writeln!(stdout, "{payload}").map_err(|e| format!("stdout write: {e}"))?;
            stdout.flush().map_err(|e| format!("stdout flush: {e}"))?;
        } else if let Some(ref endpoint) = target {
            ring.push(payload);
            let can_attempt = next_retry_at.map_or(true, |when| Instant::now() >= when);
            if can_attempt {
                match drain_buffer(&mut ring, endpoint, cfg.api_key.as_deref()) {
                    Ok(()) => {
                        backoff = Duration::from_secs(1);
                        next_retry_at = None;
                    }
                    Err(err) => {
                        eprintln!(
                            "syspulse-agent warn: delivery failed ({err}); buffered={}/{} dropped={} retry_in={}s",
                            ring.len(),
                            ring.capacity(),
                            ring.dropped_total(),
                            backoff.as_secs()
                        );
                        next_retry_at = Some(Instant::now() + backoff);
                        backoff = next_backoff(backoff);
                    }
                }
            }
        }

        if cfg.once {
            break;
        }

        let interval = Duration::from_millis(cfg.interval_ms);
        let elapsed = tick_start.elapsed();
        if let Some(remaining) = interval.checked_sub(elapsed) {
            thread::sleep(remaining);
        }
    }

    Ok(())
}

fn drain_buffer(
    ring: &mut RingBuffer<String>,
    target: &HttpTarget,
    api_key: Option<&str>,
) -> Result<(), String> {
    while let Some(oldest) = ring.peek() {
        post_json(target, oldest, api_key).map_err(|e| e.to_string())?;
        let _ = ring.pop();
    }
    Ok(())
}
