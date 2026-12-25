//! 时段问候语、每日摘要与周期报告总结句。
//!
//! 语气规范：简洁、客观、中性，无拟人说教与感叹评判，只陈述客观使用数据。

use time::Date;

use super::{format_amount, format_duration, pick_fun, stable_index};
use crate::daytime::{TimeZone, local_hour};
use crate::model::InputCounts;

/// 一天里的时段，用于决定问候语与时段文案。
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, serde::Serialize, serde::Deserialize)]
pub enum TimeOfDay {
    /// 5:00–11:00
    Morning,
    /// 11:00–13:00
    Noon,
    /// 13:00–18:00
    Afternoon,
    /// 18:00–23:00
    Evening,
    /// 23:00–5:00
    LateNight,
}

impl TimeOfDay {
    pub fn from_hour(hour: u8) -> Self {
        match hour {
            5..=10 => TimeOfDay::Morning,
            11..=12 => TimeOfDay::Noon,
            13..=17 => TimeOfDay::Afternoon,
            18..=22 => TimeOfDay::Evening,
            _ => TimeOfDay::LateNight,
        }
    }

    pub fn at(ts: i64, tz: &dyn TimeZone) -> Self {
        Self::from_hour(local_hour(ts, tz))
    }

    /// 主页标题的问候语。
    pub fn greeting(self) -> &'static str {
        match self {
            TimeOfDay::Morning => "早上好",
            TimeOfDay::Noon => "中午好",
            TimeOfDay::Afternoon => "下午好",
            TimeOfDay::Evening => "晚上好",
            TimeOfDay::LateNight => "夜深了",
        }
    }

    fn salt(self) -> u64 {
        self as u64 + 100
    }
}

/// 问候语（按本地时间）。
pub fn greeting(ts: i64, tz: &dyn TimeZone) -> &'static str {
    TimeOfDay::at(ts, tz).greeting()
}

/// 累计记录天数摘要。
pub fn days_together_line(days: i64) -> String {
    if days <= 1 {
        "开始本地记录的第 1 天".to_string()
    } else {
        format!("已累计记录第 {days} 天")
    }
}

/// 每日摘要上下文。
#[derive(Debug, Clone, Default, PartialEq, Eq)]
pub struct DailyContext {
    /// 逻辑日（决定选哪一句）
    pub day: Option<Date>,
    pub screen_secs: i64,
    pub input: InputCounts,
    /// 最常用应用的名字
    pub top_app: Option<String>,
    pub days_together: i64,
}

const MORNING_EMPTY: &[&str] = &["新的一天已开始记录", "今日尚无活跃使用记录"];
const NOON_LINES: &[&str] = &["已进入午间时段", "午间时段，注意适时休息"];
const EVENING_LINES: &[&str] = &["已进入晚间时段", "晚间时段，注意合理安排休息"];
const LATE_LINES: &[&str] = &["当前为深夜时段", "已进入深夜时段，注意合理作息"];

/// 每日摘要句：根据时段与当日数据，按「日期 + 时段」稳定地生成一句客观摘要。
pub fn daily_summary_line(ctx: &DailyContext, tod: TimeOfDay) -> String {
    let day = ctx.day.unwrap_or(Date::MIN);
    let mut pool: Vec<String> = Vec::new();
    let has_data = ctx.screen_secs > 0 || !ctx.input.is_zero();
    match tod {
        TimeOfDay::LateNight => pool.extend(LATE_LINES.iter().map(|s| s.to_string())),
        TimeOfDay::Morning if !has_data => {
            pool.extend(MORNING_EMPTY.iter().map(|s| s.to_string()));
        }
        TimeOfDay::Noon => pool.extend(NOON_LINES.iter().map(|s| s.to_string())),
        TimeOfDay::Evening => pool.extend(EVENING_LINES.iter().map(|s| s.to_string())),
        _ => {}
    }
    if has_data {
        if let Some(fun) = pick_fun(&ctx.input, ctx.screen_secs, day) {
            pool.push(fun);
        }
        if let Some(app) = ctx.top_app.as_deref().filter(|a| !a.is_empty()) {
            pool.push(format!("今日使用时长最长的是 {app}"));
        }
        if ctx.screen_secs >= 60 {
            pool.push(format!(
                "今日累计屏幕使用 {}",
                format_duration(ctx.screen_secs)
            ));
        }
    }
    if ctx.days_together > 1 && ctx.days_together % 100 == 0 {
        // 整百天优先
        return format!("已累计记录第 {} 天", ctx.days_together);
    }
    if pool.is_empty() {
        pool.push("后台统计运行中".to_string());
    }
    let i = stable_index(day, tod.salt(), pool.len());
    pool.swap_remove(i)
}

/// 报告周期（周报 / 月报 / 年度总结）的称呼。
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, serde::Serialize, serde::Deserialize)]
pub enum Period {
    Week,
    Month,
    Year,
}

impl Period {
    pub fn noun(self) -> &'static str {
        match self {
            Period::Week => "本周",
            Period::Month => "本月",
            Period::Year => "今年",
        }
    }
}

/// 周期报告的总结句。只做客观陈述，不评判使用时长多少好坏。
pub fn report_summary_line(
    period: Period,
    total_secs: i64,
    input: &InputCounts,
    top_app: Option<&str>,
    seed_day: Date,
) -> String {
    let noun = period.noun();
    if total_secs <= 0 && input.is_zero() {
        return format!("{noun}暂无屏幕使用记录");
    }
    let mut pool = vec![format!(
        "{noun}累计屏幕使用 {}",
        format_duration(total_secs)
    )];
    if let Some(app) = top_app.filter(|a| !a.is_empty()) {
        pool.push(format!("{noun}最常使用的应用是 {app}"));
    }
    if input.keys > 0 {
        pool.push(format!(
            "{noun}按键总量约相当于 {} 页《小王子》",
            format_amount(super::book_pages(input.keys))
        ));
    }
    if input.mouse_mm > 0 {
        pool.push(format!(
            "{noun}鼠标移动距离约相当于操场 {} 圈",
            format_amount(super::track_laps(input.mouse_mm))
        ));
    }
    let i = stable_index(seed_day, 200 + period as u64, pool.len());
    pool.swap_remove(i)
}
