//! 多语言（6 种语言）区域解析与日期/数值/时长格式化工具。
//!
//! 本模块保持纯 Rust、零 Win32 依赖，确保所有核心逻辑与单测均可离线运行。

use time::{Date, Weekday};

use crate::config::Language;

/// 已解析的目标界面语言（不含 `System` 占位态）。
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, Default)]
pub enum Locale {
    #[default]
    ZhCn,
    ZhTw,
    EnUs,
    JaJp,
    KoKr,
    RuRu,
}

impl Locale {
    pub const ALL: [Locale; 6] = [
        Locale::ZhCn,
        Locale::ZhTw,
        Locale::EnUs,
        Locale::JaJp,
        Locale::KoKr,
        Locale::RuRu,
    ];

    pub fn as_str(self) -> &'static str {
        match self {
            Locale::ZhCn => "zh-CN",
            Locale::ZhTw => "zh-TW",
            Locale::EnUs => "en-US",
            Locale::JaJp => "ja-JP",
            Locale::KoKr => "ko-KR",
            Locale::RuRu => "ru-RU",
        }
    }

    /// 从 BCP-47 / POSIX 语言标签解析目标区域。
    pub fn from_lang_tag(tag: &str) -> Locale {
        let cleaned = tag
            .trim()
            .split(['.', '@'])
            .next()
            .unwrap_or("")
            .to_ascii_lowercase()
            .replace('_', "-");
        if cleaned.starts_with("zh") {
            if cleaned.contains("hant")
                || cleaned.contains("-tw")
                || cleaned.contains("-hk")
                || cleaned.contains("-mo")
            {
                Locale::ZhTw
            } else {
                Locale::ZhCn
            }
        } else if cleaned.starts_with("ja") {
            Locale::JaJp
        } else if cleaned.starts_with("ko") {
            Locale::KoKr
        } else if cleaned.starts_with("ru") {
            Locale::RuRu
        } else {
            Locale::EnUs
        }
    }

    /// 从 Windows `LANGID`（如 `GetUserDefaultUILanguage()` 返回值）解析目标区域。
    pub fn from_win32_lang_id(lang_id: u16) -> Locale {
        let primary = lang_id & 0x03FF;
        let sublang = lang_id >> 10;
        match primary {
            0x04 => match sublang {
                // SUBLANG_CHINESE_TRADITIONAL (0x01), HONGKONG (0x03), MACAU (0x05)
                0x01 | 0x03 | 0x05 => Locale::ZhTw,
                _ => Locale::ZhCn,
            },
            0x11 => Locale::JaJp,
            0x12 => Locale::KoKr,
            0x19 => Locale::RuRu,
            _ => Locale::EnUs,
        }
    }

    /// 结合显式配置与已检测的系统语言解析最终区域。
    pub fn resolve_with_system(lang: Language, system: Locale) -> Locale {
        match lang {
            Language::System => system,
            Language::ZhCn => Locale::ZhCn,
            Language::ZhTw => Locale::ZhTw,
            Language::EnUs => Locale::EnUs,
            Language::JaJp => Locale::JaJp,
            Language::KoKr => Locale::KoKr,
            Language::RuRu => Locale::RuRu,
        }
    }

    /// 读取环境变量中的语言提示（用于非 Windows 环境与离线测试）；未设置时默认 `ZhCn`。
    pub fn from_env() -> Locale {
        for key in ["FLUENTTIME_LANG", "LC_ALL", "LANG"] {
            if let Ok(val) = std::env::var(key) {
                let trimmed = val.trim();
                if !trimmed.is_empty()
                    && !trimmed.eq_ignore_ascii_case("c")
                    && !trimmed.eq_ignore_ascii_case("posix")
                {
                    return Self::from_lang_tag(trimmed);
                }
            }
        }
        Locale::ZhCn
    }

    /// 解析语言配置（`System` 时通过环境变量回退，默认 `ZhCn`）。
    pub fn resolve(lang: Language) -> Locale {
        Self::resolve_with_system(lang, Self::from_env())
    }
}

fn format_grouped_int(n: i64, sep: char) -> String {
    let digits = n.unsigned_abs().to_string();
    let mut out = String::with_capacity(digits.len() + digits.len() / 3 + 1);
    for (i, c) in digits.chars().enumerate() {
        if i > 0 && (digits.len() - i).is_multiple_of(3) {
            out.push(sep);
        }
        out.push(c);
    }
    if n < 0 { format!("-{out}") } else { out }
}

fn trim_dot_zero(s: String) -> String {
    s.strip_suffix(".0").map(str::to_string).unwrap_or(s)
}

/// 将秒数换算为展示用整分钟：`secs < 60` 保持为 0（维持「不到 1 分钟」/`0分` 契约），
/// `secs >= 60` 采用四舍五入 `(secs + 30) / 60`。
#[inline]
fn rounded_minutes(secs: i64) -> i64 {
    if secs < 60 {
        0
    } else {
        secs.saturating_add(30) / 60
    }
}

/// 完整时长格式化：如 `3 小时 12 分` / `3h 12m` / `3時間12分` / `3시간 12분` / `3 ч 12 мин`。
pub fn format_duration_in(secs: i64, locale: Locale) -> String {
    let mins = rounded_minutes(secs);
    let (h, m) = (mins / 60, mins % 60);
    match locale {
        Locale::ZhCn => match (h, m) {
            (0, 0) => "不到 1 分钟".to_string(),
            (0, m) => format!("{m} 分钟"),
            (h, 0) => format!("{h} 小时"),
            (h, m) => format!("{h} 小时 {m} 分"),
        },
        Locale::ZhTw => match (h, m) {
            (0, 0) => "不到 1 分鐘".to_string(),
            (0, m) => format!("{m} 分鐘"),
            (h, 0) => format!("{h} 小時"),
            (h, m) => format!("{h} 小時 {m} 分"),
        },
        Locale::EnUs => match (h, m) {
            (0, 0) => "< 1 min".to_string(),
            (0, m) => format!("{m} min"),
            (h, 0) => format!("{h}h"),
            (h, m) => format!("{h}h {m}m"),
        },
        Locale::JaJp => match (h, m) {
            (0, 0) => "1分未満".to_string(),
            (0, m) => format!("{m}分"),
            (h, 0) => format!("{h}時間"),
            (h, m) => format!("{h}時間{m}分"),
        },
        Locale::KoKr => match (h, m) {
            (0, 0) => "1분 미만".to_string(),
            (0, m) => format!("{m}분"),
            (h, 0) => format!("{h}시간"),
            (h, m) => format!("{h}시간 {m}분"),
        },
        Locale::RuRu => match (h, m) {
            (0, 0) => "< 1 мин".to_string(),
            (0, m) => format!("{m} мин"),
            (h, 0) => format!("{h} ч"),
            (h, m) => format!("{h} ч {m} мин"),
        },
    }
}

/// 零时长占位文本（用于空报告卡片）。
pub fn format_zero_duration_in(locale: Locale) -> &'static str {
    match locale {
        Locale::ZhCn => "0 分钟",
        Locale::ZhTw => "0 分鐘",
        Locale::EnUs => "0 min",
        Locale::JaJp => "0分",
        Locale::KoKr => "0분",
        Locale::RuRu => "0 мин",
    }
}

/// 紧凑时长格式化（托盘提示与菜单）：如 `3小时12分` / `3h 12m` / `3 ч 12 мин`。
pub fn format_short_duration_in(secs: i64, locale: Locale) -> String {
    let mins = rounded_minutes(secs);
    let (h, m) = (mins / 60, mins % 60);
    match locale {
        Locale::ZhCn => {
            if h > 0 {
                format!("{h}小时{m}分")
            } else {
                format!("{m}分")
            }
        }
        Locale::ZhTw => {
            if h > 0 {
                format!("{h}小時{m}分")
            } else {
                format!("{m}分")
            }
        }
        Locale::EnUs => {
            if h > 0 {
                format!("{h}h {m}m")
            } else {
                format!("{m}m")
            }
        }
        Locale::JaJp => {
            if h > 0 {
                format!("{h}時間{m}分")
            } else {
                format!("{m}分")
            }
        }
        Locale::KoKr => {
            if h > 0 {
                format!("{h}시간 {m}분")
            } else {
                format!("{m}분")
            }
        }
        Locale::RuRu => {
            if h > 0 {
                format!("{h} ч {m} мин")
            } else {
                format!("{m} мин")
            }
        }
    }
}

/// 计数格式化：按语言习惯分组与缩略。
pub fn format_count_in(n: i64, locale: Locale) -> String {
    if n.abs() >= 1_000_000 {
        return match locale {
            Locale::ZhCn => {
                let w = trim_dot_zero(format!("{:.1}", n as f64 / 10_000.0));
                format!("{w} 万")
            }
            Locale::ZhTw => {
                let w = trim_dot_zero(format!("{:.1}", n as f64 / 10_000.0));
                format!("{w} 萬")
            }
            Locale::JaJp => {
                let w = trim_dot_zero(format!("{:.1}", n as f64 / 10_000.0));
                format!("{w}万")
            }
            Locale::KoKr => {
                let w = trim_dot_zero(format!("{:.1}", n as f64 / 10_000.0));
                format!("{w}만")
            }
            Locale::EnUs => {
                let m = trim_dot_zero(format!("{:.1}", n as f64 / 1_000_000.0));
                format!("{m}M")
            }
            Locale::RuRu => {
                let m = trim_dot_zero(format!("{:.1}", n as f64 / 1_000_000.0));
                format!("{m} млн")
            }
        };
    }
    let sep = if locale == Locale::RuRu { ' ' } else { ',' };
    format_grouped_int(n, sep)
}

/// 换算数值格式化：< 10 保留一位小数（去 `.0`），≥ 1 万按语言单位缩略。
pub fn format_amount_in(v: f64, locale: Locale) -> String {
    let v = if v.is_finite() { v.max(0.0) } else { 0.0 };
    if v < 10.0 {
        return trim_dot_zero(format!("{:.1}", v));
    }
    if v < 10_000.0 {
        return match locale {
            Locale::EnUs => format_grouped_int(v.round() as i64, ','),
            Locale::RuRu => format_grouped_int(v.round() as i64, ' '),
            _ => format!("{}", v.round() as i64),
        };
    }
    match locale {
        Locale::ZhCn => {
            let w = trim_dot_zero(format!("{:.1}", v / 10_000.0));
            format!("{w} 万")
        }
        Locale::ZhTw => {
            let w = trim_dot_zero(format!("{:.1}", v / 10_000.0));
            format!("{w} 萬")
        }
        Locale::JaJp => {
            let w = trim_dot_zero(format!("{:.1}", v / 10_000.0));
            format!("{w}万")
        }
        Locale::KoKr => {
            let w = trim_dot_zero(format!("{:.1}", v / 10_000.0));
            format!("{w}만")
        }
        Locale::EnUs => {
            if v >= 1_000_000.0 {
                let m = trim_dot_zero(format!("{:.1}", v / 1_000_000.0));
                format!("{m}M")
            } else {
                let k = trim_dot_zero(format!("{:.1}", v / 1_000.0));
                format!("{k}K")
            }
        }
        Locale::RuRu => {
            if v >= 1_000_000.0 {
                let m = trim_dot_zero(format!("{:.1}", v / 1_000_000.0));
                format!("{m} млн")
            } else {
                let k = trim_dot_zero(format!("{:.1}", v / 1_000.0));
                format!("{k} тыс.")
            }
        }
    }
}

/// 距离（毫米）格式化：`820 m` / `1.3 km`（俄语 `820 м` / `1.3 км`）。
pub fn format_distance_in(mm: i64, locale: Locale) -> String {
    let m = mm.max(0) as f64 / 1000.0;
    let (unit_m, unit_km) = if locale == Locale::RuRu {
        ("м", "км")
    } else {
        ("m", "km")
    };
    if m < 1000.0 {
        format!("{} {unit_m}", m.round() as i64)
    } else {
        let s = trim_dot_zero(format!("{:.1}", m / 1000.0));
        format!("{s} {unit_km}")
    }
}

/// 星期简写。
pub fn weekday_short(w: Weekday, locale: Locale) -> &'static str {
    match locale {
        Locale::ZhCn => match w {
            Weekday::Monday => "周一",
            Weekday::Tuesday => "周二",
            Weekday::Wednesday => "周三",
            Weekday::Thursday => "周四",
            Weekday::Friday => "周五",
            Weekday::Saturday => "周六",
            Weekday::Sunday => "周日",
        },
        Locale::ZhTw => match w {
            Weekday::Monday => "週一",
            Weekday::Tuesday => "週二",
            Weekday::Wednesday => "週三",
            Weekday::Thursday => "週四",
            Weekday::Friday => "週五",
            Weekday::Saturday => "週六",
            Weekday::Sunday => "週日",
        },
        Locale::EnUs => match w {
            Weekday::Monday => "Mon",
            Weekday::Tuesday => "Tue",
            Weekday::Wednesday => "Wed",
            Weekday::Thursday => "Thu",
            Weekday::Friday => "Fri",
            Weekday::Saturday => "Sat",
            Weekday::Sunday => "Sun",
        },
        Locale::JaJp => match w {
            Weekday::Monday => "月",
            Weekday::Tuesday => "火",
            Weekday::Wednesday => "水",
            Weekday::Thursday => "木",
            Weekday::Friday => "金",
            Weekday::Saturday => "土",
            Weekday::Sunday => "日",
        },
        Locale::KoKr => match w {
            Weekday::Monday => "월",
            Weekday::Tuesday => "화",
            Weekday::Wednesday => "수",
            Weekday::Thursday => "목",
            Weekday::Friday => "금",
            Weekday::Saturday => "토",
            Weekday::Sunday => "일",
        },
        Locale::RuRu => match w {
            Weekday::Monday => "Пн",
            Weekday::Tuesday => "Вт",
            Weekday::Wednesday => "Ср",
            Weekday::Thursday => "Чт",
            Weekday::Friday => "Пт",
            Weekday::Saturday => "Сб",
            Weekday::Sunday => "Вс",
        },
    }
}

fn en_month_short(month: u8) -> &'static str {
    match month {
        1 => "Jan",
        2 => "Feb",
        3 => "Mar",
        4 => "Apr",
        5 => "May",
        6 => "Jun",
        7 => "Jul",
        8 => "Aug",
        9 => "Sep",
        10 => "Oct",
        11 => "Nov",
        12 => "Dec",
        _ => "",
    }
}

fn en_month_full(month: u8) -> &'static str {
    match month {
        1 => "January",
        2 => "February",
        3 => "March",
        4 => "April",
        5 => "May",
        6 => "June",
        7 => "July",
        8 => "August",
        9 => "September",
        10 => "October",
        11 => "November",
        12 => "December",
        _ => "",
    }
}

fn ru_month_short(month: u8) -> &'static str {
    match month {
        1 => "янв.",
        2 => "фев.",
        3 => "мар.",
        4 => "апр.",
        5 => "мая",
        6 => "июн.",
        7 => "июл.",
        8 => "авг.",
        9 => "сен.",
        10 => "окт.",
        11 => "ноя.",
        12 => "дек.",
        _ => "",
    }
}

fn ru_month_axis(month: u8) -> &'static str {
    match month {
        1 => "Янв",
        2 => "Фев",
        3 => "Мар",
        4 => "Апр",
        5 => "Май",
        6 => "Июн",
        7 => "Июл",
        8 => "Авг",
        9 => "Сен",
        10 => "Окт",
        11 => "Ноя",
        12 => "Дек",
        _ => "",
    }
}

fn ru_month_full(month: u8) -> &'static str {
    match month {
        1 => "Январь",
        2 => "Февраль",
        3 => "Март",
        4 => "Апрель",
        5 => "Май",
        6 => "Июнь",
        7 => "Июль",
        8 => "Август",
        9 => "Сентябрь",
        10 => "Октябрь",
        11 => "Ноябрь",
        12 => "Декабрь",
        _ => "",
    }
}

/// 坐标轴单月简写（年度报告 12 个月柱状图用）。
pub fn format_month_axis(month: u8, locale: Locale) -> String {
    match locale {
        Locale::ZhCn | Locale::ZhTw | Locale::JaJp => format!("{month}月"),
        Locale::KoKr => format!("{month}월"),
        Locale::EnUs => en_month_short(month).to_string(),
        Locale::RuRu => ru_month_axis(month).to_string(),
    }
}

/// 月日格式化：如 `12 月 20 日` / `Dec 20` / `12月20日` / `12월 20일` / `20 дек.`。
pub fn format_month_day(d: Date, locale: Locale) -> String {
    let m = u8::from(d.month());
    let day = d.day();
    match locale {
        Locale::ZhCn | Locale::ZhTw => format!("{m} 月 {day} 日"),
        Locale::EnUs => format!("{} {day}", en_month_short(m)),
        Locale::JaJp => format!("{m}月{day}日"),
        Locale::KoKr => format!("{m}월 {day}일"),
        Locale::RuRu => format!("{day} {}", ru_month_short(m)),
    }
}

/// 年月格式化：如 `2026 年 12 月` / `December 2026` / `2026年12月` / `2026년 12월` / `Декабрь 2026`。
pub fn format_year_month(year: i32, month: u8, locale: Locale) -> String {
    match locale {
        Locale::ZhCn | Locale::ZhTw => format!("{year} 年 {month} 月"),
        Locale::EnUs => format!("{} {year}", en_month_full(month)),
        Locale::JaJp => format!("{year}年{month}月"),
        Locale::KoKr => format!("{year}년 {month}월"),
        Locale::RuRu => format!("{} {year}", ru_month_full(month)),
    }
}

/// 完整日期格式化：如 `2026 年 12 月 20 日` / `Dec 20, 2026` / `2026年12月20日` / `2026년 12월 20일` / `20 дек. 2026`。
pub fn format_full_date(d: Date, locale: Locale) -> String {
    let year = d.year();
    let m = u8::from(d.month());
    let day = d.day();
    match locale {
        Locale::ZhCn | Locale::ZhTw => format!("{year} 年 {m} 月 {day} 日"),
        Locale::EnUs => format!("{} {day}, {year}", en_month_short(m)),
        Locale::JaJp => format!("{year}年{m}月{day}日"),
        Locale::KoKr => format!("{year}년 {m}월 {day}일"),
        Locale::RuRu => format!("{day} {} {year}", ru_month_short(m)),
    }
}

/// 日期与星期：如 `12 月 20 日 · 周日` / `Sun, Dec 20` / `12月20日 (日)` / `12월 20일 (일)` / `Вс, 20 дек.`。
pub fn format_date_with_weekday(d: Date, locale: Locale) -> String {
    let wd = weekday_short(d.weekday(), locale);
    let md = format_month_day(d, locale);
    match locale {
        Locale::ZhCn | Locale::ZhTw => format!("{md} · {wd}"),
        Locale::EnUs | Locale::RuRu => format!("{wd}, {md}"),
        Locale::JaJp | Locale::KoKr => format!("{md} ({wd})"),
    }
}

/// 日期范围：如 `12 月 7 日 – 12 月 13 日` / `Dec 7 – Dec 13`。
pub fn format_date_range(a: Date, b: Date, locale: Locale) -> String {
    format!(
        "{} – {}",
        format_month_day(a, locale),
        format_month_day(b, locale)
    )
}

#[cfg(test)]
mod tests {
    use super::*;
    use time::macros::date;

    #[test]
    fn lang_tag_and_win32_lang_id_resolution() {
        assert_eq!(Locale::from_lang_tag("zh-CN"), Locale::ZhCn);
        assert_eq!(Locale::from_lang_tag("zh_SG.UTF-8"), Locale::ZhCn);
        assert_eq!(Locale::from_lang_tag("zh-TW"), Locale::ZhTw);
        assert_eq!(Locale::from_lang_tag("zh-HK"), Locale::ZhTw);
        assert_eq!(Locale::from_lang_tag("zh-Hant-MO"), Locale::ZhTw);
        assert_eq!(Locale::from_lang_tag("ja-JP"), Locale::JaJp);
        assert_eq!(Locale::from_lang_tag("ko_KR"), Locale::KoKr);
        assert_eq!(Locale::from_lang_tag("ru-RU"), Locale::RuRu);
        assert_eq!(Locale::from_lang_tag("en-US"), Locale::EnUs);
        assert_eq!(Locale::from_lang_tag("de-DE"), Locale::EnUs);

        // Win32 LANGID: MAKELANGID(primary, sub) = (sub << 10) | primary
        assert_eq!(Locale::from_win32_lang_id(0x0804), Locale::ZhCn); // zh-CN
        assert_eq!(Locale::from_win32_lang_id(0x0404), Locale::ZhTw); // zh-TW
        assert_eq!(Locale::from_win32_lang_id(0x0C04), Locale::ZhTw); // zh-HK
        assert_eq!(Locale::from_win32_lang_id(0x1404), Locale::ZhTw); // zh-MO
        assert_eq!(Locale::from_win32_lang_id(0x0411), Locale::JaJp); // ja-JP
        assert_eq!(Locale::from_win32_lang_id(0x0412), Locale::KoKr); // ko-KR
        assert_eq!(Locale::from_win32_lang_id(0x0419), Locale::RuRu); // ru-RU
        assert_eq!(Locale::from_win32_lang_id(0x0409), Locale::EnUs); // en-US
        assert_eq!(Locale::from_win32_lang_id(0x0407), Locale::EnUs); // de-DE -> fallback en-US

        assert_eq!(
            Locale::resolve_with_system(Language::System, Locale::KoKr),
            Locale::KoKr
        );
        assert_eq!(
            Locale::resolve_with_system(Language::RuRu, Locale::ZhCn),
            Locale::RuRu
        );
    }

    #[test]
    fn formatters_cover_all_six_locales() {
        let d1 = date!(2026 - 12 - 07);
        let d2 = date!(2026 - 12 - 13);
        for loc in Locale::ALL {
            assert!(!format_duration_in(0, loc).is_empty());
            assert!(!format_duration_in(45 * 60, loc).is_empty());
            assert!(!format_duration_in(3 * 3600, loc).is_empty());
            assert!(!format_duration_in(3 * 3600 + 12 * 60, loc).is_empty());
            assert!(!format_short_duration_in(0, loc).is_empty());
            assert!(!format_short_duration_in(3 * 3600 + 12 * 60, loc).is_empty());
            assert!(!format_count_in(12_345, loc).is_empty());
            assert!(!format_count_in(1_234_567, loc).is_empty());
            assert!(!format_amount_in(25_000.0, loc).is_empty());
            assert!(!format_distance_in(820_000, loc).is_empty());
            assert!(!format_distance_in(1_300_000, loc).is_empty());
            assert!(!weekday_short(Weekday::Monday, loc).is_empty());
            assert!(!format_month_day(d1, loc).is_empty());
            assert!(!format_year_month(2026, 12, loc).is_empty());
            assert!(!format_full_date(d1, loc).is_empty());
            assert!(!format_date_with_weekday(d1, loc).is_empty());
            assert!(!format_date_range(d1, d2, loc).is_empty());
            assert!(!format_month_axis(12, loc).is_empty());
        }
        assert_eq!(
            format_duration_in(3 * 3600 + 12 * 60, Locale::EnUs),
            "3h 12m"
        );
        assert_eq!(
            format_duration_in(3 * 3600 + 12 * 60, Locale::JaJp),
            "3時間12分"
        );
        assert_eq!(
            format_duration_in(3 * 3600 + 12 * 60, Locale::KoKr),
            "3시간 12분"
        );
        assert_eq!(
            format_duration_in(3 * 3600 + 12 * 60, Locale::RuRu),
            "3 ч 12 мин"
        );
        assert_eq!(format_distance_in(1_300_000, Locale::RuRu), "1.3 км");
    }

    #[test]
    fn duration_rounding_preserves_sub_minute_contract_and_rounds_at_least_one_minute() {
        // secs < 60 严格保持原有契约（mins = 0）
        for s in [-10, 0, 1, 30, 59] {
            assert_eq!(format_duration_in(s, Locale::ZhCn), "不到 1 分钟");
            assert_eq!(format_duration_in(s, Locale::EnUs), "< 1 min");
            assert_eq!(format_short_duration_in(s, Locale::ZhCn), "0分");
            assert_eq!(format_short_duration_in(s, Locale::EnUs), "0m");
        }

        // secs >= 60 四舍五入：(secs + 30) / 60
        assert_eq!(format_duration_in(60, Locale::ZhCn), "1 分钟");
        assert_eq!(format_short_duration_in(60, Locale::ZhCn), "1分");
        assert_eq!(format_duration_in(89, Locale::ZhCn), "1 分钟");
        assert_eq!(format_short_duration_in(89, Locale::ZhCn), "1分");
        assert_eq!(format_duration_in(90, Locale::ZhCn), "2 分钟");
        assert_eq!(format_short_duration_in(90, Locale::ZhCn), "2分");
        assert_eq!(format_duration_in(237, Locale::ZhCn), "4 分钟");
        assert_eq!(format_short_duration_in(237, Locale::ZhCn), "4分");
        assert_eq!(format_duration_in(237, Locale::EnUs), "4 min");
        assert_eq!(format_short_duration_in(237, Locale::EnUs), "4m");
        assert_eq!(format_duration_in(3570, Locale::ZhCn), "1 小时");
        assert_eq!(format_short_duration_in(3570, Locale::ZhCn), "1小时0分");
        assert_eq!(format_duration_in(4089, Locale::ZhCn), "1 小时 8 分");
        assert_eq!(format_short_duration_in(4089, Locale::ZhCn), "1小时8分");
    }
}
