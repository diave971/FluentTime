use std::collections::HashMap;
use std::path::{Path, PathBuf};
use std::sync::{OnceLock, RwLock};
use std::time::{SystemTime, UNIX_EPOCH};

use fluenttime_core::achievements::{self, ACHIEVEMENTS, AchievementKind};
use fluenttime_core::config::{
    AccentMode, AppLimit, BackdropMode, ClockTime, Config, MAX_RECENT_ACCENT_COLORS, ThemeMode,
    normalize_hex_color, normalize_recent_accent_colors,
};
use fluenttime_core::convert::{self, format_count, format_distance, format_duration};
use fluenttime_core::daytime::{self, DayStart, TimeZone};
use fluenttime_core::ipc::{self, DaemonStatus, LiveDelta, PauseFor, Request, Response};
use fluenttime_core::model::{AppId, AppInfo, DaySummary, FocusSpan, InputCounts, TimeRange};
use fluenttime_core::notifications as nk;
use fluenttime_core::reminder::{ReminderKind, ReminderState, SnoozeKind};
use fluenttime_core::report as core_report;
use fluenttime_core::{Db, paths, stats};
use serde::{Deserialize, Serialize};
use time::{Date, Duration, Month, Weekday};

use crate::autostart;
use crate::envelope::FfiEnvelope;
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
    pub mode: String, // "day" | "week" | "month"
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
    pub theme: String,        // "system" | "light" | "dark"
    pub backdrop: String,     // "mica" | "mica_alt" | "acrylic" | "acrylic_thin" | "none"
    pub accent_mode: String,  // "system" | "manual"
    pub accent_color: Option<String>,
    pub recent_accent_colors: Vec<String>,
}

#[derive(Debug, Clone, Serialize, Deserialize)]
pub struct SettingsDto {
    pub theme: String,       // "system" | "light" | "dark"
    pub backdrop: String,    // "mica" | "mica_alt" | "acrylic" | "acrylic_thin" | "none"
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
    let dir = match custom_dir {
        Some(p) => p,
        None => paths::data_dir().map_err(|e| format!("无法定位数据目录：{e}"))?,
    };
    std::fs::create_dir_all(dir.join(paths::LOGS_DIR))
        .map_err(|e| format!("创建数据目录失败：{e}"))?;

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
    paths::data_dir().map_err(|e| format!("无法定位数据目录：{e}"))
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

fn notification_kind_meta(kind: &str) -> (&'static str, &'static str) {
    match kind {
        nk::KIND_SEDENTARY => ("health", "久坐提醒"),
        nk::KIND_EYE => ("health", "护眼提醒"),
        nk::KIND_LATE_NIGHT => ("health", "深夜提醒"),
        nk::KIND_APP_LIMIT => ("app_limit", "应用限额"),
        nk::KIND_MORNING => ("ritual", "早安概览"),
        nk::KIND_WRAP_UP => ("ritual", "收工总结"),
        nk::KIND_WELCOME => ("ritual", "欢迎指引"),
        nk::KIND_MILESTONE => ("milestone", "里程碑"),
        nk::KIND_ACHIEVEMENT => ("milestone", "成就"),
        nk::KIND_TEST => ("system", "测试通知"),
        _ => ("system", "系统通知"),
    }
}

fn format_notification_time(ts: i64, today_local: Date, tz: &dyn TimeZone) -> String {
    let d = daytime::local_date(ts, tz);
    let hhmm = format_clock_hhmm(ts, tz);
    if d == today_local {
        format!("今天 {hhmm}")
    } else if d == daytime::prev_day(today_local) {
        format!("昨天 {hhmm}")
    } else if d.year() == today_local.year() {
        format!("{} 月 {} 日 {hhmm}", u8::from(d.month()), d.day())
    } else {
        format!(
            "{} 年 {} 月 {} 日 {hhmm}",
            d.year(),
            u8::from(d.month()),
            d.day()
        )
    }
}

fn format_clock_hhmm(ts: i64, tz: &dyn TimeZone) -> String {
    let secs = daytime::local_secs_of_day(ts, tz);
    format!("{:02}:{:02}", secs / 3600, (secs % 3600) / 60)
}

fn weekday_short_zh(wd: Weekday) -> &'static str {
    match wd {
        Weekday::Monday => "周一",
        Weekday::Tuesday => "周二",
        Weekday::Wednesday => "周三",
        Weekday::Thursday => "周四",
        Weekday::Friday => "周五",
        Weekday::Saturday => "周六",
        Weekday::Sunday => "周日",
    }
}

fn format_date_zh(d: Date) -> String {
    format!(
        "{} 月 {} 日 · {}",
        u8::from(d.month()),
        d.day(),
        weekday_short_zh(d.weekday())
    )
}

fn format_delta_text(delta_secs: i64, prev_secs: i64, basis: &str) -> Option<String> {
    if prev_secs <= 0 && delta_secs == 0 {
        return None;
    }
    if prev_secs <= 0 {
        return Some(format!("{basis}无记录"));
    }
    let mins = delta_secs.abs() / 60;
    if mins == 0 {
        return Some(format!("与{basis}基本持平"));
    }
    let sign = if delta_secs > 0 { "多" } else { "少" };
    Some(format!(
        "较{basis}{sign} {}",
        format_duration(delta_secs.abs())
    ))
}

fn format_count_delta_text(delta: i64, prev: i64, basis: &str, unit: &str) -> Option<String> {
    if prev <= 0 && delta == 0 {
        return None;
    }
    if prev <= 0 {
        return Some(format!("{basis}无记录"));
    }
    if delta == 0 {
        return Some(format!("与{basis}持平"));
    }
    let sign = if delta > 0 { "多" } else { "少" };
    Some(format!(
        "较{basis}{sign} {} {unit}",
        format_count(delta.abs())
    ))
}

fn format_distance_delta_text(delta_mm: i64, prev_mm: i64, basis: &str) -> Option<String> {
    if prev_mm <= 0 && delta_mm == 0 {
        return None;
    }
    if prev_mm <= 0 {
        return Some(format!("{basis}无记录"));
    }
    if delta_mm.abs() < 1000 {
        return Some(format!("与{basis}基本持平"));
    }
    let sign = if delta_mm > 0 { "多" } else { "少" };
    Some(format!(
        "较{basis}{sign} {}",
        format_distance(delta_mm.abs())
    ))
}

fn normalize_display_vk(vk: u16) -> u16 {
    match vk {
        0x10 => 0xA0, // VK_SHIFT -> VK_LSHIFT
        0x11 => 0xA2, // VK_CONTROL -> VK_LCONTROL
        0x12 => 0xA4, // VK_MENU -> VK_LMENU
        other => other,
    }
}

fn vk_label_zh(vk: u16) -> String {
    match vk {
        0xA0 => "左 Shift".to_string(),
        0xA1 => "右 Shift".to_string(),
        0xA2 => "左 Ctrl".to_string(),
        0xA3 => "右 Ctrl".to_string(),
        0xA4 => "左 Alt".to_string(),
        0xA5 => "右 Alt".to_string(),
        0x5B => "左 Win".to_string(),
        0x5C => "右 Win".to_string(),
        0x60..=0x69 => format!("小键盘 {}", vk - 0x60),
        0x6A => "小键盘 *".to_string(),
        0x6B => "小键盘 +".to_string(),
        0x6D => "小键盘 -".to_string(),
        0x6E => "小键盘 .".to_string(),
        0x6F => "小键盘 /".to_string(),
        0x90 => "Num Lock".to_string(),
        0x91 => "Scroll Lock".to_string(),
        0x13 => "Pause".to_string(),
        0xE8 => "小键盘 Enter".to_string(),
        _ => stats::vk_name(vk)
            .map(str::to_string)
            .unwrap_or_else(|| format!("VK 0x{vk:02X}")),
    }
}

fn format_last_flush_label(last_flush: Option<i64>, now: i64) -> Option<String> {
    let ts = last_flush?;
    let diff = (now - ts).max(0);
    Some(if diff < 5 {
        "刚刚".to_string()
    } else if diff < 60 {
        format!("{diff} 秒前")
    } else if diff < 3600 {
        format!("{} 分钟前", diff / 60)
    } else {
        format!("{} 小时前", diff / 3600)
    })
}

fn safe_keys_convert_text(keys: i64, day: Date) -> String {
    if keys <= 0 {
        return "暂无键盘敲击记录".to_string();
    }
    if keys >= 400 {
        convert::pick_keys(keys, day)
    } else {
        format!("累计敲击 {} 次（仅计数，不记录内容）", format_count(keys))
    }
}

fn safe_mouse_convert_text(mouse_mm: i64, day: Date) -> String {
    if mouse_mm <= 0 {
        return "暂无鼠标移动记录".to_string();
    }
    if mouse_mm >= 800_000 {
        convert::pick_mouse(mouse_mm, day)
    } else if mouse_mm >= 400_000 {
        let laps = mouse_mm as f64 / 400_000.0;
        format!("约相当于绕 400 米标准操场 {laps:.1} 圈")
    } else if mouse_mm >= 50_000 {
        let lanes = (mouse_mm as f64 / 50_000.0).max(1.0);
        format!("约相当于穿过 {lanes:.1} 条 50 米标准泳道")
    } else {
        format!("桌面累计移动 {}", format_distance(mouse_mm))
    }
}

fn safe_scroll_convert_text(scroll: i64, day: Date) -> String {
    if scroll <= 0 {
        return "暂无滚轮滚动记录".to_string();
    }
    if convert::scroll_floors(scroll) >= 0.5 {
        convert::pick_scroll(scroll, day)
    } else {
        format!("滚轮累计滚动 {} 格", format_count(scroll))
    }
}

fn safe_clicks_convert_text(input: &InputCounts) -> String {
    let total = input.clicks();
    if total <= 0 {
        return "暂无鼠标点击记录".to_string();
    }
    let l_pct = ((input.lclick.max(0) * 100) as f64 / total as f64).round() as i64;
    let r_pct = ((input.rclick.max(0) * 100) as f64 / total as f64).round() as i64;
    if input.scroll > 0 {
        let floors = convert::scroll_floors(input.scroll);
        if floors >= 0.5 {
            return format!(
                "左键 {l_pct}% · 右键 {r_pct}% · 滚轮约 {} 层楼高",
                convert::format_amount(floors)
            );
        }
        return format!(
            "左键 {l_pct}% · 右键 {r_pct}% · 滚轮 {} 格",
            format_count(input.scroll)
        );
    }
    format!("左键 {l_pct}% · 右键 {r_pct}%")
}

fn pause_status_text(paused_until: Option<i64>, now: i64, tz: &dyn TimeZone) -> String {
    let Some(until) = paused_until else {
        return "正在记录".to_string();
    };
    let secs = daytime::local_secs_of_day(until, tz);
    let day = if daytime::local_date(until, tz) == daytime::local_date(now, tz) {
        ""
    } else {
        "明天 "
    };
    format!("已暂停，{day}{:02}:{:02} 恢复", secs / 3600, (secs % 3600) / 60)
}

fn query_daemon_status(pipe: &str, tz: &dyn TimeZone) -> DaemonStatusDto {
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
            pause_status_text: pause_status_text(paused_until, now, tz),
            last_flush,
            last_flush_label: format_last_flush_label(last_flush, now),
            version,
        },
        _ => DaemonStatusDto {
            running: false,
            pid: 0,
            paused: false,
            paused_until: None,
            pause_status_text: "后台记录服务未运行".to_string(),
            last_flush: None,
            last_flush_label: None,
            version: env!("CARGO_PKG_VERSION").to_string(),
        },
    }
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

fn app_name_of(apps: &HashMap<AppId, AppInfo>, id: AppId) -> String {
    apps.get(&id)
        .map(|a| a.label().to_string())
        .unwrap_or_else(|| format!("应用 #{id}"))
}

fn app_exe_of(apps: &HashMap<AppId, AppInfo>, id: AppId) -> String {
    apps.get(&id)
        .map(|a| a.exe_name.clone())
        .unwrap_or_default()
}

fn to_input_dto(c: &InputCounts) -> InputSummaryDto {
    let clicks = c.clicks();
    InputSummaryDto {
        keys: c.keys,
        keys_text: format_count(c.keys),
        clicks,
        clicks_text: format_count(clicks),
        lclick: c.lclick,
        rclick: c.rclick,
        mclick: c.mclick,
        scroll: c.scroll,
        mouse_mm: c.mouse_mm,
        mouse_distance_text: format_distance(c.mouse_mm),
    }
}

fn build_timeline_dtos(
    segments: &[fluenttime_core::model::TimelineSegment],
    range: TimeRange,
    apps: &HashMap<AppId, AppInfo>,
    tz: &dyn TimeZone,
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
                app_name: app_name_of(apps, s.app_id),
                color_index: color_index_for(s.app_id),
                start_ratio,
                end_ratio,
                start_label: format_clock_hhmm(s.start, tz),
                end_label: format_clock_hhmm(s.end, tz),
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
    let req: HomeIntroSetRequest = if payload.is_empty() {
        HomeIntroSetRequest { dismissed: true }
    } else {
        serde_json::from_slice(payload).map_err(|e| format!("参数错误：{e}"))?
    };
    let db_path = data_dir.join(paths::DB_FILE);
    let db = Db::open(&db_path).map_err(|e| format!("打开数据库失败：{e}"))?;
    let val = if req.dismissed { "1" } else { "0" };
    db.meta_set(fluenttime_core::export::META_HOME_INTRO_DISMISSED, val)
        .map_err(|e| format!("保存首次说明状态失败：{e}"))?;
    Ok(req.dismissed)
}

fn handle_home_summary(data_dir: &Path, payload: &[u8]) -> Result<HomeSummaryDto, String> {
    let req: HomeRequest = if payload.is_empty() {
        HomeRequest::default()
    } else {
        serde_json::from_slice(payload).unwrap_or_default()
    };

    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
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
                .map_err(|e| format!("查询主页汇总失败：{e}"))?;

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
            let category = cfg.record.category_for(&exe_name);
            AppUsageRowDto {
                app_id: a.app_id,
                name: app_name_of(&app_map, a.app_id),
                exe_name,
                category,
                icon_path: ensure_icon_cached(data_dir, db.as_ref(), a.app_id),
                color_index: color_index_for(a.app_id),
                secs: a.secs,
                duration_text: format_duration(a.secs),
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
            label: weekday_short_zh(d.day.weekday()).to_string(),
            secs: d.secs,
            duration_text: format_duration(d.secs),
            is_today: d.day == today,
        })
        .collect();

    let delta_secs = yesterday_same.map(|y| summary.screen_secs - y);
    let delta_text = match (delta_secs, yesterday_same) {
        (Some(d), Some(y)) => {
            format_delta_text(d, y, if is_today { "昨日同期" } else { "前一日" })
        }
        _ => None,
    };

    let last_week_same_day = last_week_echo.map(|(d, secs, top_id)| HomeEchoBackDto {
        day: daytime::day_key(d),
        date_label: format!("{} 月 {} 日", u8::from(d.month()), d.day()),
        duration_text: format_duration(secs),
        top_app_name: top_id.map(|id| app_name_of(&app_map, id)),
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
                limit_text: format_duration(limit_secs),
                enabled: limit.enabled,
                excluded_by_filter: false,
                used_secs,
                used_text: format_duration(used_secs),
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
    let intro_dismissed = is_home_intro_dismissed(db.as_ref());

    let daemon = query_daemon_status(&pipe, &tz);

    Ok(HomeSummaryDto {
        day: daytime::day_key(target_day),
        date_label: format_date_zh(target_day),
        screen_secs: summary.screen_secs,
        screen_duration_text: format_duration(summary.screen_secs),
        yesterday_same_time_secs: yesterday_same,
        delta_secs,
        delta_text,
        days_recorded,
        day_start_hour: cfg.record.day_start_hour,
        day_start_minute: cfg.record.day_start_minute,
        timeline: build_timeline_dtos(&summary.timeline, summary.range, &app_map, &tz),
        keys_convert_text: safe_keys_convert_text(summary.input.keys, target_day),
        clicks_convert_text: safe_clicks_convert_text(&summary.input),
        mouse_convert_text: safe_mouse_convert_text(summary.input.mouse_mm, target_day),
        input: to_input_dto(&summary.input),
        top_apps,
        week_days,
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

fn period_bounds(mode: &str, anchor: Date) -> (Date, Date, Date, Date, String) {
    match mode {
        "week" => {
            let mon = daytime::week_monday(anchor);
            let sun = mon + Duration::days(6);
            let prev_mon = mon - Duration::days(7);
            let prev_sun = mon - Duration::days(1);
            let label = format!(
                "{} 月 {} 日 – {} 月 {} 日",
                u8::from(mon.month()),
                mon.day(),
                u8::from(sun.month()),
                sun.day()
            );
            (mon, sun, prev_mon, prev_sun, label)
        }
        "month" => {
            let (first, last) = daytime::month_bounds(anchor);
            let prev_last = daytime::prev_day(first);
            let (prev_first, _) = daytime::month_bounds(prev_last);
            let label = format!("{} 年 {} 月", first.year(), u8::from(first.month()));
            (first, last, prev_first, prev_last, label)
        }
        _ => {
            let prev = daytime::prev_day(anchor);
            let label = format_date_zh(anchor);
            (anchor, anchor, prev, prev, label)
        }
    }
}

fn handle_screen_period(data_dir: &Path, payload: &[u8]) -> Result<ScreenPeriodDto, String> {
    let req: ScreenPeriodRequest =
        serde_json::from_slice(payload).map_err(|e| format!("参数错误：{e}"))?;
    let mode = match req.mode.as_str() {
        "week" => "week",
        "month" => "month",
        _ => "day",
    };

    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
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

    let (first, last, prev_first, prev_last, range_label) = period_bounds(mode, anchor);
    let range = TimeRange::from(daytime::days_range(first, last, day_start, &tz));
    let mut prev_range = TimeRange::from(daytime::days_range(prev_first, prev_last, day_start, &tz));
    let is_current = first <= today && today <= last;
    if is_current {
        let elapsed = (now - range.start).clamp(0, prev_range.len());
        prev_range = TimeRange::new(prev_range.start, prev_range.start + elapsed);
    }

    let (mut spans, mut prev_secs) = if let Some(ref db_ref) = db {
        let conn = db_ref.conn();
        let s = stats::focus_spans(conn, range).map_err(|e| format!("查询前台区间失败：{e}"))?;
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
        build_timeline_dtos(&segs, range, &app_map, &tz)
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
                                app_name: app_name_of(&app_map, id),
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
                    label: format!("{} {}", weekday_short_zh(d.weekday()), d.day()),
                    total_secs: total,
                    duration_text: format_duration(total),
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
                    duration_text: format_duration(secs),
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
            trends.entry(id).or_insert_with(|| vec![0; day_ranges.len()])[i] = secs;
        }
    }

    let apps: Vec<AppUsageRowDto> = ranked
        .iter()
        .map(|a| {
            let exe_name = app_exe_of(&app_map, a.app_id);
            let category = cfg.record.category_for(&exe_name);
            AppUsageRowDto {
                app_id: a.app_id,
                name: app_name_of(&app_map, a.app_id),
                exe_name,
                category,
                icon_path: ensure_icon_cached(data_dir, db.as_ref(), a.app_id),
                color_index: color_index_for(a.app_id),
                secs: a.secs,
                duration_text: format_duration(a.secs),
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
    let basis = match mode {
        "week" => if is_current { "上周同期" } else { "上周" },
        "month" => if is_current { "上月同期" } else { "上月" },
        _ => if is_current { "昨日同期" } else { "前一日" },
    };
    let delta_text = format_delta_text(delta_secs, prev_secs, basis);

    Ok(ScreenPeriodDto {
        mode: mode.to_string(),
        anchor: daytime::day_key(anchor),
        first_day: daytime::day_key(first),
        last_day: daytime::day_key(last),
        range_label,
        can_go_next: last < today,
        total_secs,
        total_duration_text: format_duration(total_secs),
        daily_avg_secs,
        daily_avg_text: format_duration(daily_avg_secs),
        prev_secs,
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
    let req: AppDetailRequest =
        serde_json::from_slice(payload).map_err(|e| format!("参数错误：{e}"))?;
    let mode = match req.mode.as_str() {
        "week" => "week",
        "month" => "month",
        _ => "day",
    };

    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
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

    let (first, last, _, _, _) = period_bounds(mode, anchor);
    let range = TimeRange::from(daytime::days_range(first, last, day_start, &tz));
    let (daily_first, daily_last) = if mode == "day" {
        let mon = daytime::week_monday(anchor);
        (mon, mon + Duration::days(6))
    } else {
        (first, last)
    };
    let daily_range = TimeRange::from(daytime::days_range(daily_first, daily_last, day_start, &tz));

    let (mut spans, mut daily_spans, mut app_input) = if let Some(ref db_ref) = db {
        let conn = db_ref.conn();
        let s = stats::focus_spans(conn, range).unwrap_or_default();
        let ds = if mode == "day" {
            stats::focus_spans(conn, daily_range).unwrap_or_default()
        } else {
            s.clone()
        };
        let inp = stats::input_by_app(conn, range)
            .unwrap_or_default()
            .into_iter()
            .find(|(id, _)| *id == req.app_id)
            .map(|(_, c)| c)
            .unwrap_or_default();
        (s, ds, inp)
    } else {
        (Vec::new(), Vec::new(), InputCounts::default())
    };

    drop(snapshot);

    if let Some(ref d) = delta {
        merge_live_spans(&mut spans, d, range);
        merge_live_spans(&mut daily_spans, d, daily_range);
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
        format!(
            "{} 月 {} 日 {} 开始",
            u8::from(d.month()),
            d.day(),
            format_clock_hhmm(st.start, &tz)
        )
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
                    weekday_short_zh(d.weekday()).to_string()
                },
                secs,
                duration_text: format_duration(secs),
                is_today: d == today,
            }
        })
        .collect();

    let first_seen_label = app_info.and_then(|info| {
        (info.first_seen > 0).then(|| {
            let d = daytime::local_date(info.first_seen, &tz);
            format!("{} 月 {} 日", u8::from(d.month()), d.day())
        })
    });

    let exe_name = app_exe_of(&app_map, req.app_id);
    let category = cfg.record.category_for(&exe_name);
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
        name: app_name_of(&app_map, req.app_id),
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
        total_duration_text: format_duration(total_secs),
        period_share: if period_total > 0 {
            total_secs as f64 / period_total as f64
        } else {
            0.0
        },
        longest_focus_secs: longest_secs,
        longest_focus_text: format_duration(longest_secs),
        longest_focus_at_label,
        input: to_input_dto(&app_input),
        daily,
        hourly_secs: hourly.to_vec(),
    })
}

fn handle_keyboard_period(data_dir: &Path, payload: &[u8]) -> Result<KeyboardPeriodDto, String> {
    let req: KeyboardPeriodRequest =
        serde_json::from_slice(payload).map_err(|e| format!("参数错误：{e}"))?;
    let mode = match req.mode.as_str() {
        "week" => "week",
        "month" => "month",
        _ => "day",
    };

    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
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

    let (first, last, prev_first, prev_last, range_label) = period_bounds(mode, anchor);
    let range = TimeRange::from(daytime::days_range(first, last, day_start, &tz));
    let mut prev_range = TimeRange::from(daytime::days_range(prev_first, prev_last, day_start, &tz));
    let is_current = first <= today && today <= last;
    if is_current {
        let elapsed = (now - range.start).clamp(0, prev_range.len());
        prev_range = TimeRange::new(prev_range.start, prev_range.start + elapsed);
    }

    let (mut totals, mut prev_totals, raw_keys, mut hourly, raw_shortcuts, raw_by_app) =
        if let Some(ref db_ref) = db {
            let conn = db_ref.conn();
            let t = stats::input_totals(conn, range)
                .map_err(|e| format!("查询键鼠合计失败：{e}"))?;
            let pt = stats::input_totals(conn, prev_range).unwrap_or_default();
            let ks = stats::key_counts(conn, range)
                .map_err(|e| format!("查询按键分布失败：{e}"))?;
            let hr = stats::keys_by_local_hour(conn, range, &tz)
                .map_err(|e| format!("查询小时按键分布失败：{e}"))?;
            let sc = stats::shortcut_counts(conn, first, last)
                .map_err(|e| format!("查询快捷键统计失败：{e}"))?;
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

    let mut vk_map: HashMap<u16, i64> = HashMap::new();
    for (vk, count) in raw_keys {
        if count > 0 {
            *vk_map.entry(normalize_display_vk(vk)).or_insert(0) += count;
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
                *vk_map.entry(normalize_display_vk(k.vk)).or_insert(0) += k.count;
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
            label: vk_label_zh(kh.vk),
            count: kh.count,
            count_text: format_count(kh.count),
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
            count_text: format_count(count),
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
                name: app_name_of(&app_map, app_id),
                exe_name: app_exe_of(&app_map, app_id),
                icon_path: ensure_icon_cached(data_dir, db.as_ref(), app_id),
                color_index: color_index_for(app_id),
                keys: c.keys,
                keys_text: format_count(c.keys),
                clicks,
                clicks_text: format_count(clicks),
                scroll: c.scroll,
                mouse_mm: c.mouse_mm,
                mouse_distance_text: format_distance(c.mouse_mm),
                key_share: if totals.keys > 0 {
                    c.keys as f64 / totals.keys as f64
                } else {
                    0.0
                },
            }
        })
        .collect();

    let basis = match mode {
        "week" => if is_current { "上周同期" } else { "上周" },
        "month" => if is_current { "上月同期" } else { "上月" },
        _ => if is_current { "昨日同期" } else { "前一日" },
    };
    let prev_clicks = prev_totals.clicks();
    let keys_delta_text =
        format_count_delta_text(totals.keys - prev_totals.keys, prev_totals.keys, basis, "次");
    let clicks_delta_text =
        format_count_delta_text(totals.clicks() - prev_clicks, prev_clicks, basis, "次");
    let mouse_delta_text = format_distance_delta_text(
        totals.mouse_mm - prev_totals.mouse_mm,
        prev_totals.mouse_mm,
        basis,
    );
    let scroll_mm = (totals.scroll.max(0) as f64 * convert::SCROLL_MM_PER_NOTCH).round() as i64;

    Ok(KeyboardPeriodDto {
        mode: mode.to_string(),
        anchor: daytime::day_key(anchor),
        first_day: first_key,
        last_day: last_key,
        range_label,
        can_go_next: last < today,
        input: to_input_dto(&totals),
        daily_avg_keys,
        daily_avg_keys_text: format_count(daily_avg_keys),
        prev_keys: prev_totals.keys,
        keys_delta_text,
        prev_clicks,
        clicks_delta_text,
        prev_mouse_mm: prev_totals.mouse_mm,
        mouse_delta_text,
        scroll_distance_text: format_distance(scroll_mm),
        keys_convert_text: safe_keys_convert_text(totals.keys, anchor),
        mouse_convert_text: safe_mouse_convert_text(totals.mouse_mm, anchor),
        scroll_convert_text: safe_scroll_convert_text(totals.scroll, anchor),
        top_key_label,
        top_key_count,
        top_key_count_text,
        peak_hour,
        peak_hour_keys,
        total_shortcuts,
        total_shortcuts_text: format_count(total_shortcuts),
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
        backdrop: cfg.appearance.backdrop.as_str().to_string(),
        accent_mode: cfg.appearance.accent_mode.as_str().to_string(),
        accent_color: cfg.appearance.normalized_accent_color(),
        recent_accent_colors: cfg.appearance.normalized_recent_accent_colors(),
    })
}

fn handle_settings_get(data_dir: &Path) -> Result<SettingsDto, String> {
    let config_path = data_dir.join(paths::CONFIG_FILE);
    let cfg = Config::load_or_default(&config_path);
    let tz = cfg.record.time_zone();
    let pipe = pipe_name_for(data_dir);
    let db = open_db_readonly(data_dir);

    let db_path = data_dir.join(paths::DB_FILE);
    let db_size_bytes = std::fs::metadata(&db_path).map_or(0, |m| m.len());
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
        daemon: query_daemon_status(&pipe, &tz),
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

fn handle_settings_save(
    data_dir: &Path,
    payload: &[u8],
) -> Result<SettingsSaveResultDto, String> {
    let req: SettingsSaveRequest =
        serde_json::from_slice(payload).map_err(|e| format!("配置参数无效：{e}"))?;

    if req.day_start_hour >= 24 || req.day_start_minute >= 60 {
        return Err("一天的起点时间超出合法范围".to_string());
    }
    if req.idle_minutes == 0 || req.idle_minutes > 120 {
        return Err("空闲判定时长需在 1 到 120 分钟之间".to_string());
    }
    if let Some(off) = req.utc_offset_minutes
        && !(-720..=840).contains(&off)
    {
        return Err("UTC 偏移超出合法范围（-12:00 ~ +14:00）".to_string());
    }

    let config_path = data_dir.join(paths::CONFIG_FILE);
    // A2：区分首次启动与配置损坏，损坏文件不静默覆盖
    let mut cfg = Config::load(&config_path)
        .map_err(|e| format!("现有配置文件损坏或不可读，已拒绝覆盖：{e}"))?;

    let old_record = cfg.record.clone();
    cfg.appearance.theme = ThemeMode::parse(&req.theme).unwrap_or(ThemeMode::System);
    if let Some(ref b) = req.backdrop {
        cfg.appearance.backdrop = BackdropMode::parse(b).unwrap_or_default();
    }
    if let Some(ref m) = req.accent_mode {
        cfg.appearance.accent_mode = AccentMode::parse(m).unwrap_or_default();
    }
    if let Some(ref raw_color) = req.accent_color {
        let trimmed = raw_color.trim();
        if !trimmed.is_empty() {
            let norm = normalize_hex_color(trimmed)
                .ok_or_else(|| "主题色格式无效，请使用 #RRGGBB 十六进制颜色".to_string())?;
            cfg.appearance.accent_color = Some(norm);
        }
    }
    if let Some(ref recent) = req.recent_accent_colors {
        cfg.appearance.recent_accent_colors =
            normalize_recent_accent_colors(recent, MAX_RECENT_ACCENT_COLORS);
    } else {
        cfg.appearance.recent_accent_colors = cfg.appearance.normalized_recent_accent_colors();
    }
    cfg.record.day_start_hour = req.day_start_hour;
    cfg.record.day_start_minute = req.day_start_minute;
    cfg.record.utc_offset_minutes = req.utc_offset_minutes;
    cfg.record.idle_minutes = req.idle_minutes;
    cfg.record.allowlist_enabled = req.allowlist_enabled;
    cfg.record.excluded_apps = dedup_exe_list(req.excluded_apps);
    cfg.record.allowed_apps = dedup_exe_list(req.allowed_apps);

    cfg.save(&config_path)
        .map_err(|e| format!("保存配置失败：{e}"))?;

    let record_changed = old_record != cfg.record;
    let mut warning = None;
    let db_path = data_dir.join(paths::DB_FILE);
    if !old_record.same_app_filter(&cfg.record) && db_path.is_file() {
        match Db::open(&db_path)
            .and_then(|db| fluenttime_core::export::sync_excluded(db.conn(), &cfg.record))
        {
            Ok(_) => {}
            Err(e) => {
                warning = Some(format!("配置已保存，但同步数据库排除标记失败：{e}"));
            }
        }
    }

    let pipe = pipe_name_for(data_dir);
    let daemon_synced = matches!(
        pipe_client::request(&pipe, &Request::ReloadConfig, DEFAULT_TIMEOUT),
        Ok(Response::Ok)
    );
    if record_changed && !daemon_synced && warning.is_none() {
        warning = Some("设置已保存；后台服务当前未运行或未响应，将在下次启动时生效。".to_string());
    }

    Ok(SettingsSaveResultDto {
        saved: true,
        daemon_synced,
        warning,
    })
}

fn handle_notifications_get(data_dir: &Path) -> Result<NotificationsOverviewDto, String> {
    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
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

    let (mut spans, reminder_state, raw_history, today_notification_count, total_notification_count) =
        if let Some(ref db_ref) = db {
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
                    && f.exe_name.trim().eq_ignore_ascii_case(limit.exe_name.trim())
            });
            let fired_100 = reminder_state.limits_fired.iter().any(|f| {
                f.day == today_key
                    && f.percent == 100
                    && f.exe_name.trim().eq_ignore_ascii_case(limit.exe_name.trim())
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
                limit_text: format_duration(limit_secs),
                enabled: limit.enabled,
                excluded_by_filter: cfg.record.is_excluded(&limit.exe_name),
                used_secs,
                used_text: format_duration(used_secs),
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
        let (_, label) = notification_kind_meta(kind_str);
        queued.push(QueuedReminderDto {
            state: "snoozed".to_string(),
            kind: kind_str.to_string(),
            label: label.to_string(),
            detail: format!("稍后提醒，预计 {} 再次推送", format_clock_hhmm(s.due_at, &tz)),
            due_ts: s.due_at,
        });
    }
    let max_defer_secs = i64::from(cfg.dnd.max_defer_minutes) * 60;
    for p in &reminder_state.pending {
        if now - p.due_at > max_defer_secs {
            continue;
        }
        let (kind_str, label, enabled) = match &p.kind {
            ReminderKind::Sedentary { .. } => {
                (nk::KIND_SEDENTARY, "久坐提醒", cfg.reminders.sedentary.enabled)
            }
            ReminderKind::EyeCare => (nk::KIND_EYE, "护眼提醒", cfg.reminders.eye.enabled),
            ReminderKind::LateNight { .. } => {
                (nk::KIND_LATE_NIGHT, "深夜提醒", cfg.reminders.late_night.enabled)
            }
            ReminderKind::AppLimit { exe_name, .. } => (
                nk::KIND_APP_LIMIT,
                "应用限额",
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
        queued.push(QueuedReminderDto {
            state: "deferred".to_string(),
            kind: kind_str.to_string(),
            label: label.to_string(),
            detail: format!("免打扰推迟中（原定 {}）", format_clock_hhmm(p.due_at, &tz)),
            due_ts: p.due_at,
        });
    }
    queued.sort_by_key(|q| q.due_ts);

    let history: Vec<NotificationLogItemDto> = raw_history
        .into_iter()
        .map(|entry| {
            let (category, kind_label) = notification_kind_meta(&entry.kind);
            let is_today = entry.ts >= today_range.start && entry.ts < today_range.end;
            NotificationLogItemDto {
                ts: entry.ts,
                kind: entry.kind,
                category: category.to_string(),
                kind_label: kind_label.to_string(),
                title: entry.title,
                body: entry.body,
                time_label: format_notification_time(entry.ts, today_local, &tz),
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
        daemon: query_daemon_status(&pipe, &tz),
    })
}

fn handle_notifications_save(
    data_dir: &Path,
    payload: &[u8],
) -> Result<SettingsSaveResultDto, String> {
    let req: NotificationsSaveRequest =
        serde_json::from_slice(payload).map_err(|e| format!("提醒配置参数无效：{e}"))?;

    if !(5..=480).contains(&req.sedentary.minutes) {
        return Err("久坐提醒时长需在 5 到 480 分钟之间".to_string());
    }
    if !(1..=60).contains(&req.sedentary.break_minutes) {
        return Err("休息判定离开时长需在 1 到 60 分钟之间".to_string());
    }
    if !(5..=180).contains(&req.eye.interval_minutes) {
        return Err("护眼提醒间隔需在 5 到 180 分钟之间".to_string());
    }
    if !(5..=120).contains(&req.eye.look_away_secs) {
        return Err("远眺时长需在 5 到 120 秒之间".to_string());
    }
    if !(5..=240).contains(&req.dnd.max_defer_minutes) {
        return Err("推迟提醒最长等待时长需在 5 到 240 分钟之间".to_string());
    }

    let late_night_after = ClockTime::parse(&req.late_night.after)
        .ok_or_else(|| format!("深夜提醒时间格式无效：{}", req.late_night.after))?;
    let quiet_start = ClockTime::parse(&req.dnd.quiet_start)
        .ok_or_else(|| format!("安静时段开始时间格式无效：{}", req.dnd.quiet_start))?;
    let quiet_end = ClockTime::parse(&req.dnd.quiet_end)
        .ok_or_else(|| format!("安静时段结束时间格式无效：{}", req.dnd.quiet_end))?;
    let wrap_up_after = ClockTime::parse(&req.rituals.wrap_up_after)
        .ok_or_else(|| format!("收工总结时间格式无效：{}", req.rituals.wrap_up_after))?;

    let mut clean_limits: Vec<AppLimit> = Vec::with_capacity(req.app_limits.len());
    for item in req.app_limits {
        let exe = item.exe_name.trim();
        if exe.is_empty() {
            return Err("应用限额中的进程名不能为空".to_string());
        }
        if !(5..=1440).contains(&item.minutes_per_day) {
            return Err(format!(
                "{exe} 的每日限额需在 5 到 1440 分钟之间"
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
        .map_err(|e| format!("现有配置文件损坏或不可读，已拒绝覆盖：{e}"))?;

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
        .map_err(|e| format!("保存提醒配置失败：{e}"))?;

    let pipe = pipe_name_for(data_dir);
    let daemon_synced = matches!(
        pipe_client::request(&pipe, &Request::ReloadConfig, DEFAULT_TIMEOUT),
        Ok(Response::Ok)
    );
    let warning = if daemon_synced {
        None
    } else {
        Some("规则已保存；后台服务当前未运行或未响应，将在启动后生效。".to_string())
    };

    Ok(SettingsSaveResultDto {
        saved: true,
        daemon_synced,
        warning,
    })
}

fn handle_notifications_test(data_dir: &Path) -> Result<NotificationTestResultDto, String> {
    let pipe = pipe_name_for(data_dir);
    match pipe_client::request(&pipe, &Request::TestNotification, DEFAULT_TIMEOUT) {
        Ok(Response::Ok) => Ok(NotificationTestResultDto {
            sent: true,
            message: "已通过后台服务发送测试通知至 Windows 通知中心".to_string(),
        }),
        Ok(Response::Error { message }) => Err(message),
        Ok(_) => Err("后台服务返回了意外响应".to_string()),
        Err(e)
            if e.kind() == std::io::ErrorKind::NotFound || e.raw_os_error() == Some(2) =>
        {
            Err("后台记录服务未运行，请先前往「设置」启动后台服务后再测试通知".to_string())
        }
        Err(e) => Err(format!("连接后台服务失败：{e}")),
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

fn format_unlocked_date(ts: i64, tz: &dyn TimeZone) -> String {
    let d = daytime::local_date(ts, tz);
    format!("{} 年 {} 月 {} 日", d.year(), u8::from(d.month()), d.day())
}

fn to_achievement_dto(
    status: &achievements::AchievementStatus,
    tz: &dyn TimeZone,
) -> AchievementItemDto {
    let unlocked = status.is_unlocked();
    let masked = status.def.kind == AchievementKind::Hidden && !unlocked;
    let fraction = status.fraction();
    let percent = (fraction * 100.0).floor().clamp(0.0, 100.0) as u32;
    let unit = status.def.unit;

    AchievementItemDto {
        id: status.def.id.to_string(),
        name: status.shown_name().to_string(),
        description: status.shown_description().to_string(),
        kind: achievement_kind_key(status.def.kind).to_string(),
        kind_label: status.def.kind.label().to_string(),
        progress: if unlocked {
            status.def.target
        } else {
            status.progress
        },
        target: status.def.target,
        unit: unit.to_string(),
        progress_text: format!(
            "{} {unit}",
            format_count(if unlocked {
                status.def.target
            } else {
                status.progress
            })
        ),
        target_text: format!("{} {unit}", format_count(status.def.target)),
        fraction,
        percent,
        unlocked,
        masked,
        unlocked_at: status.unlocked_at,
        unlocked_date_label: status.unlocked_at.map(|ts| format_unlocked_date(ts, tz)),
    }
}

fn handle_achievements_list(data_dir: &Path) -> Result<AchievementsOverviewDto, String> {
    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
    let tz = cfg.record.time_zone();
    let day_start = cfg.day_start();
    let now = now_unix();
    let db = open_db_readonly(data_dir);

    let (statuses, pending_defs, days_recorded) = if let Some(ref db_ref) = db {
        let conn = db_ref.conn();
        let list = achievements::list_with_progress(conn)
            .map_err(|e| format!("查询里程碑进度失败：{e}"))?;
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
        .map(|s| to_achievement_dto(s, &tz))
        .collect();

    let by_id: HashMap<&str, &AchievementItemDto> =
        items.iter().map(|i| (i.id.as_str(), i)).collect();

    let pending_celebrations: Vec<AchievementItemDto> = pending_defs
        .into_iter()
        .map(|def| {
            if let Some(existing) = by_id.get(def.id) {
                let mut dto = (*existing).clone();
                dto.unlocked = true;
                dto.masked = false;
                dto.name = def.name.to_string();
                dto.description = def.description.to_string();
                dto
            } else {
                to_achievement_dto(
                    &achievements::AchievementStatus {
                        def,
                        progress: def.target,
                        unlocked_at: Some(now),
                    },
                    &tz,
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
    let db_path = data_dir.join(paths::DB_FILE);
    if !db_path.is_file() {
        return Ok(true);
    }
    let db = Db::open(&db_path).map_err(|e| format!("打开数据库失败：{e}"))?;
    achievements::clear_pending_celebrations(&db)
        .map_err(|e| format!("清空待展示里程碑队列失败：{e}"))?;
    Ok(true)
}

fn handle_notifications_clear_history(data_dir: &Path) -> Result<ClearHistoryResultDto, String> {
    let db_path = data_dir.join(paths::DB_FILE);
    if !db_path.is_file() {
        return Ok(ClearHistoryResultDto { cleared_count: 0 });
    }
    let db = Db::open(&db_path).map_err(|e| format!("打开数据库失败：{e}"))?;
    let cleared_count =
        nk::clear_notifications(db.conn()).map_err(|e| format!("清空通知历史失败：{e}"))?;
    Ok(ClearHistoryResultDto { cleared_count })
}

fn handle_daemon_pause(data_dir: &Path, payload: &[u8]) -> Result<DaemonStatusDto, String> {
    let req: PauseRequest =
        serde_json::from_slice(payload).map_err(|e| format!("参数错误：{e}"))?;
    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
    let tz = cfg.record.time_zone();
    let pipe = pipe_name_for(data_dir);

    let duration = if req.until_tomorrow {
        PauseFor::UntilTomorrow
    } else {
        PauseFor::Minutes(req.minutes.unwrap_or(30).max(1))
    };

    pipe_client::request(&pipe, &Request::Pause { duration }, DEFAULT_TIMEOUT)
        .map_err(|e| format!("无法暂停后台记录：{e}"))?;

    Ok(query_daemon_status(&pipe, &tz))
}

fn handle_daemon_resume(data_dir: &Path) -> Result<DaemonStatusDto, String> {
    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
    let tz = cfg.record.time_zone();
    let pipe = pipe_name_for(data_dir);

    pipe_client::request(&pipe, &Request::Resume, DEFAULT_TIMEOUT)
        .map_err(|e| format!("无法恢复后台记录：{e}"))?;

    Ok(query_daemon_status(&pipe, &tz))
}

fn handle_daemon_launch(data_dir: &Path) -> Result<DaemonStatusDto, String> {
    let daemon_exe = autostart::daemon_path()
        .filter(|p| p.is_file())
        .ok_or_else(|| "未在程序同目录找到 FluentTimeDaemon.exe".to_string())?;
    let mut cmd = std::process::Command::new(&daemon_exe);
    if let Ok(default_dir) = paths::data_dir()
        && !same_path(&default_dir, data_dir)
    {
        cmd.env(paths::DATA_DIR_ENV, data_dir);
    }
    cmd.spawn().map_err(|e| format!("启动后台服务失败：{e}"))?;
    std::thread::sleep(std::time::Duration::from_millis(350));

    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
    let tz = cfg.record.time_zone();
    let pipe = pipe_name_for(data_dir);
    Ok(query_daemon_status(&pipe, &tz))
}

fn handle_data_export(data_dir: &Path, payload: &[u8]) -> Result<ExportResultDto, String> {
    let req: ExportRequest =
        serde_json::from_slice(payload).map_err(|e| format!("导出参数错误：{e}"))?;
    let target_base = PathBuf::from(req.target_dir.trim());
    if req.target_dir.trim().is_empty() || !target_base.is_dir() {
        return Err("目标导出目录不存在".to_string());
    }
    let db_path = data_dir.join(paths::DB_FILE);
    if !db_path.is_file() {
        return Err("尚无可供导出的本地记录数据库".to_string());
    }

    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
    let tz = cfg.record.time_zone();
    let now = now_unix();
    let out_dir = target_base.join(format!(
        "FluentTime-Export-{}",
        daytime::day_key(daytime::local_date(now, &tz))
    ));

    let db = Db::open_readonly(&db_path).map_err(|e| format!("打开数据库失败：{e}"))?;
    // A4：同一只读事务快照内导出所有表，避免跨表不一致
    let tx = db
        .conn()
        .unchecked_transaction()
        .map_err(|e| format!("建立一致性快照失败：{e}"))?;
    let _ = tx.query_row("SELECT COUNT(*) FROM sqlite_schema", [], |_| Ok(()));

    let fmt = req.format.to_ascii_lowercase();
    let (output_path, file_count) = if fmt == "json" {
        let p = fluenttime_core::export::export_json(&tx, &out_dir, now)
            .map_err(|e| format!("导出 JSON 失败：{e}"))?;
        (p.to_string_lossy().into_owned(), 1)
    } else {
        let files = fluenttime_core::export::export_csv(&tx, &out_dir)
            .map_err(|e| format!("导出 CSV 失败：{e}"))?;
        (out_dir.to_string_lossy().into_owned(), files.len())
    };
    drop(tx);

    Ok(ExportResultDto {
        output_path,
        format: if fmt == "json" { "json" } else { "csv" }.to_string(),
        file_count,
    })
}

/// A1 严格清库协议：在线时必须先确认 Pause 成功再清库，清库提交后确认 DataReset 成功，再恢复原暂停状态。
fn handle_data_clear_all(data_dir: &Path) -> Result<ClearAllResultDto, String> {
    let pipe = pipe_name_for(data_dir);
    let daemon_before = match pipe_client::request(&pipe, &Request::Status, DEFAULT_TIMEOUT) {
        Ok(Response::Status(s)) => Some(s.paused_until),
        Err(e) if e.kind() == std::io::ErrorKind::NotFound => None,
        Err(e) if e.raw_os_error() == Some(2) => None, // ERROR_FILE_NOT_FOUND
        Err(e) => {
            return Err(format!(
                "后台服务通信异常（{e}），为防止旧记录回流已取消删除，请稍后重试"
            ));
        }
        Ok(_) => {
            return Err("后台服务返回异常状态，已取消删除".to_string());
        }
    };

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
                return Err(format!("后台未能暂停记录（{message}），已取消删除"));
            }
            Ok(_) => return Err("后台未能确认暂停，已取消删除".to_string()),
            Err(e) => return Err(format!("暂停后台记录超时或失败（{e}），已取消删除")),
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
            .map_err(|e| format!("清空数据库失败：{e}"));
        if let Err(err) = del_res {
            restore_daemon(daemon_before);
            return Err(err);
        }
    }

    clear_icon_cache(data_dir);

    let (daemon_reset, warning) = if daemon_before.is_some() {
        let reset_ok = matches!(
            pipe_client::request(&pipe, &Request::DataReset, std::time::Duration::from_millis(800)),
            Ok(Response::Ok)
        );
        restore_daemon(daemon_before);
        if reset_ok {
            (true, None)
        } else {
            (
                false,
                Some("数据库已清空，但后台内存缓存未确认重置，请重启后台服务以防旧记录回流。".to_string()),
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
    let req: OpenFolderRequest =
        serde_json::from_slice(payload).map_err(|e| format!("参数错误：{e}"))?;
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
        return Err(format!("目录不存在：{}", target.display()));
    }
    std::process::Command::new("explorer.exe")
        .arg(&target)
        .spawn()
        .map_err(|e| format!("无法打开资源管理器：{e}"))?;
    Ok(true)
}

fn handle_toggle_app_rule(
    data_dir: &Path,
    payload: &[u8],
) -> Result<SettingsSaveResultDto, String> {
    let req: ToggleAppRuleRequest =
        serde_json::from_slice(payload).map_err(|e| format!("参数错误：{e}"))?;
    let exe = req.exe_name.trim();
    if exe.is_empty() {
        return Err("进程名不能为空".to_string());
    }

    let config_path = data_dir.join(paths::CONFIG_FILE);
    let mut cfg = Config::load(&config_path)
        .map_err(|e| format!("现有配置文件损坏或不可读，已拒绝覆盖：{e}"))?;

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
        .map_err(|e| format!("保存过滤规则失败：{e}"))?;

    let mut warning = None;
    let db_path = data_dir.join(paths::DB_FILE);
    if db_path.is_file()
        && let Err(e) = Db::open(&db_path)
            .and_then(|db| fluenttime_core::export::sync_excluded(db.conn(), &cfg.record))
    {
        warning = Some(format!("规则已保存，但同步数据库标记失败：{e}"));
    }

    let pipe = pipe_name_for(data_dir);
    let daemon_synced = matches!(
        pipe_client::request(&pipe, &Request::ReloadConfig, DEFAULT_TIMEOUT),
        Ok(Response::Ok)
    );
    if !daemon_synced && warning.is_none() {
        warning = Some("过滤规则已保存；后台服务未运行或未响应，将在启动后生效。".to_string());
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
    let req: SetAppCategoryRequest =
        serde_json::from_slice(payload).map_err(|e| format!("参数错误：{e}"))?;
    let exe = req.exe_name.trim().to_ascii_lowercase();
    let cat = req.category.trim();
    if exe.is_empty() || cat.is_empty() {
        return Err("进程名与分类名称均不能为空".to_string());
    }

    let config_path = data_dir.join(paths::CONFIG_FILE);
    let mut cfg = Config::load(&config_path)
        .map_err(|e| format!("现有配置文件损坏或不可读，已拒绝覆盖：{e}"))?;

    cfg.record.app_categories.insert(exe, cat.to_string());
    cfg.save(&config_path)
        .map_err(|e| format!("保存应用分类失败：{e}"))?;

    Ok(SettingsSaveResultDto {
        saved: true,
        daemon_synced: true,
        warning: None,
    })
}

fn handle_set_app_limit(
    data_dir: &Path,
    payload: &[u8],
) -> Result<SettingsSaveResultDto, String> {
    let req: SetAppLimitRequest =
        serde_json::from_slice(payload).map_err(|e| format!("参数错误：{e}"))?;
    let exe = req.exe_name.trim();
    if exe.is_empty() {
        return Err("进程名不能为空".to_string());
    }
    if !(5..=1440).contains(&req.minutes_per_day) {
        return Err("每日限额需在 5 到 1440 分钟之间".to_string());
    }

    let config_path = data_dir.join(paths::CONFIG_FILE);
    let mut cfg = Config::load(&config_path)
        .map_err(|e| format!("现有配置文件损坏或不可读，已拒绝覆盖：{e}"))?;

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
        .map_err(|e| format!("保存应用限额失败：{e}"))?;

    let pipe = pipe_name_for(data_dir);
    let daemon_synced = matches!(
        pipe_client::request(&pipe, &Request::ReloadConfig, DEFAULT_TIMEOUT),
        Ok(Response::Ok)
    );
    let warning = if daemon_synced {
        None
    } else {
        Some("应用限额已保存；后台服务未运行或未响应，将在启动后生效。".to_string())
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
    let req: QuickToggleReminderRequest =
        serde_json::from_slice(payload).map_err(|e| format!("参数错误：{e}"))?;

    let config_path = data_dir.join(paths::CONFIG_FILE);
    let mut cfg = Config::load(&config_path)
        .map_err(|e| format!("现有配置文件损坏或不可读，已拒绝覆盖：{e}"))?;

    match req.kind.as_str() {
        "sedentary" => cfg.reminders.sedentary.enabled = req.enabled,
        "eye" => cfg.reminders.eye.enabled = req.enabled,
        "late_night" => cfg.reminders.late_night.enabled = req.enabled,
        other => return Err(format!("不支持的快捷提醒类型：{other}")),
    }

    cfg.save(&config_path)
        .map_err(|e| format!("保存提醒开关失败：{e}"))?;

    let pipe = pipe_name_for(data_dir);
    let daemon_synced = matches!(
        pipe_client::request(&pipe, &Request::ReloadConfig, DEFAULT_TIMEOUT),
        Ok(Response::Ok)
    );
    let warning = if daemon_synced {
        None
    } else {
        Some("提醒状态已保存；后台服务未运行或未响应，将在启动后生效。".to_string())
    };

    Ok(SettingsSaveResultDto {
        saved: true,
        daemon_synced,
        warning,
    })
}

fn handle_report_get(data_dir: &Path, payload: &[u8]) -> Result<ReportOverviewDto, String> {
    let req: ReportRequest = if payload.is_empty() {
        ReportRequest::default()
    } else {
        serde_json::from_slice(payload).map_err(|e| format!("参数错误：{e}"))?
    };
    let kind_str = match req.kind.as_str() {
        "month" => "month",
        "year" => "year",
        _ => "week",
    };

    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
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
            title: match kind_str {
                "month" => format!("{} 年 {} 月", avail.last_month.0, avail.last_month.1),
                "year" => format!("{} 年度总结", today.year()),
                _ => "上周周报".to_string(),
            },
            first_day: daytime::day_key(today),
            last_day: daytime::day_key(today),
            year_open: avail.year_open,
            has_data: false,
            total_secs: 0,
            total_duration_text: "0 分钟".to_string(),
            daily_avg_text: "0 分钟".to_string(),
            active_days: 0,
            delta_text: None,
            busiest_day_label: None,
            busiest_day_duration: None,
            latest_use_label: None,
            longest_focus_app: None,
            longest_focus_duration: None,
            input: to_input_dto(&InputCounts::default()),
            top_key_label: None,
            top_key_count_text: None,
            top_shortcut_combo: None,
            top_shortcut_count_text: None,
            mouse_line: "当前周期暂无鼠标移动记录".to_string(),
            summary_line: "尚无该周期的屏幕使用记录。".to_string(),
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
    .map_err(|e| format!("生成周期报告失败：{e}"))?;

    let extras = core_report::report_extras(db_ref.conn(), &report, day_start, &tz).ok();
    let basis = match kind_str {
        "month" => "上月",
        "year" => "去年",
        _ => "上周",
    };
    let delta_text = format_delta_text(
        report.compare.delta_secs,
        report.compare.previous_secs,
        basis,
    );

    let top_apps: Vec<AppUsageRowDto> = if let Some(ref ex) = extras {
        ex.ranking
            .iter()
            .take(5)
            .map(|r| {
                let exe_name = app_exe_of(&app_map, r.app_id);
                let category = cfg.record.category_for(&exe_name);
                AppUsageRowDto {
                    app_id: r.app_id,
                    name: r.name.clone(),
                    exe_name,
                    category,
                    icon_path: ensure_icon_cached(data_dir, db.as_ref(), r.app_id),
                    color_index: color_index_for(r.app_id),
                    secs: r.secs,
                    duration_text: format_duration(r.secs),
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
                let category = cfg.record.category_for(&exe_name);
                AppUsageRowDto {
                    app_id: a.app_id,
                    name: name.clone(),
                    exe_name,
                    category,
                    icon_path: ensure_icon_cached(data_dir, db.as_ref(), a.app_id),
                    color_index: color_index_for(a.app_id),
                    secs: a.secs,
                    duration_text: format_duration(a.secs),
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
                    label: format!("{m}月"),
                    secs,
                    duration_text: format_duration(secs),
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
                    weekday_short_zh(d.day.weekday()).to_string()
                },
                secs: d.secs,
                duration_text: format_duration(d.secs),
                is_today: d.day == today,
            })
            .collect()
    };

    let (busiest_day_label, busiest_day_duration) = report
        .busiest_day
        .map(|d| {
            (
                Some(format!("{} 月 {} 日", u8::from(d.day.month()), d.day.day())),
                Some(format_duration(d.secs)),
            )
        })
        .unwrap_or((None, None));

    let latest_use_label = report.latest_use.map(|u| {
        format!(
            "{} 月 {} 日 {:02}:{:02}",
            u8::from(u.day.month()),
            u.day.day(),
            u.clock.hour,
            u.clock.minute
        )
    });

    let (longest_focus_app, longest_focus_duration) = extras
        .as_ref()
        .and_then(|e| e.longest_focus.as_ref())
        .map(|lf| (Some(lf.name.clone()), Some(format_duration(lf.secs()))))
        .unwrap_or((None, None));

    let (top_key_label, top_key_count_text) = report
        .keyboard
        .top_key
        .map(|(vk, n)| (Some(vk_label_zh(vk)), Some(format_count(n))))
        .unwrap_or((None, None));

    let (top_shortcut_combo, top_shortcut_count_text) = report
        .keyboard
        .top_shortcut
        .as_ref()
        .map(|(c, n)| (Some(c.clone()), Some(format_count(*n))))
        .unwrap_or((None, None));

    let mouse_line = safe_mouse_convert_text(report.input.mouse_mm, report.last);

    Ok(ReportOverviewDto {
        kind: kind_str.to_string(),
        title: core_report::report_title(&report),
        first_day: daytime::day_key(report.first),
        last_day: daytime::day_key(report.last),
        year_open: avail.year_open,
        has_data: report.total_secs > 0,
        total_secs: report.total_secs,
        total_duration_text: format_duration(report.total_secs),
        daily_avg_text: format_duration(report.daily_avg_secs),
        active_days: report.active_days,
        delta_text,
        busiest_day_label,
        busiest_day_duration,
        latest_use_label,
        longest_focus_app,
        longest_focus_duration,
        input: to_input_dto(&report.input),
        top_key_label,
        top_key_count_text,
        top_shortcut_combo,
        top_shortcut_count_text,
        mouse_line,
        summary_line: report.summary_line,
        top_apps,
        daily,
    })
}

fn handle_protocol_snooze(data_dir: &Path, payload: &[u8]) -> Result<bool, String> {
    let req: SnoozeUriRequest =
        serde_json::from_slice(payload).map_err(|e| format!("参数错误：{e}"))?;
    let uri = fluenttime_core::ipc::uri::EchoUri::parse(&req.uri)
        .ok_or_else(|| "无法解析协议 URI".to_string())?;
    let Some(ipc_req) = uri.to_request() else {
        return Ok(false);
    };
    let pipe = pipe_name_for(data_dir);
    pipe_client::request(&pipe, &ipc_req, DEFAULT_TIMEOUT)
        .map_err(|e| format!("转发提醒指令失败：{e}"))?;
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
            let status = query_daemon_status(&pipe_name_for(&data_dir), &cfg.record.time_zone());
            FfiEnvelope::ok(status, "daemon:status").to_json_bytes()
        }
        "daemon.pause" => wrap_result(handle_daemon_pause(&data_dir, payload), "daemon:pause"),
        "daemon.resume" => wrap_result(handle_daemon_resume(&data_dir), "daemon:resume"),
        "daemon.launch" => wrap_result(handle_daemon_launch(&data_dir), "daemon:launch"),
        "home.summary.get" => wrap_result(handle_home_summary(&data_dir, payload), "home:summary"),
        "home.intro.get" => wrap_result(handle_home_intro_get(&data_dir), "home:intro_get"),
        "home.intro.set" => wrap_result(handle_home_intro_set(&data_dir, payload), "home:intro_set"),
        "screen.period.get" => {
            wrap_result(handle_screen_period(&data_dir, payload), "screen:period")
        }
        "screen.app_detail.get" => {
            wrap_result(handle_app_detail(&data_dir, payload), "screen:app_detail")
        }
        "keyboard.period.get" => {
            wrap_result(handle_keyboard_period(&data_dir, payload), "keyboard:period")
        }
        "settings.appearance.get" => wrap_result(
            handle_appearance_get(&data_dir),
            "settings:appearance_get",
        ),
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
            let res = serde_json::from_slice::<AutostartSetRequest>(payload)
                .map_err(|e| format!("参数错误：{e}"))
                .and_then(|r| {
                    autostart::set(r.enabled).map_err(|e| format!("修改开机自启失败：{e}"))?;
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
        _ => FfiEnvelope::<()>::err("UNKNOWN_COMMAND", format!("未知命令：{cmd}"), false)
            .to_json_bytes(),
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
        let dir = std::env::temp_dir().join(format!(
            "fluenttime-ffi-appear-test-{}",
            std::process::id()
        ));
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
}
