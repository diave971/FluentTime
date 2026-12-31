using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace FluentTime.App.Interop;

public sealed class FfiErrorDto
{
    [JsonPropertyName("code")] public string Code { get; set; } = string.Empty;
    [JsonPropertyName("message")] public string Message { get; set; } = string.Empty;
    [JsonPropertyName("retryable")] public bool Retryable { get; set; }
}

public sealed class FfiEnvelope<T>
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("data")] public T? Data { get; set; }
    [JsonPropertyName("error")] public FfiErrorDto? Error { get; set; }
    [JsonPropertyName("source")] public string? Source { get; set; }
}

public sealed class InitCoreResultDto
{
    [JsonPropertyName("data_dir")] public string DataDir { get; set; } = string.Empty;
    [JsonPropertyName("db_exists")] public bool DbExists { get; set; }
    [JsonPropertyName("initialized")] public bool Initialized { get; set; }
}

public sealed class DaemonStatusDto
{
    [JsonPropertyName("running")] public bool Running { get; set; }
    [JsonPropertyName("pid")] public uint Pid { get; set; }
    [JsonPropertyName("paused")] public bool Paused { get; set; }
    [JsonPropertyName("paused_until")] public long? PausedUntil { get; set; }
    [JsonPropertyName("pause_status_text")] public string PauseStatusText { get; set; } = string.Empty;
    [JsonPropertyName("last_flush")] public long? LastFlush { get; set; }
    [JsonPropertyName("last_flush_label")] public string? LastFlushLabel { get; set; }
    [JsonPropertyName("version")] public string Version { get; set; } = string.Empty;
}

public sealed class TimelineSegmentDto
{
    [JsonPropertyName("app_id")] public long AppId { get; set; }
    [JsonPropertyName("app_name")] public string AppName { get; set; } = string.Empty;
    [JsonPropertyName("color_index")] public int ColorIndex { get; set; }
    [JsonPropertyName("start_ratio")] public double StartRatio { get; set; }
    [JsonPropertyName("end_ratio")] public double EndRatio { get; set; }
    [JsonPropertyName("start_label")] public string StartLabel { get; set; } = string.Empty;
    [JsonPropertyName("end_label")] public string EndLabel { get; set; } = string.Empty;
    [JsonPropertyName("secs")] public long Secs { get; set; }
}

public sealed class AppUsageRowDto
{
    [JsonPropertyName("app_id")] public long AppId { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("exe_name")] public string ExeName { get; set; } = string.Empty;
    [JsonPropertyName("category")] public string Category { get; set; } = "其他";
    [JsonPropertyName("icon_path")] public string? IconPath { get; set; }
    [JsonPropertyName("color_index")] public int ColorIndex { get; set; }
    [JsonPropertyName("secs")] public long Secs { get; set; }
    [JsonPropertyName("duration_text")] public string DurationText { get; set; } = string.Empty;
    [JsonPropertyName("share")] public double Share { get; set; }
    [JsonPropertyName("trend_secs")] public List<long> TrendSecs { get; set; } = [];
}

public sealed class DayBarDto
{
    [JsonPropertyName("day")] public string Day { get; set; } = string.Empty;
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
    [JsonPropertyName("secs")] public long Secs { get; set; }
    [JsonPropertyName("duration_text")] public string DurationText { get; set; } = string.Empty;
    [JsonPropertyName("is_today")] public bool IsToday { get; set; }
}

public sealed class InputSummaryDto
{
    [JsonPropertyName("keys")] public long Keys { get; set; }
    [JsonPropertyName("keys_text")] public string KeysText { get; set; } = "0";
    [JsonPropertyName("clicks")] public long Clicks { get; set; }
    [JsonPropertyName("clicks_text")] public string ClicksText { get; set; } = "0";
    [JsonPropertyName("lclick")] public long Lclick { get; set; }
    [JsonPropertyName("rclick")] public long Rclick { get; set; }
    [JsonPropertyName("mclick")] public long Mclick { get; set; }
    [JsonPropertyName("scroll")] public long Scroll { get; set; }
    [JsonPropertyName("mouse_mm")] public long MouseMm { get; set; }
    [JsonPropertyName("mouse_distance_text")] public string MouseDistanceText { get; set; } = "0 m";
}

public sealed class HomeEchoBackDto
{
    [JsonPropertyName("day")] public string Day { get; set; } = string.Empty;
    [JsonPropertyName("date_label")] public string DateLabel { get; set; } = string.Empty;
    [JsonPropertyName("duration_text")] public string DurationText { get; set; } = string.Empty;
    [JsonPropertyName("top_app_name")] public string? TopAppName { get; set; }
}

public sealed class HomeSummaryDto
{
    [JsonPropertyName("day")] public string Day { get; set; } = string.Empty;
    [JsonPropertyName("date_label")] public string DateLabel { get; set; } = string.Empty;
    [JsonPropertyName("screen_secs")] public long ScreenSecs { get; set; }
    [JsonPropertyName("screen_duration_text")] public string ScreenDurationText { get; set; } = string.Empty;
    [JsonPropertyName("yesterday_same_time_secs")] public long? YesterdaySameTimeSecs { get; set; }
    [JsonPropertyName("delta_secs")] public long? DeltaSecs { get; set; }
    [JsonPropertyName("delta_text")] public string? DeltaText { get; set; }
    [JsonPropertyName("days_recorded")] public long DaysRecorded { get; set; }
    [JsonPropertyName("day_start_hour")] public byte DayStartHour { get; set; }
    [JsonPropertyName("day_start_minute")] public byte DayStartMinute { get; set; }
    [JsonPropertyName("timeline")] public List<TimelineSegmentDto> Timeline { get; set; } = [];
    [JsonPropertyName("input")] public InputSummaryDto Input { get; set; } = new();
    [JsonPropertyName("keys_convert_text")] public string KeysConvertText { get; set; } = string.Empty;
    [JsonPropertyName("clicks_convert_text")] public string ClicksConvertText { get; set; } = string.Empty;
    [JsonPropertyName("mouse_convert_text")] public string MouseConvertText { get; set; } = string.Empty;
    [JsonPropertyName("top_apps")] public List<AppUsageRowDto> TopApps { get; set; } = [];
    [JsonPropertyName("week_days")] public List<DayBarDto> WeekDays { get; set; } = [];
    [JsonPropertyName("week_total_text")] public string WeekTotalText { get; set; } = string.Empty;
    [JsonPropertyName("week_avg_text")] public string WeekAvgText { get; set; } = string.Empty;
    [JsonPropertyName("week_peak_text")] public string? WeekPeakText { get; set; }
    [JsonPropertyName("delta_compact_text")] public string? DeltaCompactText { get; set; }
    [JsonPropertyName("last_week_same_day")] public HomeEchoBackDto? LastWeekSameDay { get; set; }
    [JsonPropertyName("sedentary_enabled")] public bool SedentaryEnabled { get; set; }
    [JsonPropertyName("sedentary_minutes")] public uint SedentaryMinutes { get; set; } = 50;
    [JsonPropertyName("eye_enabled")] public bool EyeEnabled { get; set; }
    [JsonPropertyName("eye_minutes")] public uint EyeMinutes { get; set; } = 20;
    [JsonPropertyName("app_limits")] public List<AppLimitItemDto> AppLimits { get; set; } = [];
    [JsonPropertyName("weekly_report_available")] public bool WeeklyReportAvailable { get; set; }
    [JsonPropertyName("weekly_report_label")] public string WeeklyReportLabel { get; set; } = string.Empty;
    [JsonPropertyName("intro_dismissed")] public bool IntroDismissed { get; set; }
    [JsonPropertyName("daemon")] public DaemonStatusDto Daemon { get; set; } = new();
}

public sealed class StackedBarSegmentDto
{
    [JsonPropertyName("app_id")] public long AppId { get; set; }
    [JsonPropertyName("app_name")] public string AppName { get; set; } = string.Empty;
    [JsonPropertyName("color_index")] public int ColorIndex { get; set; }
    [JsonPropertyName("secs")] public long Secs { get; set; }
}

public sealed class StackedDayDto
{
    [JsonPropertyName("day")] public string Day { get; set; } = string.Empty;
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
    [JsonPropertyName("total_secs")] public long TotalSecs { get; set; }
    [JsonPropertyName("duration_text")] public string DurationText { get; set; } = string.Empty;
    [JsonPropertyName("is_today")] public bool IsToday { get; set; }
    [JsonPropertyName("segments")] public List<StackedBarSegmentDto> Segments { get; set; } = [];
    [JsonPropertyName("other_secs")] public long OtherSecs { get; set; }
}

public sealed class HeatDayDto
{
    [JsonPropertyName("day")] public string Day { get; set; } = string.Empty;
    [JsonPropertyName("day_of_month")] public byte DayOfMonth { get; set; }
    [JsonPropertyName("weekday")] public byte Weekday { get; set; }
    [JsonPropertyName("secs")] public long Secs { get; set; }
    [JsonPropertyName("duration_text")] public string DurationText { get; set; } = string.Empty;
    [JsonPropertyName("level")] public byte Level { get; set; }
    [JsonPropertyName("is_today")] public bool IsToday { get; set; }
}

public sealed class ScreenPeriodDto
{
    [JsonPropertyName("mode")] public string Mode { get; set; } = "day";
    [JsonPropertyName("anchor")] public string Anchor { get; set; } = string.Empty;
    [JsonPropertyName("first_day")] public string FirstDay { get; set; } = string.Empty;
    [JsonPropertyName("last_day")] public string LastDay { get; set; } = string.Empty;
    [JsonPropertyName("range_label")] public string RangeLabel { get; set; } = string.Empty;
    [JsonPropertyName("can_go_next")] public bool CanGoNext { get; set; }
    [JsonPropertyName("total_secs")] public long TotalSecs { get; set; }
    [JsonPropertyName("total_duration_text")] public string TotalDurationText { get; set; } = string.Empty;
    [JsonPropertyName("daily_avg_secs")] public long DailyAvgSecs { get; set; }
    [JsonPropertyName("daily_avg_text")] public string DailyAvgText { get; set; } = string.Empty;
    [JsonPropertyName("prev_secs")] public long PrevSecs { get; set; }
    [JsonPropertyName("prev_duration_text")] public string PrevDurationText { get; set; } = string.Empty;
    [JsonPropertyName("delta_secs")] public long DeltaSecs { get; set; }
    [JsonPropertyName("delta_text")] public string? DeltaText { get; set; }
    [JsonPropertyName("day_start_hour")] public byte DayStartHour { get; set; }
    [JsonPropertyName("day_start_minute")] public byte DayStartMinute { get; set; }
    [JsonPropertyName("day_timeline")] public List<TimelineSegmentDto> DayTimeline { get; set; } = [];
    [JsonPropertyName("stacked_days")] public List<StackedDayDto> StackedDays { get; set; } = [];
    [JsonPropertyName("month_heatmap")] public List<HeatDayDto> MonthHeatmap { get; set; } = [];
    [JsonPropertyName("apps")] public List<AppUsageRowDto> Apps { get; set; } = [];
}

public sealed class AppDetailDto
{
    [JsonPropertyName("app_id")] public long AppId { get; set; }
    [JsonPropertyName("anchor")] public string Anchor { get; set; } = string.Empty;
    [JsonPropertyName("range_label")] public string RangeLabel { get; set; } = string.Empty;
    [JsonPropertyName("can_go_next")] public bool CanGoNext { get; set; }
    [JsonPropertyName("day_start_hour")] public byte DayStartHour { get; set; } = 4;
    [JsonPropertyName("day_start_minute")] public byte DayStartMinute { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("exe_name")] public string ExeName { get; set; } = string.Empty;
    [JsonPropertyName("exe_path")] public string ExePath { get; set; } = string.Empty;
    [JsonPropertyName("category")] public string Category { get; set; } = "其他";
    [JsonPropertyName("icon_path")] public string? IconPath { get; set; }
    [JsonPropertyName("color_index")] public int ColorIndex { get; set; }
    [JsonPropertyName("excluded")] public bool Excluded { get; set; }
    [JsonPropertyName("allowlist_enabled")] public bool AllowlistEnabled { get; set; }
    [JsonPropertyName("limit_enabled")] public bool LimitEnabled { get; set; }
    [JsonPropertyName("limit_minutes")] public uint LimitMinutes { get; set; } = 60;
    [JsonPropertyName("first_seen_label")] public string? FirstSeenLabel { get; set; }
    [JsonPropertyName("total_secs")] public long TotalSecs { get; set; }
    [JsonPropertyName("total_duration_text")] public string TotalDurationText { get; set; } = string.Empty;
    [JsonPropertyName("period_share")] public double PeriodShare { get; set; }
    [JsonPropertyName("longest_focus_secs")] public long LongestFocusSecs { get; set; }
    [JsonPropertyName("longest_focus_text")] public string LongestFocusText { get; set; } = string.Empty;
    [JsonPropertyName("longest_focus_at_label")] public string? LongestFocusAtLabel { get; set; }
    [JsonPropertyName("input")] public InputSummaryDto Input { get; set; } = new();
    [JsonPropertyName("daily")] public List<DayBarDto> Daily { get; set; } = [];
    [JsonPropertyName("hourly_secs")] public List<long> HourlySecs { get; set; } = [];
}

public sealed class KeyHeatDto
{
    [JsonPropertyName("vk")] public int Vk { get; set; }
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
    [JsonPropertyName("count")] public long Count { get; set; }
    [JsonPropertyName("count_text")] public string CountText { get; set; } = "0";
    [JsonPropertyName("share")] public double Share { get; set; }
    [JsonPropertyName("level")] public byte Level { get; set; }
}

public sealed class ShortcutRowDto
{
    [JsonPropertyName("combo")] public string Combo { get; set; } = string.Empty;
    [JsonPropertyName("count")] public long Count { get; set; }
    [JsonPropertyName("count_text")] public string CountText { get; set; } = "0";
    [JsonPropertyName("share")] public double Share { get; set; }
}

public sealed class AppInputRowDto
{
    [JsonPropertyName("app_id")] public long AppId { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("exe_name")] public string ExeName { get; set; } = string.Empty;
    [JsonPropertyName("category")] public string Category { get; set; } = "其他";
    [JsonPropertyName("icon_path")] public string? IconPath { get; set; }
    [JsonPropertyName("color_index")] public int ColorIndex { get; set; }
    [JsonPropertyName("keys")] public long Keys { get; set; }
    [JsonPropertyName("keys_text")] public string KeysText { get; set; } = "0";
    [JsonPropertyName("clicks")] public long Clicks { get; set; }
    [JsonPropertyName("clicks_text")] public string ClicksText { get; set; } = "0";
    [JsonPropertyName("scroll")] public long Scroll { get; set; }
    [JsonPropertyName("mouse_mm")] public long MouseMm { get; set; }
    [JsonPropertyName("mouse_distance_text")] public string MouseDistanceText { get; set; } = "0 m";
    [JsonPropertyName("key_share")] public double KeyShare { get; set; }
}

public sealed class KeyboardPeriodDto
{
    [JsonPropertyName("mode")] public string Mode { get; set; } = "day";
    [JsonPropertyName("keyboard_layout")] public string KeyboardLayout { get; set; } = "full104";
    [JsonPropertyName("anchor")] public string Anchor { get; set; } = string.Empty;
    [JsonPropertyName("first_day")] public string FirstDay { get; set; } = string.Empty;
    [JsonPropertyName("last_day")] public string LastDay { get; set; } = string.Empty;
    [JsonPropertyName("range_label")] public string RangeLabel { get; set; } = string.Empty;
    [JsonPropertyName("can_go_next")] public bool CanGoNext { get; set; }
    [JsonPropertyName("input")] public InputSummaryDto Input { get; set; } = new();
    [JsonPropertyName("daily_avg_keys")] public long DailyAvgKeys { get; set; }
    [JsonPropertyName("daily_avg_keys_text")] public string DailyAvgKeysText { get; set; } = "0";
    [JsonPropertyName("prev_keys")] public long PrevKeys { get; set; }
    [JsonPropertyName("keys_delta_text")] public string? KeysDeltaText { get; set; }
    [JsonPropertyName("prev_clicks")] public long PrevClicks { get; set; }
    [JsonPropertyName("clicks_delta_text")] public string? ClicksDeltaText { get; set; }
    [JsonPropertyName("prev_mouse_mm")] public long PrevMouseMm { get; set; }
    [JsonPropertyName("mouse_delta_text")] public string? MouseDeltaText { get; set; }
    [JsonPropertyName("scroll_distance_text")] public string ScrollDistanceText { get; set; } = "0 m";
    [JsonPropertyName("keys_convert_text")] public string KeysConvertText { get; set; } = string.Empty;
    [JsonPropertyName("mouse_convert_text")] public string MouseConvertText { get; set; } = string.Empty;
    [JsonPropertyName("scroll_convert_text")] public string ScrollConvertText { get; set; } = string.Empty;
    [JsonPropertyName("top_key_label")] public string? TopKeyLabel { get; set; }
    [JsonPropertyName("top_key_count")] public long TopKeyCount { get; set; }
    [JsonPropertyName("top_key_count_text")] public string? TopKeyCountText { get; set; }
    [JsonPropertyName("peak_hour")] public byte? PeakHour { get; set; }
    [JsonPropertyName("peak_hour_keys")] public long PeakHourKeys { get; set; }
    [JsonPropertyName("total_shortcuts")] public long TotalShortcuts { get; set; }
    [JsonPropertyName("total_shortcuts_text")] public string TotalShortcutsText { get; set; } = "0";
    [JsonPropertyName("keys")] public List<KeyHeatDto> Keys { get; set; } = [];
    [JsonPropertyName("shortcuts")] public List<ShortcutRowDto> Shortcuts { get; set; } = [];
    [JsonPropertyName("hourly_keys")] public List<long> HourlyKeys { get; set; } = [];
    [JsonPropertyName("app_inputs")] public List<AppInputRowDto> AppInputs { get; set; } = [];
}

public sealed class KnownAppDto
{
    [JsonPropertyName("app_id")] public long AppId { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("exe_name")] public string ExeName { get; set; } = string.Empty;
    [JsonPropertyName("category")] public string Category { get; set; } = "其他";
    [JsonPropertyName("icon_path")] public string? IconPath { get; set; }
    [JsonPropertyName("excluded")] public bool Excluded { get; set; }
}

public sealed class AppearanceDto
{
    [JsonPropertyName("theme")] public string Theme { get; set; } = "system";
    [JsonPropertyName("language")] public string Language { get; set; } = "system";
    [JsonPropertyName("backdrop")] public string Backdrop { get; set; } = "mica";
    [JsonPropertyName("accent_mode")] public string AccentMode { get; set; } = "system";
    [JsonPropertyName("accent_color")] public string? AccentColor { get; set; }
    [JsonPropertyName("recent_accent_colors")] public List<string> RecentAccentColors { get; set; } = [];
}

public sealed class SettingsDto
{
    [JsonPropertyName("theme")] public string Theme { get; set; } = "system";
    [JsonPropertyName("language")] public string Language { get; set; } = "system";
    [JsonPropertyName("keyboard_layout")] public string KeyboardLayout { get; set; } = "full104";
    [JsonPropertyName("backdrop")] public string Backdrop { get; set; } = "mica";
    [JsonPropertyName("accent_mode")] public string AccentMode { get; set; } = "system";
    [JsonPropertyName("accent_color")] public string? AccentColor { get; set; }
    [JsonPropertyName("recent_accent_colors")] public List<string> RecentAccentColors { get; set; } = [];
    [JsonPropertyName("day_start_hour")] public byte DayStartHour { get; set; } = 4;
    [JsonPropertyName("day_start_minute")] public byte DayStartMinute { get; set; }
    [JsonPropertyName("utc_offset_minutes")] public int? UtcOffsetMinutes { get; set; }
    [JsonPropertyName("idle_minutes")] public uint IdleMinutes { get; set; } = 5;
    [JsonPropertyName("allowlist_enabled")] public bool AllowlistEnabled { get; set; }
    [JsonPropertyName("excluded_apps")] public List<string> ExcludedApps { get; set; } = [];
    [JsonPropertyName("allowed_apps")] public List<string> AllowedApps { get; set; } = [];
    [JsonPropertyName("known_apps")] public List<KnownAppDto> KnownApps { get; set; } = [];
    [JsonPropertyName("autostart_enabled")] public bool AutostartEnabled { get; set; }
    [JsonPropertyName("autostart_available")] public bool AutostartAvailable { get; set; }
    [JsonPropertyName("daemon")] public DaemonStatusDto Daemon { get; set; } = new();
    [JsonPropertyName("data_dir")] public string DataDir { get; set; } = string.Empty;
    [JsonPropertyName("db_size_bytes")] public ulong DbSizeBytes { get; set; }
    [JsonPropertyName("schema_version")] public long SchemaVersion { get; set; }
    [JsonPropertyName("version")] public string Version { get; set; } = "1.2701.1.0";
}

public sealed class SettingsSaveResultDto
{
    [JsonPropertyName("saved")] public bool Saved { get; set; }
    [JsonPropertyName("daemon_synced")] public bool DaemonSynced { get; set; }
    [JsonPropertyName("warning")] public string? Warning { get; set; }
}

public sealed class AutostartResultDto
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("available")] public bool Available { get; set; }
}

public sealed class ExportResultDto
{
    [JsonPropertyName("output_path")] public string OutputPath { get; set; } = string.Empty;
    [JsonPropertyName("format")] public string Format { get; set; } = string.Empty;
    [JsonPropertyName("file_count")] public int FileCount { get; set; }
}

public sealed class ClearAllResultDto
{
    [JsonPropertyName("cleared")] public bool Cleared { get; set; }
    [JsonPropertyName("daemon_reset")] public bool DaemonReset { get; set; }
    [JsonPropertyName("warning")] public string? Warning { get; set; }
}

// ── Requests ──

public sealed class HomeRequestDto
{
    [JsonPropertyName("day")] public string? Day { get; set; }
}

public sealed class HomeIntroSetRequestDto
{
    [JsonPropertyName("dismissed")] public bool Dismissed { get; set; } = true;
}

public sealed class ScreenPeriodRequestDto
{
    [JsonPropertyName("mode")] public string Mode { get; set; } = "day";
    [JsonPropertyName("anchor")] public string? Anchor { get; set; }
}

public sealed class AppDetailRequestDto
{
    [JsonPropertyName("app_id")] public long AppId { get; set; }
    [JsonPropertyName("mode")] public string Mode { get; set; } = "day";
    [JsonPropertyName("anchor")] public string? Anchor { get; set; }
}

public sealed class KeyboardPeriodRequestDto
{
    [JsonPropertyName("mode")] public string Mode { get; set; } = "day";
    [JsonPropertyName("anchor")] public string? Anchor { get; set; }
}

public sealed class PauseRequestDto
{
    [JsonPropertyName("minutes")] public uint? Minutes { get; set; }
    [JsonPropertyName("until_tomorrow")] public bool UntilTomorrow { get; set; }
}

public sealed class SettingsSaveRequestDto
{
    [JsonPropertyName("theme")] public string Theme { get; set; } = "system";
    [JsonPropertyName("language")] public string Language { get; set; } = "system";
    [JsonPropertyName("keyboard_layout")] public string KeyboardLayout { get; set; } = "full104";
    [JsonPropertyName("backdrop")] public string Backdrop { get; set; } = "mica";
    [JsonPropertyName("accent_mode")] public string AccentMode { get; set; } = "system";
    [JsonPropertyName("accent_color")] public string? AccentColor { get; set; }
    [JsonPropertyName("recent_accent_colors")] public List<string> RecentAccentColors { get; set; } = [];
    [JsonPropertyName("day_start_hour")] public byte DayStartHour { get; set; } = 4;
    [JsonPropertyName("day_start_minute")] public byte DayStartMinute { get; set; }
    [JsonPropertyName("utc_offset_minutes")] public int? UtcOffsetMinutes { get; set; }
    [JsonPropertyName("idle_minutes")] public uint IdleMinutes { get; set; } = 5;
    [JsonPropertyName("allowlist_enabled")] public bool AllowlistEnabled { get; set; }
    [JsonPropertyName("excluded_apps")] public List<string> ExcludedApps { get; set; } = [];
    [JsonPropertyName("allowed_apps")] public List<string> AllowedApps { get; set; } = [];
}

public sealed class AutostartSetRequestDto
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
}

public sealed class ExportRequestDto
{
    [JsonPropertyName("format")] public string Format { get; set; } = "csv";
    [JsonPropertyName("target_dir")] public string TargetDir { get; set; } = string.Empty;
}

public sealed class OpenFolderRequestDto
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = "data";
    [JsonPropertyName("path")] public string? Path { get; set; }
}

public sealed class SnoozeUriRequestDto
{
    [JsonPropertyName("uri")] public string Uri { get; set; } = string.Empty;
}

// ── Notifications & Reminders ──

public sealed class SedentaryConfigDto
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("minutes")] public uint Minutes { get; set; } = 50;
    [JsonPropertyName("break_minutes")] public uint BreakMinutes { get; set; } = 5;
}

public sealed class EyeCareConfigDto
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("interval_minutes")] public uint IntervalMinutes { get; set; } = 20;
    [JsonPropertyName("look_away_secs")] public uint LookAwaySecs { get; set; } = 20;
}

public sealed class LateNightConfigDto
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("after")] public string After { get; set; } = "00:30";
}

public sealed class AppLimitItemDto
{
    [JsonPropertyName("exe_name")] public string ExeName { get; set; } = string.Empty;
    [JsonPropertyName("display_name")] public string DisplayName { get; set; } = string.Empty;
    [JsonPropertyName("app_id")] public long? AppId { get; set; }
    [JsonPropertyName("icon_path")] public string? IconPath { get; set; }
    [JsonPropertyName("color_index")] public int ColorIndex { get; set; }
    [JsonPropertyName("minutes_per_day")] public uint MinutesPerDay { get; set; } = 60;
    [JsonPropertyName("limit_text")] public string LimitText { get; set; } = string.Empty;
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
    [JsonPropertyName("excluded_by_filter")] public bool ExcludedByFilter { get; set; }
    [JsonPropertyName("used_secs")] public long UsedSecs { get; set; }
    [JsonPropertyName("used_text")] public string UsedText { get; set; } = string.Empty;
    [JsonPropertyName("ratio")] public double Ratio { get; set; }
    [JsonPropertyName("percent")] public uint Percent { get; set; }
    [JsonPropertyName("reached_80")] public bool Reached80 { get; set; }
    [JsonPropertyName("reached_100")] public bool Reached100 { get; set; }
}

public sealed class DndConfigDto
{
    [JsonPropertyName("when_fullscreen")] public bool WhenFullscreen { get; set; } = true;
    [JsonPropertyName("follow_focus_assist")] public bool FollowFocusAssist { get; set; } = true;
    [JsonPropertyName("quiet_hours")] public bool QuietHours { get; set; }
    [JsonPropertyName("quiet_start")] public string QuietStart { get; set; } = "22:00";
    [JsonPropertyName("quiet_end")] public string QuietEnd { get; set; } = "08:00";
    [JsonPropertyName("max_defer_minutes")] public uint MaxDeferMinutes { get; set; } = 30;
}

public sealed class RitualsConfigDto
{
    [JsonPropertyName("morning")] public bool Morning { get; set; } = true;
    [JsonPropertyName("wrap_up")] public bool WrapUp { get; set; } = true;
    [JsonPropertyName("wrap_up_after")] public string WrapUpAfter { get; set; } = "18:00";
    [JsonPropertyName("weekly_report")] public bool WeeklyReport { get; set; } = true;
    [JsonPropertyName("milestones")] public bool Milestones { get; set; } = true;
    [JsonPropertyName("recap_missed_wrap_up")] public bool RecapMissedWrapUp { get; set; } = true;
}

public sealed class QueuedReminderDto
{
    [JsonPropertyName("state")] public string State { get; set; } = string.Empty;
    [JsonPropertyName("kind")] public string Kind { get; set; } = string.Empty;
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
    [JsonPropertyName("detail")] public string Detail { get; set; } = string.Empty;
    [JsonPropertyName("due_ts")] public long DueTs { get; set; }
}

public sealed class NotificationLogItemDto
{
    [JsonPropertyName("ts")] public long Ts { get; set; }
    [JsonPropertyName("kind")] public string Kind { get; set; } = string.Empty;
    [JsonPropertyName("category")] public string Category { get; set; } = string.Empty;
    [JsonPropertyName("kind_label")] public string KindLabel { get; set; } = string.Empty;
    [JsonPropertyName("title")] public string Title { get; set; } = string.Empty;
    [JsonPropertyName("body")] public string Body { get; set; } = string.Empty;
    [JsonPropertyName("time_label")] public string TimeLabel { get; set; } = string.Empty;
    [JsonPropertyName("is_today")] public bool IsToday { get; set; }
}

public sealed class NotificationsOverviewDto
{
    [JsonPropertyName("sedentary")] public SedentaryConfigDto Sedentary { get; set; } = new();
    [JsonPropertyName("eye")] public EyeCareConfigDto Eye { get; set; } = new();
    [JsonPropertyName("late_night")] public LateNightConfigDto LateNight { get; set; } = new();
    [JsonPropertyName("app_limits")] public List<AppLimitItemDto> AppLimits { get; set; } = [];
    [JsonPropertyName("dnd")] public DndConfigDto Dnd { get; set; } = new();
    [JsonPropertyName("rituals")] public RitualsConfigDto Rituals { get; set; } = new();
    [JsonPropertyName("in_quiet_hours")] public bool InQuietHours { get; set; }
    [JsonPropertyName("day_start_label")] public string DayStartLabel { get; set; } = "04:00";
    [JsonPropertyName("today_notification_count")] public int TodayNotificationCount { get; set; }
    [JsonPropertyName("total_notification_count")] public int TotalNotificationCount { get; set; }
    [JsonPropertyName("queued")] public List<QueuedReminderDto> Queued { get; set; } = [];
    [JsonPropertyName("history")] public List<NotificationLogItemDto> History { get; set; } = [];
    [JsonPropertyName("known_apps")] public List<KnownAppDto> KnownApps { get; set; } = [];
    [JsonPropertyName("daemon")] public DaemonStatusDto Daemon { get; set; } = new();
}

public sealed class AppLimitConfigInputDto
{
    [JsonPropertyName("exe_name")] public string ExeName { get; set; } = string.Empty;
    [JsonPropertyName("minutes_per_day")] public uint MinutesPerDay { get; set; } = 60;
    [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
}

public sealed class NotificationsSaveRequestDto
{
    [JsonPropertyName("sedentary")] public SedentaryConfigDto Sedentary { get; set; } = new();
    [JsonPropertyName("eye")] public EyeCareConfigDto Eye { get; set; } = new();
    [JsonPropertyName("late_night")] public LateNightConfigDto LateNight { get; set; } = new();
    [JsonPropertyName("app_limits")] public List<AppLimitConfigInputDto> AppLimits { get; set; } = [];
    [JsonPropertyName("dnd")] public DndConfigDto Dnd { get; set; } = new();
    [JsonPropertyName("rituals")] public RitualsConfigDto Rituals { get; set; } = new();
}

public sealed class NotificationTestResultDto
{
    [JsonPropertyName("sent")] public bool Sent { get; set; }
    [JsonPropertyName("message")] public string Message { get; set; } = string.Empty;
}

public sealed class ClearHistoryResultDto
{
    [JsonPropertyName("cleared_count")] public int ClearedCount { get; set; }
}

// ── Achievements & Milestones ──

public sealed class AchievementItemDto
{
    [JsonPropertyName("id")] public string Id { get; set; } = string.Empty;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("description")] public string Description { get; set; } = string.Empty;
    [JsonPropertyName("kind")] public string Kind { get; set; } = string.Empty;
    [JsonPropertyName("kind_label")] public string KindLabel { get; set; } = string.Empty;
    [JsonPropertyName("progress")] public long Progress { get; set; }
    [JsonPropertyName("target")] public long Target { get; set; }
    [JsonPropertyName("unit")] public string Unit { get; set; } = string.Empty;
    [JsonPropertyName("progress_text")] public string ProgressText { get; set; } = string.Empty;
    [JsonPropertyName("target_text")] public string TargetText { get; set; } = string.Empty;
    [JsonPropertyName("fraction")] public double Fraction { get; set; }
    [JsonPropertyName("percent")] public uint Percent { get; set; }
    [JsonPropertyName("unlocked")] public bool Unlocked { get; set; }
    [JsonPropertyName("masked")] public bool Masked { get; set; }
    [JsonPropertyName("unlocked_at")] public long? UnlockedAt { get; set; }
    [JsonPropertyName("unlocked_date_label")] public string? UnlockedDateLabel { get; set; }
}

public sealed class AchievementsOverviewDto
{
    [JsonPropertyName("total_count")] public int TotalCount { get; set; }
    [JsonPropertyName("unlocked_count")] public int UnlockedCount { get; set; }
    [JsonPropertyName("hidden_total")] public int HiddenTotal { get; set; }
    [JsonPropertyName("hidden_unlocked")] public int HiddenUnlocked { get; set; }
    [JsonPropertyName("days_recorded")] public long DaysRecorded { get; set; }
    [JsonPropertyName("items")] public List<AchievementItemDto> Items { get; set; } = [];
    [JsonPropertyName("pending_celebrations")] public List<AchievementItemDto> PendingCelebrations { get; set; } = [];
}

// ── Reports & App Quick Management ──

public sealed class ReportOverviewDto
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = "week";
    [JsonPropertyName("title")] public string Title { get; set; } = string.Empty;
    [JsonPropertyName("first_day")] public string FirstDay { get; set; } = string.Empty;
    [JsonPropertyName("last_day")] public string LastDay { get; set; } = string.Empty;
    [JsonPropertyName("year_open")] public bool YearOpen { get; set; }
    [JsonPropertyName("has_data")] public bool HasData { get; set; }
    [JsonPropertyName("total_secs")] public long TotalSecs { get; set; }
    [JsonPropertyName("total_duration_text")] public string TotalDurationText { get; set; } = string.Empty;
    [JsonPropertyName("daily_avg_text")] public string DailyAvgText { get; set; } = string.Empty;
    [JsonPropertyName("active_days")] public int ActiveDays { get; set; }
    [JsonPropertyName("delta_text")] public string? DeltaText { get; set; }
    [JsonPropertyName("busiest_day_label")] public string? BusiestDayLabel { get; set; }
    [JsonPropertyName("busiest_day_duration")] public string? BusiestDayDuration { get; set; }
    [JsonPropertyName("latest_use_label")] public string? LatestUseLabel { get; set; }
    [JsonPropertyName("longest_focus_app")] public string? LongestFocusApp { get; set; }
    [JsonPropertyName("longest_focus_duration")] public string? LongestFocusDuration { get; set; }
    [JsonPropertyName("input")] public InputSummaryDto Input { get; set; } = new();
    [JsonPropertyName("top_key_label")] public string? TopKeyLabel { get; set; }
    [JsonPropertyName("top_key_count_text")] public string? TopKeyCountText { get; set; }
    [JsonPropertyName("top_shortcut_combo")] public string? TopShortcutCombo { get; set; }
    [JsonPropertyName("top_shortcut_count_text")] public string? TopShortcutCountText { get; set; }
    [JsonPropertyName("mouse_line")] public string MouseLine { get; set; } = string.Empty;
    [JsonPropertyName("summary_line")] public string SummaryLine { get; set; } = string.Empty;
    [JsonPropertyName("top_apps")] public List<AppUsageRowDto> TopApps { get; set; } = [];
    [JsonPropertyName("daily")] public List<DayBarDto> Daily { get; set; } = [];
}

public sealed class ToggleAppRuleRequestDto
{
    [JsonPropertyName("exe_name")] public string ExeName { get; set; } = string.Empty;
    [JsonPropertyName("excluded")] public bool Excluded { get; set; }
}

public sealed class SetAppCategoryRequestDto
{
    [JsonPropertyName("exe_name")] public string ExeName { get; set; } = string.Empty;
    [JsonPropertyName("category")] public string Category { get; set; } = "其他";
}

public sealed class SetAppLimitRequestDto
{
    [JsonPropertyName("exe_name")] public string ExeName { get; set; } = string.Empty;
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("minutes_per_day")] public uint MinutesPerDay { get; set; } = 60;
}

public sealed class QuickToggleReminderRequestDto
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = "sedentary";
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
}

public sealed class ReportRequestDto
{
    [JsonPropertyName("kind")] public string Kind { get; set; } = "week";
    [JsonPropertyName("anchor")] public string? Anchor { get; set; }
}

// ── Windows 11 Widgets ──

public sealed class WidgetSummaryRequestDto
{
    [JsonPropertyName("locale")] public string? Locale { get; set; }
    [JsonPropertyName("day_offset")] public int? DayOffset { get; set; }
}

public sealed class WidgetInstanceStateDto
{
    [JsonPropertyName("dayOffset")] public int DayOffset { get; set; }
    [JsonPropertyName("viewMode")] public int ViewMode { get; set; }
}

public sealed class WidgetAppRowDto
{
    [JsonPropertyName("app_id")] public long AppId { get; set; }
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("exe_name")] public string ExeName { get; set; } = string.Empty;
    [JsonPropertyName("icon_path")] public string? IconPath { get; set; }
    [JsonPropertyName("category_label")] public string CategoryLabel { get; set; } = string.Empty;
    [JsonPropertyName("category_color_index")] public int CategoryColorIndex { get; set; }
    [JsonPropertyName("color_index")] public int ColorIndex { get; set; }
    [JsonPropertyName("secs")] public long Secs { get; set; }
    [JsonPropertyName("duration_text")] public string DurationText { get; set; } = string.Empty;
    [JsonPropertyName("short_duration_text")] public string ShortDurationText { get; set; } = string.Empty;
    [JsonPropertyName("share")] public double Share { get; set; }
    [JsonPropertyName("share_percent")] public uint SharePercent { get; set; }
}

public sealed class WidgetCategoryRowDto
{
    [JsonPropertyName("key")] public string Key { get; set; } = string.Empty;
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
    [JsonPropertyName("color_index")] public int ColorIndex { get; set; }
    [JsonPropertyName("secs")] public long Secs { get; set; }
    [JsonPropertyName("duration_text")] public string DurationText { get; set; } = string.Empty;
    [JsonPropertyName("short_duration_text")] public string ShortDurationText { get; set; } = string.Empty;
    [JsonPropertyName("share")] public double Share { get; set; }
    [JsonPropertyName("share_percent")] public uint SharePercent { get; set; }
}

public sealed class WidgetHourlySegDto
{
    [JsonPropertyName("color_index")] public int ColorIndex { get; set; }
    [JsonPropertyName("secs")] public long Secs { get; set; }
}

public sealed class WidgetHourlySlotDto
{
    [JsonPropertyName("hour")] public int Hour { get; set; }
    [JsonPropertyName("total_secs")] public long TotalSecs { get; set; }
    [JsonPropertyName("segments")] public List<WidgetHourlySegDto> Segments { get; set; } = [];
}

public sealed class WidgetTrendDayDto
{
    [JsonPropertyName("day")] public string Day { get; set; } = string.Empty;
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
    [JsonPropertyName("secs")] public long Secs { get; set; }
    [JsonPropertyName("duration_text")] public string DurationText { get; set; } = string.Empty;
    [JsonPropertyName("short_duration_text")] public string ShortDurationText { get; set; } = string.Empty;
    [JsonPropertyName("ratio")] public double Ratio { get; set; }
    [JsonPropertyName("is_today")] public bool IsToday { get; set; }
}

public sealed class WidgetHeatRowDto
{
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
    [JsonPropertyName("today_col")] public int TodayCol { get; set; } = -1;
    [JsonPropertyName("levels")] public List<int> Levels { get; set; } = [];
}

public sealed class WidgetTrendsDto
{
    [JsonPropertyName("daily_avg_secs")] public long DailyAvgSecs { get; set; }
    [JsonPropertyName("daily_avg_text")] public string DailyAvgText { get; set; } = string.Empty;
    [JsonPropertyName("daily_avg_short_text")] public string DailyAvgShortText { get; set; } = string.Empty;
    [JsonPropertyName("avg_ratio")] public double AvgRatio { get; set; }
    [JsonPropertyName("week_total_text")] public string WeekTotalText { get; set; } = string.Empty;
    [JsonPropertyName("week_delta_text")] public string? WeekDeltaText { get; set; }
    [JsonPropertyName("peak_hour_label")] public string PeakHourLabel { get; set; } = string.Empty;
    [JsonPropertyName("streak_days")] public long StreakDays { get; set; }
    [JsonPropertyName("streak_text")] public string StreakText { get; set; } = string.Empty;
    [JsonPropertyName("total_days_text")] public string TotalDaysText { get; set; } = string.Empty;
    [JsonPropertyName("heatmap_28d")] public List<WidgetHeatRowDto> Heatmap28d { get; set; } = [];
}

public sealed class WidgetShortcutDto
{
    [JsonPropertyName("combo")] public string Combo { get; set; } = string.Empty;
    [JsonPropertyName("count")] public long Count { get; set; }
    [JsonPropertyName("count_text")] public string CountText { get; set; } = string.Empty;
}

public sealed class WidgetKeyboardDto
{
    [JsonPropertyName("keys_delta_text")] public string? KeysDeltaText { get; set; }
    [JsonPropertyName("lclick_text")] public string LclickText { get; set; } = "0";
    [JsonPropertyName("rclick_text")] public string RclickText { get; set; } = "0";
    [JsonPropertyName("scroll_text")] public string ScrollText { get; set; } = "0";
    [JsonPropertyName("peak_hour_text")] public string PeakHourText { get; set; } = "—";
    [JsonPropertyName("hourly_keys")] public List<long> HourlyKeys { get; set; } = [];
    [JsonPropertyName("ansi_heat_levels")] public List<int> AnsiHeatLevels { get; set; } = [];
    [JsonPropertyName("top_shortcuts")] public List<WidgetShortcutDto> TopShortcuts { get; set; } = [];
}

public sealed class WidgetLabelsDto
{
    [JsonPropertyName("app_title")] public string AppTitle { get; set; } = "FluentTime";
    [JsonPropertyName("today_heading")] public string TodayHeading { get; set; } = string.Empty;
    [JsonPropertyName("today_short_heading")] public string TodayShortHeading { get; set; } = string.Empty;
    [JsonPropertyName("keys_label")] public string KeysLabel { get; set; } = string.Empty;
    [JsonPropertyName("clicks_label")] public string ClicksLabel { get; set; } = string.Empty;
    [JsonPropertyName("mouse_label")] public string MouseLabel { get; set; } = string.Empty;
    [JsonPropertyName("top_apps_heading")] public string TopAppsHeading { get; set; } = string.Empty;
    [JsonPropertyName("trend_heading")] public string TrendHeading { get; set; } = string.Empty;
    [JsonPropertyName("empty_today_text")] public string EmptyTodayText { get; set; } = string.Empty;
    [JsonPropertyName("updated_prefix")] public string UpdatedPrefix { get; set; } = string.Empty;
    [JsonPropertyName("refresh_action")] public string RefreshAction { get; set; } = string.Empty;
    [JsonPropertyName("pause_action")] public string PauseAction { get; set; } = string.Empty;
    [JsonPropertyName("resume_action")] public string ResumeAction { get; set; } = string.Empty;
    [JsonPropertyName("start_daemon_action")] public string StartDaemonAction { get; set; } = string.Empty;
    [JsonPropertyName("open_app_action")] public string OpenAppAction { get; set; } = string.Empty;
    [JsonPropertyName("status_recording_short")] public string StatusRecordingShort { get; set; } = string.Empty;
    [JsonPropertyName("status_paused_short")] public string StatusPausedShort { get; set; } = string.Empty;
    [JsonPropertyName("status_offline_short")] public string StatusOfflineShort { get; set; } = string.Empty;
    [JsonPropertyName("active_apps_label")] public string ActiveAppsLabel { get; set; } = string.Empty;
    [JsonPropertyName("top_category_label")] public string TopCategoryLabel { get; set; } = string.Empty;
    [JsonPropertyName("longest_app_label")] public string LongestAppLabel { get; set; } = string.Empty;
    [JsonPropertyName("categories_heading")] public string CategoriesHeading { get; set; } = string.Empty;
    [JsonPropertyName("daily_avg_label")] public string DailyAvgLabel { get; set; } = string.Empty;
    [JsonPropertyName("vs_last_week_label")] public string VsLastWeekLabel { get; set; } = string.Empty;
    [JsonPropertyName("streak_label")] public string StreakLabel { get; set; } = string.Empty;
    [JsonPropertyName("peak_hour_label")] public string PeakHourLabel { get; set; } = string.Empty;
    [JsonPropertyName("heatmap_28d_heading")] public string Heatmap28dHeading { get; set; } = string.Empty;
    [JsonPropertyName("week_categories_heading")] public string WeekCategoriesHeading { get; set; } = string.Empty;
    [JsonPropertyName("less_label")] public string LessLabel { get; set; } = string.Empty;
    [JsonPropertyName("more_label")] public string MoreLabel { get; set; } = string.Empty;
    [JsonPropertyName("lclick_label")] public string LclickLabel { get; set; } = string.Empty;
    [JsonPropertyName("rclick_label")] public string RclickLabel { get; set; } = string.Empty;
    [JsonPropertyName("scroll_label")] public string ScrollLabel { get; set; } = string.Empty;
    [JsonPropertyName("hourly_keys_heading")] public string HourlyKeysHeading { get; set; } = string.Empty;
    [JsonPropertyName("key_heatmap_heading")] public string KeyHeatmapHeading { get; set; } = string.Empty;
    [JsonPropertyName("shortcuts_heading")] public string ShortcutsHeading { get; set; } = string.Empty;
    [JsonPropertyName("privacy_keys_note")] public string PrivacyKeysNote { get; set; } = string.Empty;
    [JsonPropertyName("hour_ticks")] public List<string> HourTicks { get; set; } = [];
    [JsonPropertyName("yesterday_heading")] public string YesterdayHeading { get; set; } = string.Empty;
    [JsonPropertyName("yesterday_short_heading")] public string YesterdayShortHeading { get; set; } = string.Empty;
    [JsonPropertyName("toggle_day_tooltip")] public string ToggleDayTooltip { get; set; } = string.Empty;
    [JsonPropertyName("toggle_view_tooltip")] public string ToggleViewTooltip { get; set; } = string.Empty;
    [JsonPropertyName("avg_short_tab")] public string AvgShortTab { get; set; } = string.Empty;
    [JsonPropertyName("total_short_tab")] public string TotalShortTab { get; set; } = string.Empty;
    [JsonPropertyName("heatmap_short_tab")] public string HeatmapShortTab { get; set; } = string.Empty;
    [JsonPropertyName("hourly_short_tab")] public string HourlyShortTab { get; set; } = string.Empty;
    [JsonPropertyName("view_all_label")] public string ViewAllLabel { get; set; } = string.Empty;
}

public sealed class WidgetSummaryDto
{
    [JsonPropertyName("locale")] public string Locale { get; set; } = "zh-CN";
    [JsonPropertyName("day_offset")] public int DayOffset { get; set; }
    [JsonPropertyName("is_today")] public bool IsToday { get; set; } = true;
    [JsonPropertyName("day")] public string Day { get; set; } = string.Empty;
    [JsonPropertyName("date_label")] public string DateLabel { get; set; } = string.Empty;
    [JsonPropertyName("updated_at_label")] public string UpdatedAtLabel { get; set; } = string.Empty;
    [JsonPropertyName("screen_secs")] public long ScreenSecs { get; set; }
    [JsonPropertyName("screen_duration_text")] public string ScreenDurationText { get; set; } = string.Empty;
    [JsonPropertyName("screen_short_duration_text")] public string ScreenShortDurationText { get; set; } = string.Empty;
    [JsonPropertyName("yesterday_same_time_secs")] public long? YesterdaySameTimeSecs { get; set; }
    [JsonPropertyName("delta_secs")] public long? DeltaSecs { get; set; }
    [JsonPropertyName("delta_text")] public string? DeltaText { get; set; }
    [JsonPropertyName("active_app_count")] public int ActiveAppCount { get; set; }
    [JsonPropertyName("input")] public InputSummaryDto Input { get; set; } = new();
    [JsonPropertyName("top_apps")] public List<WidgetAppRowDto> TopApps { get; set; } = [];
    [JsonPropertyName("categories")] public List<WidgetCategoryRowDto> Categories { get; set; } = [];
    [JsonPropertyName("hourly_bars")] public List<WidgetHourlySlotDto> HourlyBars { get; set; } = [];
    [JsonPropertyName("trend_7d")] public List<WidgetTrendDayDto> Trend7d { get; set; } = [];
    [JsonPropertyName("trends")] public WidgetTrendsDto Trends { get; set; } = new();
    [JsonPropertyName("keyboard")] public WidgetKeyboardDto Keyboard { get; set; } = new();
    [JsonPropertyName("daemon")] public DaemonStatusDto Daemon { get; set; } = new();
    [JsonPropertyName("labels")] public WidgetLabelsDto Labels { get; set; } = new();
}
