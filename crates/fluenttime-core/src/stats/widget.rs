//! Windows 11 小组件专用统计汇总（纯逻辑、零 Win32 依赖、可 100% 脱机单测）。
//!
//! 聚合逻辑严格留在 Rust 核心：
//! - 今日屏幕时长 + 昨日同时刻中性环比（与主页统计口径完全一致）
//! - 今日键鼠活跃计数（只计总数，不存按键内容）
//! - Top 5 应用排行与占比
//! - 近 7 日滚动趋势（`today - 6 ..= today`，避免周一出现 6 天空白柱）
//! - 合并守护进程内存中的 `LiveDelta` 未落盘增量

use rusqlite::Connection;
use time::{Date, Duration};

use crate::daytime::{self, DayStart, TimeZone};
use crate::db::Result;
use crate::ipc::LiveDelta;
use crate::model::{AppId, DaySummary, InputCounts, TimeRange};
use crate::stats;

/// 小组件 Top 应用上限。
pub const WIDGET_TOP_APPS_LIMIT: usize = 5;

/// 小组件趋势天数（含今日共 7 天）。
pub const WIDGET_TREND_DAYS: usize = 7;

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

#[derive(Debug, Clone, PartialEq)]
pub struct WidgetRawSummary {
    pub day: Date,
    pub range: TimeRange,
    pub screen_secs: i64,
    pub yesterday_same_time_secs: Option<i64>,
    pub delta_secs: Option<i64>,
    pub input: InputCounts,
    pub top_apps: Vec<WidgetAppUsage>,
    pub trend_7d: Vec<WidgetDayPoint>,
}

/// 生成小组件所需的原始统计数据。
/// `conn` 为 `None`（例如首次安装尚未产生数据库）时返回全 0 且完整的 7 日骨架。
pub fn widget_summary(
    conn: Option<&Connection>,
    now: i64,
    start: DayStart,
    tz: &dyn TimeZone,
    delta: Option<&LiveDelta>,
) -> Result<WidgetRawSummary> {
    let effective_now = delta.map_or(now, |d| d.now.max(now));
    let today = daytime::logical_day(effective_now, start, tz);
    let today_range = TimeRange::from(daytime::day_range(today, start, tz));

    let rolling_days: Vec<Date> = (0..WIDGET_TREND_DAYS)
        .rev()
        .map(|offset| today - Duration::days(offset as i64))
        .collect();

    let (mut summary, yesterday_same_time_secs, mut trend_secs) = if let Some(c) = conn {
        let s = stats::day_summary(c, today, start, tz)?;

        let unflushed = |r: TimeRange| delta.map_or(0, |d| d.focus_secs_in(r));
        let yday = TimeRange::from(daytime::day_range(daytime::prev_day(today), start, tz));
        let yfull = stats::screen_secs(c, yday)? + unflushed(yday);
        let y_same = if yfull > 0 {
            let elapsed = (effective_now - s.range.start).clamp(0, yday.len());
            let same = TimeRange::new(yday.start, yday.start + elapsed);
            Some(stats::screen_secs(c, same)? + unflushed(same))
        } else {
            None
        };

        let totals = stats::daily_totals(c, &rolling_days, start, tz)?;
        let secs: Vec<(Date, TimeRange, i64)> = totals
            .into_iter()
            .map(|t| (t.day, t.range, t.secs))
            .collect();
        (s, y_same, secs)
    } else {
        let empty = DaySummary {
            day: today,
            range: today_range,
            screen_secs: 0,
            timeline: Vec::new(),
            apps: Vec::new(),
            input: InputCounts::default(),
            week: Vec::new(),
        };
        let secs: Vec<(Date, TimeRange, i64)> = rolling_days
            .iter()
            .map(|&d| (d, TimeRange::from(daytime::day_range(d, start, tz)), 0))
            .collect();
        (empty, None, secs)
    };

    if let Some(d) = delta {
        d.merge_into(&mut summary);
        for (_, range, secs) in &mut trend_secs {
            *secs += d.focus_secs_in(*range);
        }
    }

    let total_app_secs: i64 = summary.apps.iter().map(|a| a.secs).sum();
    let top_apps: Vec<WidgetAppUsage> = summary
        .top_apps(WIDGET_TOP_APPS_LIMIT)
        .iter()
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

    let max_trend_secs = trend_secs.iter().map(|(_, _, s)| *s).max().unwrap_or(0);
    let trend_7d: Vec<WidgetDayPoint> = trend_secs
        .into_iter()
        .map(|(day, _, secs)| WidgetDayPoint {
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

    let delta_secs = yesterday_same_time_secs.map(|y| summary.screen_secs - y);

    Ok(WidgetRawSummary {
        day: today,
        range: summary.range,
        screen_secs: summary.screen_secs,
        yesterday_same_time_secs,
        delta_secs,
        input: summary.input,
        top_apps,
        trend_7d,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::Db;
    use crate::daytime::FixedOffset;
    use crate::model::{FlushBatch, FocusSpan, InputMinute, NewApp};
    use time::macros::{date, datetime};

    const TZ: FixedOffset = FixedOffset(8 * 3600);

    fn local(dt: time::PrimitiveDateTime) -> i64 {
        dt.assume_offset(time::UtcOffset::from_hms(8, 0, 0).unwrap())
            .unix_timestamp()
    }

    #[test]
    fn empty_db_returns_zeroed_rolling_seven_days() {
        let now = local(datetime!(2026-12-29 14:30));
        let res = widget_summary(None, now, DayStart::default(), &TZ, None).unwrap();
        assert_eq!(res.day, date!(2026 - 12 - 29));
        assert_eq!(res.screen_secs, 0);
        assert_eq!(res.yesterday_same_time_secs, None);
        assert_eq!(res.delta_secs, None);
        assert!(res.top_apps.is_empty());
        assert_eq!(res.trend_7d.len(), 7);
        assert_eq!(res.trend_7d[0].day, date!(2026 - 12 - 23));
        assert_eq!(res.trend_7d[6].day, date!(2026 - 12 - 29));
        assert!(res.trend_7d[6].is_today);
        assert!(res.trend_7d[..6].iter().all(|d| !d.is_today && d.secs == 0 && d.ratio == 0.0));
    }

    #[test]
    fn aggregates_top5_rolling_7d_delta_and_live_delta() {
        let mut db = Db::open_in_memory().unwrap();
        let mut apps = Vec::new();
        for name in ["a.exe", "b.exe", "c.exe", "d.exe", "e.exe", "f.exe", "excluded.exe"] {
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
        db.set_app_excluded(apps[6], true).unwrap();

        let span = |app_id, s, e| FocusSpan {
            app_id,
            start_ts: local(s),
            end_ts: local(e),
        };

        db.write_batch(&FlushBatch {
            focus: vec![
                // 3 天前：120 分钟（7 日最高）
                span(apps[0], datetime!(2026-12-26 10:00), datetime!(2026-12-26 12:00)),
                // 昨天 09:00-10:00（同时刻前 60 分钟）+ 18:00-19:00（晚于今日当前时刻 15:00）
                span(apps[0], datetime!(2026-12-28 09:00), datetime!(2026-12-28 10:00)),
                span(apps[1], datetime!(2026-12-28 18:00), datetime!(2026-12-28 19:00)),
                // 今日：6 个正常应用 + 1 个排除应用
                span(apps[0], datetime!(2026-12-29 09:00), datetime!(2026-12-29 09:30)), // 30m
                span(apps[1], datetime!(2026-12-29 09:30), datetime!(2026-12-29 09:55)), // 25m
                span(apps[2], datetime!(2026-12-29 10:00), datetime!(2026-12-29 10:20)), // 20m
                span(apps[3], datetime!(2026-12-29 10:20), datetime!(2026-12-29 10:35)), // 15m
                span(apps[4], datetime!(2026-12-29 10:35), datetime!(2026-12-29 10:45)), // 10m
                span(apps[5], datetime!(2026-12-29 10:45), datetime!(2026-12-29 10:50)), // 5m (第 6 名被截断)
                span(apps[6], datetime!(2026-12-29 11:00), datetime!(2026-12-29 12:00)), // 排除
            ],
            input: vec![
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
                    app_id: apps[6], // 排除应用不计入
                    counts: InputCounts {
                        keys: 9999,
                        ..Default::default()
                    },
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
            focus: vec![span(
                apps[0],
                datetime!(2026-12-29 14:45),
                datetime!(2026-12-29 15:00),
            )], // +15m -> apps[0] 合计 45m，今日合计 120m
            input: vec![InputMinute {
                minute_ts: local(datetime!(2026-12-29 14:50)),
                app_id: apps[0],
                counts: InputCounts {
                    keys: 120,
                    lclick: 15,
                    mouse_mm: 3_000,
                    ..Default::default()
                },
            }],
            ..Default::default()
        };

        let res = widget_summary(Some(db.conn()), now, DayStart::default(), &TZ, Some(&delta))
            .unwrap();

        assert_eq!(res.day, date!(2026 - 12 - 29));
        // 今日合计：105m (DB) + 15m (LiveDelta) = 120m = 7200s
        assert_eq!(res.screen_secs, 120 * 60);
        // 昨日同时刻（04:00..15:00）仅含 09:00-10:00 的 60m
        assert_eq!(res.yesterday_same_time_secs, Some(60 * 60));
        assert_eq!(res.delta_secs, Some(60 * 60));

        // 键鼠合计含 LiveDelta，不含 excluded 应用
        assert_eq!(res.input.keys, 620);
        assert_eq!(res.input.clicks(), 120);
        assert_eq!(res.input.mouse_mm, 15_000);

        // Top 5 排序与截断
        assert_eq!(res.top_apps.len(), 5);
        assert_eq!(res.top_apps[0].app_id, apps[0]);
        assert_eq!(res.top_apps[0].secs, 45 * 60);
        assert!((res.top_apps[0].share - (45.0 / 120.0)).abs() < 1e-6);
        assert_eq!(res.top_apps[4].app_id, apps[4]);
        assert_eq!(res.top_apps[4].secs, 10 * 60);

        // 7 日滚动趋势：12-23..=12-29，12-26 (120m) 与 12-29 (120m) 同为峰值 ratio=1.0
        assert_eq!(res.trend_7d.len(), 7);
        assert_eq!(res.trend_7d[3].day, date!(2026 - 12 - 26));
        assert_eq!(res.trend_7d[3].secs, 120 * 60);
        assert!((res.trend_7d[3].ratio - 1.0).abs() < 1e-6);
        assert_eq!(res.trend_7d[5].day, date!(2026 - 12 - 28));
        assert_eq!(res.trend_7d[5].secs, 120 * 60); // 昨日全天 120m
        assert_eq!(res.trend_7d[6].day, date!(2026 - 12 - 29));
        assert_eq!(res.trend_7d[6].secs, 120 * 60);
        assert!(res.trend_7d[6].is_today);
        assert!((res.trend_7d[6].ratio - 1.0).abs() < 1e-6);
    }

    #[test]
    fn custom_day_start_before_boundary_maps_to_previous_logical_day() {
        let now = local(datetime!(2026-12-29 02:30));
        // 逻辑日从 04:00 开始，02:30 仍属 2026-12-28
        let res = widget_summary(None, now, DayStart { hour: 4, minute: 0 }, &TZ, None).unwrap();
        assert_eq!(res.day, date!(2026 - 12 - 28));
        assert_eq!(res.trend_7d[6].day, date!(2026 - 12 - 28));
        assert!(res.trend_7d[6].is_today);
    }
}
