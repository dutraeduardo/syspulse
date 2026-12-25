//! Binary entry point for `syspulse-desktop`.

#![forbid(unsafe_code)]

use std::env;

use syspulse_desktop::app::SysPulseApp;
use syspulse_desktop::config::DesktopConfig;

fn main() -> eframe::Result<()> {
    let config = match DesktopConfig::from_env_and_args(env::args()) {
        Ok(cfg) => cfg,
        Err(err) => {
            eprintln!("syspulse-desktop configuration error: {err}");
            std::process::exit(2);
        }
    };

    let options = eframe::NativeOptions {
        viewport: egui::ViewportBuilder::default()
            .with_title("syspulse-desktop — Real-time Observability Console")
            .with_inner_size([1280.0, 820.0])
            .with_min_inner_size([900.0, 560.0]),
        ..Default::default()
    };

    eframe::run_native(
        "syspulse-desktop",
        options,
        Box::new(move |cc| Ok(Box::new(SysPulseApp::new(cc, config)))),
    )
}
