//! Dark observability palette and `egui` theme matching `syspulse` visual identity.

use egui::{Color32, CornerRadius, Stroke, Visuals};

/// Main canvas background (`#09090b`).
pub const BG_CANVAS: Color32 = Color32::from_rgb(0x09, 0x09, 0x0b);
/// Panel background (`#111114`).
pub const BG_PANEL: Color32 = Color32::from_rgb(0x11, 0x11, 0x14);
/// Elevated card/input background (`#17171c`).
pub const BG_ELEVATED: Color32 = Color32::from_rgb(0x17, 0x17, 0x1c);
/// Subtle panel border (`#222228`).
pub const BORDER_SUBTLE: Color32 = Color32::from_rgb(0x22, 0x22, 0x28);
/// Strong border (`#2e2e36`).
pub const BORDER_STRONG: Color32 = Color32::from_rgb(0x2e, 0x2e, 0x36);
/// Primary text (`#ececf1`).
pub const TEXT_PRIMARY: Color32 = Color32::from_rgb(0xec, 0xec, 0xf1);
/// Secondary text (`#a1a1aa`).
pub const TEXT_SECONDARY: Color32 = Color32::from_rgb(0xa1, 0xa1, 0xaa);
/// Muted text (`#71717a`).
pub const TEXT_MUTED: Color32 = Color32::from_rgb(0x71, 0x71, 0x7a);

/// Healthy / OK accent (`#10b981`).
pub const ACCENT_OK: Color32 = Color32::from_rgb(0x10, 0xb9, 0x81);
/// Warning accent (`#f59e0b`).
pub const ACCENT_WARN: Color32 = Color32::from_rgb(0xf5, 0x9e, 0x0b);
/// Critical accent (`#ef4444`).
pub const ACCENT_CRIT: Color32 = Color32::from_rgb(0xef, 0x44, 0x44);
/// Receive / CPU / cyan accent (`#38bdf8`).
pub const ACCENT_CYAN: Color32 = Color32::from_rgb(0x38, 0xbd, 0xf8);
/// Transmit / purple accent (`#a78bfa`).
pub const ACCENT_VIOLET: Color32 = Color32::from_rgb(0xa7, 0x8b, 0xfa);

/// Installs the dark observability theme into the `egui::Context`.
pub fn apply_theme(ctx: &egui::Context) {
    let mut visuals = Visuals::dark();
    visuals.panel_fill = BG_CANVAS;
    visuals.window_fill = BG_PANEL;
    visuals.extreme_bg_color = BG_ELEVATED;
    visuals.faint_bg_color = BG_PANEL;
    visuals.widgets.noninteractive.bg_fill = BG_PANEL;
    visuals.widgets.noninteractive.bg_stroke = Stroke::new(1.0_f32, BORDER_SUBTLE);
    visuals.widgets.noninteractive.fg_stroke = Stroke::new(1.0_f32, TEXT_PRIMARY);
    visuals.widgets.inactive.bg_fill = BG_ELEVATED;
    visuals.widgets.inactive.bg_stroke = Stroke::new(1.0_f32, BORDER_STRONG);
    visuals.widgets.inactive.corner_radius = CornerRadius::same(4);
    visuals.widgets.hovered.bg_fill = Color32::from_rgb(0x22, 0x22, 0x2a);
    visuals.widgets.hovered.bg_stroke = Stroke::new(1.0_f32, ACCENT_CYAN);
    visuals.widgets.active.bg_fill = Color32::from_rgb(0x1f, 0x29, 0x37);
    visuals.selection.bg_fill = Color32::from_rgb(0x0c, 0x4a, 0x6e);
    visuals.selection.stroke = Stroke::new(1.0_f32, ACCENT_CYAN);
    ctx.set_visuals(visuals);
}
