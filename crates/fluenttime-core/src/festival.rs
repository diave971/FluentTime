//! 节日与纪念日提示：元旦、春节、用户生日、10 月 24 日程序员节、使用周年。
//!
//! 这里只做纯日期判断，不碰数据库和配置：生日来自 `config.rituals.birthday`（`MM-DD`，用
//! [`parse_birthday`] 解析），安装日期来自 `Db::installed_at`（调用方换成本地日期）。

use time::{Date, Month};

/// 春节（农历正月初一）的公历日期，2025–2035。表外的年份不触发春节彩蛋。
const SPRING_FESTIVAL: [(i32, u8, u8); 11] = [
    (2025, 1, 29),
    (2026, 2, 17),
    (2027, 2, 6),
    (2028, 1, 26),
    (2029, 2, 13),
    (2030, 2, 3),
    (2031, 1, 23),
    (2032, 2, 11),
    (2033, 1, 31),
    (2034, 2, 19),
    (2035, 2, 8),
];

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum FestivalKind {
    /// 1 月 1 日
    NewYear,
    /// 春节（农历正月初一）
    SpringFestival,
    /// 用户生日
    Birthday,
    /// 10 月 24 日程序员节
    ProgrammerDay,
    /// 使用周年（安装日期的第 `years` 个周年）
    Anniversary { years: i32 },
}

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Festival {
    pub kind: FestivalKind,
    /// 保留字段（无吉祥物插画，统一空字符串）
    pub illustration: &'static str,
    /// 节日提示文案（2–3 条，简短中性）
    pub lines: Vec<String>,
}

impl Festival {
    /// 按种子挑一条文案（同一天用同一个种子，刷新时不跳来跳去）。
    pub fn line(&self, seed: u64) -> &str {
        if self.lines.is_empty() {
            return "";
        }
        &self.lines[(seed % self.lines.len() as u64) as usize]
    }
}

/// 今天是不是节日。同一天撞上多个节日时，按「生日 → 周年 → 元旦 → 春节 → 程序员节」取第一个。
///
/// - `birthday`：(月, 日)；2 月 29 日的生日在平年里提前到 2 月 28 日；
/// - `installed_at`：安装那天的本地日期；满一年及以上的那天才算周年（2 月 29 日同样处理）。
pub fn festival_for(
    date: Date,
    birthday: Option<(u8, u8)>,
    installed_at: Option<Date>,
) -> Option<Festival> {
    if let Some((m, d)) = birthday
        && same_day_of_year(date, m, d)
    {
        return Some(make(FestivalKind::Birthday));
    }
    if let Some(inst) = installed_at {
        let years = date.year() - inst.year();
        if years >= 1 && same_day_of_year(date, inst.month() as u8, inst.day()) {
            return Some(make(FestivalKind::Anniversary { years }));
        }
    }
    let (m, d) = (date.month() as u8, date.day());
    if (m, d) == (1, 1) {
        return Some(make(FestivalKind::NewYear));
    }
    if SPRING_FESTIVAL
        .iter()
        .any(|&(y, sm, sd)| y == date.year() && (sm, sd) == (m, d))
    {
        return Some(make(FestivalKind::SpringFestival));
    }
    if (m, d) == (10, 24) {
        return Some(make(FestivalKind::ProgrammerDay));
    }
    None
}

/// `date` 是不是每年的 (月, 日)；2 月 29 日在平年里算 2 月 28 日。
fn same_day_of_year(date: Date, month: u8, day: u8) -> bool {
    let (m, d) = (date.month() as u8, date.day());
    if (month, day) == (2, 29) && !time::util::is_leap_year(date.year()) {
        return (m, d) == (2, 28);
    }
    (m, d) == (month, day)
}

fn make(kind: FestivalKind) -> Festival {
    let lines: Vec<String> = match kind {
        FestivalKind::NewYear => strs(&[
            "元旦快乐，开启新一年的使用记录",
            "新年伊始，祝工作与生活顺心",
        ]),
        FestivalKind::SpringFestival => {
            strs(&["春节快乐，祝新春万事顺意", "新春佳节，注意合理安排休息时间"])
        }
        FestivalKind::Birthday => {
            strs(&["生日快乐，祝今天一切顺心", "生日快乐，愿新的一岁平安顺遂"])
        }
        FestivalKind::ProgrammerDay => strs(&["1024 程序员节快乐", "10 月 24 日，向专注创造致敬"]),
        FestivalKind::Anniversary { years } => vec![
            format!("FluentTime 已连续记录第 {years} 周年"),
            format!("本地屏幕使用记录已满 {years} 周年"),
        ],
    };
    Festival {
        kind,
        illustration: "",
        lines,
    }
}

fn strs(v: &[&str]) -> Vec<String> {
    v.iter().map(|s| (*s).to_string()).collect()
}

/// 解析配置里的生日 `MM-DD`（也接受 `M-D`）。不合法的日期返回 `None`；2 月 29 日合法。
pub fn parse_birthday(s: &str) -> Option<(u8, u8)> {
    let (m, d) = s.trim().split_once('-')?;
    let (m, d): (u8, u8) = (m.trim().parse().ok()?, d.trim().parse().ok()?);
    let month = Month::try_from(m).ok()?;
    // 用闰年判断天数上限，这样 2 月 29 日也算合法
    (d >= 1 && d <= time::util::days_in_month(month, 2024)).then_some((m, d))
}

/// 写回配置用的格式 `MM-DD`。
pub fn format_birthday(month: u8, day: u8) -> String {
    format!("{month:02}-{day:02}")
}

/// 某个月最多有几天（按闰年算，2 月是 29 天）；月份不合法时返回 31。设置页的「日」下拉用。
pub fn max_days_in_month(month: u8) -> u8 {
    Month::try_from(month).map_or(31, |m| time::util::days_in_month(m, 2024))
}

#[cfg(test)]
mod tests {
    use super::*;
    use time::macros::date;

    fn kind(d: Date, bd: Option<(u8, u8)>, inst: Option<Date>) -> Option<FestivalKind> {
        festival_for(d, bd, inst).map(|f| f.kind)
    }

    #[test]
    fn fixed_dates() {
        assert_eq!(
            kind(date!(2027 - 01 - 01), None, None),
            Some(FestivalKind::NewYear)
        );
        assert_eq!(
            kind(date!(2026 - 10 - 24), None, None),
            Some(FestivalKind::ProgrammerDay)
        );
        assert_eq!(kind(date!(2026 - 12 - 12), None, None), None);
        assert_eq!(kind(date!(2026 - 01 - 02), None, None), None);
    }

    #[test]
    fn spring_festival_table() {
        for (y, m, d) in SPRING_FESTIVAL {
            let dt = Date::from_calendar_date(y, Month::try_from(m).unwrap(), d).unwrap();
            assert_eq!(
                kind(dt, None, None),
                Some(FestivalKind::SpringFestival),
                "{dt}"
            );
        }
        assert_eq!(
            kind(date!(2026 - 02 - 17), None, None),
            Some(FestivalKind::SpringFestival)
        );
        assert_eq!(kind(date!(2026 - 02 - 18), None, None), None);
        // 表外年份不触发
        assert_eq!(kind(date!(2036 - 01 - 28), None, None), None);
    }

    #[test]
    fn birthday_and_leap_day() {
        assert_eq!(
            kind(date!(2026 - 05 - 20), Some((5, 20)), None),
            Some(FestivalKind::Birthday)
        );
        assert_eq!(kind(date!(2026 - 05 - 21), Some((5, 20)), None), None);
        // 2 月 29 日的生日：平年 2 月 28 日过，闰年还是 2 月 29 日
        assert_eq!(
            kind(date!(2027 - 02 - 28), Some((2, 29)), None),
            Some(FestivalKind::Birthday)
        );
        assert_eq!(kind(date!(2028 - 02 - 28), Some((2, 29)), None), None);
        assert_eq!(
            kind(date!(2028 - 02 - 29), Some((2, 29)), None),
            Some(FestivalKind::Birthday)
        );
    }

    #[test]
    fn anniversary() {
        let inst = Some(date!(2025 - 12 - 12));
        assert_eq!(
            kind(date!(2025 - 12 - 12), None, inst),
            None,
            "安装当天不算"
        );
        assert_eq!(
            kind(date!(2026 - 12 - 12), None, inst),
            Some(FestivalKind::Anniversary { years: 1 })
        );
        let f = festival_for(date!(2028 - 12 - 12), None, inst).unwrap();
        assert_eq!(f.kind, FestivalKind::Anniversary { years: 3 });
        assert!(f.lines.iter().any(|l| l.contains('3')));
        assert!(f.illustration.is_empty());
    }

    #[test]
    fn priority_birthday_first() {
        // 生日撞上元旦：生日优先；周年撞上程序员节：周年优先
        assert_eq!(
            kind(date!(2027 - 01 - 01), Some((1, 1)), None),
            Some(FestivalKind::Birthday)
        );
        assert_eq!(
            kind(date!(2027 - 10 - 24), None, Some(date!(2026 - 10 - 24))),
            Some(FestivalKind::Anniversary { years: 1 })
        );
    }

    #[test]
    fn lines_are_short_and_varied() {
        let all = [
            festival_for(date!(2027 - 01 - 01), None, None).unwrap(),
            festival_for(date!(2027 - 02 - 06), None, None).unwrap(),
            festival_for(date!(2026 - 05 - 20), Some((5, 20)), None).unwrap(),
            festival_for(date!(2027 - 10 - 24), None, None).unwrap(),
            festival_for(date!(2028 - 12 - 12), None, Some(date!(2025 - 12 - 12))).unwrap(),
        ];
        for f in all {
            assert!(f.illustration.is_empty());
            assert!((2..=3).contains(&f.lines.len()));
            for l in &f.lines {
                assert!(l.chars().count() <= 24, "{l}");
                for forbidden in ["波波", "bobo", "Echo", "我们", "啦", "～", "！"] {
                    assert!(
                        !l.contains(forbidden),
                        "包含旧文案或拟人词 {forbidden:?}：{l}"
                    );
                }
            }
            assert_ne!(f.line(0), f.line(1));
        }
    }

    #[test]
    fn birthday_parse_format() {
        assert_eq!(parse_birthday("05-20"), Some((5, 20)));
        assert_eq!(parse_birthday(" 2-29 "), Some((2, 29)));
        assert_eq!(parse_birthday("02-30"), None);
        assert_eq!(parse_birthday("13-01"), None);
        assert_eq!(parse_birthday("00-10"), None);
        assert_eq!(parse_birthday("abc"), None);
        assert_eq!(format_birthday(5, 3), "05-03");
        assert_eq!(parse_birthday(&format_birthday(12, 31)), Some((12, 31)));
        assert_eq!(max_days_in_month(2), 29);
        assert_eq!(max_days_in_month(4), 30);
        assert_eq!(max_days_in_month(0), 31);
    }
}
