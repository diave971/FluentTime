use std::collections::{BTreeMap, HashMap};
use std::path::{Path, PathBuf};
use std::sync::{OnceLock, RwLock};
use std::time::{SystemTime, UNIX_EPOCH};

use fluenttime_core::achievements::{self, ACHIEVEMENTS, AchievementKind};
use fluenttime_core::config::{
    AccentMode, AppLimit, BackdropMode, ClockTime, Config, KeyboardLayout, Language,
    MAX_RECENT_ACCENT_COLORS, ThemeMode, normalize_hex_color, normalize_recent_accent_colors,
};
use fluenttime_core::convert;
use fluenttime_core::daytime::{self, DayStart, TimeZone};
use fluenttime_core::i18n::{
    Locale, format_count_in, format_date_range, format_date_with_weekday, format_distance_in,
    format_duration_in, format_full_date, format_month_axis, format_month_day,
    format_short_duration_in, format_year_month, format_zero_duration_in, weekday_short,
};
use fluenttime_core::ipc::{self, DaemonStatus, LiveDelta, PauseFor, Request, Response};
use fluenttime_core::model::{AppId, AppInfo, DaySummary, FocusSpan, InputCounts, TimeRange};
use fluenttime_core::notifications as nk;
use fluenttime_core::reminder::{ReminderKind, ReminderState, SnoozeKind};
use fluenttime_core::report as core_report;
use fluenttime_core::{Db, paths, stats};
use serde::{Deserialize, Serialize};
use time::{Date, Duration, Month};

use crate::autostart;
use crate::envelope::FfiEnvelope;
use crate::l10n::{self, Msg};
use crate::pipe_client::{self, DEFAULT_TIMEOUT};

static DATA_DIR: OnceLock<RwLock<PathBuf>> = OnceLock::new();

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct InitCoreResult {
    pub data_dir: String,
    pub db_exists: bool,
    pub initialized: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct DaemonStatusDto {
    pub running: bool,
    pub pid: u32,
    pub paused: bool,
    pub paused_until: Option<i64>,
    pub pause_status_text: String,
    pub last_flush: Option<i64>,
    pub last_flush_label: Option<String>,
    pub version: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct TimelineSegmentDto {
    pub app_id: i64,
    pub app_name: String,
    pub color_index: i32,
    pub start_ratio: f64,
    pub end_ratio: f64,
    pub start_label: String,
    pub end_label: String,
    pub secs: i64,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct AppUsageRowDto {
    pub app_id: i64,
    pub name: String,
    pub exe_name: String,
    pub category: String,
    pub icon_path: Option<String>,
    pub color_index: i32,
    pub secs: i64,
    pub duration_text: String,
    pub share: f64,
    pub trend_secs: Vec<i64>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct DayBarDto {
    pub day: String,
    pub label: String,
    pub secs: i64,
    pub duration_text: String,
    pub is_today: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct InputSummaryDto {
    pub keys: i64,
    pub keys_text: String,
    pub clicks: i64,
    pub clicks_text: String,
    pub lclick: i64,
    pub rclick: i64,
    pub mclick: i64,
    pub scroll: i64,
    pub mouse_mm: i64,
    pub mouse_distance_text: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct WidgetAppRowDto {
    pub app_id: i64,
    pub name: String,
    pub exe_name: String,
    pub icon_path: Option<String>,
    pub category_label: String,
    pub category_color_index: i32,
    pub color_index: i32,
    pub secs: i64,
    pub duration_text: String,
    pub short_duration_text: String,
    pub share: f64,
    pub share_percent: u32,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct WidgetCategoryRowDto {
    pub key: String,
    pub label: String,
    pub color_index: i32,
    pub secs: i64,
    pub duration_text: String,
    pub short_duration_text: String,
    pub share: f64,
    pub share_percent: u32,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct WidgetHourlySegDto {
    pub color_index: i32,
    pub secs: i64,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct WidgetHourlySlotDto {
    pub hour: u8,
    pub total_secs: i64,
    pub segments: Vec<WidgetHourlySegDto>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct WidgetTrendDayDto {
    pub day: String,
    pub label: String,
    pub secs: i64,
    pub duration_text: String,
    pub short_duration_text: String,
    pub ratio: f64,
    pub is_today: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct WidgetHeatRowDto {
    pub label: String,
    pub today_col: i32,
    pub levels: [i32; 7],
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct WidgetTrendsDto {
    pub daily_avg_secs: i64,
    pub daily_avg_text: String,
    pub daily_avg_short_text: String,
    pub avg_ratio: f64,
    pub week_total_text: String,
    pub week_delta_text: Option<String>,
    pub peak_hour_label: String,
    pub streak_days: i64,
    pub streak_text: String,
    pub total_days_text: String,
    pub heatmap_28d: Vec<WidgetHeatRowDto>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct WidgetShortcutDto {
    pub combo: String,
    pub count: i64,
    pub count_text: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct WidgetKeyboardDto {
    pub keys_delta_text: Option<String>,
    pub lclick_text: String,
    pub rclick_text: String,
    pub scroll_text: String,
    pub peak_hour_text: String,
    pub hourly_keys: Vec<i64>,
    pub ansi_heat_levels: Vec<u8>,
    pub top_shortcuts: Vec<WidgetShortcutDto>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct WidgetLabelsDto {
    pub app_title: String,
    pub today_heading: String,
    pub today_short_heading: String,
    pub yesterday_heading: String,
    pub yesterday_short_heading: String,
    pub toggle_day_tooltip: String,
    pub toggle_view_tooltip: String,
    pub avg_short_tab: String,
    pub total_short_tab: String,
    pub heatmap_short_tab: String,
    pub hourly_short_tab: String,
    pub view_all_label: String,
    pub keys_label: String,
    pub clicks_label: String,
    pub mouse_label: String,
    pub top_apps_heading: String,
    pub trend_heading: String,
    pub empty_today_text: String,
    pub updated_prefix: String,
    pub refresh_action: String,
    pub pause_action: String,
    pub resume_action: String,
    pub start_daemon_action: String,
    pub open_app_action: String,
    pub status_recording_short: String,
    pub status_paused_short: String,
    pub status_offline_short: String,
    pub active_apps_label: String,
    pub top_category_label: String,
    pub longest_app_label: String,
    pub categories_heading: String,
    pub daily_avg_label: String,
    pub vs_last_week_label: String,
    pub streak_label: String,
    pub peak_hour_label: String,
    pub heatmap_28d_heading: String,
    pub week_categories_heading: String,
    pub less_label: String,
    pub more_label: String,
    pub lclick_label: String,
    pub rclick_label: String,
    pub scroll_label: String,
    pub hourly_keys_heading: String,
    pub key_heatmap_heading: String,
    pub shortcuts_heading: String,
    pub privacy_keys_note: String,
    pub hour_ticks: [String; 4],
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct WidgetSummaryDto {
    pub locale: String,
    pub day: String,
    pub day_offset: i32,
    pub is_today: bool,
    pub date_label: String,
    pub updated_at_label: String,
    pub screen_secs: i64,
    pub screen_duration_text: String,
    pub screen_short_duration_text: String,
    pub yesterday_same_time_secs: Option<i64>,
    pub delta_secs: Option<i64>,
    pub delta_text: Option<String>,
    pub active_app_count: usize,
    pub input: InputSummaryDto,
    pub top_apps: Vec<WidgetAppRowDto>,
    pub categories: Vec<WidgetCategoryRowDto>,
    pub hourly_bars: Vec<WidgetHourlySlotDto>,
    pub trend_7d: Vec<WidgetTrendDayDto>,
    pub trends: WidgetTrendsDto,
    pub keyboard: WidgetKeyboardDto,
    pub daemon: DaemonStatusDto,
    pub labels: WidgetLabelsDto,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct HomeEchoBackDto {
    pub day: String,
    pub date_label: String,
    pub duration_text: String,
    pub top_app_name: Option<String>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct HomeSummaryDto {
    pub day: String,
    pub date_label: String,
    pub screen_secs: i64,
    pub screen_duration_text: String,
    pub yesterday_same_time_secs: Option<i64>,
    pub delta_secs: Option<i64>,
    pub delta_text: Option<String>,
    pub delta_compact_text: Option<String>,
    pub days_recorded: i64,
    pub day_start_hour: u8,
    pub day_start_minute: u8,
    pub timeline: Vec<TimelineSegmentDto>,
    pub input: InputSummaryDto,
    pub keys_convert_text: String,
    pub clicks_convert_text: String,
    pub mouse_convert_text: String,
    pub top_apps: Vec<AppUsageRowDto>,
    pub week_days: Vec<DayBarDto>,
    pub week_total_text: String,
    pub week_avg_text: String,
    pub week_peak_text: Option<String>,
    pub last_week_same_day: Option<HomeEchoBackDto>,
    pub sedentary_enabled: bool,
    pub sedentary_minutes: u32,
    pub eye_enabled: bool,
    pub eye_minutes: u32,
    pub app_limits: Vec<AppLimitItemDto>,
    pub weekly_report_available: bool,
    pub weekly_report_label: String,
    pub intro_dismissed: bool,
    pub daemon: DaemonStatusDto,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct StackedBarSegmentDto {
    pub app_id: i64,
    pub app_name: String,
    pub color_index: i32,
    pub secs: i64,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct StackedDayDto {
    pub day: String,
    pub label: String,
    pub total_secs: i64,
    pub duration_text: String,
    pub is_today: bool,
    pub segments: Vec<StackedBarSegmentDto>,
    pub other_secs: i64,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct HeatDayDto {
    pub day: String,
    pub day_of_month: u8,
    pub weekday: u8, // 0 = Mon .. 6 = Sun
    pub secs: i64,
    pub duration_text: String,
    pub level: u8, // 0..=4
    pub is_today: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct ScreenPeriodDto {
    pub mode: String, // "day" | "week" | "month"
    pub anchor: String,
    pub first_day: String,
    pub last_day: String,
    pub range_label: String,
    pub can_go_next: bool,
    pub total_secs: i64,
    pub total_duration_text: String,
    pub daily_avg_secs: i64,
    pub daily_avg_text: String,
    pub prev_secs: i64,
    pub prev_duration_text: String,
    pub delta_secs: i64,
    pub delta_text: Option<String>,
    pub day_start_hour: u8,
    pub day_start_minute: u8,
    pub day_timeline: Vec<TimelineSegmentDto>,
    pub stacked_days: Vec<StackedDayDto>,
    pub month_heatmap: Vec<HeatDayDto>,
    pub apps: Vec<AppUsageRowDto>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct AppDetailDto {
    pub app_id: i64,
    pub anchor: String,
    pub range_label: String,
    pub can_go_next: bool,
    pub day_start_hour: u8,
    pub day_start_minute: u8,
    pub name: String,
    pub exe_name: String,
    pub exe_path: String,
    pub category: String,
    pub icon_path: Option<String>,
    pub color_index: i32,
    pub excluded: bool,
    pub allowlist_enabled: bool,
    pub limit_enabled: bool,
    pub limit_minutes: u32,
    pub first_seen_label: Option<String>,
    pub total_secs: i64,
    pub total_duration_text: String,
    pub period_share: f64,
    pub longest_focus_secs: i64,
    pub longest_focus_text: String,
    pub longest_focus_at_label: Option<String>,
    pub input: InputSummaryDto,
    pub daily: Vec<DayBarDto>,
    pub hourly_secs: Vec<i64>, // 长度 24
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct KeyHeatDto {
    pub vk: u16,
    pub label: String,
    pub count: i64,
    pub count_text: String,
    pub share: f64,
    pub level: u8, // 0..=4
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct ShortcutRowDto {
    pub combo: String,
    pub count: i64,
    pub count_text: String,
    pub share: f64,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct AppInputRowDto {
    pub app_id: i64,
    pub name: String,
    pub exe_name: String,
    pub icon_path: Option<String>,
    pub color_index: i32,
    pub keys: i64,
    pub keys_text: String,
    pub clicks: i64,
    pub clicks_text: String,
    pub scroll: i64,
    pub mouse_mm: i64,
    pub mouse_distance_text: String,
    pub key_share: f64,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct KeyboardPeriodDto {
    pub mode: String,            // "day" | "week" | "month"
    pub keyboard_layout: String, // "full104" | "tkl87" | "jis109"
    pub anchor: String,
    pub first_day: String,
    pub last_day: String,
    pub range_label: String,
    pub can_go_next: bool,
    pub input: InputSummaryDto,
    pub daily_avg_keys: i64,
    pub daily_avg_keys_text: String,
    pub prev_keys: i64,
    pub keys_delta_text: Option<String>,
    pub prev_clicks: i64,
    pub clicks_delta_text: Option<String>,
    pub prev_mouse_mm: i64,
    pub mouse_delta_text: Option<String>,
    pub scroll_distance_text: String,
    pub keys_convert_text: String,
    pub mouse_convert_text: String,
    pub scroll_convert_text: String,
    pub top_key_label: Option<String>,
    pub top_key_count: i64,
    pub top_key_count_text: Option<String>,
    pub peak_hour: Option<u8>,
    pub peak_hour_keys: i64,
    pub total_shortcuts: i64,
    pub total_shortcuts_text: String,
    pub keys: Vec<KeyHeatDto>,
    pub shortcuts: Vec<ShortcutRowDto>,
    pub hourly_keys: Vec<i64>, // 长度 24
    pub app_inputs: Vec<AppInputRowDto>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct KnownAppDto {
    pub app_id: i64,
    pub name: String,
    pub exe_name: String,
    pub icon_path: Option<String>,
    pub excluded: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct AppearanceDto {
    pub theme: String,       // "system" | "light" | "dark"
    pub language: String,    // "system" | "zh-CN" | "zh-TW" | "en-US" | "ja-JP" | "ko-KR" | "ru-RU"
    pub backdrop: String,    // "mica" | "mica_alt" | "acrylic" | "acrylic_thin" | "none"
    pub accent_mode: String, // "system" | "manual"
    pub accent_color: Option<String>,
    pub recent_accent_colors: Vec<String>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct SettingsDto {
    pub theme: String,           // "system" | "light" | "dark"
    pub keyboard_layout: String, // "full104" | "tkl87" | "jis109"
    pub language: String, // "system" | "zh-CN" | "zh-TW" | "en-US" | "ja-JP" | "ko-KR" | "ru-RU"
    pub backdrop: String, // "mica" | "mica_alt" | "acrylic" | "acrylic_thin" | "none"
    pub accent_mode: String, // "system" | "manual"
    pub accent_color: Option<String>,
    pub recent_accent_colors: Vec<String>,
    pub day_start_hour: u8,
    pub day_start_minute: u8,
    pub utc_offset_minutes: Option<i32>,
    pub idle_minutes: u32,
    pub allowlist_enabled: bool,
    pub excluded_apps: Vec<String>,
    pub allowed_apps: Vec<String>,
    pub known_apps: Vec<KnownAppDto>,
    pub autostart_enabled: bool,
    pub autostart_available: bool,
    pub daemon: DaemonStatusDto,
    pub data_dir: String,
    pub db_size_bytes: u64,
    pub schema_version: i64,
    pub version: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct SettingsSaveResultDto {
    pub saved: bool,
    pub daemon_synced: bool,
    pub warning: Option<String>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct AutostartResultDto {
    pub enabled: bool,
    pub available: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct ExportResultDto {
    pub output_path: String,
    pub format: String,
    pub file_count: usize,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct ClearAllResultDto {
    pub cleared: bool,
    pub daemon_reset: bool,
    pub warning: Option<String>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct SedentaryConfigDto {
    pub enabled: bool,
    pub minutes: u32,
    pub break_minutes: u32,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct EyeCareConfigDto {
    pub enabled: bool,
    pub interval_minutes: u32,
    pub look_away_secs: u32,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct LateNightConfigDto {
    pub enabled: bool,
    pub after: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct AppLimitItemDto {
    pub exe_name: String,
    pub display_name: String,
    pub app_id: Option<i64>,
    pub icon_path: Option<String>,
    pub color_index: i32,
    pub minutes_per_day: u32,
    pub limit_text: String,
    pub enabled: bool,
    pub excluded_by_filter: bool,
    pub used_secs: i64,
    pub used_text: String,
    pub ratio: f64,
    pub percent: u32,
    pub reached_80: bool,
    pub reached_100: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct DndConfigDto {
    pub when_fullscreen: bool,
    pub follow_focus_assist: bool,
    pub quiet_hours: bool,
    pub quiet_start: String,
    pub quiet_end: String,
    pub max_defer_minutes: u32,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct RitualsConfigDto {
    pub morning: bool,
    pub wrap_up: bool,
    pub wrap_up_after: String,
    pub weekly_report: bool,
    pub milestones: bool,
    pub recap_missed_wrap_up: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct QueuedReminderDto {
    pub state: String, // "snoozed" | "deferred"
    pub kind: String,
    pub label: String,
    pub detail: String,
    pub due_ts: i64,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct NotificationLogItemDto {
    pub ts: i64,
    pub kind: String,
    pub category: String, // "health" | "app_limit" | "ritual" | "milestone" | "system"
    pub kind_label: String,
    pub title: String,
    pub body: String,
    pub time_label: String,
    pub is_today: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct NotificationsOverviewDto {
    pub sedentary: SedentaryConfigDto,
    pub eye: EyeCareConfigDto,
    pub late_night: LateNightConfigDto,
    pub app_limits: Vec<AppLimitItemDto>,
    pub dnd: DndConfigDto,
    pub rituals: RitualsConfigDto,
    pub in_quiet_hours: bool,
    pub day_start_label: String,
    pub today_notification_count: usize,
    pub total_notification_count: usize,
    pub queued: Vec<QueuedReminderDto>,
    pub history: Vec<NotificationLogItemDto>,
    pub known_apps: Vec<KnownAppDto>,
    pub daemon: DaemonStatusDto,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct AppLimitConfigInput {
    pub exe_name: String,
    pub minutes_per_day: u32,
    pub enabled: bool,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct NotificationsSaveRequest {
    pub sedentary: SedentaryConfigDto,
    pub eye: EyeCareConfigDto,
    pub late_night: LateNightConfigDto,
    pub app_limits: Vec<AppLimitConfigInput>,
    pub dnd: DndConfigDto,
    pub rituals: RitualsConfigDto,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct NotificationTestResultDto {
    pub sent: bool,
    pub message: String,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct ClearHistoryResultDto {
    pub cleared_count: usize,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct AchievementItemDto {
    pub id: String,
    pub name: String,
    pub description: String,
    pub kind: String, // "cumulative" | "moment" | "habit" | "hidden"
    pub kind_label: String,
    pub progress: i64,
    pub target: i64,
    pub unit: String,
    pub progress_text: String,
    pub target_text: String,
    pub fraction: f64,
    pub percent: u32,
    pub unlocked: bool,
    pub masked: bool,
    pub unlocked_at: Option<i64>,
    pub unlocked_date_label: Option<String>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct AchievementsOverviewDto {
    pub total_count: usize,
    pub unlocked_count: usize,
    pub hidden_total: usize,
    pub hidden_unlocked: usize,
    pub days_recorded: i64,
    pub items: Vec<AchievementItemDto>,
    pub pending_celebrations: Vec<AchievementItemDto>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct ReportOverviewDto {
    pub kind: String, // "week" | "month" | "year"
    pub title: String,
    pub first_day: String,
    pub last_day: String,
    pub year_open: bool,
    pub has_data: bool,
    pub total_secs: i64,
    pub total_duration_text: String,
    pub daily_avg_text: String,
    pub active_days: usize,
    pub delta_text: Option<String>,
    pub busiest_day_label: Option<String>,
    pub busiest_day_duration: Option<String>,
    pub latest_use_label: Option<String>,
    pub longest_focus_app: Option<String>,
    pub longest_focus_duration: Option<String>,
    pub input: InputSummaryDto,
    pub top_key_label: Option<String>,
    pub top_key_count_text: Option<String>,
    pub top_shortcut_combo: Option<String>,
    pub top_shortcut_count_text: Option<String>,
    pub mouse_line: String,
    pub summary_line: String,
    pub top_apps: Vec<AppUsageRowDto>,
    pub daily: Vec<DayBarDto>,
}

#[derive(Debug, Deserialize)]
struct ToggleAppRuleRequest {
    exe_name: String,
    excluded: bool,
}

#[derive(Debug, Deserialize)]
struct SetAppCategoryRequest {
    exe_name: String,
    category: String,
}

#[derive(Debug, Deserialize)]
struct SetAppLimitRequest {
    exe_name: String,
    enabled: bool,
    minutes_per_day: u32,
}

#[derive(Debug, Deserialize)]
struct QuickToggleReminderRequest {
    kind: String, // "sedentary" | "eye"
    enabled: bool,
}

#[derive(Debug, Deserialize, Default)]
#[serde(default)]
struct ReportRequest {
    kind: String, // "week" | "month" | "year"
    anchor: Option<String>,
}

#[derive(Debug, Deserialize, Default)]
#[serde(default)]
struct HomeRequest {
    day: Option<String>,
}

#[derive(Debug, Deserialize, Default)]
#[serde(default)]
struct WidgetSummaryRequest {
    locale: Option<String>,
    #[serde(default)]
    day_offset: Option<i32>,
}

fn default_true() -> bool {
    true
}

#[derive(Debug, Deserialize)]
struct HomeIntroSetRequest {
    #[serde(default = "default_true")]
    dismissed: bool,
}

#[derive(Debug, Deserialize)]
struct ScreenPeriodRequest {
    mode: String,
    anchor: Option<String>,
}

#[derive(Debug, Deserialize)]
struct AppDetailRequest {
    app_id: i64,
    mode: String,
    anchor: Option<String>,
}

#[derive(Debug, Deserialize)]
struct KeyboardPeriodRequest {
    mode: String,
    anchor: Option<String>,
}

#[derive(Debug, Deserialize)]
struct PauseRequest {
    minutes: Option<u32>,
    #[serde(default)]
    until_tomorrow: bool,
}

#[derive(Debug, Deserialize)]
struct SettingsSaveRequest {
    theme: String,
    #[serde(default)]
    keyboard_layout: Option<String>,
    #[serde(default)]
    language: Option<String>,
    #[serde(default)]
    backdrop: Option<String>,
    #[serde(default)]
    accent_mode: Option<String>,
    #[serde(default)]
    accent_color: Option<String>,
    #[serde(default)]
    recent_accent_colors: Option<Vec<String>>,
    day_start_hour: u8,
    day_start_minute: u8,
    utc_offset_minutes: Option<i32>,
    idle_minutes: u32,
    allowlist_enabled: bool,
    excluded_apps: Vec<String>,
    allowed_apps: Vec<String>,
}

#[derive(Debug, Deserialize)]
struct AutostartSetRequest {
    enabled: bool,
}

#[derive(Debug, Deserialize)]
struct ExportRequest {
    format: String, // "csv" | "json"
    target_dir: String,
}

#[derive(Debug, Deserialize)]
struct OpenFolderRequest {
    kind: String, // "data" | "logs" | "path"
    path: Option<String>,
}

#[derive(Debug, Deserialize)]
struct SnoozeUriRequest {
    uri: String,
}

pub fn init_core(custom_dir: Option<PathBuf>) -> Result<InitCoreResult, String> {
    let locale = l10n::system_locale();
    let dir = match custom_dir {
        Some(p) => p,
        None => {
            paths::data_dir().map_err(|e| l10n::with_detail(Msg::LocateDataDirFailed, locale, e))?
        }
    };
    std::fs::create_dir_all(dir.join(paths::LOGS_DIR))
        .map_err(|e| l10n::with_detail(Msg::CreateDataDirFailed, locale, e))?;

    let lock = DATA_DIR.get_or_init(|| RwLock::new(dir.clone()));
    if let Ok(mut guard) = lock.write() {
        *guard = dir.clone();
    }

    let db_exists = dir.join(paths::DB_FILE).exists();
    Ok(InitCoreResult {
        data_dir: dir.to_string_lossy().into_owned(),
        db_exists,
        initialized: true,
    })
}

fn current_data_dir() -> Result<PathBuf, String> {
    if let Some(lock) = DATA_DIR.get()
        && let Ok(guard) = lock.read()
    {
        return Ok(guard.clone());
    }
    let locale = l10n::system_locale();
    paths::data_dir().map_err(|e| l10n::with_detail(Msg::LocateDataDirFailed, locale, e))
}

fn pipe_name_for(data_dir: &Path) -> String {
    if let Ok(default_dir) = paths::data_dir()
        && same_path(&default_dir, data_dir)
    {
        return ipc::pipe_name_for_current_user();
    }
    let mut h: u32 = 0x811c_9dc5;
    for b in data_dir
        .to_string_lossy()
        .trim_end_matches(['\\', '/'])
        .to_lowercase()
        .bytes()
    {
        h ^= u32::from(b);
        h = h.wrapping_mul(0x0100_0193);
    }
    let user = std::env::var("USERNAME").unwrap_or_default();
    let base = match std::env::var("USERDOMAIN") {
        Ok(domain) if !domain.is_empty() => ipc::pipe_name(&format!("{domain}.{user}")),
        _ => ipc::pipe_name(&user),
    };
    format!("{base}.{h:08x}")
}

fn same_path(a: &Path, b: &Path) -> bool {
    a.to_string_lossy()
        .trim_end_matches(['\\', '/'])
        .eq_ignore_ascii_case(b.to_string_lossy().trim_end_matches(['\\', '/']))
}

fn now_unix() -> i64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map_or(0, |d| d.as_secs() as i64)
}

fn color_index_for(app_id: AppId) -> i32 {
    app_id.rem_euclid(8) as i32
}

fn color_index_for_exe(exe: &str) -> i32 {
    let mut h: u32 = 0x811c_9dc5;
    for b in exe.trim().to_ascii_lowercase().bytes() {
        h ^= u32::from(b);
        h = h.wrapping_mul(0x0100_0193);
    }
    (h % 8) as i32
}

fn strip_exe_suffix(exe: &str) -> String {
    exe.strip_suffix(".exe")
        .or_else(|| exe.strip_suffix(".EXE"))
        .unwrap_or(exe)
        .to_string()
}

fn normalize_display_vk(vk: u16, layout: KeyboardLayout) -> u16 {
    match vk {
        0x10 => 0xA0, // VK_SHIFT -> VK_LSHIFT
        0x11 => 0xA2, // VK_CONTROL -> VK_LCONTROL
        0x12 => 0xA4, // VK_MENU -> VK_LMENU
        0xF4 => 0xF3, // VK_DBE_DBCSCHAR -> VK_DBE_SBCSCHAR（半角/全角双码归一）
        // JIS 109 布局下按物理键帽归并因修饰键产生的派生 IME 键码：
        // - 英数/CapsLock 键单按发 0xF0，Shift 按发 0x14
        // - カタカナ/ひらがな/ローマ字键单按发 0xF2，Shift 发 0xF1，Alt 发 0xF5
        0xF0 if layout.is_jis() => 0x14,
        0xF1 | 0xF5 if layout.is_jis() => 0xF2,
        other => other,
    }
}

fn query_daemon_status(pipe: &str, tz: &dyn TimeZone, locale: Locale) -> DaemonStatusDto {
    match pipe_client::request(pipe, &Request::Status, DEFAULT_TIMEOUT) {
        Ok(Response::Status(DaemonStatus {
            version,
            pid,
            now,
            paused_until,
            last_flush,
            ..
        })) => DaemonStatusDto {
            running: true,
            pid,
            paused: paused_until.is_some(),
            paused_until,
            pause_status_text: l10n::pause_status_text(paused_until, now, tz, locale),
            last_flush,
            last_flush_label: l10n::format_last_flush_label(last_flush, now, locale),
            version,
        },
        _ => DaemonStatusDto {
            running: false,
            pid: 0,
            paused: false,
            paused_until: None,
            pause_status_text: l10n::daemon_offline_status(locale).to_string(),
            last_flush: None,
            last_flush_label: None,
            version: env!("CARGO_PKG_VERSION").to_string(),
        },
    }
}

fn has_cached_icon_file(data_dir: &Path, app_id: AppId) -> bool {
    data_dir
        .join("icon-cache")
        .join(format!("app_{app_id}.png"))
        .is_file()
}

fn ensure_icon_cached(data_dir: &Path, db: Option<&Db>, app_id: AppId) -> Option<String> {
    let cache_dir = data_dir.join("icon-cache");
    let target = cache_dir.join(format!("app_{app_id}.png"));
    if target.is_file() {
        return Some(target.to_string_lossy().into_owned());
    }
    let db = db?;
    let bytes = db.app_icon(app_id).ok().flatten()?;
    if bytes.is_empty() {
        return None;
    }
    if std::fs::create_dir_all(&cache_dir).is_err() {
        return None;
    }
    let tmp = cache_dir.join(format!("app_{app_id}.{}.tmp", std::process::id()));
    if std::fs::write(&tmp, &bytes).is_err() {
        return None;
    }
    if std::fs::rename(&tmp, &target).is_err() {
        let _ = std::fs::remove_file(&tmp);
        if !target.is_file() {
            return None;
        }
    }
    Some(target.to_string_lossy().into_owned())
}

fn clear_icon_cache(data_dir: &Path) {
    let cache_dir = data_dir.join("icon-cache");
    if cache_dir.is_dir() {
        let _ = std::fs::remove_dir_all(&cache_dir);
    }
}

fn open_db_readonly(data_dir: &Path) -> Option<Db> {
    let db_path = data_dir.join(paths::DB_FILE);
    if !db_path.is_file() {
        return None;
    }
    Db::open_readonly(&db_path).ok()
}

fn load_app_map(db: Option<&Db>) -> HashMap<AppId, AppInfo> {
    db.and_then(|d| d.apps().ok())
        .unwrap_or_default()
        .into_iter()
        .map(|a| (a.id, a))
        .collect()
}

fn app_name_of(apps: &HashMap<AppId, AppInfo>, id: AppId, locale: Locale) -> String {
    apps.get(&id)
        .map(|a| a.label().to_string())
        .unwrap_or_else(|| l10n::app_fallback_name(id, locale))
}

fn app_exe_of(apps: &HashMap<AppId, AppInfo>, id: AppId) -> String {
    apps.get(&id)
        .map(|a| a.exe_name.clone())
        .unwrap_or_default()
}

fn app_category_of(cfg: &Config, apps: &HashMap<AppId, AppInfo>, id: AppId) -> String {
    match apps.get(&id) {
        Some(info) => cfg.record.category_for_app(&info.exe_name, &info.exe_path),
        None => cfg.record.category_for_app("", ""),
    }
}

fn to_input_dto(c: &InputCounts, locale: Locale) -> InputSummaryDto {
    let clicks = c.clicks();
    InputSummaryDto {
        keys: c.keys,
        keys_text: format_count_in(c.keys, locale),
        clicks,
        clicks_text: format_count_in(clicks, locale),
        lclick: c.lclick,
        rclick: c.rclick,
        mclick: c.mclick,
        scroll: c.scroll,
        mouse_mm: c.mouse_mm,
        mouse_distance_text: format_distance_in(c.mouse_mm, locale),
    }
}

fn build_timeline_dtos(
    segments: &[fluenttime_core::model::TimelineSegment],
    range: TimeRange,
    apps: &HashMap<AppId, AppInfo>,
    tz: &dyn TimeZone,
    locale: Locale,
) -> Vec<TimelineSegmentDto> {
    let span_len = range.len().max(1) as f64;
    segments
        .iter()
        .filter(|s| s.end > s.start)
        .map(|s| {
            let start_ratio = ((s.start - range.start) as f64 / span_len).clamp(0.0, 1.0);
            let end_ratio = ((s.end - range.start) as f64 / span_len).clamp(start_ratio, 1.0);
            TimelineSegmentDto {
                app_id: s.app_id,
                app_name: app_name_of(apps, s.app_id, locale),
                color_index: color_index_for(s.app_id),
                start_ratio,
                end_ratio,
                start_label: l10n::format_clock_hhmm(s.start, tz),
                end_label: l10n::format_clock_hhmm(s.end, tz),
                secs: s.end - s.start,
            }
        })
        .collect()
}

fn merge_live_spans(spans: &mut Vec<FocusSpan>, delta: &LiveDelta, range: TimeRange) {
    let stored_end = spans.iter().map(|f| f.end_ts).max().unwrap_or(range.start);
    for f in &delta.focus {
        let Some((s, e)) = range.clip(f.start_ts, f.end_ts) else {
            continue;
        };
        let s = s.max(stored_end);
        if e > s {
            spans.push(FocusSpan {
                app_id: f.app_id,
                start_ts: s,
                end_ts: e,
            });
        }
    }
    spans.sort_by_key(|s| (s.start_ts, s.end_ts));
}

fn empty_day_summary(day: Date, start: DayStart, tz: &dyn TimeZone) -> DaySummary {
    let range = |d| TimeRange::from(daytime::day_range(d, start, tz));
    DaySummary {
        day,
        range: range(day),
        screen_secs: 0,
        timeline: Vec::new(),
        apps: Vec::new(),
        input: InputCounts::default(),
        week: daytime::week_days(day)
            .iter()
            .map(|&d| fluenttime_core::model::DayTotal {
                day: d,
                range: range(d),
                secs: 0,
            })
            .collect(),
    }
}

fn is_home_intro_dismissed(db: Option<&Db>) -> bool {
    db.and_then(|d| {
        d.meta_get(fluenttime_core::export::META_HOME_INTRO_DISMISSED)
            .ok()
            .flatten()
    })
    .is_some_and(|v| matches!(v.trim(), "1" | "true"))
}

fn handle_home_intro_get(data_dir: &Path) -> Result<bool, String> {
    let db = open_db_readonly(data_dir);
    Ok(is_home_intro_dismissed(db.as_ref()))
}

fn handle_home_intro_set(data_dir: &Path, payload: &[u8]) -> Result<bool, String> {
    let locale = l10n::resolve_locale_for_dir(data_dir);
    let req: HomeIntroSetRequest = if payload.is_empty() {
        HomeIntroSetRequest { dismissed: true }
    } else {
        serde_json::from_slice(payload)
            .map_err(|e| l10n::with_detail(Msg::InvalidParams, locale, e))?
    };
    let db_path = data_dir.join(paths::DB_FILE);
    // 幂等短路：库已存在且标记已一致时免开写连接，减轻对单写者的干扰。
    if db_path.is_file()
        && let Some(ro) = open_db_readonly(data_dir)
        && is_home_intro_dismissed(Some(&ro)) == req.dismissed
    {
        return Ok(req.dismissed);
    }
    // daemon 在线时优先走单写者 IPC，避免跨进程写锁争抢。
    let pipe = pipe_name_for(data_dir);
    if matches!(
        pipe_client::request(
            &pipe,
            &Request::SetHomeIntro {
                dismissed: req.dismissed,
            },
            DEFAULT_TIMEOUT,
        ),
        Ok(Response::Ok)
    ) {
        return Ok(req.dismissed);
    }
    let db = Db::open(&db_path).map_err(|e| l10n::with_detail(Msg::OpenDbFailed, locale, e))?;
    let val = if req.dismissed { "1" } else { "0" };
    db.meta_set(fluenttime_core::export::META_HOME_INTRO_DISMISSED, val)
        .map_err(|e| l10n::with_detail(Msg::SaveIntroStateFailed, locale, e))?;
    Ok(req.dismissed)
}

fn handle_home_summary(data_dir: &Path, payload: &[u8]) -> Result<HomeSummaryDto, String> {
    let req: HomeRequest = if payload.is_empty() {
        HomeRequest::default()
    } else {
        serde_json::from_slice(payload).unwrap_or_default()
    };

    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
    let locale = l10n::resolve_locale(&cfg);
    let tz = cfg.record.time_zone();
    let day_start = cfg.day_start();
    let pipe = pipe_name_for(data_dir);

    let db = open_db_readonly(data_dir);
    let (snapshot, _running, delta) = pipe_client::live_snapshot(db.as_ref(), &pipe);
    let now = delta
        .as_ref()
        .map_or_else(now_unix, |d| d.now.max(now_unix()));
    let today = daytime::logical_day(now, day_start, &tz);
    let target_day = req
        .day
        .as_deref()
        .and_then(daytime::parse_day_key)
        .unwrap_or(today);
    let is_today = target_day == today;

    let (mut summary, yesterday_same, days_recorded, last_week_echo, today_limits_raw) =
        if let Some(ref db_ref) = db {
            let conn = db_ref.conn();
            let s = stats::day_summary(conn, target_day, day_start, &tz)
                .map_err(|e| l10n::with_detail(Msg::QueryHomeFailed, locale, e))?;

            let unflushed = |r: TimeRange| delta.as_ref().map_or(0, |d| d.focus_secs_in(r));
            let yday = TimeRange::from(daytime::day_range(
                daytime::prev_day(target_day),
                day_start,
                &tz,
            ));
            let yfull = stats::screen_secs(conn, yday).unwrap_or(0) + unflushed(yday);
            let y_same = if yfull > 0 {
                if is_today {
                    let elapsed = (now - s.range.start).clamp(0, yday.len());
                    let same = TimeRange::new(yday.start, yday.start + elapsed);
                    Some(stats::screen_secs(conn, same).unwrap_or(0) + unflushed(same))
                } else {
                    Some(yfull)
                }
            } else {
                None
            };
            let days = stats::days_together(conn, now, day_start, &tz).unwrap_or(1);

            // 往日回响：上周同日摘要（仅在有记录时展示）
            let lw_day = target_day - Duration::days(7);
            let lw_echo = stats::day_summary(conn, lw_day, day_start, &tz)
                .ok()
                .filter(|ls| ls.screen_secs > 0)
                .map(|ls| {
                    let top_id = ls.top_apps(1).first().map(|a| a.app_id);
                    (lw_day, ls.screen_secs, top_id)
                });

            let lim_spans = if cfg.reminders.app_limits.is_empty() {
                Vec::new()
            } else {
                let today_r = TimeRange::from(daytime::day_range(today, day_start, &tz));
                stats::focus_spans(conn, today_r).unwrap_or_default()
            };

            (s, y_same, days, lw_echo, lim_spans)
        } else {
            (
                empty_day_summary(target_day, day_start, &tz),
                None,
                1,
                None,
                Vec::new(),
            )
        };

    drop(snapshot);

    if let Some(ref d) = delta {
        d.merge_into(&mut summary);
    }

    let app_map = load_app_map(db.as_ref());
    let total_app_secs: i64 = summary.apps.iter().map(|a| a.secs).sum();

    let top_apps: Vec<AppUsageRowDto> = summary
        .top_apps(8)
        .iter()
        .map(|a| {
            let exe_name = app_exe_of(&app_map, a.app_id);
            let category = app_category_of(&cfg, &app_map, a.app_id);
            AppUsageRowDto {
                app_id: a.app_id,
                name: app_name_of(&app_map, a.app_id, locale),
                exe_name,
                category,
                icon_path: ensure_icon_cached(data_dir, db.as_ref(), a.app_id),
                color_index: color_index_for(a.app_id),
                secs: a.secs,
                duration_text: format_duration_in(a.secs, locale),
                share: if total_app_secs > 0 {
                    a.secs as f64 / total_app_secs as f64
                } else {
                    0.0
                },
                trend_secs: Vec::new(),
            }
        })
        .collect();

    let week_days: Vec<DayBarDto> = summary
        .week
        .iter()
        .map(|d| DayBarDto {
            day: daytime::day_key(d.day),
            label: weekday_short(d.day.weekday(), locale).to_string(),
            secs: d.secs,
            duration_text: format_duration_in(d.secs, locale),
            is_today: d.day == today,
        })
        .collect();

    let week_total_secs: i64 = summary
        .week
        .iter()
        .filter(|d| d.secs > 0)
        .map(|d| d.secs)
        .sum();
    let active_week_days = summary.week.iter().filter(|d| d.secs > 0).count() as i64;
    let week_avg_secs = if active_week_days > 0 {
        week_total_secs / active_week_days
    } else {
        0
    };
    let week_total_text = format_widget_short_duration(week_total_secs, locale);
    let week_avg_text = format_widget_short_duration(week_avg_secs, locale);
    let week_peak_text = summary
        .week
        .iter()
        .filter(|d| d.secs > 0)
        .max_by(|a, b| a.secs.cmp(&b.secs).then(b.day.cmp(&a.day)))
        .map(|peak| {
            format!(
                "{} · {}",
                weekday_short(peak.day.weekday(), locale),
                format_widget_short_duration(peak.secs, locale)
            )
        });

    let delta_secs = yesterday_same.map(|y| summary.screen_secs - y);
    let delta_text = match (delta_secs, yesterday_same) {
        (Some(d), Some(y)) => {
            l10n::format_delta_text(d, y, l10n::basis_label("day", is_today, locale), locale)
        }
        _ => None,
    };
    let delta_compact_text = match (delta_secs, yesterday_same) {
        (Some(d), Some(_)) => Some(l10n::format_delta_compact_text(d, locale)),
        _ => None,
    };

    let last_week_same_day = last_week_echo.map(|(d, secs, top_id)| HomeEchoBackDto {
        day: daytime::day_key(d),
        date_label: format_month_day(d, locale),
        duration_text: format_duration_in(secs, locale),
        top_app_name: top_id.map(|id| app_name_of(&app_map, id, locale)),
    });

    // 今日已启用应用限额进度（用于主页右栏快捷状态与页头胶囊）
    let mut lim_spans = today_limits_raw;
    if let Some(ref d) = delta
        && !cfg.reminders.app_limits.is_empty()
    {
        let today_r = TimeRange::from(daytime::day_range(today, day_start, &tz));
        merge_live_spans(&mut lim_spans, d, today_r);
    }
    let mut exe_info: HashMap<String, &AppInfo> = HashMap::new();
    for info in app_map.values() {
        let key = info.exe_name.trim().to_ascii_lowercase();
        if !key.is_empty() {
            exe_info.entry(key).or_insert(info);
        }
    }
    let mut usage_by_exe: HashMap<String, i64> = HashMap::new();
    for sp in &lim_spans {
        if let Some(info) = app_map.get(&sp.app_id)
            && !info.excluded
        {
            *usage_by_exe
                .entry(info.exe_name.trim().to_ascii_lowercase())
                .or_insert(0) += (sp.end_ts - sp.start_ts).max(0);
        }
    }
    let app_limits: Vec<AppLimitItemDto> = cfg
        .reminders
        .app_limits
        .iter()
        .filter(|l| l.enabled && !cfg.record.is_excluded(&l.exe_name))
        .map(|limit| {
            let exe_key = limit.exe_name.trim().to_ascii_lowercase();
            let info = exe_info.get(&exe_key).copied();
            let used_secs = usage_by_exe.get(&exe_key).copied().unwrap_or(0);
            let limit_secs = i64::from(limit.minutes_per_day.max(1)) * 60;
            let ratio = used_secs as f64 / limit_secs as f64;
            let percent = ((used_secs * 100) / limit_secs).clamp(0, 999) as u32;
            AppLimitItemDto {
                exe_name: limit.exe_name.clone(),
                display_name: info
                    .map(|a| a.label().to_string())
                    .unwrap_or_else(|| strip_exe_suffix(&limit.exe_name)),
                app_id: info.map(|a| a.id),
                icon_path: info.and_then(|a| ensure_icon_cached(data_dir, db.as_ref(), a.id)),
                color_index: info
                    .map(|a| color_index_for(a.id))
                    .unwrap_or_else(|| color_index_for_exe(&limit.exe_name)),
                minutes_per_day: limit.minutes_per_day,
                limit_text: format_duration_in(limit_secs, locale),
                enabled: limit.enabled,
                excluded_by_filter: false,
                used_secs,
                used_text: format_duration_in(used_secs, locale),
                ratio,
                percent,
                reached_80: used_secs * 100 >= limit_secs * 80,
                reached_100: used_secs >= limit_secs,
            }
        })
        .collect();

    let avail = core_report::availability(today);
    let lw_end = avail.last_week_monday + Duration::days(6);
    let weekly_report_label = format!(
        "{}/{} – {}/{}",
        u8::from(avail.last_week_monday.month()),
        avail.last_week_monday.day(),
        u8::from(lw_end.month()),
        lw_end.day()
    );
    let weekly_report_available = days_recorded >= 2;
    let intro_dismissed = is_home_intro_dismissed(db.as_ref()) || days_recorded > 1;

    let daemon = query_daemon_status(&pipe, &tz, locale);

    Ok(HomeSummaryDto {
        day: daytime::day_key(target_day),
        date_label: format_date_with_weekday(target_day, locale),
        screen_secs: summary.screen_secs,
        screen_duration_text: format_duration_in(summary.screen_secs, locale),
        yesterday_same_time_secs: yesterday_same,
        delta_secs,
        delta_text,
        delta_compact_text,
        days_recorded,
        day_start_hour: cfg.record.day_start_hour,
        day_start_minute: cfg.record.day_start_minute,
        timeline: build_timeline_dtos(&summary.timeline, summary.range, &app_map, &tz, locale),
        keys_convert_text: l10n::safe_keys_convert_text(summary.input.keys, target_day, locale),
        clicks_convert_text: l10n::safe_clicks_convert_text(&summary.input, locale),
        mouse_convert_text: l10n::safe_mouse_convert_text(
            summary.input.mouse_mm,
            target_day,
            locale,
        ),
        input: to_input_dto(&summary.input, locale),
        top_apps,
        week_days,
        week_total_text,
        week_avg_text,
        week_peak_text,
        last_week_same_day,
        sedentary_enabled: cfg.reminders.sedentary.enabled,
        sedentary_minutes: cfg.reminders.sedentary.minutes,
        eye_enabled: cfg.reminders.eye.enabled,
        eye_minutes: cfg.reminders.eye.interval_minutes,
        app_limits,
        weekly_report_available,
        weekly_report_label,
        intro_dismissed,
        daemon,
    })
}

fn period_bounds(mode: &str, anchor: Date, locale: Locale) -> (Date, Date, Date, Date, String) {
    match mode {
        "week" => {
            let mon = daytime::week_monday(anchor);
            let sun = mon + Duration::days(6);
            let prev_mon = mon - Duration::days(7);
            let prev_sun = mon - Duration::days(1);
            let label = format_date_range(mon, sun, locale);
            (mon, sun, prev_mon, prev_sun, label)
        }
        "month" => {
            let (first, last) = daytime::month_bounds(anchor);
            let prev_last = daytime::prev_day(first);
            let (prev_first, _) = daytime::month_bounds(prev_last);
            let label = format_year_month(first.year(), u8::from(first.month()), locale);
            (first, last, prev_first, prev_last, label)
        }
        _ => {
            let prev = daytime::prev_day(anchor);
            let label = format_date_with_weekday(anchor, locale);
            (anchor, anchor, prev, prev, label)
        }
    }
}

fn handle_screen_period(data_dir: &Path, payload: &[u8]) -> Result<ScreenPeriodDto, String> {
    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
    let locale = l10n::resolve_locale(&cfg);
    let req: ScreenPeriodRequest = serde_json::from_slice(payload)
        .map_err(|e| l10n::with_detail(Msg::InvalidParams, locale, e))?;
    let mode = match req.mode.as_str() {
        "week" => "week",
        "month" => "month",
        _ => "day",
    };

    let tz = cfg.record.time_zone();
    let day_start = cfg.day_start();
    let pipe = pipe_name_for(data_dir);

    let db = open_db_readonly(data_dir);
    let (snapshot, _running, delta) = pipe_client::live_snapshot(db.as_ref(), &pipe);
    let now = delta
        .as_ref()
        .map_or_else(now_unix, |d| d.now.max(now_unix()));
    let today = daytime::logical_day(now, day_start, &tz);
    let anchor = req
        .anchor
        .as_deref()
        .and_then(daytime::parse_day_key)
        .unwrap_or(today);

    let (first, last, prev_first, prev_last, range_label) = period_bounds(mode, anchor, locale);
    let range = TimeRange::from(daytime::days_range(first, last, day_start, &tz));
    let mut prev_range =
        TimeRange::from(daytime::days_range(prev_first, prev_last, day_start, &tz));
    let is_current = first <= today && today <= last;
    if is_current {
        let elapsed = (now - range.start).clamp(0, prev_range.len());
        prev_range = TimeRange::new(prev_range.start, prev_range.start + elapsed);
    }

    let (mut spans, mut prev_secs) = if let Some(ref db_ref) = db {
        let conn = db_ref.conn();
        let s = stats::focus_spans(conn, range)
            .map_err(|e| l10n::with_detail(Msg::QueryFocusSpansFailed, locale, e))?;
        let p = stats::screen_secs(conn, prev_range).unwrap_or(0);
        (s, p)
    } else {
        (Vec::new(), 0)
    };

    drop(snapshot);

    if let Some(ref d) = delta {
        merge_live_spans(&mut spans, d, range);
        prev_secs += d.focus_secs_in(prev_range);
    }

    let app_map = load_app_map(db.as_ref());
    let total_secs: i64 = spans.iter().map(|s| s.end_ts - s.start_ts).sum();

    // 各应用聚合
    let mut by_app: HashMap<AppId, i64> = HashMap::new();
    for s in &spans {
        *by_app.entry(s.app_id).or_insert(0) += s.end_ts - s.start_ts;
    }
    let mut ranked: Vec<fluenttime_core::model::AppUsage> = by_app
        .into_iter()
        .map(|(app_id, secs)| fluenttime_core::model::AppUsage { app_id, secs })
        .collect();
    stats::sort_usage(&mut ranked);

    let day_ranges = stats::period::day_ranges(first, last, day_start, &tz);
    let split = stats::period::split_by_days(&spans, &day_ranges);
    let elapsed_days = day_ranges
        .iter()
        .filter(|(d, _)| *d <= today)
        .count()
        .max(1) as i64;
    let daily_avg_secs = total_secs / elapsed_days;

    let day_timeline = if mode == "day" {
        let segs = stats::build_timeline(&spans, stats::TIMELINE_MERGE_GAP_SECS);
        build_timeline_dtos(&segs, range, &app_map, &tz, locale)
    } else {
        Vec::new()
    };

    let stacked_days = if mode == "week" {
        let top_ids: Vec<AppId> = ranked.iter().take(5).map(|a| a.app_id).collect();
        day_ranges
            .iter()
            .zip(split.iter())
            .map(|(&(d, _), map)| {
                let total: i64 = map.values().sum();
                let mut used_top = 0i64;
                let segments: Vec<StackedBarSegmentDto> = top_ids
                    .iter()
                    .filter_map(|&id| {
                        let secs = map.get(&id).copied().unwrap_or(0);
                        if secs > 0 {
                            used_top += secs;
                            Some(StackedBarSegmentDto {
                                app_id: id,
                                app_name: app_name_of(&app_map, id, locale),
                                color_index: color_index_for(id),
                                secs,
                            })
                        } else {
                            None
                        }
                    })
                    .collect();
                StackedDayDto {
                    day: daytime::day_key(d),
                    label: format!("{} {}", weekday_short(d.weekday(), locale), d.day()),
                    total_secs: total,
                    duration_text: format_duration_in(total, locale),
                    is_today: d == today,
                    segments,
                    other_secs: (total - used_top).max(0),
                }
            })
            .collect()
    } else {
        Vec::new()
    };

    let month_heatmap = if mode == "month" {
        let max_secs = split
            .iter()
            .map(|m| m.values().sum::<i64>())
            .max()
            .unwrap_or(0);
        day_ranges
            .iter()
            .zip(split.iter())
            .map(|(&(d, _), map)| {
                let secs: i64 = map.values().sum();
                HeatDayDto {
                    day: daytime::day_key(d),
                    day_of_month: d.day(),
                    weekday: d.weekday().number_days_from_monday(),
                    secs,
                    duration_text: format_duration_in(secs, locale),
                    level: stats::heat_level(secs, max_secs),
                    is_today: d == today,
                }
            })
            .collect()
    } else {
        Vec::new()
    };

    let mut trends: HashMap<AppId, Vec<i64>> = HashMap::new();
    for (i, map) in split.iter().enumerate() {
        for (&id, &secs) in map {
            trends
                .entry(id)
                .or_insert_with(|| vec![0; day_ranges.len()])[i] = secs;
        }
    }

    let apps: Vec<AppUsageRowDto> = ranked
        .iter()
        .map(|a| {
            let exe_name = app_exe_of(&app_map, a.app_id);
            let category = app_category_of(&cfg, &app_map, a.app_id);
            AppUsageRowDto {
                app_id: a.app_id,
                name: app_name_of(&app_map, a.app_id, locale),
                exe_name,
                category,
                icon_path: ensure_icon_cached(data_dir, db.as_ref(), a.app_id),
                color_index: color_index_for(a.app_id),
                secs: a.secs,
                duration_text: format_duration_in(a.secs, locale),
                share: if total_secs > 0 {
                    a.secs as f64 / total_secs as f64
                } else {
                    0.0
                },
                trend_secs: trends.remove(&a.app_id).unwrap_or_default(),
            }
        })
        .collect();

    let delta_secs = total_secs - prev_secs;
    let basis = l10n::basis_label(mode, is_current, locale);
    let delta_text = l10n::format_delta_text(delta_secs, prev_secs, basis, locale);

    let prev_duration_text = if prev_secs <= 0 {
        format_zero_duration_in(locale).to_string()
    } else {
        format_duration_in(prev_secs, locale)
    };

    Ok(ScreenPeriodDto {
        mode: mode.to_string(),
        anchor: daytime::day_key(anchor),
        first_day: daytime::day_key(first),
        last_day: daytime::day_key(last),
        range_label,
        can_go_next: last < today,
        total_secs,
        total_duration_text: format_duration_in(total_secs, locale),
        daily_avg_secs,
        daily_avg_text: format_duration_in(daily_avg_secs, locale),
        prev_secs,
        prev_duration_text,
        delta_secs,
        delta_text,
        day_start_hour: cfg.record.day_start_hour,
        day_start_minute: cfg.record.day_start_minute,
        day_timeline,
        stacked_days,
        month_heatmap,
        apps,
    })
}

fn handle_app_detail(data_dir: &Path, payload: &[u8]) -> Result<AppDetailDto, String> {
    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
    let locale = l10n::resolve_locale(&cfg);
    let req: AppDetailRequest = serde_json::from_slice(payload)
        .map_err(|e| l10n::with_detail(Msg::InvalidParams, locale, e))?;
    let mode = match req.mode.as_str() {
        "week" => "week",
        "month" => "month",
        _ => "day",
    };

    let tz = cfg.record.time_zone();
    let day_start = cfg.day_start();
    let pipe = pipe_name_for(data_dir);

    let db = open_db_readonly(data_dir);
    let (snapshot, _running, delta) = pipe_client::live_snapshot(db.as_ref(), &pipe);
    let now = delta
        .as_ref()
        .map_or_else(now_unix, |d| d.now.max(now_unix()));
    let today = daytime::logical_day(now, day_start, &tz);
    let anchor = req
        .anchor
        .as_deref()
        .and_then(daytime::parse_day_key)
        .unwrap_or(today);

    let (first, last, _, _, range_label) = period_bounds(mode, anchor, locale);
    let range = TimeRange::from(daytime::days_range(first, last, day_start, &tz));
    let (daily_first, daily_last) = if mode == "day" {
        let mon = daytime::week_monday(anchor);
        (mon, mon + Duration::days(6))
    } else {
        (first, last)
    };
    let daily_range = TimeRange::from(daytime::days_range(daily_first, daily_last, day_start, &tz));

    // UX-03：单应用详情保留自身历史记录，即使该应用已被设为“不统计此应用”。
    let (mut spans, mut daily_spans, mut app_input) = if let Some(ref db_ref) = db {
        let conn = db_ref.conn();
        let s = stats::focus_spans_including_app(conn, range, req.app_id).unwrap_or_default();
        let ds = if mode == "day" {
            stats::focus_spans_for_app(conn, req.app_id, daily_range).unwrap_or_default()
        } else {
            s.iter()
                .filter(|sp| sp.app_id == req.app_id)
                .copied()
                .collect()
        };
        let inp = stats::input_for_app(conn, req.app_id, range).unwrap_or_default();
        (s, ds, inp)
    } else {
        (Vec::new(), Vec::new(), InputCounts::default())
    };

    drop(snapshot);

    if let Some(ref d) = delta {
        merge_live_spans(&mut spans, d, range);
        let stored_daily_end = daily_spans
            .iter()
            .map(|f| f.end_ts)
            .max()
            .unwrap_or(daily_range.start);
        for f in d.focus.iter().filter(|f| f.app_id == req.app_id) {
            if let Some((s, e)) = daily_range.clip(f.start_ts, f.end_ts) {
                let s = s.max(stored_daily_end);
                if e > s {
                    daily_spans.push(FocusSpan {
                        app_id: f.app_id,
                        start_ts: s,
                        end_ts: e,
                    });
                }
            }
        }
        daily_spans.sort_by_key(|s| (s.start_ts, s.end_ts));
        for m in d
            .input
            .iter()
            .filter(|m| m.app_id == req.app_id && range.contains(m.minute_ts))
        {
            app_input.add(&m.counts);
        }
    }

    let app_map = load_app_map(db.as_ref());
    let app_info = app_map.get(&req.app_id);

    let period_total: i64 = spans.iter().map(|s| s.end_ts - s.start_ts).sum();
    let mine: Vec<FocusSpan> = spans
        .iter()
        .filter(|s| s.app_id == req.app_id)
        .copied()
        .collect();
    let total_secs: i64 = mine.iter().map(|s| s.end_ts - s.start_ts).sum();

    let hourly = stats::app_detail::hourly_secs(&mine, &tz);
    let longest_streak = stats::app_detail::longest_streak(
        &spans,
        Some(req.app_id),
        stats::app_detail::FOCUS_STREAK_GAP_SECS,
    );
    let longest_secs = longest_streak.map_or(0, |st| st.secs());
    let longest_focus_at_label = longest_streak.filter(|st| st.secs() > 0).map(|st| {
        let d = daytime::local_date(st.start, &tz);
        let hhmm = l10n::format_clock_hhmm(st.start, &tz);
        l10n::longest_focus_at_label(d, &hhmm, locale)
    });

    let day_ranges = stats::period::day_ranges(daily_first, daily_last, day_start, &tz);
    let split = stats::period::split_by_days(&daily_spans, &day_ranges);
    let daily: Vec<DayBarDto> = day_ranges
        .iter()
        .zip(split.iter())
        .map(|(&(d, _), map)| {
            let secs = map.get(&req.app_id).copied().unwrap_or(0);
            DayBarDto {
                day: daytime::day_key(d),
                label: if mode == "month" {
                    format!("{}", d.day())
                } else {
                    weekday_short(d.weekday(), locale).to_string()
                },
                secs,
                duration_text: format_duration_in(secs, locale),
                is_today: d == today,
            }
        })
        .collect();

    let first_seen_label = app_info.and_then(|info| {
        (info.first_seen > 0).then(|| {
            let d = daytime::local_date(info.first_seen, &tz);
            format_month_day(d, locale)
        })
    });

    let exe_name = app_exe_of(&app_map, req.app_id);
    let category = app_category_of(&cfg, &app_map, req.app_id);
    let existing_limit = cfg
        .reminders
        .app_limits
        .iter()
        .find(|l| l.exe_name.trim().eq_ignore_ascii_case(exe_name.trim()));
    let limit_enabled = existing_limit.is_some_and(|l| l.enabled);
    let limit_minutes = existing_limit.map_or(60, |l| l.minutes_per_day);
    let excluded_effective = cfg.record.is_excluded(&exe_name);

    Ok(AppDetailDto {
        app_id: req.app_id,
        anchor: daytime::day_key(anchor),
        range_label,
        can_go_next: last < today,
        day_start_hour: cfg.record.day_start_hour,
        day_start_minute: cfg.record.day_start_minute,
        name: app_name_of(&app_map, req.app_id, locale),
        exe_name,
        exe_path: app_info.map(|a| a.exe_path.clone()).unwrap_or_default(),
        category,
        icon_path: ensure_icon_cached(data_dir, db.as_ref(), req.app_id),
        color_index: color_index_for(req.app_id),
        excluded: excluded_effective,
        allowlist_enabled: cfg.record.allowlist_enabled,
        limit_enabled,
        limit_minutes,
        first_seen_label,
        total_secs,
        total_duration_text: format_duration_in(total_secs, locale),
        period_share: if excluded_effective {
            0.0
        } else if period_total > 0 {
            total_secs as f64 / period_total as f64
        } else {
            0.0
        },
        longest_focus_secs: longest_secs,
        longest_focus_text: format_duration_in(longest_secs, locale),
        longest_focus_at_label,
        input: to_input_dto(&app_input, locale),
        daily,
        hourly_secs: hourly.to_vec(),
    })
}

fn handle_keyboard_period(data_dir: &Path, payload: &[u8]) -> Result<KeyboardPeriodDto, String> {
    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
    let locale = l10n::resolve_locale(&cfg);
    let req: KeyboardPeriodRequest = serde_json::from_slice(payload)
        .map_err(|e| l10n::with_detail(Msg::InvalidParams, locale, e))?;
    let mode = match req.mode.as_str() {
        "week" => "week",
        "month" => "month",
        _ => "day",
    };

    let tz = cfg.record.time_zone();
    let day_start = cfg.day_start();
    let pipe = pipe_name_for(data_dir);

    let db = open_db_readonly(data_dir);
    let (snapshot, _running, delta) = pipe_client::live_snapshot(db.as_ref(), &pipe);
    let now = delta
        .as_ref()
        .map_or_else(now_unix, |d| d.now.max(now_unix()));
    let today = daytime::logical_day(now, day_start, &tz);
    let anchor = req
        .anchor
        .as_deref()
        .and_then(daytime::parse_day_key)
        .unwrap_or(today);

    let (first, last, prev_first, prev_last, range_label) = period_bounds(mode, anchor, locale);
    let range = TimeRange::from(daytime::days_range(first, last, day_start, &tz));
    let mut prev_range =
        TimeRange::from(daytime::days_range(prev_first, prev_last, day_start, &tz));
    let is_current = first <= today && today <= last;
    if is_current {
        let elapsed = (now - range.start).clamp(0, prev_range.len());
        prev_range = TimeRange::new(prev_range.start, prev_range.start + elapsed);
    }

    let (mut totals, mut prev_totals, raw_keys, mut hourly, raw_shortcuts, raw_by_app) =
        if let Some(ref db_ref) = db {
            let conn = db_ref.conn();
            let t = stats::input_totals(conn, range)
                .map_err(|e| l10n::with_detail(Msg::QueryInputTotalsFailed, locale, e))?;
            let pt = stats::input_totals(conn, prev_range).unwrap_or_default();
            let ks = stats::key_counts(conn, range)
                .map_err(|e| l10n::with_detail(Msg::QueryKeyCountsFailed, locale, e))?;
            let hr = stats::keys_by_local_hour(conn, range, &tz)
                .map_err(|e| l10n::with_detail(Msg::QueryHourlyKeysFailed, locale, e))?;
            let sc = stats::shortcut_counts(conn, first, last)
                .map_err(|e| l10n::with_detail(Msg::QueryShortcutsFailed, locale, e))?;
            let ba = stats::input_by_app(conn, range).unwrap_or_default();
            (t, pt, ks, hr, sc, ba)
        } else {
            (
                InputCounts::default(),
                InputCounts::default(),
                Vec::new(),
                [0i64; 24],
                Vec::new(),
                Vec::new(),
            )
        };

    drop(snapshot);

    let layout = cfg.appearance.keyboard_layout;
    let mut vk_map: HashMap<u16, i64> = HashMap::new();
    for (vk, count) in raw_keys {
        if count > 0 {
            *vk_map.entry(normalize_display_vk(vk, layout)).or_insert(0) += count;
        }
    }

    let mut shortcut_map: HashMap<String, i64> = HashMap::new();
    for (combo, count) in raw_shortcuts {
        if count > 0 {
            *shortcut_map.entry(combo).or_insert(0) += count;
        }
    }

    let mut by_app_map: HashMap<AppId, InputCounts> = HashMap::new();
    for (app_id, counts) in raw_by_app {
        if !counts.is_zero() {
            by_app_map.entry(app_id).or_default().add(&counts);
        }
    }

    let first_key = daytime::day_key(first);
    let last_key = daytime::day_key(last);

    if let Some(ref d) = delta {
        totals.add(&d.input_in(range));
        prev_totals.add(&d.input_in(prev_range));

        for k in &d.key_hours {
            if k.count > 0 && range.contains(k.hour_ts) {
                *vk_map
                    .entry(normalize_display_vk(k.vk, layout))
                    .or_insert(0) += k.count;
                hourly[usize::from(daytime::local_hour(k.hour_ts, &tz))] += k.count;
            }
        }

        for s in &d.shortcuts {
            if s.count > 0 && s.day >= first_key && s.day <= last_key {
                *shortcut_map.entry(s.combo.clone()).or_insert(0) += s.count;
            }
        }

        for m in d.input.iter().filter(|m| range.contains(m.minute_ts)) {
            if !m.counts.is_zero() {
                by_app_map.entry(m.app_id).or_default().add(&m.counts);
            }
        }
    }

    let mut vk_ranked: Vec<(u16, i64)> = vk_map.into_iter().collect();
    vk_ranked.sort_by(|a, b| b.1.cmp(&a.1).then(a.0.cmp(&b.0)));
    let keys: Vec<KeyHeatDto> = stats::keyboard::to_heat(&vk_ranked)
        .into_iter()
        .map(|kh| KeyHeatDto {
            vk: kh.vk,
            label: l10n::vk_label_for_layout(kh.vk, locale, layout),
            count: kh.count,
            count_text: format_count_in(kh.count, locale),
            share: kh.share,
            level: kh.level,
        })
        .collect();

    let (top_key_label, top_key_count, top_key_count_text) = keys
        .first()
        .map(|k| (Some(k.label.clone()), k.count, Some(k.count_text.clone())))
        .unwrap_or((None, 0, None));

    let mut shortcut_ranked: Vec<(String, i64)> = shortcut_map.into_iter().collect();
    shortcut_ranked.sort_by(|a, b| b.1.cmp(&a.1).then(a.0.cmp(&b.0)));
    let total_shortcuts: i64 = shortcut_ranked.iter().map(|(_, c)| *c).sum();
    let shortcuts: Vec<ShortcutRowDto> = shortcut_ranked
        .into_iter()
        .map(|(combo, count)| ShortcutRowDto {
            combo,
            count,
            count_text: format_count_in(count, locale),
            share: if total_shortcuts > 0 {
                count as f64 / total_shortcuts as f64
            } else {
                0.0
            },
        })
        .collect();

    let (peak_hour, peak_hour_keys) = hourly
        .iter()
        .copied()
        .enumerate()
        .max_by(|(hi, a), (hj, b)| a.cmp(b).then(hj.cmp(hi)))
        .filter(|(_, c)| *c > 0)
        .map(|(h, c)| (Some(h as u8), c))
        .unwrap_or((None, 0));

    let day_ranges = stats::period::day_ranges(first, last, day_start, &tz);
    let elapsed_days = day_ranges
        .iter()
        .filter(|(d, _)| *d <= today)
        .count()
        .max(1) as i64;
    let daily_avg_keys = totals.keys / elapsed_days;

    let app_map = load_app_map(db.as_ref());
    let mut app_ranked: Vec<(AppId, InputCounts)> = by_app_map.into_iter().collect();
    app_ranked.sort_by(|a, b| {
        b.1.keys
            .cmp(&a.1.keys)
            .then(b.1.clicks().cmp(&a.1.clicks()))
            .then(b.1.mouse_mm.cmp(&a.1.mouse_mm))
            .then(a.0.cmp(&b.0))
    });
    let app_inputs: Vec<AppInputRowDto> = app_ranked
        .into_iter()
        .take(8)
        .map(|(app_id, c)| {
            let clicks = c.clicks();
            AppInputRowDto {
                app_id,
                name: app_name_of(&app_map, app_id, locale),
                exe_name: app_exe_of(&app_map, app_id),
                icon_path: ensure_icon_cached(data_dir, db.as_ref(), app_id),
                color_index: color_index_for(app_id),
                keys: c.keys,
                keys_text: format_count_in(c.keys, locale),
                clicks,
                clicks_text: format_count_in(clicks, locale),
                scroll: c.scroll,
                mouse_mm: c.mouse_mm,
                mouse_distance_text: format_distance_in(c.mouse_mm, locale),
                key_share: if totals.keys > 0 {
                    c.keys as f64 / totals.keys as f64
                } else {
                    0.0
                },
            }
        })
        .collect();

    let basis = l10n::basis_label(mode, is_current, locale);
    let prev_clicks = prev_totals.clicks();
    let keys_delta_text = l10n::format_count_delta_text(
        totals.keys - prev_totals.keys,
        prev_totals.keys,
        basis,
        locale,
    );
    let clicks_delta_text =
        l10n::format_count_delta_text(totals.clicks() - prev_clicks, prev_clicks, basis, locale);
    let mouse_delta_text = l10n::format_distance_delta_text(
        totals.mouse_mm - prev_totals.mouse_mm,
        prev_totals.mouse_mm,
        basis,
        locale,
    );
    let scroll_mm = (totals.scroll.max(0) as f64 * convert::SCROLL_MM_PER_NOTCH).round() as i64;

    Ok(KeyboardPeriodDto {
        mode: mode.to_string(),
        keyboard_layout: cfg.appearance.keyboard_layout.as_str().to_string(),
        anchor: daytime::day_key(anchor),
        first_day: first_key,
        last_day: last_key,
        range_label,
        can_go_next: last < today,
        input: to_input_dto(&totals, locale),
        daily_avg_keys,
        daily_avg_keys_text: format_count_in(daily_avg_keys, locale),
        prev_keys: prev_totals.keys,
        keys_delta_text,
        prev_clicks,
        clicks_delta_text,
        prev_mouse_mm: prev_totals.mouse_mm,
        mouse_delta_text,
        scroll_distance_text: format_distance_in(scroll_mm, locale),
        keys_convert_text: l10n::safe_keys_convert_text(totals.keys, anchor, locale),
        mouse_convert_text: l10n::safe_mouse_convert_text(totals.mouse_mm, anchor, locale),
        scroll_convert_text: l10n::safe_scroll_convert_text(totals.scroll, anchor, locale),
        top_key_label,
        top_key_count,
        top_key_count_text,
        peak_hour,
        peak_hour_keys,
        total_shortcuts,
        total_shortcuts_text: format_count_in(total_shortcuts, locale),
        keys,
        shortcuts,
        hourly_keys: hourly.to_vec(),
        app_inputs,
    })
}

fn handle_appearance_get(data_dir: &Path) -> Result<AppearanceDto, String> {
    let config_path = data_dir.join(paths::CONFIG_FILE);
    let cfg = Config::load_or_default(&config_path);
    Ok(AppearanceDto {
        theme: cfg.appearance.theme.as_str().to_string(),
        language: cfg.appearance.language.as_str().to_string(),
        backdrop: cfg.appearance.backdrop.as_str().to_string(),
        accent_mode: cfg.appearance.accent_mode.as_str().to_string(),
        accent_color: cfg.appearance.normalized_accent_color(),
        recent_accent_colors: cfg.appearance.normalized_recent_accent_colors(),
    })
}

fn db_total_size_bytes(data_dir: &Path) -> u64 {
    let mut total = 0u64;
    for suffix in ["", "-wal", "-shm"] {
        let p = data_dir.join(format!("{}{suffix}", paths::DB_FILE));
        if let Ok(meta) = std::fs::metadata(&p) {
            total = total.saturating_add(meta.len());
        }
    }
    total
}

fn handle_settings_get(data_dir: &Path) -> Result<SettingsDto, String> {
    let config_path = data_dir.join(paths::CONFIG_FILE);
    let cfg = Config::load_or_default(&config_path);
    let locale = l10n::resolve_locale(&cfg);
    let tz = cfg.record.time_zone();
    let pipe = pipe_name_for(data_dir);
    let db = open_db_readonly(data_dir);

    let db_size_bytes = db_total_size_bytes(data_dir);
    let schema_version = db
        .as_ref()
        .and_then(|d| d.schema_version().ok())
        .unwrap_or(0);

    let mut known_apps: Vec<KnownAppDto> = db
        .as_ref()
        .and_then(|d| d.apps().ok())
        .unwrap_or_default()
        .into_iter()
        .map(|a| KnownAppDto {
            app_id: a.id,
            name: a.label().to_string(),
            exe_name: a.exe_name,
            icon_path: ensure_icon_cached(data_dir, db.as_ref(), a.id),
            excluded: a.excluded,
        })
        .collect();
    known_apps.sort_by_key(|a| a.name.to_lowercase());

    Ok(SettingsDto {
        theme: cfg.appearance.theme.as_str().to_string(),
        keyboard_layout: cfg.appearance.keyboard_layout.as_str().to_string(),
        language: cfg.appearance.language.as_str().to_string(),
        backdrop: cfg.appearance.backdrop.as_str().to_string(),
        accent_mode: cfg.appearance.accent_mode.as_str().to_string(),
        accent_color: cfg.appearance.normalized_accent_color(),
        recent_accent_colors: cfg.appearance.normalized_recent_accent_colors(),
        day_start_hour: cfg.record.day_start_hour,
        day_start_minute: cfg.record.day_start_minute,
        utc_offset_minutes: cfg.record.utc_offset_minutes,
        idle_minutes: cfg.record.idle_minutes,
        allowlist_enabled: cfg.record.allowlist_enabled,
        excluded_apps: cfg.record.excluded_apps,
        allowed_apps: cfg.record.allowed_apps,
        known_apps,
        autostart_enabled: autostart::is_enabled(),
        autostart_available: autostart::is_available(),
        daemon: query_daemon_status(&pipe, &tz, locale),
        data_dir: data_dir.to_string_lossy().into_owned(),
        db_size_bytes,
        schema_version,
        version: env!("CARGO_PKG_VERSION").to_string(),
    })
}

fn dedup_exe_list(list: Vec<String>) -> Vec<String> {
    let mut out = Vec::new();
    for raw in list {
        let s = raw.trim();
        if !s.is_empty() && !out.iter().any(|e: &String| e.eq_ignore_ascii_case(s)) {
            out.push(s.to_string());
        }
    }
    out
}

fn handle_settings_save(data_dir: &Path, payload: &[u8]) -> Result<SettingsSaveResultDto, String> {
    let locale = l10n::resolve_locale_for_dir(data_dir);
    let req: SettingsSaveRequest = serde_json::from_slice(payload)
        .map_err(|e| l10n::with_detail(Msg::InvalidConfigParams, locale, e))?;

    if req.day_start_hour >= 24 || req.day_start_minute >= 60 {
        return Err(l10n::text(Msg::DayStartOutOfRange, locale).to_string());
    }
    if req.idle_minutes == 0 || req.idle_minutes > 120 {
        return Err(l10n::text(Msg::IdleMinutesOutOfRange, locale).to_string());
    }
    if let Some(off) = req.utc_offset_minutes
        && !(-720..=840).contains(&off)
    {
        return Err(l10n::text(Msg::UtcOffsetOutOfRange, locale).to_string());
    }

    let config_path = data_dir.join(paths::CONFIG_FILE);
    // A2：区分首次启动与配置损坏，损坏文件不静默覆盖
    let mut cfg = Config::load(&config_path)
        .map_err(|e| l10n::with_detail(Msg::ConfigCorruptRefused, locale, e))?;

    let old_record = cfg.record.clone();
    let old_language = cfg.appearance.language;
    cfg.appearance.theme = ThemeMode::parse(&req.theme).unwrap_or(ThemeMode::System);
    if let Some(ref layout) = req.keyboard_layout {
        cfg.appearance.keyboard_layout =
            KeyboardLayout::parse(layout).unwrap_or(KeyboardLayout::Full104);
    }
    if let Some(ref lang) = req.language {
        cfg.appearance.language = Language::parse(lang).unwrap_or(Language::System);
    }
    if let Some(ref b) = req.backdrop {
        cfg.appearance.backdrop = BackdropMode::parse(b).unwrap_or_default();
    }
    if let Some(ref m) = req.accent_mode {
        cfg.appearance.accent_mode = AccentMode::parse(m).unwrap_or_default();
    }
    if let Some(ref raw_color) = req.accent_color {
        let trimmed = raw_color.trim();
        if !trimmed.is_empty() {
            let norm = normalize_hex_color(trimmed).ok_or_else(|| {
                l10n::with_detail(Msg::InvalidConfigParams, locale, "accent_color (#RRGGBB)")
            })?;
            cfg.appearance.accent_color = Some(norm);
        }
    }
    if let Some(ref recent) = req.recent_accent_colors {
        cfg.appearance.recent_accent_colors =
            normalize_recent_accent_colors(recent, MAX_RECENT_ACCENT_COLORS);
    } else {
        cfg.appearance.recent_accent_colors = cfg.appearance.normalized_recent_accent_colors();
    }
    let next_locale = l10n::resolve_locale(&cfg);
    cfg.record.day_start_hour = req.day_start_hour;
    cfg.record.day_start_minute = req.day_start_minute;
    cfg.record.utc_offset_minutes = req.utc_offset_minutes;
    cfg.record.idle_minutes = req.idle_minutes;
    cfg.record.allowlist_enabled = req.allowlist_enabled;
    cfg.record.excluded_apps = dedup_exe_list(req.excluded_apps);
    cfg.record.allowed_apps = dedup_exe_list(req.allowed_apps);

    cfg.save(&config_path)
        .map_err(|e| l10n::with_detail(Msg::SaveConfigFailed, next_locale, e))?;

    let record_changed = old_record != cfg.record;
    let mut warning = None;
    let db_path = data_dir.join(paths::DB_FILE);
    if !old_record.same_app_filter(&cfg.record) && db_path.is_file() {
        match Db::open(&db_path)
            .and_then(|db| fluenttime_core::export::sync_excluded(db.conn(), &cfg.record))
        {
            Ok(_) => {}
            Err(e) => {
                warning = Some(l10n::with_detail(Msg::SyncExcludedFailed, next_locale, e));
            }
        }
    }

    let pipe = pipe_name_for(data_dir);
    let daemon_synced = matches!(
        pipe_client::request(&pipe, &Request::ReloadConfig, DEFAULT_TIMEOUT),
        Ok(Response::Ok)
    );
    let daemon_relevant_changed = record_changed || old_language != cfg.appearance.language;
    if daemon_relevant_changed && !daemon_synced && warning.is_none() {
        warning = Some(l10n::text(Msg::SavedDaemonOffline, next_locale).to_string());
    }

    Ok(SettingsSaveResultDto {
        saved: true,
        daemon_synced,
        warning,
    })
}

fn handle_notifications_get(data_dir: &Path) -> Result<NotificationsOverviewDto, String> {
    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
    let locale = l10n::resolve_locale(&cfg);
    let tz = cfg.record.time_zone();
    let day_start = cfg.day_start();
    let pipe = pipe_name_for(data_dir);

    let db = open_db_readonly(data_dir);
    let (snapshot, _running, delta) = pipe_client::live_snapshot(db.as_ref(), &pipe);
    let now = delta
        .as_ref()
        .map_or_else(now_unix, |d| d.now.max(now_unix()));
    let today = daytime::logical_day(now, day_start, &tz);
    let today_local = daytime::local_date(now, &tz);
    let today_range = TimeRange::from(daytime::day_range(today, day_start, &tz));
    let today_key = daytime::day_key(today);

    let (
        mut spans,
        reminder_state,
        raw_history,
        today_notification_count,
        total_notification_count,
    ) = if let Some(ref db_ref) = db {
        let conn = db_ref.conn();
        let s = if cfg.reminders.app_limits.is_empty() {
            Vec::new()
        } else {
            stats::focus_spans(conn, today_range).unwrap_or_default()
        };
        let st = ReminderState::load(conn).unwrap_or_default();
        let hist = nk::recent_notifications(conn, 100).unwrap_or_default();
        let today_cnt =
            nk::count_notifications_in(conn, today_range.start, today_range.end).unwrap_or(0);
        let total_cnt = nk::count_notifications(conn).unwrap_or(0);
        (s, st, hist, today_cnt, total_cnt)
    } else {
        (Vec::new(), ReminderState::default(), Vec::new(), 0, 0)
    };

    drop(snapshot);

    if let Some(ref d) = delta
        && !cfg.reminders.app_limits.is_empty()
    {
        merge_live_spans(&mut spans, d, today_range);
    }

    let app_map = load_app_map(db.as_ref());

    // exe_name (lowercase) -> 代表性的 AppInfo（用于展示友好名与真实图标）
    let mut exe_info: HashMap<String, &AppInfo> = HashMap::new();
    for info in app_map.values() {
        let key = info.exe_name.trim().to_ascii_lowercase();
        if key.is_empty() {
            continue;
        }
        exe_info
            .entry(key)
            .and_modify(|cur| {
                if cur.excluded && !info.excluded {
                    *cur = info;
                }
            })
            .or_insert(info);
    }

    let mut usage_by_exe: HashMap<String, i64> = HashMap::new();
    for sp in &spans {
        if let Some(info) = app_map.get(&sp.app_id)
            && !info.excluded
        {
            let key = info.exe_name.trim().to_ascii_lowercase();
            *usage_by_exe.entry(key).or_insert(0) += (sp.end_ts - sp.start_ts).max(0);
        }
    }

    let app_limits: Vec<AppLimitItemDto> = cfg
        .reminders
        .app_limits
        .iter()
        .map(|limit| {
            let exe_key = limit.exe_name.trim().to_ascii_lowercase();
            let info = exe_info.get(&exe_key).copied();
            let used_secs = usage_by_exe.get(&exe_key).copied().unwrap_or(0);
            let limit_secs = i64::from(limit.minutes_per_day.max(1)) * 60;
            let ratio = used_secs as f64 / limit_secs as f64;
            let percent = ((used_secs * 100) / limit_secs).clamp(0, 999) as u32;
            let fired_80 = reminder_state.limits_fired.iter().any(|f| {
                f.day == today_key
                    && f.percent == 80
                    && f.exe_name
                        .trim()
                        .eq_ignore_ascii_case(limit.exe_name.trim())
            });
            let fired_100 = reminder_state.limits_fired.iter().any(|f| {
                f.day == today_key
                    && f.percent == 100
                    && f.exe_name
                        .trim()
                        .eq_ignore_ascii_case(limit.exe_name.trim())
            });

            AppLimitItemDto {
                exe_name: limit.exe_name.clone(),
                display_name: info
                    .map(|a| a.label().to_string())
                    .unwrap_or_else(|| strip_exe_suffix(&limit.exe_name)),
                app_id: info.map(|a| a.id),
                icon_path: info.and_then(|a| ensure_icon_cached(data_dir, db.as_ref(), a.id)),
                color_index: info
                    .map(|a| color_index_for(a.id))
                    .unwrap_or_else(|| color_index_for_exe(&limit.exe_name)),
                minutes_per_day: limit.minutes_per_day,
                limit_text: format_duration_in(limit_secs, locale),
                enabled: limit.enabled,
                excluded_by_filter: cfg.record.is_excluded(&limit.exe_name),
                used_secs,
                used_text: format_duration_in(used_secs, locale),
                ratio,
                percent,
                reached_80: used_secs * 100 >= limit_secs * 80 || fired_80,
                reached_100: used_secs >= limit_secs || fired_100,
            }
        })
        .collect();

    // 当前待送达队列（稍后提醒 + 免打扰推迟中，过滤已过期与已关闭项）
    let mut queued: Vec<QueuedReminderDto> = Vec::new();
    for s in &reminder_state.snoozed {
        let enabled = match s.kind {
            SnoozeKind::Sedentary => cfg.reminders.sedentary.enabled,
            SnoozeKind::Eye => cfg.reminders.eye.enabled,
            SnoozeKind::LateNight => cfg.reminders.late_night.enabled,
        };
        if !enabled || s.due_at + 600 < now {
            continue;
        }
        let kind_str = s.kind.as_str();
        let (_, label) = l10n::notification_kind_meta(kind_str, locale);
        let hhmm = l10n::format_clock_hhmm(s.due_at, &tz);
        queued.push(QueuedReminderDto {
            state: "snoozed".to_string(),
            kind: kind_str.to_string(),
            label: label.to_string(),
            detail: l10n::queued_snooze_detail(&hhmm, locale),
            due_ts: s.due_at,
        });
    }
    let max_defer_secs = i64::from(cfg.dnd.max_defer_minutes) * 60;
    for p in &reminder_state.pending {
        if now - p.due_at > max_defer_secs {
            continue;
        }
        let (kind_str, enabled) = match &p.kind {
            ReminderKind::Sedentary { .. } => (nk::KIND_SEDENTARY, cfg.reminders.sedentary.enabled),
            ReminderKind::EyeCare => (nk::KIND_EYE, cfg.reminders.eye.enabled),
            ReminderKind::LateNight { .. } => {
                (nk::KIND_LATE_NIGHT, cfg.reminders.late_night.enabled)
            }
            ReminderKind::AppLimit { exe_name, .. } => (
                nk::KIND_APP_LIMIT,
                !cfg.record.is_excluded(exe_name)
                    && cfg
                        .reminders
                        .app_limits
                        .iter()
                        .any(|l| l.enabled && l.exe_name.eq_ignore_ascii_case(exe_name)),
            ),
        };
        if !enabled {
            continue;
        }
        let (_, label) = l10n::notification_kind_meta(kind_str, locale);
        let hhmm = l10n::format_clock_hhmm(p.due_at, &tz);
        queued.push(QueuedReminderDto {
            state: "deferred".to_string(),
            kind: kind_str.to_string(),
            label: label.to_string(),
            detail: l10n::queued_defer_detail(&hhmm, locale),
            due_ts: p.due_at,
        });
    }
    queued.sort_by_key(|q| q.due_ts);

    let history: Vec<NotificationLogItemDto> = raw_history
        .into_iter()
        .map(|entry| {
            let (category, kind_label) = l10n::notification_kind_meta(&entry.kind, locale);
            let is_today = entry.ts >= today_range.start && entry.ts < today_range.end;
            NotificationLogItemDto {
                ts: entry.ts,
                kind: entry.kind,
                category: category.to_string(),
                kind_label: kind_label.to_string(),
                title: entry.title,
                body: entry.body,
                time_label: l10n::format_notification_time(entry.ts, today_local, &tz, locale),
                is_today,
            }
        })
        .collect();

    let mut known_apps: Vec<KnownAppDto> = app_map
        .into_values()
        .map(|a| KnownAppDto {
            app_id: a.id,
            name: a.label().to_string(),
            exe_name: a.exe_name,
            icon_path: ensure_icon_cached(data_dir, db.as_ref(), a.id),
            excluded: a.excluded,
        })
        .collect();
    known_apps.sort_by_key(|a| a.name.to_lowercase());

    let minute_of_day = (daytime::local_secs_of_day(now, &tz) / 60) as u32;
    let in_quiet_hours = cfg.dnd.in_quiet_hours(minute_of_day);

    Ok(NotificationsOverviewDto {
        sedentary: SedentaryConfigDto {
            enabled: cfg.reminders.sedentary.enabled,
            minutes: cfg.reminders.sedentary.minutes,
            break_minutes: cfg.reminders.sedentary.break_minutes,
        },
        eye: EyeCareConfigDto {
            enabled: cfg.reminders.eye.enabled,
            interval_minutes: cfg.reminders.eye.interval_minutes,
            look_away_secs: cfg.reminders.eye.look_away_secs,
        },
        late_night: LateNightConfigDto {
            enabled: cfg.reminders.late_night.enabled,
            after: cfg.reminders.late_night.after.to_string(),
        },
        app_limits,
        dnd: DndConfigDto {
            when_fullscreen: cfg.dnd.when_fullscreen,
            follow_focus_assist: cfg.dnd.follow_focus_assist,
            quiet_hours: cfg.dnd.quiet_hours,
            quiet_start: cfg.dnd.quiet_start.to_string(),
            quiet_end: cfg.dnd.quiet_end.to_string(),
            max_defer_minutes: cfg.dnd.max_defer_minutes,
        },
        rituals: RitualsConfigDto {
            morning: cfg.rituals.morning,
            wrap_up: cfg.rituals.wrap_up,
            wrap_up_after: cfg.rituals.wrap_up_after.to_string(),
            weekly_report: cfg.rituals.weekly_report,
            milestones: cfg.rituals.milestones,
            recap_missed_wrap_up: cfg.rituals.recap_missed_wrap_up,
        },
        in_quiet_hours,
        day_start_label: format!(
            "{:02}:{:02}",
            cfg.record.day_start_hour, cfg.record.day_start_minute
        ),
        today_notification_count,
        total_notification_count,
        queued,
        history,
        known_apps,
        daemon: query_daemon_status(&pipe, &tz, locale),
    })
}

fn handle_notifications_save(
    data_dir: &Path,
    payload: &[u8],
) -> Result<SettingsSaveResultDto, String> {
    let locale = l10n::resolve_locale_for_dir(data_dir);
    let req: NotificationsSaveRequest = serde_json::from_slice(payload)
        .map_err(|e| l10n::with_detail(Msg::InvalidReminderParams, locale, e))?;

    if !(5..=480).contains(&req.sedentary.minutes) {
        return Err(l10n::text(Msg::SedentaryMinutesRange, locale).to_string());
    }
    if !(1..=60).contains(&req.sedentary.break_minutes) {
        return Err(l10n::text(Msg::SedentaryBreakRange, locale).to_string());
    }
    if !(5..=180).contains(&req.eye.interval_minutes) {
        return Err(l10n::text(Msg::EyeIntervalRange, locale).to_string());
    }
    if !(5..=120).contains(&req.eye.look_away_secs) {
        return Err(l10n::text(Msg::EyeLookAwayRange, locale).to_string());
    }
    if !(5..=240).contains(&req.dnd.max_defer_minutes) {
        return Err(l10n::text(Msg::MaxDeferRange, locale).to_string());
    }

    let late_night_after = ClockTime::parse(&req.late_night.after).ok_or_else(|| {
        l10n::with_detail(Msg::InvalidLateNightTime, locale, &req.late_night.after)
    })?;
    let quiet_start = ClockTime::parse(&req.dnd.quiet_start).ok_or_else(|| {
        l10n::with_detail(Msg::InvalidQuietStartTime, locale, &req.dnd.quiet_start)
    })?;
    let quiet_end = ClockTime::parse(&req.dnd.quiet_end)
        .ok_or_else(|| l10n::with_detail(Msg::InvalidQuietEndTime, locale, &req.dnd.quiet_end))?;
    let wrap_up_after = ClockTime::parse(&req.rituals.wrap_up_after).ok_or_else(|| {
        l10n::with_detail(Msg::InvalidWrapUpTime, locale, &req.rituals.wrap_up_after)
    })?;

    let mut clean_limits: Vec<AppLimit> = Vec::with_capacity(req.app_limits.len());
    for item in req.app_limits {
        let exe = item.exe_name.trim();
        if exe.is_empty() {
            return Err(l10n::text(Msg::EmptyExeName, locale).to_string());
        }
        if !(5..=1440).contains(&item.minutes_per_day) {
            return Err(format!(
                "{exe}: {}",
                l10n::text(Msg::AppLimitMinutesRange, locale)
            ));
        }
        if let Some(existing) = clean_limits
            .iter_mut()
            .find(|x| x.exe_name.eq_ignore_ascii_case(exe))
        {
            existing.minutes_per_day = item.minutes_per_day;
            existing.enabled = item.enabled;
        } else {
            clean_limits.push(AppLimit {
                exe_name: exe.to_string(),
                minutes_per_day: item.minutes_per_day,
                enabled: item.enabled,
            });
        }
    }

    let config_path = data_dir.join(paths::CONFIG_FILE);
    // A2：损坏的配置文件拒绝静默覆盖
    let mut cfg = Config::load(&config_path)
        .map_err(|e| l10n::with_detail(Msg::ConfigCorruptRefused, locale, e))?;

    cfg.reminders.sedentary.enabled = req.sedentary.enabled;
    cfg.reminders.sedentary.minutes = req.sedentary.minutes;
    cfg.reminders.sedentary.break_minutes = req.sedentary.break_minutes;

    cfg.reminders.eye.enabled = req.eye.enabled;
    cfg.reminders.eye.interval_minutes = req.eye.interval_minutes;
    cfg.reminders.eye.look_away_secs = req.eye.look_away_secs;

    cfg.reminders.late_night.enabled = req.late_night.enabled;
    cfg.reminders.late_night.after = late_night_after;

    cfg.reminders.app_limits = clean_limits;

    cfg.dnd.when_fullscreen = req.dnd.when_fullscreen;
    cfg.dnd.follow_focus_assist = req.dnd.follow_focus_assist;
    cfg.dnd.quiet_hours = req.dnd.quiet_hours;
    cfg.dnd.quiet_start = quiet_start;
    cfg.dnd.quiet_end = quiet_end;
    cfg.dnd.max_defer_minutes = req.dnd.max_defer_minutes;

    cfg.rituals.morning = req.rituals.morning;
    cfg.rituals.wrap_up = req.rituals.wrap_up;
    cfg.rituals.wrap_up_after = wrap_up_after;
    cfg.rituals.weekly_report = req.rituals.weekly_report;
    cfg.rituals.milestones = req.rituals.milestones;
    cfg.rituals.recap_missed_wrap_up = req.rituals.recap_missed_wrap_up;

    cfg.save(&config_path)
        .map_err(|e| l10n::with_detail(Msg::SaveReminderConfigFailed, locale, e))?;

    let pipe = pipe_name_for(data_dir);
    let daemon_synced = matches!(
        pipe_client::request(&pipe, &Request::ReloadConfig, DEFAULT_TIMEOUT),
        Ok(Response::Ok)
    );
    let warning = if daemon_synced {
        None
    } else {
        Some(l10n::text(Msg::RulesSavedDaemonOffline, locale).to_string())
    };

    Ok(SettingsSaveResultDto {
        saved: true,
        daemon_synced,
        warning,
    })
}

fn handle_notifications_test(data_dir: &Path) -> Result<NotificationTestResultDto, String> {
    let locale = l10n::resolve_locale_for_dir(data_dir);
    let pipe = pipe_name_for(data_dir);
    match pipe_client::request(&pipe, &Request::TestNotification, DEFAULT_TIMEOUT) {
        Ok(Response::Ok) => Ok(NotificationTestResultDto {
            sent: true,
            message: l10n::test_notification_sent_msg(locale).to_string(),
        }),
        Ok(Response::Error { message }) => Err(message),
        Ok(_) => Err(l10n::text(Msg::UnexpectedDaemonResponse, locale).to_string()),
        Err(e) if e.kind() == std::io::ErrorKind::NotFound || e.raw_os_error() == Some(2) => {
            Err(l10n::text(Msg::DaemonNotRunningForTest, locale).to_string())
        }
        Err(e) => Err(l10n::with_detail(Msg::ConnectDaemonFailed, locale, e)),
    }
}

fn achievement_kind_key(kind: AchievementKind) -> &'static str {
    match kind {
        AchievementKind::Cumulative => "cumulative",
        AchievementKind::Moment => "moment",
        AchievementKind::Habit => "habit",
        AchievementKind::Hidden => "hidden",
    }
}

fn format_unlocked_date(ts: i64, tz: &dyn TimeZone, locale: Locale) -> String {
    let d = daytime::local_date(ts, tz);
    format_full_date(d, locale)
}

fn to_achievement_dto(
    status: &achievements::AchievementStatus,
    tz: &dyn TimeZone,
    locale: Locale,
) -> AchievementItemDto {
    let unlocked = status.is_unlocked();
    let masked = status.def.kind == AchievementKind::Hidden && !unlocked;
    let fraction = status.fraction();
    let percent = (fraction * 100.0).floor().clamp(0.0, 100.0) as u32;
    let (_, _, unit) = status.def.localized(locale);
    let shown_progress = if unlocked {
        status.def.target
    } else {
        status.progress
    };

    AchievementItemDto {
        id: status.def.id.to_string(),
        name: status.shown_name_in(locale).to_string(),
        description: status.shown_description_in(locale).to_string(),
        kind: achievement_kind_key(status.def.kind).to_string(),
        kind_label: status.def.kind.label_in(locale).to_string(),
        progress: shown_progress,
        target: status.def.target,
        unit: unit.to_string(),
        progress_text: format!("{} {unit}", format_count_in(shown_progress, locale)),
        target_text: format!("{} {unit}", format_count_in(status.def.target, locale)),
        fraction,
        percent,
        unlocked,
        masked,
        unlocked_at: status.unlocked_at,
        unlocked_date_label: status
            .unlocked_at
            .map(|ts| format_unlocked_date(ts, tz, locale)),
    }
}

fn handle_achievements_list(data_dir: &Path) -> Result<AchievementsOverviewDto, String> {
    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
    let locale = l10n::resolve_locale(&cfg);
    let tz = cfg.record.time_zone();
    let day_start = cfg.day_start();
    let now = now_unix();
    let db = open_db_readonly(data_dir);

    let (statuses, pending_defs, days_recorded) = if let Some(ref db_ref) = db {
        let conn = db_ref.conn();
        let list = achievements::list_with_progress(conn)
            .map_err(|e| l10n::with_detail(Msg::QueryMilestonesFailed, locale, e))?;
        let pending = achievements::pending_celebrations(conn).unwrap_or_default();
        let days = stats::days_together(conn, now, day_start, &tz).unwrap_or(1);
        (list, pending, days)
    } else {
        let list = ACHIEVEMENTS
            .iter()
            .map(|def| achievements::AchievementStatus {
                def,
                progress: 0,
                unlocked_at: None,
            })
            .collect();
        (list, Vec::new(), 1)
    };

    let items: Vec<AchievementItemDto> = statuses
        .iter()
        .map(|s| to_achievement_dto(s, &tz, locale))
        .collect();

    let by_id: HashMap<&str, &AchievementItemDto> =
        items.iter().map(|i| (i.id.as_str(), i)).collect();

    let pending_celebrations: Vec<AchievementItemDto> = pending_defs
        .into_iter()
        .map(|def| {
            if let Some(existing) = by_id.get(def.id) {
                let (name, description, _) = def.localized(locale);
                let mut dto = (*existing).clone();
                dto.unlocked = true;
                dto.masked = false;
                dto.name = name.to_string();
                dto.description = description.to_string();
                dto
            } else {
                to_achievement_dto(
                    &achievements::AchievementStatus {
                        def,
                        progress: def.target,
                        unlocked_at: Some(now),
                    },
                    &tz,
                    locale,
                )
            }
        })
        .collect();

    let total_count = items.len();
    let unlocked_count = items.iter().filter(|i| i.unlocked).count();
    let hidden_total = items.iter().filter(|i| i.kind == "hidden").count();
    let hidden_unlocked = items
        .iter()
        .filter(|i| i.kind == "hidden" && i.unlocked)
        .count();

    Ok(AchievementsOverviewDto {
        total_count,
        unlocked_count,
        hidden_total,
        hidden_unlocked,
        days_recorded,
        items,
        pending_celebrations,
    })
}

fn handle_achievements_clear_celebrations(data_dir: &Path) -> Result<bool, String> {
    let locale = l10n::resolve_locale_for_dir(data_dir);
    let db_path = data_dir.join(paths::DB_FILE);
    if !db_path.is_file() {
        return Ok(true);
    }
    let db = Db::open(&db_path).map_err(|e| l10n::with_detail(Msg::OpenDbFailed, locale, e))?;
    achievements::clear_pending_celebrations(&db)
        .map_err(|e| l10n::with_detail(Msg::ClearCelebrationsFailed, locale, e))?;
    Ok(true)
}

fn handle_notifications_clear_history(data_dir: &Path) -> Result<ClearHistoryResultDto, String> {
    let locale = l10n::resolve_locale_for_dir(data_dir);
    let db_path = data_dir.join(paths::DB_FILE);
    if !db_path.is_file() {
        return Ok(ClearHistoryResultDto { cleared_count: 0 });
    }
    let db = Db::open(&db_path).map_err(|e| l10n::with_detail(Msg::OpenDbFailed, locale, e))?;
    let cleared_count = nk::clear_notifications(db.conn())
        .map_err(|e| l10n::with_detail(Msg::ClearNotifHistoryFailed, locale, e))?;
    Ok(ClearHistoryResultDto { cleared_count })
}

fn handle_daemon_pause(data_dir: &Path, payload: &[u8]) -> Result<DaemonStatusDto, String> {
    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
    let locale = l10n::resolve_locale(&cfg);
    let req: PauseRequest = serde_json::from_slice(payload)
        .map_err(|e| l10n::with_detail(Msg::InvalidParams, locale, e))?;
    let tz = cfg.record.time_zone();
    let pipe = pipe_name_for(data_dir);

    let duration = if req.until_tomorrow {
        PauseFor::UntilTomorrow
    } else {
        PauseFor::Minutes(req.minutes.unwrap_or(30).max(1))
    };

    pipe_client::request(&pipe, &Request::Pause { duration }, DEFAULT_TIMEOUT)
        .map_err(|e| l10n::with_detail(Msg::PauseDaemonFailed, locale, e))?;

    Ok(query_daemon_status(&pipe, &tz, locale))
}

fn handle_daemon_resume(data_dir: &Path) -> Result<DaemonStatusDto, String> {
    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
    let locale = l10n::resolve_locale(&cfg);
    let tz = cfg.record.time_zone();
    let pipe = pipe_name_for(data_dir);

    pipe_client::request(&pipe, &Request::Resume, DEFAULT_TIMEOUT)
        .map_err(|e| l10n::with_detail(Msg::ResumeDaemonFailed, locale, e))?;

    Ok(query_daemon_status(&pipe, &tz, locale))
}

fn handle_daemon_launch(data_dir: &Path) -> Result<DaemonStatusDto, String> {
    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
    let locale = l10n::resolve_locale(&cfg);
    let tz = cfg.record.time_zone();
    let pipe = pipe_name_for(data_dir);

    let initial = query_daemon_status(&pipe, &tz, locale);
    if initial.running {
        return Ok(initial);
    }

    let daemon_exe = autostart::daemon_path()
        .filter(|p| p.is_file())
        .ok_or_else(|| l10n::text(Msg::DaemonExeNotFound, locale).to_string())?;
    let mut cmd = std::process::Command::new(&daemon_exe);
    if let Some(dir) = daemon_exe.parent() {
        cmd.current_dir(dir);
    }
    cmd.stdin(std::process::Stdio::null())
        .stdout(std::process::Stdio::null())
        .stderr(std::process::Stdio::null());
    if let Ok(default_dir) = paths::data_dir()
        && !same_path(&default_dir, data_dir)
    {
        cmd.env(paths::DATA_DIR_ENV, data_dir);
    }
    let mut child = cmd
        .spawn()
        .map_err(|e| l10n::with_detail(Msg::LaunchDaemonFailed, locale, e))?;

    let deadline = std::time::Instant::now() + std::time::Duration::from_millis(1500);
    loop {
        let exited = matches!(child.try_wait(), Ok(Some(_)));
        let status = query_daemon_status(&pipe, &tz, locale);
        if status.running || exited {
            return Ok(status);
        }
        let now = std::time::Instant::now();
        if now >= deadline {
            return Ok(status);
        }
        std::thread::sleep(
            std::time::Duration::from_millis(50).min(deadline.saturating_duration_since(now)),
        );
    }
}

/// 导出临时目录守卫：未提交前发生任何错误均自动删除临时目录，不留垃圾。
struct StagingDirGuard(Option<PathBuf>);

impl StagingDirGuard {
    fn new(path: PathBuf) -> Self {
        Self(Some(path))
    }

    fn path(&self) -> &Path {
        self.0.as_deref().unwrap_or_else(|| Path::new(""))
    }

    fn disarm(&mut self) {
        self.0 = None;
    }
}

impl Drop for StagingDirGuard {
    fn drop(&mut self) {
        if let Some(dir) = self.0.take() {
            let _ = std::fs::remove_dir_all(dir);
        }
    }
}

/// 同父目录安全替换目录：若目标目录已存在，先移至隐藏备份目录，再移入新目录；失败时自动回滚备份。
fn commit_staging_dir(staging: &Path, target: &Path) -> std::io::Result<()> {
    if !target.exists() {
        return std::fs::rename(staging, target);
    }
    let unique_nanos = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map_or(0, |d| d.as_nanos());
    let backup = target.with_file_name(format!(
        ".{}.bak-{}-{}",
        target
            .file_name()
            .and_then(|n| n.to_str())
            .unwrap_or("export"),
        std::process::id(),
        unique_nanos
    ));
    std::fs::rename(target, &backup)?;
    match std::fs::rename(staging, target) {
        Ok(()) => {
            let _ = std::fs::remove_dir_all(&backup);
            Ok(())
        }
        Err(err) => {
            let _ = std::fs::rename(&backup, target);
            Err(err)
        }
    }
}

fn handle_data_export(data_dir: &Path, payload: &[u8]) -> Result<ExportResultDto, String> {
    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
    let locale = l10n::resolve_locale(&cfg);
    let req: ExportRequest = serde_json::from_slice(payload)
        .map_err(|e| l10n::with_detail(Msg::InvalidExportParams, locale, e))?;
    let target_base = PathBuf::from(req.target_dir.trim());
    if req.target_dir.trim().is_empty() || !target_base.is_dir() {
        return Err(l10n::text(Msg::ExportDirNotFound, locale).to_string());
    }
    let db_path = data_dir.join(paths::DB_FILE);
    if !db_path.is_file() {
        return Err(l10n::text(Msg::NoDbToExport, locale).to_string());
    }

    let tz = cfg.record.time_zone();
    let now = now_unix();
    let out_dir = target_base.join(format!(
        "FluentTime-Export-{}",
        daytime::day_key(daytime::local_date(now, &tz))
    ));
    let unique_nanos = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map_or(0, |d| d.as_nanos());
    let staging_dir = target_base.join(format!(
        ".FluentTime-Export-{}-{}.tmp",
        std::process::id(),
        unique_nanos
    ));
    let mut staging_guard = StagingDirGuard::new(staging_dir);

    let db =
        Db::open_readonly(&db_path).map_err(|e| l10n::with_detail(Msg::OpenDbFailed, locale, e))?;
    // A4：同一只读事务快照内导出所有表，避免跨表不一致
    let tx = db
        .conn()
        .unchecked_transaction()
        .map_err(|e| l10n::with_detail(Msg::SnapshotFailed, locale, e))?;
    let _ = tx.query_row("SELECT COUNT(*) FROM sqlite_schema", [], |_| Ok(()));

    let fmt = req.format.to_ascii_lowercase();
    let is_json = fmt == "json";
    let file_count = if is_json {
        let _ = fluenttime_core::export::export_json(&tx, staging_guard.path(), now)
            .map_err(|e| l10n::with_detail(Msg::ExportJsonFailed, locale, e))?;
        1
    } else {
        let files = fluenttime_core::export::export_csv(&tx, staging_guard.path())
            .map_err(|e| l10n::with_detail(Msg::ExportCsvFailed, locale, e))?;
        files.len()
    };
    drop(tx);
    drop(db);

    commit_staging_dir(staging_guard.path(), &out_dir).map_err(|e| {
        l10n::with_detail(
            if is_json {
                Msg::ExportJsonFailed
            } else {
                Msg::ExportCsvFailed
            },
            locale,
            e,
        )
    })?;
    staging_guard.disarm();

    let output_path = if is_json {
        out_dir
            .join("fluenttime-export.json")
            .to_string_lossy()
            .into_owned()
    } else {
        out_dir.to_string_lossy().into_owned()
    };

    Ok(ExportResultDto {
        output_path,
        format: if is_json { "json" } else { "csv" }.to_string(),
        file_count,
    })
}

/// 单写者清库协议：
/// - daemon 在线时优先通过 `Request::ClearAllData` 在 daemon 唯一长连接内原子完成删表、VACUUM、WAL 截断与内存重置；
/// - 若遇到尚未支持 `ClearAllData` 的旧版 daemon，回退至 Pause -> 本地清库 -> DataReset -> 恢复协议；
/// - daemon 离线时直接本地 `Db::open` 执行清库与物理擦除。
fn handle_data_clear_all(data_dir: &Path) -> Result<ClearAllResultDto, String> {
    let locale = l10n::resolve_locale_for_dir(data_dir);
    let pipe = pipe_name_for(data_dir);
    let daemon_before = match pipe_client::request(&pipe, &Request::Status, DEFAULT_TIMEOUT) {
        Ok(Response::Status(s)) => Some(s.paused_until),
        Err(e) if e.kind() == std::io::ErrorKind::NotFound => None,
        Err(e) if e.raw_os_error() == Some(2) => None, // ERROR_FILE_NOT_FOUND
        Err(e) => {
            return Err(l10n::with_detail(
                Msg::DaemonCommErrorClearAborted,
                locale,
                e,
            ));
        }
        Ok(_) => {
            return Err(l10n::text(Msg::DaemonBadStatusClearAborted, locale).to_string());
        }
    };

    // daemon 在线时优先由 daemon 单写者长连接直接完成删表 + VACUUM + WAL 截断 + 内存清空。
    if daemon_before.is_some() {
        match pipe_client::request(
            &pipe,
            &Request::ClearAllData,
            std::time::Duration::from_secs(10),
        ) {
            Ok(Response::Ok) => {
                clear_icon_cache(data_dir);
                return Ok(ClearAllResultDto {
                    cleared: true,
                    daemon_reset: true,
                    warning: None,
                });
            }
            Ok(Response::Error { message }) if message.contains("unknown variant") => {
                // 兼容尚未升级的旧版 daemon，向下走传统 Pause + 本地清库 + DataReset 协议。
            }
            Ok(Response::Error { message }) => {
                return Err(l10n::with_detail(Msg::ClearDbFailed, locale, message));
            }
            Ok(_) => {
                return Err(l10n::text(Msg::UnexpectedDaemonResponse, locale).to_string());
            }
            Err(e) => {
                return Err(l10n::with_detail(
                    Msg::DaemonCommErrorClearAborted,
                    locale,
                    e,
                ));
            }
        }
    }

    if daemon_before.is_some() {
        match pipe_client::request(
            &pipe,
            &Request::Pause {
                duration: PauseFor::Minutes(10),
            },
            std::time::Duration::from_millis(800),
        ) {
            Ok(Response::Ok) => {}
            Ok(Response::Error { message }) => {
                return Err(l10n::with_detail(
                    Msg::DaemonPauseErrorClearAborted,
                    locale,
                    message,
                ));
            }
            Ok(_) => {
                return Err(l10n::text(Msg::DaemonPauseUnconfirmedClearAborted, locale).to_string());
            }
            Err(e) => {
                return Err(l10n::with_detail(
                    Msg::DaemonPauseTimeoutClearAborted,
                    locale,
                    e,
                ));
            }
        }
    }

    let restore_daemon = |before: Option<Option<i64>>| match before {
        Some(None) => {
            let _ = pipe_client::request(&pipe, &Request::Resume, DEFAULT_TIMEOUT);
        }
        Some(Some(until)) => {
            let left = (until - now_unix()).max(60);
            let mins = ((left + 59) / 60) as u32;
            let _ = pipe_client::request(
                &pipe,
                &Request::Pause {
                    duration: PauseFor::Minutes(mins.max(1)),
                },
                DEFAULT_TIMEOUT,
            );
        }
        None => {}
    };

    let db_path = data_dir.join(paths::DB_FILE);
    if db_path.is_file() {
        let del_res = Db::open(&db_path)
            .and_then(|db| fluenttime_core::export::delete_all_data(&db))
            .map_err(|e| l10n::with_detail(Msg::ClearDbFailed, locale, e));
        if let Err(err) = del_res {
            restore_daemon(daemon_before);
            return Err(err);
        }
    }

    clear_icon_cache(data_dir);

    let (daemon_reset, warning) = if daemon_before.is_some() {
        let reset_ok = matches!(
            pipe_client::request(
                &pipe,
                &Request::DataReset,
                std::time::Duration::from_millis(800)
            ),
            Ok(Response::Ok)
        );
        restore_daemon(daemon_before);
        if reset_ok {
            (true, None)
        } else {
            (
                false,
                Some(l10n::text(Msg::ClearedDaemonResetUnconfirmed, locale).to_string()),
            )
        }
    } else {
        (true, None)
    };

    Ok(ClearAllResultDto {
        cleared: true,
        daemon_reset,
        warning,
    })
}

fn handle_open_folder(data_dir: &Path, payload: &[u8]) -> Result<bool, String> {
    let locale = l10n::resolve_locale_for_dir(data_dir);
    let req: OpenFolderRequest = serde_json::from_slice(payload)
        .map_err(|e| l10n::with_detail(Msg::InvalidParams, locale, e))?;
    let target = match req.kind.as_str() {
        "logs" => data_dir.join(paths::LOGS_DIR),
        "path" => {
            let raw = req.path.unwrap_or_default();
            let p = PathBuf::from(raw.trim());
            if p.is_file() {
                p.parent().map(Path::to_path_buf).unwrap_or(p)
            } else {
                p
            }
        }
        _ => data_dir.to_path_buf(),
    };
    if !target.is_dir() {
        return Err(l10n::with_detail(
            Msg::FolderNotFound,
            locale,
            target.display(),
        ));
    }
    std::process::Command::new("explorer.exe")
        .arg(&target)
        .spawn()
        .map_err(|e| l10n::with_detail(Msg::OpenExplorerFailed, locale, e))?;
    Ok(true)
}

fn handle_toggle_app_rule(
    data_dir: &Path,
    payload: &[u8],
) -> Result<SettingsSaveResultDto, String> {
    let locale = l10n::resolve_locale_for_dir(data_dir);
    let req: ToggleAppRuleRequest = serde_json::from_slice(payload)
        .map_err(|e| l10n::with_detail(Msg::InvalidParams, locale, e))?;
    let exe = req.exe_name.trim();
    if exe.is_empty() {
        return Err(l10n::text(Msg::EmptyExeName, locale).to_string());
    }

    let config_path = data_dir.join(paths::CONFIG_FILE);
    let mut cfg = Config::load(&config_path)
        .map_err(|e| l10n::with_detail(Msg::ConfigCorruptRefused, locale, e))?;

    if cfg.record.allowlist_enabled {
        // 白名单模式下：excluded=true 表示从白名单移除，excluded=false 表示加入白名单
        if req.excluded {
            cfg.record
                .allowed_apps
                .retain(|x| !x.trim().eq_ignore_ascii_case(exe));
        } else if !cfg
            .record
            .allowed_apps
            .iter()
            .any(|x| x.trim().eq_ignore_ascii_case(exe))
        {
            cfg.record.allowed_apps.push(exe.to_string());
        }
    } else if req.excluded {
        if !cfg
            .record
            .excluded_apps
            .iter()
            .any(|x| x.trim().eq_ignore_ascii_case(exe))
        {
            cfg.record.excluded_apps.push(exe.to_string());
        }
    } else {
        cfg.record
            .excluded_apps
            .retain(|x| !x.trim().eq_ignore_ascii_case(exe));
    }

    cfg.save(&config_path)
        .map_err(|e| l10n::with_detail(Msg::SaveFilterRuleFailed, locale, e))?;

    let mut warning = None;
    let db_path = data_dir.join(paths::DB_FILE);
    if db_path.is_file()
        && let Err(e) = Db::open(&db_path)
            .and_then(|db| fluenttime_core::export::sync_excluded(db.conn(), &cfg.record))
    {
        warning = Some(l10n::with_detail(Msg::RuleSavedSyncDbFailed, locale, e));
    }

    let pipe = pipe_name_for(data_dir);
    let daemon_synced = matches!(
        pipe_client::request(&pipe, &Request::ReloadConfig, DEFAULT_TIMEOUT),
        Ok(Response::Ok)
    );
    if !daemon_synced && warning.is_none() {
        warning = Some(l10n::text(Msg::FilterRuleSavedDaemonOffline, locale).to_string());
    }

    Ok(SettingsSaveResultDto {
        saved: true,
        daemon_synced,
        warning,
    })
}

fn handle_set_app_category(
    data_dir: &Path,
    payload: &[u8],
) -> Result<SettingsSaveResultDto, String> {
    let locale = l10n::resolve_locale_for_dir(data_dir);
    let req: SetAppCategoryRequest = serde_json::from_slice(payload)
        .map_err(|e| l10n::with_detail(Msg::InvalidParams, locale, e))?;
    let exe = req.exe_name.trim().to_ascii_lowercase();
    let cat = req.category.trim();
    if exe.is_empty() || cat.is_empty() {
        return Err(l10n::text(Msg::EmptyExeOrCategory, locale).to_string());
    }

    let config_path = data_dir.join(paths::CONFIG_FILE);
    let mut cfg = Config::load(&config_path)
        .map_err(|e| l10n::with_detail(Msg::ConfigCorruptRefused, locale, e))?;

    cfg.record.app_categories.insert(exe, cat.to_string());
    cfg.save(&config_path)
        .map_err(|e| l10n::with_detail(Msg::SaveCategoryFailed, locale, e))?;

    Ok(SettingsSaveResultDto {
        saved: true,
        daemon_synced: true,
        warning: None,
    })
}

fn handle_set_app_limit(data_dir: &Path, payload: &[u8]) -> Result<SettingsSaveResultDto, String> {
    let locale = l10n::resolve_locale_for_dir(data_dir);
    let req: SetAppLimitRequest = serde_json::from_slice(payload)
        .map_err(|e| l10n::with_detail(Msg::InvalidParams, locale, e))?;
    let exe = req.exe_name.trim();
    if exe.is_empty() {
        return Err(l10n::text(Msg::EmptyExeName, locale).to_string());
    }
    if !(5..=1440).contains(&req.minutes_per_day) {
        return Err(l10n::text(Msg::AppLimitMinutesRange, locale).to_string());
    }

    let config_path = data_dir.join(paths::CONFIG_FILE);
    let mut cfg = Config::load(&config_path)
        .map_err(|e| l10n::with_detail(Msg::ConfigCorruptRefused, locale, e))?;

    if let Some(existing) = cfg
        .reminders
        .app_limits
        .iter_mut()
        .find(|l| l.exe_name.trim().eq_ignore_ascii_case(exe))
    {
        existing.enabled = req.enabled;
        existing.minutes_per_day = req.minutes_per_day;
    } else if req.enabled {
        cfg.reminders.app_limits.push(AppLimit {
            exe_name: exe.to_string(),
            minutes_per_day: req.minutes_per_day,
            enabled: true,
        });
    }

    cfg.save(&config_path)
        .map_err(|e| l10n::with_detail(Msg::SaveAppLimitFailed, locale, e))?;

    let pipe = pipe_name_for(data_dir);
    let daemon_synced = matches!(
        pipe_client::request(&pipe, &Request::ReloadConfig, DEFAULT_TIMEOUT),
        Ok(Response::Ok)
    );
    let warning = if daemon_synced {
        None
    } else {
        Some(l10n::text(Msg::AppLimitSavedDaemonOffline, locale).to_string())
    };

    Ok(SettingsSaveResultDto {
        saved: true,
        daemon_synced,
        warning,
    })
}

fn handle_quick_toggle_reminder(
    data_dir: &Path,
    payload: &[u8],
) -> Result<SettingsSaveResultDto, String> {
    let locale = l10n::resolve_locale_for_dir(data_dir);
    let req: QuickToggleReminderRequest = serde_json::from_slice(payload)
        .map_err(|e| l10n::with_detail(Msg::InvalidParams, locale, e))?;

    let config_path = data_dir.join(paths::CONFIG_FILE);
    let mut cfg = Config::load(&config_path)
        .map_err(|e| l10n::with_detail(Msg::ConfigCorruptRefused, locale, e))?;

    match req.kind.as_str() {
        "sedentary" => cfg.reminders.sedentary.enabled = req.enabled,
        "eye" => cfg.reminders.eye.enabled = req.enabled,
        "late_night" => cfg.reminders.late_night.enabled = req.enabled,
        other => {
            return Err(l10n::with_detail(
                Msg::UnsupportedQuickReminder,
                locale,
                other,
            ));
        }
    }

    cfg.save(&config_path)
        .map_err(|e| l10n::with_detail(Msg::SaveQuickReminderFailed, locale, e))?;

    let pipe = pipe_name_for(data_dir);
    let daemon_synced = matches!(
        pipe_client::request(&pipe, &Request::ReloadConfig, DEFAULT_TIMEOUT),
        Ok(Response::Ok)
    );
    let warning = if daemon_synced {
        None
    } else {
        Some(l10n::text(Msg::ReminderStateSavedDaemonOffline, locale).to_string())
    };

    Ok(SettingsSaveResultDto {
        saved: true,
        daemon_synced,
        warning,
    })
}

fn handle_report_get(data_dir: &Path, payload: &[u8]) -> Result<ReportOverviewDto, String> {
    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
    let locale = l10n::resolve_locale(&cfg);
    let req: ReportRequest = if payload.is_empty() {
        ReportRequest::default()
    } else {
        serde_json::from_slice(payload)
            .map_err(|e| l10n::with_detail(Msg::InvalidParams, locale, e))?
    };
    let kind_str = match req.kind.as_str() {
        "month" => "month",
        "year" => "year",
        _ => "week",
    };

    let tz = cfg.record.time_zone();
    let day_start = cfg.day_start();
    let now = now_unix();
    let today = daytime::logical_day(now, day_start, &tz);
    let avail = core_report::availability(today);

    let db = open_db_readonly(data_dir);
    let app_map = load_app_map(db.as_ref());

    let Some(ref db_ref) = db else {
        return Ok(ReportOverviewDto {
            kind: kind_str.to_string(),
            title: l10n::empty_report_title(kind_str, avail.last_month, today.year(), locale),
            first_day: daytime::day_key(today),
            last_day: daytime::day_key(today),
            year_open: avail.year_open,
            has_data: false,
            total_secs: 0,
            total_duration_text: format_zero_duration_in(locale).to_string(),
            daily_avg_text: format_zero_duration_in(locale).to_string(),
            active_days: 0,
            delta_text: None,
            busiest_day_label: None,
            busiest_day_duration: None,
            latest_use_label: None,
            longest_focus_app: None,
            longest_focus_duration: None,
            input: to_input_dto(&InputCounts::default(), locale),
            top_key_label: None,
            top_key_count_text: None,
            top_shortcut_combo: None,
            top_shortcut_count_text: None,
            mouse_line: l10n::empty_report_mouse_line(locale).to_string(),
            summary_line: l10n::empty_report_summary_line(locale).to_string(),
            top_apps: Vec::new(),
            daily: Vec::new(),
        });
    };

    let anchor_date = req.anchor.as_deref().and_then(daytime::parse_day_key);
    let report = match kind_str {
        "month" => {
            let (yr, mo) = anchor_date
                .map(|d| (d.year(), d.month()))
                .unwrap_or_else(|| {
                    let m = Month::try_from(avail.last_month.1).unwrap_or(today.month());
                    (avail.last_month.0, m)
                });
            core_report::monthly_report(db_ref.conn(), yr, mo, day_start, &tz)
        }
        "year" => {
            let yr = anchor_date.map_or(today.year(), |d| d.year());
            core_report::yearly_report(db_ref.conn(), yr, day_start, &tz)
        }
        _ => {
            let mon = anchor_date
                .map(daytime::week_monday)
                .unwrap_or(avail.last_week_monday);
            core_report::weekly_report(db_ref.conn(), mon, day_start, &tz)
        }
    }
    .map_err(|e| l10n::with_detail(Msg::GenerateReportFailed, locale, e))?;

    let extras = core_report::report_extras(db_ref.conn(), &report, day_start, &tz).ok();
    let basis = l10n::basis_label(kind_str, false, locale);
    let delta_text = l10n::format_delta_text(
        report.compare.delta_secs,
        report.compare.previous_secs,
        basis,
        locale,
    );

    let top_apps: Vec<AppUsageRowDto> = if let Some(ref ex) = extras {
        ex.ranking
            .iter()
            .take(5)
            .map(|r| {
                let exe_name = app_exe_of(&app_map, r.app_id);
                let category = app_category_of(&cfg, &app_map, r.app_id);
                AppUsageRowDto {
                    app_id: r.app_id,
                    name: r.name.clone(),
                    exe_name,
                    category,
                    icon_path: ensure_icon_cached(data_dir, db.as_ref(), r.app_id),
                    color_index: color_index_for(r.app_id),
                    secs: r.secs,
                    duration_text: format_duration_in(r.secs, locale),
                    share: r.share,
                    trend_secs: Vec::new(),
                }
            })
            .collect()
    } else {
        report
            .top_apps
            .iter()
            .zip(report.top_app_names.iter())
            .map(|(a, name)| {
                let exe_name = app_exe_of(&app_map, a.app_id);
                let category = app_category_of(&cfg, &app_map, a.app_id);
                AppUsageRowDto {
                    app_id: a.app_id,
                    name: name.clone(),
                    exe_name,
                    category,
                    icon_path: ensure_icon_cached(data_dir, db.as_ref(), a.app_id),
                    color_index: color_index_for(a.app_id),
                    secs: a.secs,
                    duration_text: format_duration_in(a.secs, locale),
                    share: a.share,
                    trend_secs: Vec::new(),
                }
            })
            .collect()
    };

    let daily: Vec<DayBarDto> = if kind_str == "year" {
        // 年度总结按 12 个月聚合柱条
        let mut by_month = [0i64; 12];
        for d in &report.daily {
            let idx = (u8::from(d.day.month()) as usize).saturating_sub(1);
            if idx < 12 {
                by_month[idx] += d.secs;
            }
        }
        (1..=12u8)
            .map(|m| {
                let secs = by_month[usize::from(m - 1)];
                DayBarDto {
                    day: format!("{}-{m:02}-01", report.first.year()),
                    label: format_month_axis(m, locale),
                    secs,
                    duration_text: format_duration_in(secs, locale),
                    is_today: report.first.year() == today.year() && m == u8::from(today.month()),
                }
            })
            .collect()
    } else {
        report
            .daily
            .iter()
            .map(|d| DayBarDto {
                day: daytime::day_key(d.day),
                label: if kind_str == "month" {
                    format!("{}", d.day.day())
                } else {
                    weekday_short(d.day.weekday(), locale).to_string()
                },
                secs: d.secs,
                duration_text: format_duration_in(d.secs, locale),
                is_today: d.day == today,
            })
            .collect()
    };

    let (busiest_day_label, busiest_day_duration) = report
        .busiest_day
        .map(|d| {
            (
                Some(format_month_day(d.day, locale)),
                Some(format_duration_in(d.secs, locale)),
            )
        })
        .unwrap_or((None, None));

    let latest_use_label = report.latest_use.map(|u| {
        format!(
            "{} {:02}:{:02}",
            format_month_day(u.day, locale),
            u.clock.hour,
            u.clock.minute
        )
    });

    let (longest_focus_app, longest_focus_duration) = extras
        .as_ref()
        .and_then(|e| e.longest_focus.as_ref())
        .map(|lf| {
            (
                Some(lf.name.clone()),
                Some(format_duration_in(lf.secs(), locale)),
            )
        })
        .unwrap_or((None, None));

    let (top_key_label, top_key_count_text) = report
        .keyboard
        .top_key
        .map(|(vk, n)| {
            let layout = cfg.appearance.keyboard_layout;
            (
                Some(l10n::vk_label_for_layout(
                    normalize_display_vk(vk, layout),
                    locale,
                    layout,
                )),
                Some(format_count_in(n, locale)),
            )
        })
        .unwrap_or((None, None));

    let (top_shortcut_combo, top_shortcut_count_text) = report
        .keyboard
        .top_shortcut
        .as_ref()
        .map(|(c, n)| (Some(c.clone()), Some(format_count_in(*n, locale))))
        .unwrap_or((None, None));

    let mouse_line = l10n::safe_mouse_convert_text(report.input.mouse_mm, report.last, locale);
    let summary_line = convert::lines::report_summary_line_in(
        report.kind,
        report.total_secs,
        &report.input,
        report.top_app_names.first().map(String::as_str),
        report.last,
        locale,
    );

    Ok(ReportOverviewDto {
        kind: kind_str.to_string(),
        title: core_report::report_title_in(&report, locale),
        first_day: daytime::day_key(report.first),
        last_day: daytime::day_key(report.last),
        year_open: avail.year_open,
        has_data: report.total_secs > 0,
        total_secs: report.total_secs,
        total_duration_text: format_duration_in(report.total_secs, locale),
        daily_avg_text: format_duration_in(report.daily_avg_secs, locale),
        active_days: report.active_days,
        delta_text,
        busiest_day_label,
        busiest_day_duration,
        latest_use_label,
        longest_focus_app,
        longest_focus_duration,
        input: to_input_dto(&report.input, locale),
        top_key_label,
        top_key_count_text,
        top_shortcut_combo,
        top_shortcut_count_text,
        mouse_line,
        summary_line,
        top_apps,
        daily,
    })
}

fn format_widget_duration(secs: i64, locale: Locale) -> String {
    if secs <= 0 {
        format_zero_duration_in(locale).to_string()
    } else {
        format_duration_in(secs, locale)
    }
}

fn format_widget_short_duration(secs: i64, locale: Locale) -> String {
    if secs <= 0 {
        format_zero_duration_in(locale).to_string()
    } else if secs < 60 {
        format_duration_in(secs, locale)
    } else {
        format_short_duration_in(secs, locale)
    }
}

fn build_widget_categories(
    apps: &[fluenttime_core::model::AppUsage],
    app_map: &HashMap<AppId, AppInfo>,
    cfg: &Config,
    locale: Locale,
) -> Vec<WidgetCategoryRowDto> {
    let mut grouped: HashMap<String, (String, i32, i64)> = HashMap::new();
    for app in apps.iter().filter(|a| a.secs > 0) {
        let raw_cat = app_category_of(cfg, app_map, app.app_id);
        let meta = l10n::widget_category_meta(&raw_cat, locale);
        grouped
            .entry(meta.key)
            .and_modify(|entry| entry.2 += app.secs)
            .or_insert((meta.label, meta.color_index, app.secs));
    }

    let mut ranked: Vec<(String, String, i32, i64)> = grouped
        .into_iter()
        .filter(|(_, (_, _, secs))| *secs > 0)
        .map(|(key, (label, color_index, secs))| (key, label, color_index, secs))
        .collect();
    ranked.sort_by(|a, b| b.3.cmp(&a.3).then(a.2.cmp(&b.2)).then(a.0.cmp(&b.0)));

    let mut top4: Vec<(String, String, i32, i64)> = if ranked.len() <= 4 {
        ranked
    } else if ranked[..3].iter().any(|c| c.0 == "other") {
        // 前 3 名已含 "other"：保留其余前 3 个非 other 分类，并将第 5+ 项合并进既有 other
        let mut non_other = Vec::with_capacity(4);
        let mut other_secs = 0i64;
        for (key, label, color_index, secs) in ranked {
            if key != "other" && non_other.len() < 3 {
                non_other.push((key, label, color_index, secs));
            } else {
                other_secs += secs;
            }
        }
        let other_meta = l10n::widget_other_category_meta(locale);
        non_other.push((
            other_meta.key,
            other_meta.label,
            other_meta.color_index,
            other_secs,
        ));
        non_other
    } else {
        let mut head: Vec<(String, String, i32, i64)> = ranked[..3].to_vec();
        let tail_secs: i64 = ranked[3..].iter().map(|c| c.3).sum();
        let other_meta = l10n::widget_other_category_meta(locale);
        head.push((
            other_meta.key,
            other_meta.label,
            other_meta.color_index,
            tail_secs,
        ));
        head
    };
    // 折叠第 5+ 尾部进 other 后统一按 secs 降序重排，确保 categories[0] 与圆环首段对应真实最大分类
    top4.sort_by(|a, b| b.3.cmp(&a.3).then(a.2.cmp(&b.2)).then(a.0.cmp(&b.0)));

    let total_secs: i64 = top4.iter().map(|c| c.3).sum();
    let allocated_mins: Option<Vec<i64>> = if total_secs >= 60 {
        let target_mins = total_secs.saturating_add(30) / 60;
        let mut mins: Vec<i64> = top4.iter().map(|c| c.3 / 60).collect();
        let sum_base: i64 = mins.iter().sum();
        let deficit = (target_mins - sum_base).clamp(0, top4.len() as i64) as usize;
        if deficit > 0 {
            let mut order: Vec<usize> = (0..top4.len()).collect();
            order.sort_by(|&i, &j| {
                let ri = top4[i].3 % 60;
                let rj = top4[j].3 % 60;
                rj.cmp(&ri).then(top4[j].3.cmp(&top4[i].3)).then(i.cmp(&j))
            });
            for &idx in order.iter().take(deficit) {
                mins[idx] += 1;
            }
        }
        Some(mins)
    } else {
        None
    };

    top4.into_iter()
        .enumerate()
        .map(|(idx, (key, label, color_index, secs))| {
            let share = if total_secs > 0 {
                (secs as f64 / total_secs as f64).clamp(0.0, 1.0)
            } else {
                0.0
            };
            let (duration_text, short_duration_text) = match allocated_mins.as_ref() {
                Some(mins) => {
                    let alloc = mins[idx];
                    if secs > 0 && alloc == 0 {
                        let lt1 = format_duration_in(secs, locale);
                        (lt1.clone(), lt1)
                    } else {
                        let alloc_secs = alloc * 60;
                        (
                            format_widget_duration(alloc_secs, locale),
                            format_widget_short_duration(alloc_secs, locale),
                        )
                    }
                }
                None => (
                    format_widget_duration(secs, locale),
                    format_widget_short_duration(secs, locale),
                ),
            };
            WidgetCategoryRowDto {
                key,
                label,
                color_index,
                secs,
                duration_text,
                short_duration_text,
                share,
                share_percent: (share * 100.0).round().clamp(0.0, 100.0) as u32,
            }
        })
        .collect()
}

fn build_widget_hourly_bars(
    hourly_app_secs: &[Vec<(AppId, i64)>],
    app_map: &HashMap<AppId, AppInfo>,
    cfg: &Config,
    locale: Locale,
) -> Vec<WidgetHourlySlotDto> {
    (0..24u8)
        .map(|hour| {
            let mut by_color: BTreeMap<i32, i64> = BTreeMap::new();
            if let Some(entries) = hourly_app_secs.get(usize::from(hour)) {
                for &(app_id, secs) in entries {
                    if secs > 0 {
                        let raw_cat = app_category_of(cfg, app_map, app_id);
                        let color_index = l10n::widget_category_meta(&raw_cat, locale).color_index;
                        *by_color.entry(color_index).or_insert(0) += secs;
                    }
                }
            }
            let mut remaining = 3600i64;
            let mut total_secs = 0i64;
            let mut segments = Vec::with_capacity(by_color.len());
            for (color_index, secs) in by_color {
                let clamped = secs.max(0).min(remaining);
                if clamped > 0 {
                    segments.push(WidgetHourlySegDto {
                        color_index,
                        secs: clamped,
                    });
                    total_secs += clamped;
                    remaining -= clamped;
                }
            }
            WidgetHourlySlotDto {
                hour,
                total_secs: total_secs.clamp(0, 3600),
                segments,
            }
        })
        .collect()
}

fn resolve_widget_app_name(apps: &HashMap<AppId, AppInfo>, id: AppId, locale: Locale) -> String {
    let Some(info) = apps.get(&id) else {
        return l10n::app_fallback_name(id, locale);
    };
    if let Some(dn) = info
        .display_name
        .as_deref()
        .map(str::trim)
        .filter(|s| !s.is_empty())
    {
        return dn.to_string();
    }
    let exe = info.exe_name.trim();
    if !exe.is_empty() {
        let mut best: Option<(AppId, &str)> = None;
        for cand in apps.values() {
            if !cand.excluded
                && cand.exe_name.trim().eq_ignore_ascii_case(exe)
                && let Some(dn) = cand
                    .display_name
                    .as_deref()
                    .map(str::trim)
                    .filter(|s| !s.is_empty())
                && best.is_none_or(|(bid, _)| cand.id < bid)
            {
                best = Some((cand.id, dn));
            }
        }
        if let Some((_, dn)) = best {
            return dn.to_string();
        }
    }
    info.label().to_string()
}

fn resolve_widget_icon_path(
    data_dir: &Path,
    db: Option<&Db>,
    apps: &HashMap<AppId, AppInfo>,
    id: AppId,
) -> Option<String> {
    if let Some(path) = ensure_icon_cached(data_dir, db, id) {
        return Some(path);
    }
    let info = apps.get(&id)?;
    let exe = info.exe_name.trim();
    let mut candidates: Vec<&AppInfo> = if !exe.is_empty() {
        apps.values()
            .filter(|c| c.id != id && !c.excluded && c.exe_name.trim().eq_ignore_ascii_case(exe))
            .collect()
    } else {
        let label = info.label().trim();
        if label.is_empty() {
            return None;
        }
        apps.values()
            .filter(|c| {
                c.id != id
                    && !c.excluded
                    && c.exe_name.trim().is_empty()
                    && c.label().trim().eq_ignore_ascii_case(label)
            })
            .collect()
    };
    candidates.sort_by_key(|c| c.id);
    candidates
        .into_iter()
        .find_map(|c| ensure_icon_cached(data_dir, db, c.id))
}

fn handle_widget_summary(data_dir: &Path, payload: &[u8]) -> Result<WidgetSummaryDto, String> {
    let req: WidgetSummaryRequest = if payload.is_empty() {
        WidgetSummaryRequest::default()
    } else {
        serde_json::from_slice(payload).unwrap_or_default()
    };
    let locale_override = req
        .locale
        .as_deref()
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .map(Locale::from_lang_tag);
    let day_offset = req.day_offset.unwrap_or(0).clamp(-7, 0);
    handle_widget_summary_for_offset_with_delta(data_dir, day_offset, None, locale_override, None)
}

#[cfg(test)]
fn handle_widget_summary_at(
    data_dir: &Path,
    now_override: Option<i64>,
    locale_override: Option<Locale>,
) -> Result<WidgetSummaryDto, String> {
    handle_widget_summary_for_offset_with_delta(data_dir, 0, now_override, locale_override, None)
}

#[cfg(test)]
fn handle_widget_summary_with_delta(
    data_dir: &Path,
    now_override: Option<i64>,
    locale_override: Option<Locale>,
    delta_override: Option<LiveDelta>,
) -> Result<WidgetSummaryDto, String> {
    handle_widget_summary_for_offset_with_delta(
        data_dir,
        0,
        now_override,
        locale_override,
        delta_override,
    )
}

fn handle_widget_summary_for_offset_with_delta(
    data_dir: &Path,
    day_offset: i32,
    now_override: Option<i64>,
    locale_override: Option<Locale>,
    delta_override: Option<LiveDelta>,
) -> Result<WidgetSummaryDto, String> {
    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
    let locale = locale_override.unwrap_or_else(|| l10n::resolve_locale(&cfg));
    let tz = cfg.record.time_zone();
    let day_start = cfg.day_start();
    let pipe = pipe_name_for(data_dir);

    let db = open_db_readonly(data_dir);
    let (snapshot, _running, delta) = if now_override.is_some() || delta_override.is_some() {
        (None, false, delta_override)
    } else {
        pipe_client::live_snapshot(db.as_ref(), &pipe)
    };
    let now = now_override.unwrap_or_else(|| {
        delta
            .as_ref()
            .map_or_else(now_unix, |d| d.now.max(now_unix()))
    });

    let raw = stats::widget_summary_for_offset_with_icon_probe(
        db.as_ref().map(Db::conn),
        now,
        day_offset,
        day_start,
        &tz,
        delta.as_ref(),
        |app_id| has_cached_icon_file(data_dir, app_id),
    )
    .map_err(|e| l10n::with_detail(Msg::QueryHomeFailed, locale, e))?;

    drop(snapshot);

    let app_map = load_app_map(db.as_ref());
    let top_apps: Vec<WidgetAppRowDto> = raw
        .top_apps
        .iter()
        .map(|a| {
            let exe_name = app_exe_of(&app_map, a.app_id);
            let raw_cat = app_category_of(&cfg, &app_map, a.app_id);
            let cat_meta = l10n::widget_category_meta(&raw_cat, locale);
            WidgetAppRowDto {
                app_id: a.app_id,
                name: resolve_widget_app_name(&app_map, a.app_id, locale),
                exe_name,
                icon_path: resolve_widget_icon_path(data_dir, db.as_ref(), &app_map, a.app_id),
                category_label: cat_meta.label,
                category_color_index: cat_meta.color_index,
                color_index: color_index_for(a.app_id),
                secs: a.secs,
                duration_text: format_widget_duration(a.secs, locale),
                short_duration_text: format_widget_short_duration(a.secs, locale),
                share: a.share,
                share_percent: (a.share * 100.0).round().clamp(0.0, 100.0) as u32,
            }
        })
        .collect();

    let categories = build_widget_categories(&raw.apps, &app_map, &cfg, locale);
    let hourly_bars = build_widget_hourly_bars(&raw.hourly_app_secs, &app_map, &cfg, locale);

    let trend_7d: Vec<WidgetTrendDayDto> = raw
        .trend_7d
        .iter()
        .map(|d| WidgetTrendDayDto {
            day: daytime::day_key(d.day),
            label: weekday_short(d.day.weekday(), locale).to_string(),
            secs: d.secs,
            duration_text: format_widget_duration(d.secs, locale),
            short_duration_text: format_widget_short_duration(d.secs, locale),
            ratio: d.ratio,
            is_today: d.is_today,
        })
        .collect();

    let peak_screen_hour_label = hourly_bars
        .iter()
        .max_by(|a, b| a.total_secs.cmp(&b.total_secs).then(b.hour.cmp(&a.hour)))
        .filter(|slot| slot.total_secs > 0)
        .map(|slot| format!("{:02}:00", slot.hour))
        .unwrap_or_else(|| "—".to_string());

    let heat_row_labels = l10n::widget_heatmap_row_labels(locale);
    let heatmap_28d: Vec<WidgetHeatRowDto> = raw
        .trends
        .heatmap_28d
        .iter()
        .map(|r| WidgetHeatRowDto {
            label: heat_row_labels
                .get(r.week_index)
                .copied()
                .unwrap_or("")
                .to_string(),
            today_col: r.today_col,
            levels: r.levels,
        })
        .collect();

    let trends = WidgetTrendsDto {
        daily_avg_secs: raw.trends.daily_avg_secs,
        daily_avg_text: format_widget_duration(raw.trends.daily_avg_secs, locale),
        daily_avg_short_text: format_widget_short_duration(raw.trends.daily_avg_secs, locale),
        avg_ratio: raw.trends.avg_ratio,
        week_total_text: format_widget_duration(raw.trends.week_total_secs, locale),
        week_delta_text: l10n::format_widget_week_delta_text(
            raw.trends.daily_avg_secs,
            raw.trends.prev_daily_avg_secs,
            locale,
        ),
        peak_hour_label: peak_screen_hour_label,
        streak_days: raw.trends.streak_days,
        streak_text: l10n::format_widget_streak_text(raw.trends.streak_days, locale),
        total_days_text: l10n::format_widget_total_days_text(raw.trends.total_active_days, locale),
        heatmap_28d,
    };

    let peak_keys_hour_text = raw
        .keyboard
        .hourly_keys
        .iter()
        .copied()
        .enumerate()
        .max_by(|(hi, a), (hj, b)| a.cmp(b).then(hj.cmp(hi)))
        .filter(|(_, c)| *c > 0)
        .map(|(h, c)| format!("{h:02}:00 · {}", format_count_in(c, locale)))
        .unwrap_or_else(|| "—".to_string());

    let top_shortcuts: Vec<WidgetShortcutDto> = raw
        .keyboard
        .top_shortcuts
        .iter()
        .map(|(combo, count)| WidgetShortcutDto {
            combo: combo.clone(),
            count: *count,
            count_text: format_count_in(*count, locale),
        })
        .collect();

    let is_today = raw.is_today;
    let keyboard = WidgetKeyboardDto {
        keys_delta_text: l10n::format_widget_keys_delta_text_for_day(
            raw.input.keys,
            raw.keyboard.yesterday_keys,
            is_today,
            locale,
        ),
        lclick_text: format_count_in(raw.input.lclick, locale),
        rclick_text: format_count_in(raw.input.rclick, locale),
        scroll_text: format_count_in(raw.input.scroll, locale),
        peak_hour_text: peak_keys_hour_text,
        hourly_keys: raw.keyboard.hourly_keys.to_vec(),
        ansi_heat_levels: raw.keyboard.ansi_heat_levels.to_vec(),
        top_shortcuts,
    };

    let delta_text = match (raw.delta_secs, raw.yesterday_same_time_secs) {
        (Some(d), Some(y)) => {
            l10n::format_delta_text(d, y, l10n::basis_label("day", is_today, locale), locale)
        }
        _ => None,
    };

    let daemon = if now_override.is_some() {
        DaemonStatusDto {
            running: false,
            pid: 0,
            paused: false,
            paused_until: None,
            pause_status_text: l10n::daemon_offline_status(locale).to_string(),
            last_flush: None,
            last_flush_label: None,
            version: env!("CARGO_PKG_VERSION").to_string(),
        }
    } else {
        query_daemon_status(&pipe, &tz, locale)
    };

    let lbl = l10n::widget_labels(locale);
    let labels = WidgetLabelsDto {
        app_title: lbl.app_title.to_string(),
        today_heading: lbl.today_heading.to_string(),
        today_short_heading: lbl.today_short_heading.to_string(),
        yesterday_heading: lbl.yesterday_heading.to_string(),
        yesterday_short_heading: lbl.yesterday_short_heading.to_string(),
        toggle_day_tooltip: lbl.toggle_day_tooltip.to_string(),
        toggle_view_tooltip: lbl.toggle_view_tooltip.to_string(),
        avg_short_tab: lbl.avg_short_tab.to_string(),
        total_short_tab: lbl.total_short_tab.to_string(),
        heatmap_short_tab: lbl.heatmap_short_tab.to_string(),
        hourly_short_tab: lbl.hourly_short_tab.to_string(),
        view_all_label: lbl.view_all_label.to_string(),
        keys_label: lbl.keys_label.to_string(),
        clicks_label: lbl.clicks_label.to_string(),
        mouse_label: lbl.mouse_label.to_string(),
        top_apps_heading: lbl.top_apps_heading.to_string(),
        trend_heading: lbl.trend_heading.to_string(),
        empty_today_text: lbl.empty_today_text.to_string(),
        updated_prefix: lbl.updated_prefix.to_string(),
        refresh_action: lbl.refresh_action.to_string(),
        pause_action: lbl.pause_action.to_string(),
        resume_action: lbl.resume_action.to_string(),
        start_daemon_action: lbl.start_daemon_action.to_string(),
        open_app_action: lbl.open_app_action.to_string(),
        status_recording_short: lbl.status_recording_short.to_string(),
        status_paused_short: lbl.status_paused_short.to_string(),
        status_offline_short: lbl.status_offline_short.to_string(),
        active_apps_label: lbl.active_apps_label.to_string(),
        top_category_label: lbl.top_category_label.to_string(),
        longest_app_label: lbl.longest_app_label.to_string(),
        categories_heading: lbl.categories_heading.to_string(),
        daily_avg_label: lbl.daily_avg_label.to_string(),
        vs_last_week_label: lbl.vs_last_week_label.to_string(),
        streak_label: lbl.streak_label.to_string(),
        peak_hour_label: lbl.peak_hour_label.to_string(),
        heatmap_28d_heading: lbl.heatmap_28d_heading.to_string(),
        week_categories_heading: lbl.week_categories_heading.to_string(),
        less_label: lbl.less_label.to_string(),
        more_label: lbl.more_label.to_string(),
        lclick_label: lbl.lclick_label.to_string(),
        rclick_label: lbl.rclick_label.to_string(),
        scroll_label: lbl.scroll_label.to_string(),
        hourly_keys_heading: lbl.hourly_keys_heading.to_string(),
        key_heatmap_heading: lbl.key_heatmap_heading.to_string(),
        shortcuts_heading: lbl.shortcuts_heading.to_string(),
        privacy_keys_note: lbl.privacy_keys_note.to_string(),
        hour_ticks: lbl.hour_ticks.map(str::to_string),
    };

    Ok(WidgetSummaryDto {
        locale: locale.as_str().to_string(),
        day: daytime::day_key(raw.day),
        day_offset: raw.day_offset,
        is_today,
        date_label: format_date_with_weekday(raw.day, locale),
        updated_at_label: l10n::format_clock_hhmm(now, &tz),
        screen_secs: raw.screen_secs,
        screen_duration_text: format_widget_duration(raw.screen_secs, locale),
        screen_short_duration_text: format_widget_short_duration(raw.screen_secs, locale),
        yesterday_same_time_secs: raw.yesterday_same_time_secs,
        delta_secs: raw.delta_secs,
        delta_text,
        active_app_count: raw.active_app_count,
        input: to_input_dto(&raw.input, locale),
        top_apps,
        categories,
        hourly_bars,
        trend_7d,
        trends,
        keyboard,
        daemon,
        labels,
    })
}

fn handle_protocol_snooze(data_dir: &Path, payload: &[u8]) -> Result<bool, String> {
    let locale = l10n::resolve_locale_for_dir(data_dir);
    let req: SnoozeUriRequest = serde_json::from_slice(payload)
        .map_err(|e| l10n::with_detail(Msg::InvalidParams, locale, e))?;
    let uri = fluenttime_core::ipc::uri::EchoUri::parse(&req.uri)
        .ok_or_else(|| l10n::text(Msg::InvalidProtocolUri, locale).to_string())?;
    let Some(ipc_req) = uri.to_request() else {
        return Ok(false);
    };
    let pipe = pipe_name_for(data_dir);
    pipe_client::request(&pipe, &ipc_req, DEFAULT_TIMEOUT)
        .map_err(|e| l10n::with_detail(Msg::ForwardSnoozeFailed, locale, e))?;
    Ok(true)
}

pub fn dispatch(cmd: &str, payload: &[u8]) -> Vec<u8> {
    let data_dir = match current_data_dir() {
        Ok(d) => d,
        Err(e) => return FfiEnvelope::<()>::err("DATA_DIR_ERROR", e, false).to_json_bytes(),
    };

    match cmd {
        "daemon.status" => {
            let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
            let locale = l10n::resolve_locale(&cfg);
            let status =
                query_daemon_status(&pipe_name_for(&data_dir), &cfg.record.time_zone(), locale);
            FfiEnvelope::ok(status, "daemon:status").to_json_bytes()
        }
        "daemon.pause" => wrap_result(handle_daemon_pause(&data_dir, payload), "daemon:pause"),
        "daemon.resume" => wrap_result(handle_daemon_resume(&data_dir), "daemon:resume"),
        "daemon.launch" => wrap_result(handle_daemon_launch(&data_dir), "daemon:launch"),
        "home.summary.get" => wrap_result(handle_home_summary(&data_dir, payload), "home:summary"),
        "widget.summary.get" => {
            wrap_result(handle_widget_summary(&data_dir, payload), "widget:summary")
        }
        "home.intro.get" => wrap_result(handle_home_intro_get(&data_dir), "home:intro_get"),
        "home.intro.set" => {
            wrap_result(handle_home_intro_set(&data_dir, payload), "home:intro_set")
        }
        "screen.period.get" => {
            wrap_result(handle_screen_period(&data_dir, payload), "screen:period")
        }
        "screen.app_detail.get" => {
            wrap_result(handle_app_detail(&data_dir, payload), "screen:app_detail")
        }
        "keyboard.period.get" => wrap_result(
            handle_keyboard_period(&data_dir, payload),
            "keyboard:period",
        ),
        "settings.appearance.get" => {
            wrap_result(handle_appearance_get(&data_dir), "settings:appearance_get")
        }
        "settings.get" => wrap_result(handle_settings_get(&data_dir), "settings:get"),
        "settings.save" => wrap_result(handle_settings_save(&data_dir, payload), "settings:save"),
        "settings.toggle_app_rule" => wrap_result(
            handle_toggle_app_rule(&data_dir, payload),
            "settings:toggle_app_rule",
        ),
        "settings.set_app_category" => wrap_result(
            handle_set_app_category(&data_dir, payload),
            "settings:set_app_category",
        ),
        "notifications.get" => {
            wrap_result(handle_notifications_get(&data_dir), "notifications:get")
        }
        "notifications.save" => wrap_result(
            handle_notifications_save(&data_dir, payload),
            "notifications:save",
        ),
        "notifications.set_app_limit" => wrap_result(
            handle_set_app_limit(&data_dir, payload),
            "notifications:set_app_limit",
        ),
        "notifications.toggle_quick" => wrap_result(
            handle_quick_toggle_reminder(&data_dir, payload),
            "notifications:toggle_quick",
        ),
        "notifications.test" => {
            wrap_result(handle_notifications_test(&data_dir), "notifications:test")
        }
        "notifications.history.clear" => wrap_result(
            handle_notifications_clear_history(&data_dir),
            "notifications:history_clear",
        ),
        "report.get" => wrap_result(handle_report_get(&data_dir, payload), "report:get"),
        "achievements.list" => {
            wrap_result(handle_achievements_list(&data_dir), "achievements:list")
        }
        "achievements.celebrate.clear" => wrap_result(
            handle_achievements_clear_celebrations(&data_dir),
            "achievements:celebrate_clear",
        ),
        "settings.autostart.set" => {
            let locale = l10n::resolve_locale_for_dir(&data_dir);
            let res = serde_json::from_slice::<AutostartSetRequest>(payload)
                .map_err(|e| l10n::with_detail(Msg::InvalidParams, locale, e))
                .and_then(|r| {
                    autostart::set(r.enabled)
                        .map_err(|e| l10n::with_detail(Msg::AutostartSetFailed, locale, e))?;
                    Ok(AutostartResultDto {
                        enabled: autostart::is_enabled(),
                        available: autostart::is_available(),
                    })
                });
            wrap_result(res, "settings:autostart")
        }
        "data.export" => wrap_result(handle_data_export(&data_dir, payload), "data:export"),
        "data.clear_all" => wrap_result(handle_data_clear_all(&data_dir), "data:clear_all"),
        "system.open_folder" => {
            wrap_result(handle_open_folder(&data_dir, payload), "system:open_folder")
        }
        "protocol.forward_snooze" => wrap_result(
            handle_protocol_snooze(&data_dir, payload),
            "protocol:forward_snooze",
        ),
        _ => {
            let locale = l10n::resolve_locale_for_dir(&data_dir);
            FfiEnvelope::<()>::err(
                "UNKNOWN_COMMAND",
                l10n::with_detail(Msg::UnknownCommand, locale, cmd),
                false,
            )
            .to_json_bytes()
        }
    }
}

fn wrap_result<T: Serialize>(res: Result<T, String>, source: &str) -> Vec<u8> {
    match res {
        Ok(data) => FfiEnvelope::ok(data, source).to_json_bytes(),
        Err(msg) => FfiEnvelope::<()>::err("COMMAND_FAILED", msg, false).to_json_bytes(),
    }
}

/// 仅供 `convert` 辅助：按需确保 `Month` 始终使用，避免未来编译器告警。
#[allow(dead_code)]
fn _month_check(m: Month) -> u8 {
    u8::from(m)
}

#[allow(dead_code)]
fn _convert_ref() -> &'static str {
    let _ = convert::KEYS_PER_CHAR;
    ""
}

#[cfg(test)]
mod appearance_tests {
    use super::*;

    #[test]
    fn appearance_get_and_settings_save_roundtrip() {
        let dir =
            std::env::temp_dir().join(format!("fluenttime-ffi-appear-test-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        std::fs::create_dir_all(&dir).unwrap();

        let initial = handle_appearance_get(&dir).unwrap();
        assert_eq!(initial.theme, "system");
        assert_eq!(initial.backdrop, "mica");
        assert_eq!(initial.accent_mode, "system");
        assert_eq!(initial.accent_color, None);
        assert!(initial.recent_accent_colors.is_empty());

        let payload = serde_json::json!({
            "theme": "dark",
            "backdrop": "acrylic_thin",
            "accent_mode": "manual",
            "accent_color": "#00b7c3",
            "recent_accent_colors": ["#00b7c3", "#da3b01", "#00b7c3"],
            "day_start_hour": 4,
            "day_start_minute": 0,
            "utc_offset_minutes": null,
            "idle_minutes": 5,
            "allowlist_enabled": false,
            "excluded_apps": [],
            "allowed_apps": []
        });
        let saved = handle_settings_save(&dir, &serde_json::to_vec(&payload).unwrap()).unwrap();
        assert!(saved.saved);
        // 仅修改外观项时，即使后台守护未运行也不弹出误导警告
        assert_eq!(saved.warning, None);

        let after = handle_appearance_get(&dir).unwrap();
        assert_eq!(after.theme, "dark");
        assert_eq!(after.backdrop, "acrylic_thin");
        assert_eq!(after.accent_mode, "manual");
        assert_eq!(after.accent_color.as_deref(), Some("#00B7C3"));
        assert_eq!(after.recent_accent_colors, vec!["#00B7C3", "#DA3B01"]);

        // 非法十六进制色值必须报错并拒绝写入
        let bad_payload = serde_json::json!({
            "theme": "dark",
            "backdrop": "mica",
            "accent_mode": "manual",
            "accent_color": "not-a-color",
            "day_start_hour": 4,
            "day_start_minute": 0,
            "utc_offset_minutes": null,
            "idle_minutes": 5,
            "allowlist_enabled": false,
            "excluded_apps": [],
            "allowed_apps": []
        });
        assert!(handle_settings_save(&dir, &serde_json::to_vec(&bad_payload).unwrap()).is_err());

        let _ = std::fs::remove_dir_all(&dir);
    }

    #[test]
    fn widget_summary_formats_all_six_locales_and_merges_db_and_live_delta() {
        use fluenttime_core::model::{
            FlushBatch, FocusSpan, InputCounts, InputMinute, KeyHourCount, NewApp, ShortcutCount,
        };
        use time::macros::datetime;

        let dir =
            std::env::temp_dir().join(format!("fluenttime-ffi-widget-test-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        std::fs::create_dir_all(&dir).unwrap();

        let mut cfg = Config::default();
        cfg.record.utc_offset_minutes = Some(8 * 60);
        cfg.record.day_start_hour = 4;
        cfg.record.day_start_minute = 0;
        cfg.save(&dir.join(paths::CONFIG_FILE)).unwrap();

        let local = |dt: time::PrimitiveDateTime| {
            dt.assume_offset(time::UtcOffset::from_hms(8, 0, 0).unwrap())
                .unix_timestamp()
        };
        let now = local(datetime!(2026-12-29 16:30));

        // 1. 空库：7 日趋势、24h 柱槽、28d 4x7 热力图与 61 键热力图骨架完整
        let empty = handle_widget_summary_at(&dir, Some(now), Some(Locale::ZhCn)).unwrap();
        assert_eq!(empty.day, "2026-12-29");
        assert_eq!(empty.screen_secs, 0);
        assert_eq!(empty.active_app_count, 0);
        assert_eq!(empty.screen_duration_text, "0 分钟");
        assert_eq!(empty.trend_7d.len(), 7);
        assert!(empty.trend_7d[6].is_today);
        assert!(empty.top_apps.is_empty());
        assert!(empty.categories.is_empty());
        assert_eq!(empty.hourly_bars.len(), 24);
        assert!(
            empty
                .hourly_bars
                .iter()
                .all(|b| b.total_secs == 0 && b.segments.is_empty())
        );
        assert_eq!(empty.trends.peak_hour_label, "—");
        assert_eq!(empty.trends.week_delta_text, None);
        assert_eq!(empty.trends.heatmap_28d.len(), 4);
        assert_eq!(empty.keyboard.keys_delta_text, None);
        assert_eq!(empty.keyboard.peak_hour_text, "—");
        assert_eq!(empty.keyboard.hourly_keys.len(), 24);
        assert_eq!(empty.keyboard.ansi_heat_levels.len(), 61);
        assert_eq!(empty.delta_text, None);

        // 2. 写入 7 个应用（覆盖 6 大分类：开发/浏览/沟通/效率/媒体/其他 -> Top 4 自动将第 4+ 归入 Other）
        let mut db = Db::open(&dir.join(paths::DB_FILE)).unwrap();
        let fake_png = vec![0x89, b'P', b'N', b'G', 0x0D, 0x0A, 0x1A, 0x0A];
        let mut ids = Vec::new();
        for (exe, title, has_icon) in [
            ("Code.exe", "VS Code", true),             // 开发 (0)
            ("msedge.exe", "Microsoft Edge", false),   // 浏览 (1)
            ("WindowsTerminal.exe", "Terminal", true), // 开发 (0)
            ("Notion.exe", "Notion", false),           // 效率 (2)
            ("WeChat.exe", "WeChat", false),           // 沟通 (3)
            ("Spotify.exe", "Spotify", false),         // 媒体 (4)
            ("UnknownTool.exe", "UnknownTool", false), // 其他 (7)
        ] {
            let id = db
                .ensure_app(
                    &NewApp {
                        exe_path: format!("C:\\Apps\\{exe}"),
                        exe_name: exe.into(),
                        display_name: Some(title.into()),
                        icon: has_icon.then(|| fake_png.clone()),
                    },
                    0,
                )
                .unwrap();
            ids.push(id);
        }

        let span = |app_id, s, e| FocusSpan {
            app_id,
            start_ts: local(s),
            end_ts: local(e),
        };
        db.write_batch(&FlushBatch {
            focus: vec![
                // 上周（12-21）：70m
                span(
                    ids[0],
                    datetime!(2026-12-21 09:00),
                    datetime!(2026-12-21 10:10),
                ),
                // 昨日同时刻：60m
                span(
                    ids[0],
                    datetime!(2026-12-28 09:00),
                    datetime!(2026-12-28 10:00),
                ),
                // 今日 DB：7 个应用合计 140m（50+30+20+18+10+7+5）
                span(
                    ids[0],
                    datetime!(2026-12-29 09:00),
                    datetime!(2026-12-29 09:50),
                ), // 50m (开发)
                span(
                    ids[1],
                    datetime!(2026-12-29 10:00),
                    datetime!(2026-12-29 10:30),
                ), // 30m (浏览)
                span(
                    ids[2],
                    datetime!(2026-12-29 10:30),
                    datetime!(2026-12-29 10:50),
                ), // 20m (开发)
                span(
                    ids[3],
                    datetime!(2026-12-29 11:00),
                    datetime!(2026-12-29 11:18),
                ), // 18m (效率)
                span(
                    ids[4],
                    datetime!(2026-12-29 11:18),
                    datetime!(2026-12-29 11:28),
                ), // 10m (沟通)
                span(
                    ids[5],
                    datetime!(2026-12-29 11:30),
                    datetime!(2026-12-29 11:37),
                ), // 7m  (媒体)
                span(
                    ids[6],
                    datetime!(2026-12-29 11:40),
                    datetime!(2026-12-29 11:45),
                ), // 5m  (其他)
            ],
            input: vec![
                InputMinute {
                    minute_ts: local(datetime!(2026-12-28 09:30)),
                    app_id: ids[0],
                    counts: InputCounts {
                        keys: 3_000,
                        ..Default::default()
                    },
                },
                InputMinute {
                    minute_ts: local(datetime!(2026-12-29 09:30)),
                    app_id: ids[0],
                    counts: InputCounts {
                        keys: 4_000,
                        lclick: 500,
                        rclick: 80,
                        mclick: 10,
                        scroll: 220,
                        mouse_mm: 1_450_000,
                    },
                },
            ],
            key_hours: vec![
                KeyHourCount {
                    hour_ts: local(datetime!(2026-12-29 10:00)),
                    vk: 0x20,
                    count: 1_180,
                },
                KeyHourCount {
                    hour_ts: local(datetime!(2026-12-29 09:00)),
                    vk: 0x10,
                    count: 300,
                },
            ],
            shortcuts: vec![
                ShortcutCount {
                    day: "2026-12-29".into(),
                    combo: "Ctrl+C".into(),
                    count: 42,
                },
                ShortcutCount {
                    day: "2026-12-29".into(),
                    combo: "Ctrl+V".into(),
                    count: 38,
                },
            ],
            ..Default::default()
        })
        .unwrap();
        drop(db);

        let live = LiveDelta {
            now,
            paused: false,
            current_app: Some(ids[0]),
            focus: vec![span(
                ids[0],
                datetime!(2026-12-29 16:20),
                datetime!(2026-12-29 16:30),
            )], // +10m -> VS Code 60m，开发分类 80m，今日总计 150m
            input: vec![InputMinute {
                minute_ts: local(datetime!(2026-12-29 16:25)),
                app_id: ids[0],
                counts: InputCounts {
                    keys: 321,
                    lclick: 20,
                    ..Default::default()
                },
            }],
            key_hours: vec![KeyHourCount {
                hour_ts: local(datetime!(2026-12-29 16:00)),
                vk: 0x45,
                count: 321,
            }],
            shortcuts: vec![ShortcutCount {
                day: "2026-12-29".into(),
                combo: "Ctrl+S".into(),
                count: 50,
            }],
        };

        for loc in Locale::ALL {
            let dto =
                handle_widget_summary_with_delta(&dir, Some(now), Some(loc), Some(live.clone()))
                    .unwrap();
            assert_eq!(dto.locale, loc.as_str());
            assert_eq!(dto.screen_secs, 150 * 60);
            assert_eq!(dto.active_app_count, 7);
            assert_eq!(dto.yesterday_same_time_secs, Some(60 * 60));
            assert_eq!(dto.delta_secs, Some(90 * 60));
            assert!(dto.delta_text.as_deref().is_some_and(|s| !s.is_empty()));
            assert_eq!(dto.input.keys, 4_321);
            assert_eq!(dto.input.clicks, 610);

            // Top 6 应用（含缓存图标路径、分类名与分类色板序号）
            assert_eq!(dto.top_apps.len(), 6);
            assert_eq!(dto.top_apps[0].name, "VS Code");
            assert_eq!(dto.top_apps[0].share_percent, 40);
            assert!(
                dto.top_apps[0]
                    .icon_path
                    .as_deref()
                    .is_some_and(|p| std::path::Path::new(p).is_file())
            );
            assert_eq!(dto.top_apps[0].category_color_index, 0);
            assert!(!dto.top_apps[0].category_label.is_empty());
            assert_eq!(dto.top_apps[1].category_color_index, 1);

            // Top 4 分类聚合（开发 80m, 浏览 30m, 其他=沟通10+媒体7+其他5=22m, 效率 18m；折叠后按 secs 降序重排）
            assert_eq!(dto.categories.len(), 4);
            assert_eq!(dto.categories[0].key, "dev");
            assert_eq!(dto.categories[0].color_index, 0);
            assert_eq!(dto.categories[0].secs, 80 * 60);
            assert_eq!(dto.categories[1].key, "browser");
            assert_eq!(dto.categories[1].color_index, 1);
            assert_eq!(dto.categories[1].secs, 30 * 60);
            assert_eq!(dto.categories[2].key, "other");
            assert_eq!(dto.categories[2].color_index, 7);
            assert_eq!(dto.categories[2].secs, 22 * 60);
            assert_eq!(dto.categories[3].key, "productivity");
            assert_eq!(dto.categories[3].color_index, 2);
            assert_eq!(dto.categories[3].secs, 18 * 60);

            // 24h 分时柱（10 时为 30m 浏览 + 20m 开发 = 50m，且 segments 按 color_index 升序 0, 1）
            assert_eq!(dto.hourly_bars.len(), 24);
            assert_eq!(dto.hourly_bars[10].total_secs, 50 * 60);
            assert_eq!(dto.hourly_bars[10].segments.len(), 2);
            assert_eq!(dto.hourly_bars[10].segments[0].color_index, 0);
            assert_eq!(dto.hourly_bars[10].segments[0].secs, 20 * 60);
            assert_eq!(dto.hourly_bars[10].segments[1].color_index, 1);
            assert_eq!(dto.hourly_bars[10].segments[1].secs, 30 * 60);

            // 7 日趋势 + Trends 扩展 DTO
            assert_eq!(dto.trend_7d.len(), 7);
            assert_eq!(dto.trend_7d[6].secs, 150 * 60);
            assert!((dto.trend_7d[6].ratio - 1.0).abs() < 1e-6);
            assert_eq!(dto.trends.peak_hour_label, "09:00"); // 09 时与 10 时均为 50m，取较早时段 09:00
            assert!(
                dto.trends
                    .week_delta_text
                    .as_deref()
                    .is_some_and(|s| !s.is_empty())
            );
            assert_eq!(dto.trends.streak_days, 2);
            assert_eq!(dto.trends.heatmap_28d.len(), 4);
            assert_eq!(dto.trends.heatmap_28d[3].today_col, 1);

            // Keyboard 扩展 DTO
            assert!(
                dto.keyboard
                    .keys_delta_text
                    .as_deref()
                    .is_some_and(|s| !s.is_empty())
            );
            assert!(dto.keyboard.peak_hour_text.starts_with("10:00 · "));
            assert_eq!(dto.keyboard.hourly_keys.len(), 24);
            assert_eq!(dto.keyboard.hourly_keys[10], 1_180);
            assert_eq!(dto.keyboard.hourly_keys[16], 321);
            assert_eq!(dto.keyboard.ansi_heat_levels.len(), 61);
            assert_eq!(dto.keyboard.ansi_heat_levels[58], 0); // Fn 恒为 0
            assert_eq!(dto.keyboard.top_shortcuts.len(), 3);
            assert_eq!(dto.keyboard.top_shortcuts[0].combo, "Ctrl+S");
            assert_eq!(dto.keyboard.top_shortcuts[0].count, 50);

            // 6 语言静态标签与坐标轴完整性校验
            assert_eq!(dto.day_offset, 0);
            assert!(dto.is_today);
            assert!(!dto.updated_at_label.is_empty());
            assert!(!dto.labels.today_heading.is_empty());
            assert!(!dto.labels.yesterday_heading.is_empty());
            assert!(!dto.labels.yesterday_short_heading.is_empty());
            assert!(!dto.labels.toggle_day_tooltip.is_empty());
            assert!(!dto.labels.toggle_view_tooltip.is_empty());
            assert!(!dto.labels.avg_short_tab.is_empty());
            assert!(!dto.labels.total_short_tab.is_empty());
            assert!(!dto.labels.heatmap_short_tab.is_empty());
            assert!(!dto.labels.hourly_short_tab.is_empty());
            assert!(!dto.labels.view_all_label.is_empty());
            assert!(!dto.labels.active_apps_label.is_empty());
            assert!(!dto.labels.top_category_label.is_empty());
            assert!(!dto.labels.longest_app_label.is_empty());
            assert!(!dto.labels.categories_heading.is_empty());
            assert!(!dto.labels.daily_avg_label.is_empty());
            assert!(!dto.labels.vs_last_week_label.is_empty());
            assert!(!dto.labels.streak_label.is_empty());
            assert!(!dto.labels.peak_hour_label.is_empty());
            assert!(!dto.labels.heatmap_28d_heading.is_empty());
            assert!(!dto.labels.week_categories_heading.is_empty());
            assert!(!dto.labels.less_label.is_empty());
            assert!(!dto.labels.more_label.is_empty());
            assert!(!dto.labels.lclick_label.is_empty());
            assert!(!dto.labels.rclick_label.is_empty());
            assert!(!dto.labels.scroll_label.is_empty());
            assert!(!dto.labels.hourly_keys_heading.is_empty());
            assert!(!dto.labels.key_heatmap_heading.is_empty());
            assert!(!dto.labels.shortcuts_heading.is_empty());
            assert!(!dto.labels.privacy_keys_note.is_empty());
            assert!(dto.labels.hour_ticks.iter().all(|t| !t.is_empty()));
        }

        // 3. 严格校验 JSON snake_case 协议键与自定义分类回退映射（color_index = 7）
        let en_dto =
            handle_widget_summary_with_delta(&dir, Some(now), Some(Locale::EnUs), Some(live))
                .unwrap();
        let json_val = serde_json::to_value(&en_dto).unwrap();
        for top_key in [
            "locale",
            "day",
            "day_offset",
            "is_today",
            "date_label",
            "updated_at_label",
            "screen_secs",
            "screen_duration_text",
            "screen_short_duration_text",
            "yesterday_same_time_secs",
            "delta_secs",
            "delta_text",
            "active_app_count",
            "input",
            "top_apps",
            "categories",
            "hourly_bars",
            "trend_7d",
            "trends",
            "keyboard",
            "daemon",
            "labels",
        ] {
            assert!(json_val.get(top_key).is_some(), "missing top key {top_key}");
        }
        for label_key in [
            "yesterday_heading",
            "yesterday_short_heading",
            "toggle_day_tooltip",
            "toggle_view_tooltip",
            "avg_short_tab",
            "total_short_tab",
            "heatmap_short_tab",
            "hourly_short_tab",
            "view_all_label",
        ] {
            assert!(
                json_val["labels"]
                    .get(label_key)
                    .and_then(|v| v.as_str())
                    .is_some_and(|s| !s.is_empty()),
                "missing or empty label key {label_key}"
            );
        }
        for app_key in [
            "icon_path",
            "category_label",
            "category_color_index",
            "color_index",
            "share_percent",
        ] {
            assert!(
                json_val["top_apps"][0].get(app_key).is_some(),
                "missing app key {app_key}"
            );
        }
        for trend_key in [
            "daily_avg_secs",
            "daily_avg_text",
            "daily_avg_short_text",
            "avg_ratio",
            "week_total_text",
            "week_delta_text",
            "peak_hour_label",
            "streak_days",
            "streak_text",
            "total_days_text",
            "heatmap_28d",
        ] {
            assert!(
                json_val["trends"].get(trend_key).is_some(),
                "missing trends key {trend_key}"
            );
        }
        for kb_key in [
            "keys_delta_text",
            "lclick_text",
            "rclick_text",
            "scroll_text",
            "peak_hour_text",
            "hourly_keys",
            "ansi_heat_levels",
            "top_shortcuts",
        ] {
            assert!(
                json_val["keyboard"].get(kb_key).is_some(),
                "missing keyboard key {kb_key}"
            );
        }

        let _ = std::fs::remove_dir_all(&dir);
    }

    #[test]
    fn widget_summary_deduplicates_multi_path_exe_and_preserves_icon_on_any_instance() {
        use fluenttime_core::model::{FlushBatch, FocusSpan, NewApp};
        use time::macros::datetime;

        let local = |dt: time::PrimitiveDateTime| {
            dt.assume_offset(time::UtcOffset::from_hms(8, 0, 0).unwrap())
                .unix_timestamp()
        };
        let now = local(datetime!(2026-12-29 12:00));
        let fake_png = vec![0x89, b'P', b'N', b'G', 0x0D, 0x0A, 0x1A, 0x0A];

        // 逐一验证图标存储在 3 个不同路径 app_id 中任意一个（含非最高 secs / 非最小 app_id）时，
        // 均能合并为单行 "FluentTime"（secs == 300）、active_app_count 仅计 1 次，且 icon_path 指向有效图标文件。
        for icon_holder in 0..3usize {
            let dir = std::env::temp_dir().join(format!(
                "fluenttime-ffi-widget-dedup-{}-{icon_holder}",
                std::process::id()
            ));
            let _ = std::fs::remove_dir_all(&dir);
            std::fs::create_dir_all(&dir).unwrap();

            let mut cfg = Config::default();
            cfg.record.utc_offset_minutes = Some(8 * 60);
            cfg.record.day_start_hour = 4;
            cfg.record.day_start_minute = 0;
            cfg.save(&dir.join(paths::CONFIG_FILE)).unwrap();

            let mut db = Db::open(&dir.join(paths::DB_FILE)).unwrap();
            let paths_and_exes = [
                (
                    "C:\\dev\\FluentTime.exe",
                    "FluentTime.exe",
                    Some("FluentTime"),
                ),
                ("C:\\rel\\FluentTime.exe", "fluenttime.EXE", None),
                (
                    "C:\\WindowsApps\\FluentTime.exe",
                    "FluentTime.exe",
                    Some("FluentTime"),
                ),
            ];
            let mut fluent_ids = Vec::with_capacity(3);
            for (idx, (exe_path, exe_name, display_name)) in paths_and_exes.into_iter().enumerate()
            {
                let id = db
                    .ensure_app(
                        &NewApp {
                            exe_path: exe_path.into(),
                            exe_name: exe_name.into(),
                            display_name: display_name.map(str::to_string),
                            icon: (idx == icon_holder).then(|| fake_png.clone()),
                        },
                        0,
                    )
                    .unwrap();
                fluent_ids.push(id);
            }

            let code_id = db
                .ensure_app(
                    &NewApp {
                        exe_path: "C:\\Apps\\Code.exe".into(),
                        exe_name: "Code.exe".into(),
                        display_name: Some("VS Code".into()),
                        icon: None,
                    },
                    0,
                )
                .unwrap();

            let span = |app_id, s, e| FocusSpan {
                app_id,
                start_ts: local(s),
                end_ts: local(e),
            };
            db.write_batch(&FlushBatch {
                focus: vec![
                    span(
                        fluent_ids[0],
                        datetime!(2026-12-29 09:00),
                        datetime!(2026-12-29 09:03),
                    ), // 180s
                    span(
                        fluent_ids[1],
                        datetime!(2026-12-29 09:05),
                        datetime!(2026-12-29 09:06),
                    ), // 60s
                    span(
                        fluent_ids[2],
                        datetime!(2026-12-29 09:10),
                        datetime!(2026-12-29 09:11),
                    ), // 60s
                    span(
                        code_id,
                        datetime!(2026-12-29 09:20),
                        datetime!(2026-12-29 09:22),
                    ), // 120s
                ],
                ..Default::default()
            })
            .unwrap();
            drop(db);

            let dto = handle_widget_summary_at(&dir, Some(now), Some(Locale::ZhCn)).unwrap();
            assert_eq!(dto.screen_secs, 420);
            assert_eq!(dto.active_app_count, 2);
            assert_eq!(dto.top_apps.len(), 2);

            let ft_rows: Vec<&WidgetAppRowDto> = dto
                .top_apps
                .iter()
                .filter(|r| r.name == "FluentTime")
                .collect();
            assert_eq!(ft_rows.len(), 1);

            let ft = &dto.top_apps[0];
            assert_eq!(ft.name, "FluentTime");
            assert_eq!(ft.secs, 300);
            assert_eq!(ft.app_id, fluent_ids[icon_holder]);
            assert!((ft.share - (300.0 / 420.0)).abs() < 1e-6);
            assert_eq!(ft.share_percent, 71);
            let icon_path = ft
                .icon_path
                .as_deref()
                .expect("merged FluentTime row should preserve icon_path");
            assert!(std::path::Path::new(icon_path).is_file());
            assert_eq!(std::fs::read(icon_path).unwrap(), fake_png);

            assert_eq!(dto.top_apps[1].name, "VS Code");
            assert_eq!(dto.top_apps[1].secs, 120);
            assert_eq!(dto.top_apps[1].share_percent, 29);

            let _ = std::fs::remove_dir_all(&dir);
        }
    }

    #[test]
    fn widget_summary_day_offset_yesterday_formats_full_day_delta_and_all_six_locale_labels() {
        use fluenttime_core::model::{
            FlushBatch, FocusSpan, InputCounts, InputMinute, KeyHourCount, NewApp, ShortcutCount,
        };
        use time::macros::datetime;

        let dir =
            std::env::temp_dir().join(format!("fluenttime-ffi-widget-yday-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&dir);
        std::fs::create_dir_all(&dir).unwrap();

        let mut cfg = Config::default();
        cfg.record.utc_offset_minutes = Some(8 * 60);
        cfg.record.day_start_hour = 4;
        cfg.record.day_start_minute = 0;
        cfg.save(&dir.join(paths::CONFIG_FILE)).unwrap();

        let local = |dt: time::PrimitiveDateTime| {
            dt.assume_offset(time::UtcOffset::from_hms(8, 0, 0).unwrap())
                .unix_timestamp()
        };
        let now = local(datetime!(2026-12-29 14:00));

        let mut db = Db::open(&dir.join(paths::DB_FILE)).unwrap();
        let code_id = db
            .ensure_app(
                &NewApp {
                    exe_path: "C:\\Apps\\Code.exe".into(),
                    exe_name: "Code.exe".into(),
                    display_name: Some("VS Code".into()),
                    icon: None,
                },
                0,
            )
            .unwrap();
        let edge_id = db
            .ensure_app(
                &NewApp {
                    exe_path: "C:\\Apps\\msedge.exe".into(),
                    exe_name: "msedge.exe".into(),
                    display_name: Some("Microsoft Edge".into()),
                    icon: None,
                },
                0,
            )
            .unwrap();

        let span = |app_id, s, e| FocusSpan {
            app_id,
            start_ts: local(s),
            end_ts: local(e),
        };
        db.write_batch(&FlushBatch {
            focus: vec![
                // 前日 12-27 全天 60m（含晚间 20:00）
                span(
                    code_id,
                    datetime!(2026-12-27 10:00),
                    datetime!(2026-12-27 10:30),
                ),
                span(
                    edge_id,
                    datetime!(2026-12-27 20:00),
                    datetime!(2026-12-27 20:30),
                ),
                // 昨日 12-28 全天 75m（开发 45m + 浏览 30m，较前一日多 15m）
                span(
                    code_id,
                    datetime!(2026-12-28 09:00),
                    datetime!(2026-12-28 09:45),
                ),
                span(
                    edge_id,
                    datetime!(2026-12-28 21:00),
                    datetime!(2026-12-28 21:30),
                ),
                // 今日 12-29 20m
                span(
                    code_id,
                    datetime!(2026-12-29 10:00),
                    datetime!(2026-12-29 10:20),
                ),
            ],
            input: vec![
                InputMinute {
                    minute_ts: local(datetime!(2026-12-27 20:10)),
                    app_id: code_id,
                    counts: InputCounts {
                        keys: 800,
                        ..Default::default()
                    },
                },
                InputMinute {
                    minute_ts: local(datetime!(2026-12-28 09:10)),
                    app_id: code_id,
                    counts: InputCounts {
                        keys: 700,
                        lclick: 90,
                        rclick: 15,
                        scroll: 50,
                        mouse_mm: 40_000,
                        ..Default::default()
                    },
                },
                InputMinute {
                    minute_ts: local(datetime!(2026-12-28 21:10)),
                    app_id: edge_id,
                    counts: InputCounts {
                        keys: 500,
                        lclick: 30,
                        ..Default::default()
                    },
                },
                InputMinute {
                    minute_ts: local(datetime!(2026-12-29 10:05)),
                    app_id: code_id,
                    counts: InputCounts {
                        keys: 120,
                        ..Default::default()
                    },
                },
            ],
            key_hours: vec![
                KeyHourCount {
                    hour_ts: local(datetime!(2026-12-28 09:00)),
                    vk: 0x43,
                    count: 700,
                },
                KeyHourCount {
                    hour_ts: local(datetime!(2026-12-28 21:00)),
                    vk: 0x20,
                    count: 500,
                },
            ],
            shortcuts: vec![ShortcutCount {
                day: "2026-12-28".into(),
                combo: "Ctrl+S".into(),
                count: 24,
            }],
            ..Default::default()
        })
        .unwrap();
        drop(db);

        let today_zh = handle_widget_summary_for_offset_with_delta(
            &dir,
            0,
            Some(now),
            Some(Locale::ZhCn),
            None,
        )
        .unwrap();
        assert_eq!(today_zh.day_offset, 0);
        assert!(today_zh.is_today);
        assert_eq!(today_zh.day, "2026-12-29");
        assert_eq!(today_zh.delta_text.as_deref(), Some("较昨日同期少 25 分钟"));

        for loc in Locale::ALL {
            let yday =
                handle_widget_summary_for_offset_with_delta(&dir, -1, Some(now), Some(loc), None)
                    .unwrap();
            assert_eq!(yday.locale, loc.as_str());
            assert_eq!(yday.day, "2026-12-28");
            assert_eq!(yday.day_offset, -1);
            assert!(!yday.is_today);
            assert_eq!(yday.screen_secs, 75 * 60);
            assert_eq!(yday.yesterday_same_time_secs, Some(60 * 60));
            assert_eq!(yday.delta_secs, Some(15 * 60));
            assert!(
                yday.delta_text
                    .as_deref()
                    .is_some_and(|t| t.contains(l10n::basis_label("day", false, loc)))
            );

            assert_eq!(yday.active_app_count, 2);
            assert_eq!(yday.top_apps.len(), 2);
            assert_eq!(yday.top_apps[0].name, "VS Code");
            assert_eq!(yday.top_apps[0].secs, 45 * 60);
            assert_eq!(yday.top_apps[1].name, "Microsoft Edge");
            assert_eq!(yday.top_apps[1].secs, 30 * 60);

            assert_eq!(yday.categories.len(), 2);
            assert_eq!(yday.categories[0].key, "dev");
            assert_eq!(yday.categories[0].secs, 45 * 60);
            assert_eq!(yday.categories[1].key, "browser");
            assert_eq!(yday.categories[1].secs, 30 * 60);

            assert_eq!(yday.hourly_bars.len(), 24);
            assert_eq!(yday.hourly_bars[9].total_secs, 45 * 60);
            assert_eq!(yday.hourly_bars[21].total_secs, 30 * 60);

            assert_eq!(yday.input.keys, 1_200);
            assert_eq!(yday.input.clicks, 135);
            assert_eq!(yday.keyboard.hourly_keys[9], 700);
            assert_eq!(yday.keyboard.hourly_keys[21], 500);
            assert_eq!(yday.keyboard.top_shortcuts.len(), 1);
            assert_eq!(yday.keyboard.top_shortcuts[0].combo, "Ctrl+S");
            assert!(yday.keyboard.keys_delta_text.is_some());

            // 9 个新增本地化标签在全 6 语言下均非空
            assert!(!yday.labels.yesterday_heading.is_empty());
            assert!(!yday.labels.yesterday_short_heading.is_empty());
            assert!(!yday.labels.toggle_day_tooltip.is_empty());
            assert!(!yday.labels.toggle_view_tooltip.is_empty());
            assert!(!yday.labels.avg_short_tab.is_empty());
            assert!(!yday.labels.total_short_tab.is_empty());
            assert!(!yday.labels.heatmap_short_tab.is_empty());
            assert!(!yday.labels.hourly_short_tab.is_empty());
            assert!(!yday.labels.view_all_label.is_empty());
        }

        let yday_zh = handle_widget_summary_for_offset_with_delta(
            &dir,
            -1,
            Some(now),
            Some(Locale::ZhCn),
            None,
        )
        .unwrap();
        assert_eq!(yday_zh.delta_text.as_deref(), Some("较前一日多 15 分钟"));
        assert_eq!(
            yday_zh.keyboard.keys_delta_text.as_deref(),
            Some("较前一日 +400")
        );
        assert_eq!(
            serde_json::to_value(&yday_zh.trend_7d).unwrap(),
            serde_json::to_value(&today_zh.trend_7d).unwrap()
        );
        assert_eq!(
            yday_zh.trends.daily_avg_secs,
            today_zh.trends.daily_avg_secs
        );
        assert_eq!(yday_zh.trends.streak_days, today_zh.trends.streak_days);

        // 验证请求 JSON 解析与 day_offset 裁剪
        let req_yday =
            handle_widget_summary(&dir, br#"{"locale":"en-US","day_offset":-1}"#).unwrap();
        assert_eq!(req_yday.day_offset, -1);
        assert!(!req_yday.is_today);
        assert_eq!(req_yday.labels.yesterday_short_heading, "Yday");

        let req_clamped = handle_widget_summary(&dir, br#"{"day_offset":-99}"#).unwrap();
        assert_eq!(req_clamped.day_offset, -7);
        assert!(!req_clamped.is_today);

        let _ = std::fs::remove_dir_all(&dir);
    }

    #[test]
    fn polish_dto_contracts_excluded_app_detail_db_size_and_atomic_export() {
        use fluenttime_core::model::{FlushBatch, FocusSpan, InputCounts, InputMinute, NewApp};
        use time::macros::datetime;

        let dir = std::env::temp_dir().join(format!(
            "fluenttime-ffi-polish-contracts-{}",
            std::process::id()
        ));
        let _ = std::fs::remove_dir_all(&dir);
        std::fs::create_dir_all(&dir).unwrap();

        let mut cfg = Config::default();
        cfg.appearance.language = Language::ZhCn;
        cfg.record.utc_offset_minutes = Some(8 * 60);
        cfg.record.day_start_hour = 5;
        cfg.record.day_start_minute = 30;
        cfg.save(&dir.join(paths::CONFIG_FILE)).unwrap();

        let local = |dt: time::PrimitiveDateTime| {
            dt.assume_offset(time::UtcOffset::from_hms(8, 0, 0).unwrap())
                .unix_timestamp()
        };

        let db_path = dir.join(paths::DB_FILE);
        let (code_id, edge_id) = {
            let mut db = Db::open(&db_path).unwrap();
            let code_id = db
                .ensure_app(
                    &NewApp {
                        exe_path: r"C:\Apps\Code.exe".into(),
                        exe_name: "Code.exe".into(),
                        display_name: Some("VS Code".into()),
                        icon: None,
                    },
                    local(datetime!(2026-12-18 09:00)),
                )
                .unwrap();
            let edge_id = db
                .ensure_app(
                    &NewApp {
                        exe_path: r"C:\Apps\msedge.exe".into(),
                        exe_name: "msedge.exe".into(),
                        display_name: Some("Microsoft Edge".into()),
                        icon: None,
                    },
                    local(datetime!(2026-12-18 09:00)),
                )
                .unwrap();
            db.write_batch(&FlushBatch {
                focus: vec![
                    // 2026-12-19（前一日）：60 分钟，作为昨日对比基准
                    FocusSpan {
                        app_id: code_id,
                        start_ts: local(datetime!(2026-12-19 10:00)),
                        end_ts: local(datetime!(2026-12-19 11:00)),
                    },
                    // 2026-12-20（周日）：Code 135 分钟 + Edge 45 分钟
                    FocusSpan {
                        app_id: code_id,
                        start_ts: local(datetime!(2026-12-20 09:00)),
                        end_ts: local(datetime!(2026-12-20 11:15)),
                    },
                    FocusSpan {
                        app_id: edge_id,
                        start_ts: local(datetime!(2026-12-20 11:15)),
                        end_ts: local(datetime!(2026-12-20 12:00)),
                    },
                ],
                input: vec![InputMinute {
                    minute_ts: local(datetime!(2026-12-20 09:30)),
                    app_id: code_id,
                    counts: InputCounts {
                        keys: 640,
                        lclick: 42,
                        rclick: 8,
                        mclick: 1,
                        scroll: 20,
                        mouse_mm: 15_000,
                    },
                }],
                ..Default::default()
            })
            .unwrap();
            (code_id, edge_id)
        };

        // 1. HomeSummaryDto 新增 4 个本地化趋势字段 + JSON 键名检查
        let home = handle_home_summary(&dir, br#"{"day":"2026-12-20"}"#).unwrap();
        let home_json = serde_json::to_value(&home).unwrap();
        assert_eq!(home_json["week_total_text"], "4小时0分");
        assert_eq!(home_json["week_avg_text"], "2小时0分");
        assert_eq!(home_json["week_peak_text"], "周日 · 3小时0分");
        assert_eq!(home_json["delta_compact_text"], "多 2小时0分");
        // 无数据逻辑日：week_peak_text / delta_compact_text 为 null，总计/日均走 0 分钟
        let home_empty = handle_home_summary(&dir, br#"{"day":"2026-12-01"}"#).unwrap();
        assert_eq!(home_empty.week_total_text, "0 分钟");
        assert_eq!(home_empty.week_avg_text, "0 分钟");
        assert_eq!(home_empty.week_peak_text, None);
        assert_eq!(home_empty.delta_compact_text, None);

        // 2. ScreenPeriodDto.prev_duration_text（有上一周期 vs 无上一周期）
        let sp = handle_screen_period(&dir, br#"{"mode":"day","anchor":"2026-12-20"}"#).unwrap();
        let sp_json = serde_json::to_value(&sp).unwrap();
        assert_eq!(sp.prev_secs, 60 * 60);
        assert_eq!(sp_json["prev_duration_text"], "1 小时");
        let sp_empty_prev =
            handle_screen_period(&dir, br#"{"mode":"day","anchor":"2026-12-19"}"#).unwrap();
        assert_eq!(sp_empty_prev.prev_secs, 0);
        assert_eq!(sp_empty_prev.prev_duration_text, "0 分钟");

        // 3. AppDetailDto 新增 5 字段与 UX-03（排除后历史不归零、仅 period_share 归零）
        let before = handle_app_detail(
            &dir,
            format!(r#"{{"app_id":{code_id},"mode":"day","anchor":"2026-12-20"}}"#).as_bytes(),
        )
        .unwrap();
        let before_json = serde_json::to_value(&before).unwrap();
        assert_eq!(before_json["anchor"], "2026-12-20");
        assert!(
            before_json["range_label"]
                .as_str()
                .is_some_and(|s| s.contains("12 月 20 日"))
        );
        assert!(before_json["can_go_next"].is_boolean());
        assert_eq!(before_json["day_start_hour"], 5);
        assert_eq!(before_json["day_start_minute"], 30);
        assert!(!before.excluded);
        assert_eq!(before.total_secs, 135 * 60);
        assert!((before.period_share - 0.75).abs() < 1e-6);
        assert_eq!(before.input.keys, 640);

        // 开启「不统计此应用」
        let toggled =
            handle_toggle_app_rule(&dir, br#"{"exe_name":"Code.exe","excluded":true}"#).unwrap();
        assert!(toggled.saved);

        // 全局统计不再计入 Code.exe（只剩 Edge 的 45 分钟）
        let home_excl = handle_home_summary(&dir, br#"{"day":"2026-12-20"}"#).unwrap();
        assert_eq!(home_excl.screen_secs, 45 * 60);
        assert_eq!(home_excl.top_apps.len(), 1);
        assert_eq!(home_excl.top_apps[0].app_id, edge_id);

        // 单应用详情页保留 Code.exe 历史 focus_span / input / hourly / daily / longest_focus，仅 period_share 为 0.0
        let after = handle_app_detail(
            &dir,
            format!(r#"{{"app_id":{code_id},"mode":"day","anchor":"2026-12-20"}}"#).as_bytes(),
        )
        .unwrap();
        assert!(after.excluded);
        assert_eq!(after.total_secs, 135 * 60);
        assert_eq!(after.period_share, 0.0);
        assert_eq!(after.longest_focus_secs, 135 * 60);
        assert_eq!(after.input.keys, 640);
        assert_eq!(after.input.clicks, 51);
        assert_eq!(after.hourly_secs[9], 3600);
        assert_eq!(after.hourly_secs[10], 3600);
        assert_eq!(after.hourly_secs[11], 900);
        assert_eq!(
            after
                .daily
                .iter()
                .find(|d| d.day == "2026-12-20")
                .map(|d| d.secs),
            Some(135 * 60)
        );
        assert_eq!(
            after
                .daily
                .iter()
                .find(|d| d.day == "2026-12-19")
                .map(|d| d.secs),
            Some(60 * 60)
        );

        // 4. db_size_bytes 累加 .db + -wal + -shm
        let base_len = std::fs::metadata(&db_path).unwrap().len();
        let wal_path = dir.join(format!("{}-wal", paths::DB_FILE));
        let shm_path = dir.join(format!("{}-shm", paths::DB_FILE));
        std::fs::write(&wal_path, vec![1u8; 2048]).unwrap();
        std::fs::write(&shm_path, vec![2u8; 1024]).unwrap();
        assert_eq!(db_total_size_bytes(&dir), base_len + 2048 + 1024);
        let _ = std::fs::remove_file(&wal_path);
        let _ = std::fs::remove_file(&shm_path);

        // 5. 原子导出（首次导出 + 同日二次覆盖导出 + 无残留临时/备份目录）
        let export_root = dir.join("export-atomic");
        std::fs::create_dir_all(&export_root).unwrap();
        let exp_json_payload = serde_json::json!({
            "format": "json",
            "target_dir": export_root.to_string_lossy()
        })
        .to_string();
        let r1 = handle_data_export(&dir, exp_json_payload.as_bytes()).unwrap();
        assert!(Path::new(&r1.output_path).is_file());
        let exp_csv_payload = serde_json::json!({
            "format": "csv",
            "target_dir": export_root.to_string_lossy()
        })
        .to_string();
        let r2 = handle_data_export(&dir, exp_csv_payload.as_bytes()).unwrap();
        assert!(Path::new(&r2.output_path).is_dir());
        assert!(Path::new(&r2.output_path).join("app.csv").is_file());
        // 同父目录下不应残留任何 .tmp / .bak 目录
        let leftover: Vec<String> = std::fs::read_dir(&export_root)
            .unwrap()
            .filter_map(|e| e.ok())
            .map(|e| e.file_name().to_string_lossy().into_owned())
            .filter(|n| n.starts_with('.'))
            .collect();
        assert!(leftover.is_empty(), "导出目录残留临时目录: {leftover:?}");

        let _ = std::fs::remove_dir_all(&dir);
    }

    #[test]
    fn widget_categories_fold_resort_largest_remainder_and_rounding_regression() {
        use fluenttime_core::model::AppUsage;

        let cfg = Config::default();
        let make_app = |id: i64, exe_name: &str, exe_path: &str| {
            (
                id,
                AppInfo {
                    id,
                    exe_path: exe_path.to_string(),
                    exe_name: exe_name.to_string(),
                    display_name: None,
                    first_seen: 0,
                    excluded: false,
                },
            )
        };

        // (a) 真实复现场景：1444s(游戏) + 1440s(其他) + 792s(沟通) + 384s(浏览) + 29s(效率) = 4089s(68m09s -> 1小时8分)
        let app_map: HashMap<AppId, AppInfo> = [
            make_app(
                1,
                "Valorant-Win64-Shipping.exe",
                "C:\\Riot Games\\VALORANT\\live\\ShooterGame\\Binaries\\Win64\\Valorant-Win64-Shipping.exe",
            ),
            make_app(2, "UnknownTool.exe", "C:\\Tools\\UnknownTool.exe"),
            make_app(3, "WeChat.exe", "C:\\Apps\\WeChat.exe"),
            make_app(4, "msedge.exe", "C:\\Apps\\msedge.exe"),
            make_app(5, "Notion.exe", "C:\\Apps\\Notion.exe"),
        ]
        .into_iter()
        .collect();

        let usages = vec![
            AppUsage {
                app_id: 1,
                secs: 1444,
            }, // 游戏 (24m04s)
            AppUsage {
                app_id: 2,
                secs: 1440,
            }, // 其他 (24m00s)
            AppUsage {
                app_id: 3,
                secs: 792,
            }, // 沟通 (13m12s)
            AppUsage {
                app_id: 4,
                secs: 384,
            }, // 浏览 (6m24s)
            AppUsage {
                app_id: 5,
                secs: 29,
            }, // 效率 (29s -> 折叠进 other)
        ];

        assert_eq!(format_widget_duration(4089, Locale::ZhCn), "1 小时 8 分");
        assert_eq!(format_widget_short_duration(4089, Locale::ZhCn), "1小时8分");
        assert_eq!(format_widget_duration(237, Locale::ZhCn), "4 分钟");
        assert_eq!(format_widget_short_duration(237, Locale::ZhCn), "4分");
        assert_eq!(format_widget_duration(237, Locale::EnUs), "4 min");
        assert_eq!(format_widget_short_duration(237, Locale::EnUs), "4m");

        let cats = build_widget_categories(&usages, &app_map, &cfg, Locale::ZhCn);
        assert_eq!(cats.len(), 4);

        // 折叠后 other(1469s) 反超 game(1444s) 排第 1
        assert_eq!(cats[0].key, "other");
        assert_eq!(cats[0].color_index, 7);
        assert_eq!(cats[0].secs, 1469);
        assert_eq!(cats[0].duration_text, "25 分钟");
        assert_eq!(cats[0].short_duration_text, "25分");

        assert_eq!(cats[1].key, "game");
        assert_eq!(cats[1].color_index, 5);
        assert_eq!(cats[1].secs, 1444);
        assert_eq!(cats[1].duration_text, "24 分钟");
        assert_eq!(cats[1].short_duration_text, "24分");

        assert_eq!(cats[2].key, "communication");
        assert_eq!(cats[2].color_index, 3);
        assert_eq!(cats[2].secs, 792);
        assert_eq!(cats[2].duration_text, "13 分钟");
        assert_eq!(cats[2].short_duration_text, "13分");

        assert_eq!(cats[3].key, "browser");
        assert_eq!(cats[3].color_index, 1);
        assert_eq!(cats[3].secs, 384);
        assert_eq!(cats[3].duration_text, "6 分钟");
        assert_eq!(cats[3].short_duration_text, "6分");

        // 4 分类整分钟之和严格等于 68
        let sum_mins: i64 = cats
            .iter()
            .map(|c| {
                c.short_duration_text
                    .strip_suffix('分')
                    .expect("zh-CN short duration under 1h ends with 分")
                    .parse::<i64>()
                    .unwrap()
            })
            .sum();
        assert_eq!(sum_mins, 68);
    }

    #[test]
    fn widget_categories_sub_minute_never_shows_zero_minutes() {
        use fluenttime_core::model::AppUsage;

        let cfg = Config::default();
        let app_map: HashMap<AppId, AppInfo> = [
            (
                1,
                AppInfo {
                    id: 1,
                    exe_path: "C:\\Apps\\Code.exe".into(),
                    exe_name: "Code.exe".into(),
                    display_name: None,
                    first_seen: 0,
                    excluded: false,
                },
            ),
            (
                2,
                AppInfo {
                    id: 2,
                    exe_path: "C:\\Apps\\msedge.exe".into(),
                    exe_name: "msedge.exe".into(),
                    display_name: None,
                    first_seen: 0,
                    excluded: false,
                },
            ),
        ]
        .into_iter()
        .collect();

        // (b1) total_secs < 60：不做最大余数分摊，均走原格式化且绝不出现 0分
        let sub_total = vec![
            AppUsage {
                app_id: 1,
                secs: 30,
            },
            AppUsage {
                app_id: 2,
                secs: 20,
            },
        ];
        for loc in Locale::ALL {
            let cats = build_widget_categories(&sub_total, &app_map, &cfg, loc);
            assert_eq!(cats.len(), 2);
            let zero_short = format_short_duration_in(0, loc);
            let zero_full = format_zero_duration_in(loc);
            let lt1 = format_duration_in(20, loc);
            for c in &cats {
                assert_eq!(c.duration_text, lt1);
                assert_eq!(c.short_duration_text, lt1);
                assert_ne!(c.short_duration_text, zero_short);
                assert_ne!(c.duration_text, zero_full);
            }
        }

        // (b2) total_secs >= 60 但某非零分类分配到 0 分钟：仍显示「不到 1 分钟」，绝不显示 0分
        let mixed = vec![
            AppUsage {
                app_id: 1,
                secs: 120,
            }, // base=2, rem=0
            AppUsage {
                app_id: 2,
                secs: 10,
            }, // base=0, rem=10 -> total=130s -> target=2 -> alloc=0
        ];
        for loc in Locale::ALL {
            let cats = build_widget_categories(&mixed, &app_map, &cfg, loc);
            assert_eq!(cats.len(), 2);
            assert_eq!(cats[0].duration_text, format_duration_in(120, loc));
            assert_eq!(
                cats[0].short_duration_text,
                format_short_duration_in(120, loc)
            );
            let lt1 = format_duration_in(10, loc);
            assert_eq!(cats[1].duration_text, lt1);
            assert_eq!(cats[1].short_duration_text, lt1);
            assert_ne!(
                cats[1].short_duration_text,
                format_short_duration_in(0, loc)
            );
        }
    }

    #[test]
    fn path_heuristic_game_category_applies_across_all_ffi_views() {
        use fluenttime_core::model::{FlushBatch, FocusSpan, NewApp};
        use time::macros::datetime;

        let dir = std::env::temp_dir().join(format!(
            "fluenttime-ffi-game-path-test-{}",
            std::process::id()
        ));
        let _ = std::fs::remove_dir_all(&dir);
        std::fs::create_dir_all(&dir).unwrap();

        let mut cfg = Config::default();
        cfg.record.utc_offset_minutes = Some(8 * 60);
        cfg.record.day_start_hour = 4;
        cfg.record.day_start_minute = 0;
        cfg.save(&dir.join(paths::CONFIG_FILE)).unwrap();

        let local = |dt: time::PrimitiveDateTime| {
            dt.assume_offset(time::UtcOffset::from_hms(8, 0, 0).unwrap())
                .unix_timestamp()
        };
        let now = local(datetime!(2026-12-29 14:00));

        let mut db = Db::open(&dir.join(paths::DB_FILE)).unwrap();
        let game_id = db
            .ensure_app(
                &NewApp {
                    exe_path: "D:\\WeGameApps\\rail_apps\\LOL\\GameClient.exe".into(),
                    exe_name: "GameClient.exe".into(),
                    display_name: Some("GameClient".into()),
                    icon: None,
                },
                0,
            )
            .unwrap();
        let blender_id = db
            .ensure_app(
                &NewApp {
                    exe_path:
                        "C:\\Program Files (x86)\\Steam\\steamapps\\common\\Blender\\blender.exe"
                            .into(),
                    exe_name: "blender.exe".into(),
                    display_name: Some("Blender".into()),
                    icon: None,
                },
                0,
            )
            .unwrap();
        db.write_batch(&FlushBatch {
            focus: vec![
                FocusSpan {
                    app_id: game_id,
                    start_ts: local(datetime!(2026-12-29 10:00)),
                    end_ts: local(datetime!(2026-12-29 10:30)),
                },
                FocusSpan {
                    app_id: blender_id,
                    start_ts: local(datetime!(2026-12-29 11:00)),
                    end_ts: local(datetime!(2026-12-29 11:20)),
                },
            ],
            ..Default::default()
        })
        .unwrap();
        drop(db);

        // Widget summary（top_apps + categories + hourly_bars）
        let widget = handle_widget_summary_at(&dir, Some(now), Some(Locale::ZhCn)).unwrap();
        assert_eq!(widget.top_apps[0].category_label, "游戏");
        assert_eq!(widget.top_apps[0].category_color_index, 5);
        assert_eq!(widget.top_apps[1].category_label, "效率");
        assert_eq!(widget.top_apps[1].category_color_index, 2);
        assert_eq!(widget.categories[0].key, "game");
        assert_eq!(widget.categories[0].color_index, 5);
        assert_eq!(widget.hourly_bars[10].segments[0].color_index, 5);
        assert_eq!(widget.hourly_bars[11].segments[0].color_index, 2);

        // Home summary / Screen period / App detail / Report
        let home = handle_home_summary(&dir, br#"{"day":"2026-12-29"}"#).unwrap();
        assert_eq!(home.top_apps[0].category, "游戏");
        assert_eq!(home.top_apps[1].category, "效率");

        let screen =
            handle_screen_period(&dir, br#"{"mode":"day","anchor":"2026-12-29"}"#).unwrap();
        assert_eq!(screen.apps[0].category, "游戏");
        assert_eq!(screen.apps[1].category, "效率");

        let detail_payload =
            format!(r#"{{"app_id":{game_id},"mode":"day","anchor":"2026-12-29"}}"#);
        let detail = handle_app_detail(&dir, detail_payload.as_bytes()).unwrap();
        assert_eq!(detail.category, "游戏");

        let report = handle_report_get(&dir, br#"{"kind":"week","anchor":"2026-12-29"}"#).unwrap();
        assert_eq!(report.top_apps[0].category, "游戏");
        assert_eq!(report.top_apps[1].category, "效率");

        let _ = std::fs::remove_dir_all(&dir);
    }
}
