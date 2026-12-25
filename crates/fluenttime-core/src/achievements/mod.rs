//! 成就（PRODUCT 2.6）：规则写在代码里的静态表 [`ACHIEVEMENTS`]，daemon 每次落盘后调用 [`evaluate`] 增量评估。
//!
//! - 进度和解锁时间存在 `achievement` 表（`progress`、`unlocked_at`）；已解锁的不会重复解锁；
//! - 评估用到的游标存在 `meta["achievements.state"]`（JSON），删除全部数据时一起清掉；
//! - 徽章墙用 [`list_with_progress`]；隐藏成就未解锁时名字和描述显示为「???」。

mod celebrate;
mod eval;

pub use celebrate::{
    META_CELEBRATE, clear_pending_celebrations, pending_celebrations, push_pending_celebrations,
};
pub use eval::{META_STATE, evaluate};

use rusqlite::{Connection, OptionalExtension};

use crate::db::Result;

#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, serde::Serialize, serde::Deserialize)]
pub enum AchievementKind {
    /// 累计型：数字慢慢攒到目标
    Cumulative,
    /// 时刻型：某个时刻发生过一次
    Moment,
    /// 习惯型：一段时间里保持某种状态
    Habit,
    /// 隐藏型：解锁时才揭晓
    Hidden,
}

impl AchievementKind {
    pub fn label(self) -> &'static str {
        match self {
            AchievementKind::Cumulative => "累计",
            AchievementKind::Moment => "时刻",
            AchievementKind::Habit => "习惯",
            AchievementKind::Hidden => "隐藏",
        }
    }
}

/// 判定规则（内部用）。
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub(crate) enum Rule {
    /// 第一次评估就解锁
    FirstRun,
    TotalKeys,
    TotalClicks,
    TotalScroll,
    /// 鼠标累计米数
    MouseMeters,
    /// 某个快捷键的累计次数
    Shortcut(&'static str),
    /// 两个快捷键都达到目标（进度取较小的那个）
    ShortcutPair(&'static str, &'static str),
    /// 本地时间 `[from, to)`（时）有使用
    UsedBetween(u8, u8),
    /// 本地时间 `[from, to)`（时）开机
    BootBetween(u8, u8),
    /// 单个应用连续专注的分钟数
    FlowMinutes,
    /// 某个工作日的屏幕时长在 (0, 1 小时)
    LightWeekday,
    DaysTogether,
    /// 连续有使用记录的天数
    DayStreak,
    /// 在某个日历日（月, 日）使用过
    UsedOnDate(u8, u8),
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct AchievementDef {
    /// 稳定 id（存进数据库，不要改）
    pub id: &'static str,
    pub name: &'static str,
    pub description: &'static str,
    pub kind: AchievementKind,
    /// 目标值（时刻型 / 隐藏型多为 1）
    pub target: i64,
    /// 进度的单位（「次」「米」「天」「分钟」），界面显示「12,345 / 1,000,000 次」
    pub unit: &'static str,
    /// 保留字段（无吉祥物插画，统一空字符串）
    pub illustration: &'static str,
    pub(crate) rule: Rule,
}

#[allow(clippy::too_many_arguments)]
const fn def(
    id: &'static str,
    name: &'static str,
    description: &'static str,
    kind: AchievementKind,
    target: i64,
    unit: &'static str,
    illustration: &'static str,
    rule: Rule,
) -> AchievementDef {
    AchievementDef {
        id,
        name,
        description,
        kind,
        target,
        unit,
        illustration,
        rule,
    }
}

use AchievementKind::{Cumulative as C, Habit as H, Hidden as X, Moment as M};

/// 成就定义表（id 持久化于 SQLite `achievement` 表，保持向后兼容不变）。
#[rustfmt::skip]
pub const ACHIEVEMENTS: &[AchievementDef] = &[
    def("first_echo", "初次记录", "首次启动 FluentTime 并开始统计", M, 1, "次", "", Rule::FirstRun),
    def("keys_1m", "百万敲击", "累计键盘敲击达到 100 万次", C, 1_000_000, "次", "", Rule::TotalKeys),
    def("marathon", "马拉松里程", "鼠标累计移动达到 42.195 km", C, 42_195, "米", "", Rule::MouseMeters),
    def("undo_master", "高频撤销", "Ctrl+Z 累计触发 1 万次", C, 10_000, "次", "", Rule::Shortcut("Ctrl+Z")),
    def("copy_paste", "高频剪贴", "Ctrl+C 与 Ctrl+V 各累计触发 1 万次", C, 10_000, "次", "", Rule::ShortcutPair("Ctrl+C", "Ctrl+V")),
    def("night_owl", "深夜时段", "凌晨 3:00 后仍有活跃记录", M, 1, "次", "", Rule::UsedBetween(3, 5)),
    def("early_bird", "清晨启动", "早晨 6:00 前启动设备", M, 1, "次", "", Rule::BootBetween(4, 6)),
    def("flow", "深度专注", "单个应用连续专注达到 2 小时", H, 120, "分钟", "", Rule::FlowMinutes),
    def("digital_detox", "轻度工作日", "某个工作日活跃时长少于 1 小时", H, 1, "天", "", Rule::LightWeekday),
    def("old_friend", "年度记录", "累计记录跨度达到 365 天", C, 365, "天", "", Rule::DaysTogether),
    def("programmer_day", "1024 纪念", "在 10 月 24 日有活跃使用记录", X, 1, "次", "", Rule::UsedOnDate(10, 24)),
    // —— 补充成就
    def("keys_10k", "万次敲击", "累计键盘敲击达到 1 万次", C, 10_000, "次", "", Rule::TotalKeys),
    def("first_lap", "四百米里程", "鼠标累计移动达到 400 米", C, 400, "米", "", Rule::MouseMeters),
    def("hundred_days", "百日记录", "累计记录跨度达到 100 天", C, 100, "天", "", Rule::DaysTogether),
    def("scroll_100k", "十万滚轮", "鼠标滚轮累计滚动 10 万格", C, 100_000, "格", "", Rule::TotalScroll),
    def("clicks_100k", "十万点击", "鼠标累计点击 10 万次", C, 100_000, "次", "", Rule::TotalClicks),
    def("save_often", "高频保存", "Ctrl+S 累计触发 1000 次", C, 1_000, "次", "", Rule::Shortcut("Ctrl+S")),
    def("week_streak", "连续一周", "连续 7 天保持使用记录", H, 7, "天", "", Rule::DayStreak),
    def("time_travel", "标签恢复", "使用 Ctrl+Shift+T 恢复标签页 100 次", X, 100, "次", "", Rule::Shortcut("Ctrl+Shift+T")),
    def("new_year", "元旦记录", "在 1 月 1 日有活跃使用记录", X, 1, "次", "", Rule::UsedOnDate(1, 1)),
];

pub fn find(id: &str) -> Option<&'static AchievementDef> {
    ACHIEVEMENTS.iter().find(|a| a.id == id)
}

/// 刚刚解锁的成就（daemon 据此弹 Toast，UI 下次打开时播放庆祝动画）。
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Unlocked {
    pub def: &'static AchievementDef,
    pub unlocked_at: i64,
}

/// 徽章墙的一格。
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct AchievementStatus {
    pub def: &'static AchievementDef,
    /// 已夹到 `[0, target]`
    pub progress: i64,
    pub unlocked_at: Option<i64>,
}

impl AchievementStatus {
    pub fn is_unlocked(&self) -> bool {
        self.unlocked_at.is_some()
    }

    /// 0–1
    pub fn fraction(&self) -> f64 {
        if self.is_unlocked() {
            return 1.0;
        }
        (self.progress as f64 / self.def.target.max(1) as f64).clamp(0.0, 1.0)
    }

    fn masked(&self) -> bool {
        self.def.kind == AchievementKind::Hidden && !self.is_unlocked()
    }

    /// 界面上显示的名字（隐藏成就未解锁时是「???」）。
    pub fn shown_name(&self) -> &'static str {
        if self.masked() { "???" } else { self.def.name }
    }

    pub fn shown_description(&self) -> &'static str {
        if self.masked() {
            "达成后显示详情"
        } else {
            self.def.description
        }
    }
}

/// 读一个成就的 (progress, unlocked_at)。
pub(crate) fn read_row(conn: &Connection, id: &str) -> Result<Option<(i64, Option<i64>)>> {
    Ok(conn
        .query_row(
            "SELECT COALESCE(progress, 0), unlocked_at FROM achievement WHERE id = ?1",
            [id],
            |r| Ok((r.get(0)?, r.get(1)?)),
        )
        .optional()?)
}

/// 徽章墙：全部成就（按静态表顺序）+ 进度 + 解锁时间。
pub fn list_with_progress(conn: &Connection) -> Result<Vec<AchievementStatus>> {
    // 主页入口和成就墙都会读全表。一次读取同一份快照，避免每次切页逐枚查询。
    let mut stmt =
        conn.prepare("SELECT id, COALESCE(progress, 0), unlocked_at FROM achievement")?;
    let saved = stmt
        .query_map([], |row| {
            Ok((
                row.get::<_, String>(0)?,
                (row.get::<_, i64>(1)?, row.get(2)?),
            ))
        })?
        .collect::<rusqlite::Result<std::collections::HashMap<_, _>>>()?;
    Ok(ACHIEVEMENTS
        .iter()
        .map(|def| {
            let (progress, unlocked_at) = saved.get(def.id).copied().unwrap_or_default();
            AchievementStatus {
                def,
                progress: progress.clamp(0, def.target),
                unlocked_at,
            }
        })
        .collect())
}

/// 最近解锁的 `n` 个（主页入口卡片用），新的在前。
pub fn recent_unlocked(conn: &Connection, n: usize) -> Result<Vec<Unlocked>> {
    let mut v: Vec<Unlocked> = list_with_progress(conn)?
        .into_iter()
        .filter_map(|s| {
            s.unlocked_at.map(|t| Unlocked {
                def: s.def,
                unlocked_at: t,
            })
        })
        .collect();
    v.sort_by_key(|u| std::cmp::Reverse(u.unlocked_at));
    v.truncate(n);
    Ok(v)
}

#[cfg(test)]
mod tests;
