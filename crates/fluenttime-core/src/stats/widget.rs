//! Windows 11 小组件专用统计汇总（纯逻辑、零 Win32 依赖、可 100% 脱机单测）。
//!
//! 聚合逻辑严格留在 Rust 核心：
//! - 今日屏幕时长 + 昨日同时刻中性环比（与主页统计口径完全一致）
//! - 今日活跃应用数 + 全量应用列表（供分类聚合）+ Top 6 应用排行与占比
//! - 今日 24 小时（本地时钟 `0..23`）按应用切分的活跃时长（供按分类堆叠柱状图聚合）
//! - 近 7 日滚动趋势 + 周日均/上周日均对比 + 连续活跃天数 + 累计活跃天数 + 28 日 `4x7` 热力矩阵
//! - 今日键鼠活跃计数 + 昨日同期按键对比 + 24 小时按键分布 + 60% ANSI 61 键热力等级 + Top 6 快捷键
//! - 合并守护进程内存中的 `LiveDelta` 未落盘增量（自动剔除已排除应用）

use std::borrow::Cow;
use std::collections::{HashMap, HashSet};

use rusqlite::{Connection, params};
use time::{Date, Duration};

use crate::daytime::{self, DayStart, TimeZone};
use crate::db::Result;
use crate::ipc::LiveDelta;
use crate::model::{AppId, AppInfo, AppUsage, DaySummary, FocusSpan, InputCounts, TimeRange};
use crate::stats;

/// 小组件 Top 应用上限（支持 2x3 大号卡片展示）。
pub const WIDGET_TOP_APPS_LIMIT: usize = 6;

/// 小组件趋势天数（含今日共 7 天）。
pub const WIDGET_TREND_DAYS: usize = 7;

/// 小组件 Top 白名单快捷键上限（支持 2x3 大号卡片展示）。
pub const WIDGET_TOP_SHORTCUTS_LIMIT: usize = 6;

/// 小组件 28 日日历热力矩阵周数（4 行 × 7 列）。
pub const WIDGET_HEATMAP_WEEKS: usize = 4;

/// 60% ANSI 61 键行主序虚拟键码表（`0x00` 代表无独立 VK 的物理 `Fn` 键位，热力等级恒为 0）。
#[rustfmt::skip]
pub const WIDGET_ANSI_61_VKS: [u16; 61] = [
    // Row 0 (14): ` 1 2 3 4 5 6 7 8 9 0 - = Backspace
    0xC0, 0x31, 0x32, 0x33, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x30, 0xBD, 0xBB, 0x08,
    // Row 1 (14): Tab Q W E R T Y U I O P [ ] \
    0x09, 0x51, 0x57, 0x45, 0x52, 0x54, 0x59, 0x55, 0x49, 0x4F, 0x50, 0xDB, 0xDD, 0xDC,
    // Row 2 (13): CapsLock A S D F G H J K L ; ' Enter
    0x14, 0x41, 0x53, 0x44, 0x46, 0x47, 0x48, 0x4A, 0x4B, 0x4C, 0xBA, 0xDE, 0x0D,
    // Row 3 (12): LShift Z X C V B N M , . / RShift
    0xA0, 0x5A, 0x58, 0x43, 0x56, 0x42, 0x4E, 0x4D, 0xBC, 0xBE, 0xBF, 0xA1,
    // Row 4 (8): LCtrl LWin LAlt Space RAlt Fn Menu RCtrl
    0xA2, 0x5B, 0xA4, 0x20, 0xA5, 0x00, 0x5D, 0xA3,
];

/// 归一化 60% ANSI 键位修饰键码（折叠通用修饰键码至左修饰键）。
pub fn normalize_ansi_vk(vk: u16) -> u16 {
    match vk {
        0x10 => 0xA0, // VK_SHIFT -> VK_LSHIFT
        0x11 => 0xA2, // VK_CONTROL -> VK_LCONTROL
        0x12 => 0xA4, // VK_MENU -> VK_LMENU
        other => other,
    }
}

#[derive(Debug, Clone, PartialEq)]
pub struct WidgetAppUsage {
    pub app_id: AppId,
    pub secs: i64,
    pub share: f64,
}

#[derive(Debug, Clone, PartialEq)]
pub struct WidgetDayPoint {
    pub day: Date,
    pub secs: i64,
    pub ratio: f64,
    pub is_today: bool,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct WidgetRawHeatRow {
    pub week_index: usize,
    pub monday: Date,
    pub today_col: i32,
    pub levels: [i32; 7],
}

#[derive(Debug, Clone, PartialEq)]
pub struct WidgetRawTrends {
    pub week_total_secs: i64,
    pub daily_avg_secs: i64,
    pub avg_ratio: f64,
    pub prev_week_total_secs: i64,
    pub prev_daily_avg_secs: Option<i64>,
    pub streak_days: i64,
    pub total_active_days: i64,
    pub heatmap_28d: Vec<WidgetRawHeatRow>,
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct WidgetRawKeyboard {
    pub yesterday_keys: i64,
    pub hourly_keys: [i64; 24],
    pub ansi_heat_levels: [u8; 61],
    pub top_shortcuts: Vec<(String, i64)>,
}

#[derive(Debug, Clone, PartialEq)]
pub struct WidgetRawSummary {
    pub day: Date,
    pub day_offset: i32,
    pub is_today: bool,
    pub range: TimeRange,
    pub screen_secs: i64,
    pub yesterday_same_time_secs: Option<i64>,
    pub delta_secs: Option<i64>,
    pub active_app_count: usize,
    pub apps: Vec<AppUsage>,
    pub input: InputCounts,
    pub top_apps: Vec<WidgetAppUsage>,
    /// 长度恒为 24（对应本地时钟 `0..23` 时），每项为该小时内活跃应用 `(app_id, secs)` 列表。
    pub hourly_app_secs: Vec<Vec<(AppId, i64)>>,
    pub trend_7d: Vec<WidgetDayPoint>,
    pub trends: WidgetRawTrends,
    pub keyboard: WidgetRawKeyboard,
}

#[derive(Debug, Clone, PartialEq, Eq, Hash)]
enum AppMergeKey {
    Exe(String),
    Label(String),
    Id(AppId),
}

fn app_merge_key(app_id: AppId, info: Option<&AppInfo>) -> AppMergeKey {
    let Some(info) = info else {
        return AppMergeKey::Id(app_id);
    };
    let exe = info.exe_name.trim();
    if !exe.is_empty() {
        return AppMergeKey::Exe(exe.to_lowercase());
    }
    let label = info.label().trim();
    if !label.is_empty() {
        return AppMergeKey::Label(label.to_lowercase());
    }
    AppMergeKey::Id(app_id)
}

fn load_app_infos_with_icon_flag(conn: &Connection) -> Result<HashMap<AppId, (AppInfo, bool)>> {
    let mut stmt = conn.prepare_cached(
        "SELECT id, exe_path, exe_name, display_name, excluded, first_seen,
                CASE WHEN icon IS NOT NULL AND LENGTH(icon) > 0 THEN 1 ELSE 0 END
         FROM app",
    )?;
    let rows = stmt.query_map([], |r| {
        let info = AppInfo {
            id: r.get(0)?,
            exe_path: r.get(1)?,
            exe_name: r.get(2)?,
            display_name: r.get(3)?,
            excluded: r.get(4)?,
            first_seen: r.get(5)?,
        };
        let has_icon = r.get::<_, i64>(6)? != 0;
        Ok((info.id, (info, has_icon)))
    })?;
    Ok(rows.collect::<rusqlite::Result<_>>()?)
}

/// 归并今日未排除应用的多路径实例（例如 dev / release / MSIX 同名 `.exe`）：
/// - `exe_name` 非空时按大小写不敏感 `exe_name` 归并；否则回退至大小写不敏感 trimmed 显示名；
/// - 累加同组 `secs`；
/// - 代表 `app_id` 优先选择拥有图标（DB 存储或外部缓存）的实例，平局取单实例 `secs` 最大者，再取最小 `app_id`；
/// - 归并后按总 `secs` 降序（`app_id` 升序兜底）重排。
fn merge_today_widget_apps<F>(
    raw_apps: &[AppUsage],
    app_infos: &HashMap<AppId, (AppInfo, bool)>,
    extra_has_icon: &F,
) -> Vec<AppUsage>
where
    F: Fn(AppId) -> bool,
{
    let mut per_id_secs: HashMap<AppId, i64> = HashMap::new();
    for item in raw_apps {
        if item.secs <= 0 {
            continue;
        }
        if app_infos
            .get(&item.app_id)
            .is_some_and(|(info, _)| info.excluded)
        {
            continue;
        }
        *per_id_secs.entry(item.app_id).or_insert(0) += item.secs;
    }

    struct MergedGroup {
        total_secs: i64,
        rep_id: AppId,
        rep_has_icon: bool,
        rep_secs: i64,
    }

    let mut groups: HashMap<AppMergeKey, MergedGroup> = HashMap::new();
    for (app_id, secs) in per_id_secs {
        if secs <= 0 {
            continue;
        }
        let info_entry = app_infos.get(&app_id);
        let info = info_entry.map(|(i, _)| i);
        let has_icon = info_entry.is_some_and(|(_, db_icon)| *db_icon) || extra_has_icon(app_id);
        let key = app_merge_key(app_id, info);
        let cand_rank = (has_icon, secs, std::cmp::Reverse(app_id));

        groups
            .entry(key)
            .and_modify(|g| {
                g.total_secs += secs;
                let cur_rank = (g.rep_has_icon, g.rep_secs, std::cmp::Reverse(g.rep_id));
                if cand_rank > cur_rank {
                    g.rep_id = app_id;
                    g.rep_has_icon = has_icon;
                    g.rep_secs = secs;
                }
            })
            .or_insert(MergedGroup {
                total_secs: secs,
                rep_id: app_id,
                rep_has_icon: has_icon,
                rep_secs: secs,
            });
    }

    let mut merged: Vec<AppUsage> = groups
        .into_values()
        .filter(|g| g.total_secs > 0)
        .map(|g| AppUsage {
            app_id: g.rep_id,
            secs: g.total_secs,
        })
        .collect();
    stats::sort_usage(&mut merged);
    merged
}

fn sanitize_live_delta<'a>(
    delta: Option<&'a LiveDelta>,
    excluded: &HashSet<AppId>,
) -> Option<Cow<'a, LiveDelta>> {
    let d = delta?;
    if excluded.is_empty()
        || (!d.focus.iter().any(|f| excluded.contains(&f.app_id))
            && !d.input.iter().any(|m| excluded.contains(&m.app_id)))
    {
        Some(Cow::Borrowed(d))
    } else {
        let mut cleaned = d.clone();
        cleaned.focus.retain(|f| !excluded.contains(&f.app_id));
        cleaned.input.retain(|m| !excluded.contains(&m.app_id));
        Some(Cow::Owned(cleaned))
    }
}

fn mark_span_active_days(
    start_ts: i64,
    end_ts: i64,
    today: Date,
    start: DayStart,
    tz: &dyn TimeZone,
    out: &mut HashSet<Date>,
) {
    if end_ts <= start_ts {
        return;
    }
    let mut d = daytime::logical_day(start_ts, start, tz);
    if daytime::day_start_ts(d, start, tz) > start_ts {
        d = daytime::prev_day(d);
    }
    while d <= today {
        let (ds, de) = daytime::day_range(d, start, tz);
        if ds >= end_ts {
            break;
        }
        if end_ts.min(de) > start_ts.max(ds) {
            out.insert(d);
        }
        match d.next_day() {
            Some(next) => d = next,
            None => break,
        }
    }
}

fn collect_active_days(
    conn: Option<&Connection>,
    today: Date,
    today_end_ts: i64,
    start: DayStart,
    tz: &dyn TimeZone,
    delta: Option<&LiveDelta>,
) -> Result<HashSet<Date>> {
    let mut active = HashSet::new();
    if let Some(c) = conn {
        let mut stmt = c.prepare_cached(
            "SELECT f.start_ts, f.end_ts
             FROM focus_span f JOIN app a ON a.id = f.app_id
             WHERE a.excluded = 0 AND f.end_ts > f.start_ts AND f.start_ts < ?1",
        )?;
        let rows = stmt.query_map(params![today_end_ts], |r| {
            Ok((r.get::<_, i64>(0)?, r.get::<_, i64>(1)?))
        })?;
        for row in rows {
            let (s, e) = row?;
            mark_span_active_days(s, e.min(today_end_ts), today, start, tz, &mut active);
        }
    }
    if let Some(d) = delta {
        for f in &d.focus {
            if f.start_ts < today_end_ts && f.end_ts > f.start_ts {
                mark_span_active_days(
                    f.start_ts,
                    f.end_ts.min(today_end_ts),
                    today,
                    start,
                    tz,
                    &mut active,
                );
            }
        }
    }
    Ok(active)
}

fn compute_streak_days(active_days: &HashSet<Date>, today: Date) -> i64 {
    let anchor = if active_days.contains(&today) {
        Some(today)
    } else {
        let y = daytime::prev_day(today);
        (y < today && active_days.contains(&y)).then_some(y)
    };
    let Some(mut cur) = anchor else {
        return 0;
    };
    let mut streak = 0i64;
    while active_days.contains(&cur) {
        streak += 1;
        match cur.previous_day() {
            Some(prev) => cur = prev,
            None => break,
        }
    }
    streak
}

fn compute_hourly_app_secs(
    db_spans: &[FocusSpan],
    delta: Option<&LiveDelta>,
    today_range: TimeRange,
    tz: &dyn TimeZone,
) -> Vec<Vec<(AppId, i64)>> {
    let mut combined: Vec<FocusSpan> = db_spans.to_vec();
    if let Some(d) = delta {
        for f in &d.focus {
            if let Some((s, e)) = today_range.clip(f.start_ts, f.end_ts) {
                combined.push(FocusSpan {
                    app_id: f.app_id,
                    start_ts: s,
                    end_ts: e,
                });
            }
        }
    }
    // merge_gap = 0：仅消除可能的区间重叠并合并紧邻同应用片段，绝不桥接空闲间隙
    let non_overlapping = stats::build_timeline(&combined, 0);
    let mut by_hour: [HashMap<AppId, i64>; 24] = std::array::from_fn(|_| HashMap::new());
    for seg in non_overlapping {
        let mut t = seg.start;
        while t < seg.end {
            let next = (daytime::local_hour_floor(t, tz) + 3600).min(seg.end);
            let h = usize::from(daytime::local_hour(t, tz));
            *by_hour[h].entry(seg.app_id).or_insert(0) += next - t;
            t = next.max(t + 1);
        }
    }
    by_hour
        .into_iter()
        .map(|map| {
            let mut list: Vec<(AppId, i64)> = map.into_iter().filter(|(_, s)| *s > 0).collect();
            list.sort_by(|a, b| b.1.cmp(&a.1).then(a.0.cmp(&b.0)));
            list
        })
        .collect()
}

fn build_ansi_61_heat_levels(vk_map: &HashMap<u16, i64>) -> [u8; 61] {
    let max_vk_count = vk_map
        .iter()
        .filter(|(vk, _)| **vk != 0)
        .map(|(_, &c)| c)
        .max()
        .unwrap_or(0);
    std::array::from_fn(|idx| {
        let vk = WIDGET_ANSI_61_VKS[idx];
        if vk == 0x00 {
            0
        } else {
            let count = vk_map.get(&vk).copied().unwrap_or(0);
            stats::period::heat_level(count, max_vk_count)
        }
    })
}

/// 生成小组件所需的原始统计数据（默认 `day_offset = 0` 即今日）。
/// `conn` 为 `None`（例如首次安装尚未产生数据库）时返回全 0 且完整的 7 日 / 24h / 28d / 61 键骨架。
pub fn widget_summary(
    conn: Option<&Connection>,
    now: i64,
    start: DayStart,
    tz: &dyn TimeZone,
    delta: Option<&LiveDelta>,
) -> Result<WidgetRawSummary> {
    widget_summary_for_offset_with_icon_probe(conn, now, 0, start, tz, delta, |_| false)
}

/// 生成小组件所需的原始统计数据（默认 `day_offset = 0` 即今日），并允许上层提供额外的磁盘图标缓存探测回调（用于在同名多路径实例间优选有图标的代表 `app_id`）。
pub fn widget_summary_with_icon_probe<F>(
    conn: Option<&Connection>,
    now: i64,
    start: DayStart,
    tz: &dyn TimeZone,
    delta: Option<&LiveDelta>,
    extra_has_icon: F,
) -> Result<WidgetRawSummary>
where
    F: Fn(AppId) -> bool,
{
    widget_summary_for_offset_with_icon_probe(conn, now, 0, start, tz, delta, extra_has_icon)
}

/// 按逻辑日偏移 `day_offset`（自动裁剪至 `-7..=0`，`0` 为今日，`-1` 为昨日）生成小组件原始统计数据：
/// - 单日明细（屏幕时长、应用排行、24h 分时、键鼠计数、24h 按键、61 键热力与快捷键）聚焦于 `target_day`；
/// - 环比对比（`yesterday_same_time_secs`、`delta_secs`、`keyboard.yesterday_keys`）在 `is_today` 时对比前一日同时刻，历史日则对比前一日全天；
/// - 多日趋势（`trend_7d`、`trends` 的 7d 日均/上周日均/`heatmap_28d`、`streak_days`、`total_active_days`）始终锚定 `today`，保证小组件内切换今日/昨日时趋势稳定。
pub fn widget_summary_for_offset_with_icon_probe<F>(
    conn: Option<&Connection>,
    now: i64,
    day_offset: i32,
    start: DayStart,
    tz: &dyn TimeZone,
    delta: Option<&LiveDelta>,
    extra_has_icon: F,
) -> Result<WidgetRawSummary>
where
    F: Fn(AppId) -> bool,
{
    let clamped_offset = day_offset.clamp(-7, 0);
    let app_infos = match conn {
        Some(c) => load_app_infos_with_icon_flag(c)?,
        None => HashMap::new(),
    };
    let excluded_ids: HashSet<AppId> = app_infos
        .values()
        .filter(|(info, _)| info.excluded)
        .map(|(info, _)| info.id)
        .collect();
    let clean_delta = sanitize_live_delta(delta, &excluded_ids);
    let delta_ref = clean_delta.as_deref();

    let effective_now = delta_ref.map_or(now, |d| d.now.max(now));
    let today = daytime::logical_day(effective_now, start, tz);
    let today_range = TimeRange::from(daytime::day_range(today, start, tz));

    let target_day = today + Duration::days(i64::from(clamped_offset));
    let is_today = target_day == today;
    let target_range = TimeRange::from(daytime::day_range(target_day, start, tz));

    let this_monday = daytime::week_monday(today);
    let first_28d = this_monday - Duration::days(((WIDGET_HEATMAP_WEEKS - 1) * 7) as i64);

    let prev_day = daytime::prev_day(target_day);
    let prev_full = TimeRange::from(daytime::day_range(prev_day, start, tz));
    let compare_range = if is_today {
        let elapsed = (effective_now - target_range.start).clamp(0, prev_full.len());
        TimeRange::new(prev_full.start, prev_full.start + elapsed)
    } else {
        prev_full
    };
    let unflushed = |r: TimeRange| delta_ref.map_or(0, |d| d.focus_secs_in(r));

    let (
        mut summary,
        target_db_spans,
        yesterday_same_time_secs,
        mut series_28d,
        mut yesterday_keys,
        raw_keys,
        mut hourly_keys,
        raw_shortcuts,
    ) = if let Some(c) = conn {
        let s = stats::day_summary(c, target_day, start, tz)?;
        let spans = stats::focus_spans(c, target_range)?;

        let prev_full_secs = stats::screen_secs(c, prev_full)? + unflushed(prev_full);
        let y_same = if prev_full_secs > 0 {
            if is_today {
                Some(stats::screen_secs(c, compare_range)? + unflushed(compare_range))
            } else {
                Some(prev_full_secs)
            }
        } else {
            None
        };

        let daily = stats::daily_series(c, first_28d, today, start, tz)?;
        let y_keys = stats::input_totals(c, compare_range)?.keys;
        let ks = stats::key_counts(c, target_range)?;
        let hr = stats::keys_by_local_hour(c, target_range, tz)?;
        let sc = stats::shortcut_counts(c, target_day, target_day)?;
        (s, spans, y_same, daily, y_keys, ks, hr, sc)
    } else {
        let empty = DaySummary {
            day: target_day,
            range: target_range,
            screen_secs: 0,
            timeline: Vec::new(),
            apps: Vec::new(),
            input: InputCounts::default(),
            week: Vec::new(),
        };
        let prev_full_secs = unflushed(prev_full);
        let y_same = (prev_full_secs > 0).then(|| unflushed(compare_range));
        let daily = daytime::days_between(first_28d, today)
            .into_iter()
            .map(|d| crate::model::DayTotal {
                day: d,
                range: TimeRange::from(daytime::day_range(d, start, tz)),
                secs: 0,
            })
            .collect();
        (
            empty,
            Vec::new(),
            y_same,
            daily,
            0,
            Vec::new(),
            [0i64; 24],
            Vec::new(),
        )
    };

    if let Some(d) = delta_ref {
        d.merge_into(&mut summary);
        for item in &mut series_28d {
            item.secs += d.focus_secs_in(item.range);
        }
        yesterday_keys += d.input_in(compare_range).keys;
    }

    let day_secs_map: HashMap<Date, i64> = series_28d.iter().map(|d| (d.day, d.secs)).collect();
    let secs_on = |d: Date| day_secs_map.get(&d).copied().unwrap_or(0);

    let apps = merge_today_widget_apps(&summary.apps, &app_infos, &extra_has_icon);
    let active_app_count = apps.len();
    let total_app_secs: i64 = apps.iter().map(|a| a.secs).sum();
    let top_apps: Vec<WidgetAppUsage> = apps
        .iter()
        .take(WIDGET_TOP_APPS_LIMIT)
        .map(|a| WidgetAppUsage {
            app_id: a.app_id,
            secs: a.secs,
            share: if total_app_secs > 0 {
                (a.secs as f64 / total_app_secs as f64).clamp(0.0, 1.0)
            } else {
                0.0
            },
        })
        .collect();

    let hourly_app_secs = compute_hourly_app_secs(&target_db_spans, delta_ref, target_range, tz);

    let rolling_days: Vec<(Date, i64)> = (0..WIDGET_TREND_DAYS)
        .rev()
        .map(|offset| {
            let d = today - Duration::days(offset as i64);
            (d, secs_on(d))
        })
        .collect();
    let max_trend_secs = rolling_days.iter().map(|(_, s)| *s).max().unwrap_or(0);
    let week_total_secs: i64 = rolling_days.iter().map(|(_, s)| (*s).max(0)).sum();
    let daily_avg_secs = (week_total_secs + 3) / (WIDGET_TREND_DAYS as i64);
    let avg_ratio = if max_trend_secs > 0 {
        (daily_avg_secs as f64 / max_trend_secs as f64).clamp(0.0, 1.0)
    } else {
        0.0
    };

    let trend_7d: Vec<WidgetDayPoint> = rolling_days
        .into_iter()
        .map(|(day, secs)| WidgetDayPoint {
            day,
            secs,
            ratio: if max_trend_secs > 0 {
                (secs as f64 / max_trend_secs as f64).clamp(0.0, 1.0)
            } else {
                0.0
            },
            is_today: day == today,
        })
        .collect();

    let prev_week_total_secs: i64 = (WIDGET_TREND_DAYS..(WIDGET_TREND_DAYS * 2))
        .map(|offset| secs_on(today - Duration::days(offset as i64)).max(0))
        .sum();
    let prev_daily_avg_secs = (prev_week_total_secs > 0)
        .then_some((prev_week_total_secs + 3) / (WIDGET_TREND_DAYS as i64));

    let max_28d_secs = series_28d.iter().map(|d| d.secs).max().unwrap_or(0);
    let today_weekday_col = today.weekday().number_days_from_monday() as i32;
    let heatmap_28d: Vec<WidgetRawHeatRow> = (0..WIDGET_HEATMAP_WEEKS)
        .map(|week_idx| {
            let monday = first_28d + Duration::days((week_idx * 7) as i64);
            let today_col = if week_idx + 1 == WIDGET_HEATMAP_WEEKS {
                today_weekday_col
            } else {
                -1
            };
            let levels: [i32; 7] = std::array::from_fn(|col| {
                let d = monday + Duration::days(col as i64);
                if d > today {
                    -1
                } else {
                    i32::from(stats::period::heat_level(secs_on(d), max_28d_secs))
                }
            });
            WidgetRawHeatRow {
                week_index: week_idx,
                monday,
                today_col,
                levels,
            }
        })
        .collect();

    let active_days = collect_active_days(conn, today, today_range.end, start, tz, delta_ref)?;
    let total_active_days = active_days.len() as i64;
    let streak_days = compute_streak_days(&active_days, today);

    let mut vk_map: HashMap<u16, i64> = HashMap::new();
    for (vk, count) in raw_keys {
        if count > 0 {
            *vk_map.entry(normalize_ansi_vk(vk)).or_insert(0) += count;
        }
    }
    let mut shortcut_map: HashMap<String, i64> = HashMap::new();
    for (combo, count) in raw_shortcuts {
        if count > 0 {
            *shortcut_map.entry(combo).or_insert(0) += count;
        }
    }
    let target_day_key = daytime::day_key(target_day);
    if let Some(d) = delta_ref {
        for k in &d.key_hours {
            if k.count > 0 && target_range.contains(k.hour_ts) {
                *vk_map.entry(normalize_ansi_vk(k.vk)).or_insert(0) += k.count;
                hourly_keys[usize::from(daytime::local_hour(k.hour_ts, tz))] += k.count;
            }
        }
        for s in &d.shortcuts {
            if s.count > 0 && s.day == target_day_key {
                *shortcut_map.entry(s.combo.clone()).or_insert(0) += s.count;
            }
        }
    }

    let ansi_heat_levels = build_ansi_61_heat_levels(&vk_map);
    let mut top_shortcuts: Vec<(String, i64)> = shortcut_map.into_iter().collect();
    top_shortcuts.sort_by(|a, b| b.1.cmp(&a.1).then(a.0.cmp(&b.0)));
    top_shortcuts.truncate(WIDGET_TOP_SHORTCUTS_LIMIT);

    let delta_secs = yesterday_same_time_secs.map(|y| summary.screen_secs - y);

    Ok(WidgetRawSummary {
        day: target_day,
        day_offset: clamped_offset,
        is_today,
        range: summary.range,
        screen_secs: summary.screen_secs,
        yesterday_same_time_secs,
        delta_secs,
        active_app_count,
        apps,
        input: summary.input,
        top_apps,
        hourly_app_secs,
        trend_7d,
        trends: WidgetRawTrends {
            week_total_secs,
            daily_avg_secs,
            avg_ratio,
            prev_week_total_secs,
            prev_daily_avg_secs,
            streak_days,
            total_active_days,
            heatmap_28d,
        },
        keyboard: WidgetRawKeyboard {
            yesterday_keys,
            hourly_keys,
            ansi_heat_levels,
            top_shortcuts,
        },
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::Db;
    use crate::daytime::FixedOffset;
    use crate::model::{FlushBatch, FocusSpan, InputMinute, KeyHourCount, NewApp, ShortcutCount};
    use time::macros::{date, datetime};

    const TZ: FixedOffset = FixedOffset(8 * 3600);

    fn local(dt: time::PrimitiveDateTime) -> i64 {
        dt.assume_offset(time::UtcOffset::from_hms(8, 0, 0).unwrap())
            .unix_timestamp()
    }

    #[test]
    fn empty_db_returns_zeroed_skeletons_for_7d_24h_28d_and_61_keys() {
        // 2026-12-29 是周二（Monday=0 -> col=1，周三..周日为未来 -1）
        let now = local(datetime!(2026-12-29 14:30));
        let res = widget_summary(None, now, DayStart::default(), &TZ, None).unwrap();
        assert_eq!(res.day, date!(2026 - 12 - 29));
        assert_eq!(res.screen_secs, 0);
        assert_eq!(res.active_app_count, 0);
        assert_eq!(res.yesterday_same_time_secs, None);
        assert_eq!(res.delta_secs, None);
        assert!(res.top_apps.is_empty());
        assert_eq!(res.hourly_app_secs.len(), 24);
        assert!(res.hourly_app_secs.iter().all(Vec::is_empty));

        assert_eq!(res.trend_7d.len(), 7);
        assert_eq!(res.trend_7d[0].day, date!(2026 - 12 - 23));
        assert_eq!(res.trend_7d[6].day, date!(2026 - 12 - 29));
        assert!(res.trend_7d[6].is_today);
        assert!(
            res.trend_7d[..6]
                .iter()
                .all(|d| !d.is_today && d.secs == 0 && d.ratio == 0.0)
        );

        assert_eq!(res.trends.daily_avg_secs, 0);
        assert_eq!(res.trends.avg_ratio, 0.0);
        assert_eq!(res.trends.prev_daily_avg_secs, None);
        assert_eq!(res.trends.streak_days, 0);
        assert_eq!(res.trends.total_active_days, 0);
        assert_eq!(res.trends.heatmap_28d.len(), 4);
        for row in res.trends.heatmap_28d.iter().take(3) {
            assert_eq!(row.today_col, -1);
            assert_eq!(row.levels, [0; 7]);
        }
        assert_eq!(res.trends.heatmap_28d[3].today_col, 1); // 周二
        assert_eq!(res.trends.heatmap_28d[3].levels, [0, 0, -1, -1, -1, -1, -1]);

        assert_eq!(res.keyboard.yesterday_keys, 0);
        assert_eq!(res.keyboard.hourly_keys, [0; 24]);
        assert_eq!(res.keyboard.ansi_heat_levels.len(), 61);
        assert!(res.keyboard.ansi_heat_levels.iter().all(|&lv| lv == 0));
        assert!(res.keyboard.top_shortcuts.is_empty());
    }

    #[test]
    fn aggregates_top6_active_count_hourly_trends_heatmap_keyboard_and_live_delta() {
        let mut db = Db::open_in_memory().unwrap();
        let mut apps = Vec::new();
        for name in [
            "a.exe",
            "b.exe",
            "c.exe",
            "d.exe",
            "e.exe",
            "f.exe",
            "g.exe",
            "excluded.exe",
        ] {
            let id = db
                .ensure_app(
                    &NewApp {
                        exe_path: format!("C:\\Apps\\{name}"),
                        exe_name: name.into(),
                        display_name: None,
                        icon: None,
                    },
                    0,
                )
                .unwrap();
            apps.push(id);
        }
        db.set_app_excluded(apps[7], true).unwrap();

        let span = |app_id, s, e| FocusSpan {
            app_id,
            start_ts: local(s),
            end_ts: local(e),
        };

        db.write_batch(&FlushBatch {
            focus: vec![
                // 上周（9 天前，落入 prev 7d 与 28d 第 2 行）：70 分钟
                span(
                    apps[0],
                    datetime!(2026-12-20 10:00),
                    datetime!(2026-12-20 11:10),
                ),
                // 3 天前（12-26）：120 分钟（7 日最高）
                span(
                    apps[0],
                    datetime!(2026-12-26 10:00),
                    datetime!(2026-12-26 12:00),
                ),
                // 2 天前（12-27）：30 分钟（与 12-26、12-28、12-29 构成连续 4 天）
                span(
                    apps[1],
                    datetime!(2026-12-27 10:00),
                    datetime!(2026-12-27 10:30),
                ),
                // 昨天 09:00-10:00（同时刻前 60 分钟）+ 18:00-19:00（晚于今日当前时刻 15:00）
                span(
                    apps[0],
                    datetime!(2026-12-28 09:00),
                    datetime!(2026-12-28 10:00),
                ),
                span(
                    apps[1],
                    datetime!(2026-12-28 18:00),
                    datetime!(2026-12-28 19:00),
                ),
                // 今日：7 个正常应用（108m）+ 1 个排除应用
                span(
                    apps[0],
                    datetime!(2026-12-29 09:00),
                    datetime!(2026-12-29 09:30),
                ), // 30m
                span(
                    apps[1],
                    datetime!(2026-12-29 09:30),
                    datetime!(2026-12-29 09:55),
                ), // 25m
                span(
                    apps[2],
                    datetime!(2026-12-29 10:00),
                    datetime!(2026-12-29 10:20),
                ), // 20m
                span(
                    apps[3],
                    datetime!(2026-12-29 10:20),
                    datetime!(2026-12-29 10:35),
                ), // 15m
                span(
                    apps[4],
                    datetime!(2026-12-29 10:35),
                    datetime!(2026-12-29 10:45),
                ), // 10m
                span(
                    apps[5],
                    datetime!(2026-12-29 10:45),
                    datetime!(2026-12-29 10:50),
                ), // 5m
                span(
                    apps[6],
                    datetime!(2026-12-29 10:50),
                    datetime!(2026-12-29 10:53),
                ), // 3m (第 7 名被 Top 6 截断，但计入 active_app_count 与 apps)
                span(
                    apps[7],
                    datetime!(2026-12-29 11:00),
                    datetime!(2026-12-29 12:00),
                ), // 排除
            ],
            input: vec![
                InputMinute {
                    minute_ts: local(datetime!(2026-12-28 09:20)),
                    app_id: apps[0],
                    counts: InputCounts {
                        keys: 400,
                        ..Default::default()
                    },
                },
                InputMinute {
                    minute_ts: local(datetime!(2026-12-29 09:10)),
                    app_id: apps[0],
                    counts: InputCounts {
                        keys: 500,
                        lclick: 80,
                        rclick: 20,
                        mclick: 5,
                        scroll: 30,
                        mouse_mm: 12_000,
                    },
                },
                InputMinute {
                    minute_ts: local(datetime!(2026-12-29 11:10)),
                    app_id: apps[7], // 排除应用不计入
                    counts: InputCounts {
                        keys: 9999,
                        ..Default::default()
                    },
                },
            ],
            key_hours: vec![
                KeyHourCount {
                    hour_ts: local(datetime!(2026-12-29 09:00)),
                    vk: 0x20, // Space
                    count: 200,
                },
                KeyHourCount {
                    hour_ts: local(datetime!(2026-12-29 09:00)),
                    vk: 0x10, // Generic Shift -> 0xA0
                    count: 60,
                },
                KeyHourCount {
                    hour_ts: local(datetime!(2026-12-29 10:00)),
                    vk: 0x41, // 'A'
                    count: 300,
                },
            ],
            shortcuts: vec![
                ShortcutCount {
                    day: "2026-12-29".into(),
                    combo: "Ctrl+C".into(),
                    count: 30,
                },
                ShortcutCount {
                    day: "2026-12-29".into(),
                    combo: "Ctrl+V".into(),
                    count: 25,
                },
                ShortcutCount {
                    day: "2026-12-29".into(),
                    combo: "Ctrl+S".into(),
                    count: 20,
                },
                ShortcutCount {
                    day: "2026-12-29".into(),
                    combo: "Ctrl+Z".into(),
                    count: 15,
                },
                ShortcutCount {
                    day: "2026-12-29".into(),
                    combo: "Alt+Tab".into(),
                    count: 10,
                },
                ShortcutCount {
                    day: "2026-12-29".into(),
                    combo: "Ctrl+F".into(),
                    count: 8,
                },
                ShortcutCount {
                    day: "2026-12-29".into(),
                    combo: "Ctrl+P".into(),
                    count: 3,
                },
            ],
            ..Default::default()
        })
        .unwrap();

        let now = local(datetime!(2026-12-29 15:00));
        let delta = LiveDelta {
            now,
            paused: false,
            current_app: Some(apps[0]),
            focus: vec![
                span(
                    apps[0],
                    datetime!(2026-12-29 14:48),
                    datetime!(2026-12-29 15:00),
                ), // +12m -> apps[0] 合计 42m，今日合计 120m
                span(
                    apps[7], // 已排除应用即使在 LiveDelta 中也必须过滤
                    datetime!(2026-12-29 14:00),
                    datetime!(2026-12-29 14:30),
                ),
            ],
            input: vec![
                InputMinute {
                    minute_ts: local(datetime!(2026-12-29 14:50)),
                    app_id: apps[0],
                    counts: InputCounts {
                        keys: 120,
                        lclick: 15,
                        mouse_mm: 3_000,
                        ..Default::default()
                    },
                },
                InputMinute {
                    minute_ts: local(datetime!(2026-12-29 14:10)),
                    app_id: apps[7],
                    counts: InputCounts {
                        keys: 8888,
                        ..Default::default()
                    },
                },
            ],
            key_hours: vec![
                KeyHourCount {
                    hour_ts: local(datetime!(2026-12-29 14:00)),
                    vk: 0x11, // Generic Ctrl -> 0xA2
                    count: 100,
                },
                KeyHourCount {
                    hour_ts: local(datetime!(2026-12-29 14:00)),
                    vk: 0xA0, // LShift (+60 from DB = 120)
                    count: 60,
                },
            ],
            shortcuts: vec![ShortcutCount {
                day: "2026-12-29".into(),
                combo: "Ctrl+S".into(),
                count: 12, // 20 + 12 = 32 -> 跃升第 1 名
            }],
        };

        let res =
            widget_summary(Some(db.conn()), now, DayStart::default(), &TZ, Some(&delta)).unwrap();

        assert_eq!(res.day, date!(2026 - 12 - 29));
        // 今日合计：108m (DB) + 12m (LiveDelta) = 120m = 7200s
        assert_eq!(res.screen_secs, 120 * 60);
        assert_eq!(res.active_app_count, 7);
        assert_eq!(res.apps.len(), 7);
        // 昨日同时刻（04:00..15:00）仅含 09:00-10:00 的 60m
        assert_eq!(res.yesterday_same_time_secs, Some(60 * 60));
        assert_eq!(res.delta_secs, Some(60 * 60));

        // 键鼠合计含 LiveDelta，不含 excluded 应用
        assert_eq!(res.input.keys, 620);
        assert_eq!(res.input.clicks(), 120);
        assert_eq!(res.input.mouse_mm, 15_000);
        assert_eq!(res.keyboard.yesterday_keys, 400);

        // Top 6 排序与截断
        assert_eq!(res.top_apps.len(), 6);
        assert_eq!(res.top_apps[0].app_id, apps[0]);
        assert_eq!(res.top_apps[0].secs, 42 * 60);
        assert!((res.top_apps[0].share - (42.0 / 120.0)).abs() < 1e-6);
        assert_eq!(res.top_apps[5].app_id, apps[5]);
        assert_eq!(res.top_apps[5].secs, 5 * 60);

        // 24 小时按应用分布：09 时 55m，10 时 53m，14 时 12m
        assert_eq!(res.hourly_app_secs.len(), 24);
        let h9: i64 = res.hourly_app_secs[9].iter().map(|(_, s)| *s).sum();
        let h10: i64 = res.hourly_app_secs[10].iter().map(|(_, s)| *s).sum();
        let h14: i64 = res.hourly_app_secs[14].iter().map(|(_, s)| *s).sum();
        assert_eq!((h9, h10, h14), (55 * 60, 53 * 60, 12 * 60));

        // 7 日滚动趋势与周指标：12-26(120m) + 12-27(30m) + 12-28(120m) + 12-29(120m) = 390m = 23400s
        assert_eq!(res.trend_7d.len(), 7);
        assert_eq!(res.trends.week_total_secs, 390 * 60);
        assert_eq!(res.trends.daily_avg_secs, (390 * 60 + 3) / 7);
        assert_eq!(res.trends.prev_week_total_secs, 70 * 60);
        assert_eq!(res.trends.prev_daily_avg_secs, Some(10 * 60));
        assert_eq!(res.trends.streak_days, 4);
        assert_eq!(res.trends.total_active_days, 5);

        // 28 日 4x7 热力矩阵：今日 12-29 为周二（row 3, col 1）
        assert_eq!(res.trends.heatmap_28d.len(), 4);
        assert_eq!(res.trends.heatmap_28d[3].today_col, 1);
        assert_eq!(res.trends.heatmap_28d[3].levels[0], 4); // 周一 12-28 (120m == max)
        assert_eq!(res.trends.heatmap_28d[3].levels[1], 4); // 周二 12-29 (120m == max)
        assert_eq!(res.trends.heatmap_28d[3].levels[2], -1); // 周三 12-30 (未来)

        // 键盘 24h、61 键 ANSI 热力图（修饰键折叠 + Fn 恒 0）与 Top 6 快捷键
        assert_eq!(res.keyboard.hourly_keys[9], 260);
        assert_eq!(res.keyboard.hourly_keys[10], 300);
        assert_eq!(res.keyboard.hourly_keys[14], 160);
        assert_eq!(res.keyboard.ansi_heat_levels.len(), 61);
        let idx_of = |vk: u16| WIDGET_ANSI_61_VKS.iter().position(|&k| k == vk).unwrap();
        assert_eq!(res.keyboard.ansi_heat_levels[idx_of(0x41)], 4); // 'A' = 300 (max)
        assert_eq!(res.keyboard.ansi_heat_levels[idx_of(0x20)], 3); // Space = 200
        assert_eq!(res.keyboard.ansi_heat_levels[idx_of(0xA0)], 2); // Folded LShift = 120
        assert_eq!(res.keyboard.ansi_heat_levels[idx_of(0xA2)], 2); // Folded LCtrl = 100
        assert_eq!(res.keyboard.ansi_heat_levels[idx_of(0x00)], 0); // Fn 恒 0

        assert_eq!(res.keyboard.top_shortcuts.len(), 6);
        assert_eq!(res.keyboard.top_shortcuts[0], ("Ctrl+S".to_string(), 32));
        assert_eq!(res.keyboard.top_shortcuts[1], ("Ctrl+C".to_string(), 30));
    }

    #[test]
    fn custom_day_start_before_boundary_maps_to_previous_logical_day() {
        let now = local(datetime!(2026-12-29 02:30));
        // 逻辑日从 04:00 开始，02:30 仍属 2026-12-28
        let res = widget_summary(None, now, DayStart { hour: 4, minute: 0 }, &TZ, None).unwrap();
        assert_eq!(res.day, date!(2026 - 12 - 28));
        assert_eq!(res.trend_7d[6].day, date!(2026 - 12 - 28));
        assert!(res.trend_7d[6].is_today);
        // 2026-12-28 是周一 -> today_col = 0
        assert_eq!(res.trends.heatmap_28d[3].today_col, 0);
        assert_eq!(res.trends.heatmap_28d[3].levels[0], 0);
        assert_eq!(res.trends.heatmap_28d[3].levels[1], -1);
    }

    #[test]
    fn streak_survives_when_today_has_zero_usage_so_far() {
        let mut db = Db::open_in_memory().unwrap();
        let app = db
            .ensure_app(
                &NewApp {
                    exe_path: "C:\\Apps\\Code.exe".into(),
                    exe_name: "Code.exe".into(),
                    display_name: None,
                    icon: None,
                },
                0,
            )
            .unwrap();
        // 连续 9 天（12-20 ..= 12-28）有活跃记录，今日 12-29 尚未开始使用
        let mut focus = Vec::new();
        for day_num in 20..=28 {
            let dt_s = time::Date::from_calendar_date(2026, time::Month::December, day_num)
                .unwrap()
                .with_hms(10, 0, 0)
                .unwrap();
            let dt_e = dt_s + Duration::minutes(45);
            focus.push(FocusSpan {
                app_id: app,
                start_ts: local(dt_s),
                end_ts: local(dt_e),
            });
        }
        db.write_batch(&FlushBatch {
            focus,
            ..Default::default()
        })
        .unwrap();

        let now = local(datetime!(2026-12-29 08:30));
        let res = widget_summary(Some(db.conn()), now, DayStart::default(), &TZ, None).unwrap();
        assert_eq!(res.screen_secs, 0);
        assert_eq!(res.trends.streak_days, 9);
        assert_eq!(res.trends.total_active_days, 9);
    }

    #[test]
    fn merges_multi_path_same_exe_and_empty_exe_display_fallback_with_icon_priority() {
        let mut db = Db::open_in_memory().unwrap();
        let fake_png = vec![0x89, b'P', b'N', b'G'];

        // 3 个不同路径的 FluentTime.exe（大小写混合），仅第 3 个带 DB 图标
        let ft_dev = db
            .ensure_app(
                &NewApp {
                    exe_path: "C:\\dev\\FluentTime.exe".into(),
                    exe_name: "FluentTime.exe".into(),
                    display_name: Some("FluentTime".into()),
                    icon: None,
                },
                0,
            )
            .unwrap();
        let ft_rel = db
            .ensure_app(
                &NewApp {
                    exe_path: "C:\\rel\\FluentTime.exe".into(),
                    exe_name: "fluenttime.EXE".into(),
                    display_name: None,
                    icon: None,
                },
                0,
            )
            .unwrap();
        let ft_msix = db
            .ensure_app(
                &NewApp {
                    exe_path: "C:\\WindowsApps\\FluentTime.exe".into(),
                    exe_name: "FluentTime.exe".into(),
                    display_name: Some("FluentTime".into()),
                    icon: Some(fake_png),
                },
                0,
            )
            .unwrap();

        // 2 个 exe_name 为空但 trimmed 显示名大小写不敏感相同的特例应用
        let empty_a = db
            .ensure_app(
                &NewApp {
                    exe_path: "C:\\CustomA\\host".into(),
                    exe_name: "   ".into(),
                    display_name: Some(" Custom Widget ".into()),
                    icon: None,
                },
                0,
            )
            .unwrap();
        let empty_b = db
            .ensure_app(
                &NewApp {
                    exe_path: "C:\\CustomB\\host".into(),
                    exe_name: String::new(),
                    display_name: Some("custom widget".into()),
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
                    ft_dev,
                    datetime!(2026-12-29 09:00),
                    datetime!(2026-12-29 09:03),
                ), // 180s
                span(
                    ft_rel,
                    datetime!(2026-12-29 09:05),
                    datetime!(2026-12-29 09:06),
                ), // 60s
                span(
                    empty_a,
                    datetime!(2026-12-29 09:10),
                    datetime!(2026-12-29 09:11),
                ), // 60s
                span(
                    empty_b,
                    datetime!(2026-12-29 09:12),
                    datetime!(2026-12-29 09:14),
                ), // 120s -> 更高 secs 胜出
            ],
            ..Default::default()
        })
        .unwrap();

        let now = local(datetime!(2026-12-29 10:00));
        let delta = LiveDelta {
            now,
            paused: false,
            current_app: Some(ft_msix),
            focus: vec![span(
                ft_msix,
                datetime!(2026-12-29 09:59),
                datetime!(2026-12-29 10:00),
            )], // +60s -> FluentTime 合计 300s
            ..Default::default()
        };

        let res =
            widget_summary(Some(db.conn()), now, DayStart::default(), &TZ, Some(&delta)).unwrap();
        assert_eq!(res.active_app_count, 2);
        assert_eq!(res.apps.len(), 2);
        assert_eq!(res.top_apps.len(), 2);

        // FluentTime 合并为 300s，代表 app_id 选中带图标的 ft_msix（尽管 ft_dev 单实例 180s 更高）
        assert_eq!(res.top_apps[0].app_id, ft_msix);
        assert_eq!(res.top_apps[0].secs, 300);
        assert!((res.top_apps[0].share - (300.0 / 480.0)).abs() < 1e-6);

        // 空 exe_name 回退按显示名归并为 180s，无图标时取单实例 secs 更高的 empty_b
        assert_eq!(res.top_apps[1].app_id, empty_b);
        assert_eq!(res.top_apps[1].secs, 180);
        assert!((res.top_apps[1].share - (180.0 / 480.0)).abs() < 1e-6);
    }

    #[test]
    fn day_offset_yesterday_returns_full_day_stats_and_keeps_multiday_trends_anchored_on_today() {
        let mut db = Db::open_in_memory().unwrap();
        let code = db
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
        let edge = db
            .ensure_app(
                &NewApp {
                    exe_path: "C:\\Apps\\msedge.exe".into(),
                    exe_name: "msedge.exe".into(),
                    display_name: Some("Edge".into()),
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

        // 今日为 2026-12-29 14:00（仅过半天）：
        // - 前日 2026-12-27：上午 30m + 晚上 30m = 全天 60m，按键 900（其中晚上 20:00 有 500）
        // - 昨日 2026-12-28：上午 45m (Code) + 晚上 30m (Edge) = 全天 75m（较前一日全天 +15m）
        // - 今日 2026-12-29：上午 20m (Code)
        db.write_batch(&FlushBatch {
            focus: vec![
                span(
                    code,
                    datetime!(2026-12-27 10:00),
                    datetime!(2026-12-27 10:30),
                ),
                span(
                    edge,
                    datetime!(2026-12-27 20:00),
                    datetime!(2026-12-27 20:30),
                ),
                span(
                    code,
                    datetime!(2026-12-28 09:00),
                    datetime!(2026-12-28 09:45),
                ),
                span(
                    edge,
                    datetime!(2026-12-28 21:00),
                    datetime!(2026-12-28 21:30),
                ),
                span(
                    code,
                    datetime!(2026-12-29 10:00),
                    datetime!(2026-12-29 10:20),
                ),
            ],
            input: vec![
                InputMinute {
                    minute_ts: local(datetime!(2026-12-27 10:10)),
                    app_id: code,
                    counts: InputCounts {
                        keys: 400,
                        ..Default::default()
                    },
                },
                InputMinute {
                    minute_ts: local(datetime!(2026-12-27 20:10)),
                    app_id: edge,
                    counts: InputCounts {
                        keys: 500,
                        ..Default::default()
                    },
                },
                InputMinute {
                    minute_ts: local(datetime!(2026-12-28 09:15)),
                    app_id: code,
                    counts: InputCounts {
                        keys: 700,
                        lclick: 60,
                        rclick: 12,
                        scroll: 40,
                        mouse_mm: 25_000,
                        ..Default::default()
                    },
                },
                InputMinute {
                    minute_ts: local(datetime!(2026-12-28 21:15)),
                    app_id: edge,
                    counts: InputCounts {
                        keys: 500,
                        lclick: 40,
                        ..Default::default()
                    },
                },
                InputMinute {
                    minute_ts: local(datetime!(2026-12-29 10:05)),
                    app_id: code,
                    counts: InputCounts {
                        keys: 150,
                        ..Default::default()
                    },
                },
            ],
            key_hours: vec![
                KeyHourCount {
                    hour_ts: local(datetime!(2026-12-28 09:00)),
                    vk: 0x43, // 'C'
                    count: 700,
                },
                KeyHourCount {
                    hour_ts: local(datetime!(2026-12-28 21:00)),
                    vk: 0x20, // Space
                    count: 500,
                },
                KeyHourCount {
                    hour_ts: local(datetime!(2026-12-29 10:00)),
                    vk: 0x41, // 'A' (仅今日，昨日不应混入)
                    count: 150,
                },
            ],
            shortcuts: vec![
                ShortcutCount {
                    day: "2026-12-28".into(),
                    combo: "Ctrl+S".into(),
                    count: 18,
                },
                ShortcutCount {
                    day: "2026-12-29".into(),
                    combo: "Ctrl+C".into(),
                    count: 99,
                },
            ],
            ..Default::default()
        })
        .unwrap();

        let now = local(datetime!(2026-12-29 14:00));
        let today_res = widget_summary_for_offset_with_icon_probe(
            Some(db.conn()),
            now,
            5, // > 0 自动 clamp 为 0
            DayStart::default(),
            &TZ,
            None,
            |_| false,
        )
        .unwrap();
        assert_eq!(today_res.day_offset, 0);
        assert!(today_res.is_today);
        assert_eq!(today_res.day, date!(2026 - 12 - 29));
        assert_eq!(today_res.screen_secs, 20 * 60);
        // 今日 14:00 对比昨日同时刻（仅含 09:00-09:45 的 45m，不含 21:00 的 30m）
        assert_eq!(today_res.yesterday_same_time_secs, Some(45 * 60));

        let yday_res = widget_summary_for_offset_with_icon_probe(
            Some(db.conn()),
            now,
            -1,
            DayStart::default(),
            &TZ,
            None,
            |_| false,
        )
        .unwrap();
        assert_eq!(yday_res.day_offset, -1);
        assert!(!yday_res.is_today);
        assert_eq!(yday_res.day, date!(2026 - 12 - 28));
        // 昨日包含全天 45m + 30m = 75m，且对比前日全天 60m（含 20:00 的 30m）
        assert_eq!(yday_res.screen_secs, 75 * 60);
        assert_eq!(yday_res.yesterday_same_time_secs, Some(60 * 60));
        assert_eq!(yday_res.delta_secs, Some(15 * 60));
        assert_eq!(yday_res.active_app_count, 2);
        assert_eq!(yday_res.top_apps.len(), 2);
        assert_eq!(yday_res.top_apps[0].app_id, code);
        assert_eq!(yday_res.top_apps[0].secs, 45 * 60);
        assert_eq!(yday_res.top_apps[1].app_id, edge);
        assert_eq!(yday_res.top_apps[1].secs, 30 * 60);

        let h9: i64 = yday_res.hourly_app_secs[9].iter().map(|(_, s)| *s).sum();
        let h21: i64 = yday_res.hourly_app_secs[21].iter().map(|(_, s)| *s).sum();
        assert_eq!((h9, h21), (45 * 60, 30 * 60));
        assert_eq!(yday_res.hourly_app_secs[10].len(), 0);

        // 昨日键鼠与全天前日按键对比（700+500=1200 vs 400+500=900）
        assert_eq!(yday_res.input.keys, 1_200);
        assert_eq!(yday_res.input.clicks(), 112);
        assert_eq!(yday_res.keyboard.yesterday_keys, 900);
        assert_eq!(yday_res.keyboard.hourly_keys[9], 700);
        assert_eq!(yday_res.keyboard.hourly_keys[21], 500);
        assert_eq!(yday_res.keyboard.hourly_keys[10], 0);
        let idx_of = |vk: u16| WIDGET_ANSI_61_VKS.iter().position(|&k| k == vk).unwrap();
        assert_eq!(yday_res.keyboard.ansi_heat_levels[idx_of(0x43)], 4);
        assert_eq!(yday_res.keyboard.ansi_heat_levels[idx_of(0x41)], 0);
        assert_eq!(
            yday_res.keyboard.top_shortcuts,
            vec![("Ctrl+S".to_string(), 18)]
        );

        // 多日趋势与活跃天数保持锚定在今日，切换今日/昨日绝不跳变
        assert_eq!(yday_res.trend_7d, today_res.trend_7d);
        assert_eq!(yday_res.trends, today_res.trends);

        // 小于 -7 的偏移自动 clamp 至 -7
        let clamped_res = widget_summary_for_offset_with_icon_probe(
            None,
            now,
            -42,
            DayStart::default(),
            &TZ,
            None,
            |_| false,
        )
        .unwrap();
        assert_eq!(clamped_res.day_offset, -7);
        assert!(!clamped_res.is_today);
        assert_eq!(clamped_res.day, date!(2026 - 12 - 22));
    }
}
