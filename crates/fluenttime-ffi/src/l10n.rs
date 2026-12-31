//! FFI 命令层的 6 语言本地化格式化与提示文案。

use std::path::Path;

use fluenttime_core::config::{Config, KeyboardLayout};
use fluenttime_core::convert;
use fluenttime_core::daytime::{self, TimeZone};
use fluenttime_core::i18n::{
    Locale, format_amount_in, format_count_in, format_distance_in, format_duration_in,
    format_full_date, format_month_day, format_year_month,
};
use fluenttime_core::model::InputCounts;
use fluenttime_core::notifications as nk;
use fluenttime_core::{paths, stats};
use time::Date;
use windows_sys::Win32::Globalization::GetUserDefaultUILanguage;

/// 获取系统 UI 语言（若设置了 `FLUENTTIME_LANG` 环境变量则优先使用，便于离线单测）。
pub fn system_locale() -> Locale {
    if let Ok(val) = std::env::var("FLUENTTIME_LANG") {
        let trimmed = val.trim();
        if !trimmed.is_empty() {
            return Locale::from_lang_tag(trimmed);
        }
    }
    let lang_id = unsafe { GetUserDefaultUILanguage() };
    Locale::from_win32_lang_id(lang_id)
}

/// 结合配置文件与系统 UI 语言解析当前生效区域。
pub fn resolve_locale(cfg: &Config) -> Locale {
    Locale::resolve_with_system(cfg.appearance.language, system_locale())
}

/// 从数据目录读取配置并解析当前区域。
pub fn resolve_locale_for_dir(data_dir: &Path) -> Locale {
    let cfg = Config::load_or_default(&data_dir.join(paths::CONFIG_FILE));
    resolve_locale(&cfg)
}

pub fn format_clock_hhmm(ts: i64, tz: &dyn TimeZone) -> String {
    let secs = daytime::local_secs_of_day(ts, tz);
    format!("{:02}:{:02}", secs / 3600, (secs % 3600) / 60)
}

pub fn notification_kind_meta(kind: &str, locale: Locale) -> (&'static str, &'static str) {
    match kind {
        nk::KIND_SEDENTARY => (
            "health",
            match locale {
                Locale::ZhCn => "久坐提醒",
                Locale::ZhTw => "久坐提醒",
                Locale::EnUs => "Break reminder",
                Locale::JaJp => "休憩リマインダー",
                Locale::KoKr => "휴식 알림",
                Locale::RuRu => "Напоминание о перерыве",
            },
        ),
        nk::KIND_EYE => (
            "health",
            match locale {
                Locale::ZhCn => "护眼提醒",
                Locale::ZhTw => "護眼提醒",
                Locale::EnUs => "Eye care",
                Locale::JaJp => "目の休憩",
                Locale::KoKr => "눈 휴식 알림",
                Locale::RuRu => "Отдых для глаз",
            },
        ),
        nk::KIND_LATE_NIGHT => (
            "health",
            match locale {
                Locale::ZhCn => "深夜提醒",
                Locale::ZhTw => "深夜提醒",
                Locale::EnUs => "Late night",
                Locale::JaJp => "深夜リマインダー",
                Locale::KoKr => "심야 알림",
                Locale::RuRu => "Позднее время",
            },
        ),
        nk::KIND_APP_LIMIT => (
            "app_limit",
            match locale {
                Locale::ZhCn => "应用限额",
                Locale::ZhTw => "應用程式限額",
                Locale::EnUs => "App limit",
                Locale::JaJp => "アプリ上限",
                Locale::KoKr => "앱 사용 한도",
                Locale::RuRu => "Лимит приложения",
            },
        ),
        nk::KIND_MORNING => (
            "ritual",
            match locale {
                Locale::ZhCn => "早安概览",
                Locale::ZhTw => "早安概覽",
                Locale::EnUs => "Morning brief",
                Locale::JaJp => "朝のサマリー",
                Locale::KoKr => "아침 요약",
                Locale::RuRu => "Утренняя сводка",
            },
        ),
        nk::KIND_WRAP_UP => (
            "ritual",
            match locale {
                Locale::ZhCn => "收工总结",
                Locale::ZhTw => "收工總結",
                Locale::EnUs => "Daily wrap-up",
                Locale::JaJp => "一日のまとめ",
                Locale::KoKr => "하루 마무리",
                Locale::RuRu => "Итоги дня",
            },
        ),
        nk::KIND_WELCOME => (
            "ritual",
            match locale {
                Locale::ZhCn => "欢迎指引",
                Locale::ZhTw => "歡迎指引",
                Locale::EnUs => "Welcome",
                Locale::JaJp => "ようこそ",
                Locale::KoKr => "시작 안내",
                Locale::RuRu => "Приветствие",
            },
        ),
        nk::KIND_MILESTONE => (
            "milestone",
            match locale {
                Locale::ZhCn => "里程碑",
                Locale::ZhTw => "里程碑",
                Locale::EnUs => "Milestone",
                Locale::JaJp => "マイルストーン",
                Locale::KoKr => "마일스톤",
                Locale::RuRu => "Веха",
            },
        ),
        nk::KIND_ACHIEVEMENT => (
            "milestone",
            match locale {
                Locale::ZhCn => "成就",
                Locale::ZhTw => "成就",
                Locale::EnUs => "Achievement",
                Locale::JaJp => "実績",
                Locale::KoKr => "업적",
                Locale::RuRu => "Достижение",
            },
        ),
        nk::KIND_TEST => (
            "system",
            match locale {
                Locale::ZhCn => "测试通知",
                Locale::ZhTw => "測試通知",
                Locale::EnUs => "Test notification",
                Locale::JaJp => "テスト通知",
                Locale::KoKr => "테스트 알림",
                Locale::RuRu => "Тестовое уведомление",
            },
        ),
        _ => (
            "system",
            match locale {
                Locale::ZhCn => "系统通知",
                Locale::ZhTw => "系統通知",
                Locale::EnUs => "System notice",
                Locale::JaJp => "システム通知",
                Locale::KoKr => "시스템 알림",
                Locale::RuRu => "Системное уведомление",
            },
        ),
    }
}

pub fn format_notification_time(
    ts: i64,
    today_local: Date,
    tz: &dyn TimeZone,
    locale: Locale,
) -> String {
    let d = daytime::local_date(ts, tz);
    let hhmm = format_clock_hhmm(ts, tz);
    if d == today_local {
        match locale {
            Locale::ZhCn | Locale::ZhTw => format!("今天 {hhmm}"),
            Locale::EnUs => format!("Today {hhmm}"),
            Locale::JaJp => format!("今日 {hhmm}"),
            Locale::KoKr => format!("오늘 {hhmm}"),
            Locale::RuRu => format!("Сегодня {hhmm}"),
        }
    } else if d == daytime::prev_day(today_local) {
        match locale {
            Locale::ZhCn | Locale::ZhTw => format!("昨天 {hhmm}"),
            Locale::EnUs => format!("Yesterday {hhmm}"),
            Locale::JaJp => format!("昨日 {hhmm}"),
            Locale::KoKr => format!("어제 {hhmm}"),
            Locale::RuRu => format!("Вчера {hhmm}"),
        }
    } else if d.year() == today_local.year() {
        format!("{} {hhmm}", format_month_day(d, locale))
    } else {
        format!("{} {hhmm}", format_full_date(d, locale))
    }
}

pub fn basis_label(mode: &str, is_current: bool, locale: Locale) -> &'static str {
    match (mode, is_current, locale) {
        ("week", true, Locale::ZhCn) => "上周同期",
        ("week", false, Locale::ZhCn) => "上周",
        ("month", true, Locale::ZhCn) => "上月同期",
        ("month", false, Locale::ZhCn) => "上月",
        ("year", _, Locale::ZhCn) => "去年",
        (_, true, Locale::ZhCn) => "昨日同期",
        (_, false, Locale::ZhCn) => "前一日",

        ("week", true, Locale::ZhTw) => "上週同期",
        ("week", false, Locale::ZhTw) => "上週",
        ("month", true, Locale::ZhTw) => "上月同期",
        ("month", false, Locale::ZhTw) => "上月",
        ("year", _, Locale::ZhTw) => "去年",
        (_, true, Locale::ZhTw) => "昨日同期",
        (_, false, Locale::ZhTw) => "前一日",

        ("week", true, Locale::EnUs) => "last week (same point)",
        ("week", false, Locale::EnUs) => "last week",
        ("month", true, Locale::EnUs) => "last month (same point)",
        ("month", false, Locale::EnUs) => "last month",
        ("year", _, Locale::EnUs) => "last year",
        (_, true, Locale::EnUs) => "yesterday (same time)",
        (_, false, Locale::EnUs) => "previous day",

        ("week", true, Locale::JaJp) => "先週同時期",
        ("week", false, Locale::JaJp) => "先週",
        ("month", true, Locale::JaJp) => "先月同時期",
        ("month", false, Locale::JaJp) => "先月",
        ("year", _, Locale::JaJp) => "昨年",
        (_, true, Locale::JaJp) => "昨日同時刻",
        (_, false, Locale::JaJp) => "前日",

        ("week", true, Locale::KoKr) => "지난주 동기간",
        ("week", false, Locale::KoKr) => "지난주",
        ("month", true, Locale::KoKr) => "지난달 동기간",
        ("month", false, Locale::KoKr) => "지난달",
        ("year", _, Locale::KoKr) => "작년",
        (_, true, Locale::KoKr) => "어제 같은 시각",
        (_, false, Locale::KoKr) => "전날",

        ("week", true, Locale::RuRu) => "прошлой неделей (к этому времени)",
        ("week", false, Locale::RuRu) => "прошлой неделей",
        ("month", true, Locale::RuRu) => "прошлым месяцем (к этому времени)",
        ("month", false, Locale::RuRu) => "прошлым месяцем",
        ("year", _, Locale::RuRu) => "прошлым годом",
        (_, true, Locale::RuRu) => "вчерашним днём (к этому времени)",
        (_, false, Locale::RuRu) => "предыдущим днём",
    }
}

pub fn format_delta_text(
    delta_secs: i64,
    prev_secs: i64,
    basis: &str,
    locale: Locale,
) -> Option<String> {
    if prev_secs <= 0 && delta_secs == 0 {
        return None;
    }
    if prev_secs <= 0 {
        return Some(match locale {
            Locale::ZhCn => format!("{basis}无记录"),
            Locale::ZhTw => format!("{basis}無記錄"),
            Locale::EnUs => format!("No data for {basis}"),
            Locale::JaJp => format!("{basis}の記録なし"),
            Locale::KoKr => format!("{basis} 기록 없음"),
            Locale::RuRu => format!("Нет данных за период: {basis}"),
        });
    }
    let mins = delta_secs.abs() / 60;
    if mins == 0 {
        return Some(match locale {
            Locale::ZhCn => format!("与{basis}基本持平"),
            Locale::ZhTw => format!("與{basis}基本持平"),
            Locale::EnUs => format!("About the same as {basis}"),
            Locale::JaJp => format!("{basis}とほぼ同じ"),
            Locale::KoKr => format!("{basis} 대비 비슷함"),
            Locale::RuRu => format!("Примерно как с {basis}"),
        });
    }
    let dur = format_duration_in(delta_secs.abs(), locale);
    let more = delta_secs > 0;
    Some(match locale {
        Locale::ZhCn => format!("较{basis}{} {dur}", if more { "多" } else { "少" }),
        Locale::ZhTw => format!("較{basis}{} {dur}", if more { "多" } else { "少" }),
        Locale::EnUs => format!("{dur} {} than {basis}", if more { "more" } else { "less" }),
        Locale::JaJp => format!("{basis}より {dur} {}", if more { "増加" } else { "減少" }),
        Locale::KoKr => format!("{basis} 대비 {dur} {}", if more { "증가" } else { "감소" }),
        Locale::RuRu => format!(
            "{} на {dur} по сравнению с {basis}",
            if more { "Больше" } else { "Меньше" }
        ),
    })
}

/// 主页趋势卡紧凑差值短文案（覆盖 6 种语言，无红绿好坏评判）。
pub fn format_delta_compact_text(delta_secs: i64, locale: Locale) -> String {
    let abs = delta_secs.abs();
    if abs < 60 {
        return match locale {
            Locale::ZhCn | Locale::ZhTw => "持平",
            Locale::EnUs => "Same",
            Locale::JaJp => "ほぼ同じ",
            Locale::KoKr => "비슷함",
            Locale::RuRu => "Без изм.",
        }
        .to_string();
    }
    let dur = fluenttime_core::i18n::format_short_duration_in(abs, locale);
    let more = delta_secs > 0;
    match locale {
        Locale::ZhCn | Locale::ZhTw => format!("{} {dur}", if more { "多" } else { "少" }),
        Locale::EnUs | Locale::JaJp | Locale::KoKr | Locale::RuRu => {
            format!("{}{dur}", if more { "+" } else { "-" })
        }
    }
}

pub fn format_count_delta_text(
    delta: i64,
    prev: i64,
    basis: &str,
    locale: Locale,
) -> Option<String> {
    if prev <= 0 && delta == 0 {
        return None;
    }
    if prev <= 0 {
        return Some(match locale {
            Locale::ZhCn => format!("{basis}无记录"),
            Locale::ZhTw => format!("{basis}無記錄"),
            Locale::EnUs => format!("No data for {basis}"),
            Locale::JaJp => format!("{basis}の記録なし"),
            Locale::KoKr => format!("{basis} 기록 없음"),
            Locale::RuRu => format!("Нет данных за период: {basis}"),
        });
    }
    if delta == 0 {
        return Some(match locale {
            Locale::ZhCn => format!("与{basis}持平"),
            Locale::ZhTw => format!("與{basis}持平"),
            Locale::EnUs => format!("Same as {basis}"),
            Locale::JaJp => format!("{basis}と同じ"),
            Locale::KoKr => format!("{basis}과 동일"),
            Locale::RuRu => format!("Столько же, как с {basis}"),
        });
    }
    let cnt = format_count_in(delta.abs(), locale);
    let more = delta > 0;
    Some(match locale {
        Locale::ZhCn => format!("较{basis}{} {cnt} 次", if more { "多" } else { "少" }),
        Locale::ZhTw => format!("較{basis}{} {cnt} 次", if more { "多" } else { "少" }),
        Locale::EnUs => format!("{}{cnt} vs {basis}", if more { "+" } else { "-" }),
        Locale::JaJp => format!("{basis}より {cnt} 回{}", if more { "増加" } else { "減少" }),
        Locale::KoKr => format!(
            "{basis} 대비 {cnt}회 {}",
            if more { "증가" } else { "감소" }
        ),
        Locale::RuRu => format!(
            "{}{cnt} по сравнению с {basis}",
            if more { "+" } else { "-" }
        ),
    })
}

pub fn format_distance_delta_text(
    delta_mm: i64,
    prev_mm: i64,
    basis: &str,
    locale: Locale,
) -> Option<String> {
    if prev_mm <= 0 && delta_mm == 0 {
        return None;
    }
    if prev_mm <= 0 {
        return Some(match locale {
            Locale::ZhCn => format!("{basis}无记录"),
            Locale::ZhTw => format!("{basis}無記錄"),
            Locale::EnUs => format!("No data for {basis}"),
            Locale::JaJp => format!("{basis}の記録なし"),
            Locale::KoKr => format!("{basis} 기록 없음"),
            Locale::RuRu => format!("Нет данных за период: {basis}"),
        });
    }
    if delta_mm.abs() < 1000 {
        return Some(match locale {
            Locale::ZhCn => format!("与{basis}基本持平"),
            Locale::ZhTw => format!("與{basis}基本持平"),
            Locale::EnUs => format!("About the same as {basis}"),
            Locale::JaJp => format!("{basis}とほぼ同じ"),
            Locale::KoKr => format!("{basis} 대비 비슷함"),
            Locale::RuRu => format!("Примерно как с {basis}"),
        });
    }
    let dist = format_distance_in(delta_mm.abs(), locale);
    let more = delta_mm > 0;
    Some(match locale {
        Locale::ZhCn => format!("较{basis}{} {dist}", if more { "多" } else { "少" }),
        Locale::ZhTw => format!("較{basis}{} {dist}", if more { "多" } else { "少" }),
        Locale::EnUs => format!("{dist} {} than {basis}", if more { "more" } else { "less" }),
        Locale::JaJp => format!("{basis}より {dist} {}", if more { "増加" } else { "減少" }),
        Locale::KoKr => format!("{basis} 대비 {dist} {}", if more { "증가" } else { "감소" }),
        Locale::RuRu => format!(
            "{} на {dist} по сравнению с {basis}",
            if more { "Больше" } else { "Меньше" }
        ),
    })
}

pub fn vk_label(vk: u16, locale: Locale) -> String {
    vk_label_for_layout(vk, locale, KeyboardLayout::Full104)
}

pub fn vk_label_for_layout(vk: u16, locale: Locale, layout: KeyboardLayout) -> String {
    if layout.is_jis() {
        match vk {
            0x14 => {
                return match locale {
                    Locale::ZhCn => "Caps Lock / 英数",
                    Locale::ZhTw => "Caps Lock / 英數",
                    Locale::JaJp => "Caps Lock / 英数",
                    Locale::KoKr => "Caps Lock / 영수",
                    Locale::RuRu => "Caps Lock (Eisu)",
                    Locale::EnUs => "Caps Lock (Eisu)",
                }
                .to_string();
            }
            0xBA => return ":".to_string(),
            0xBB => return ";".to_string(),
            0xC0 => return "@".to_string(),
            0xDC => return "¥".to_string(),
            0xDE => return "^".to_string(),
            0xE2 => return "\\".to_string(),
            _ => {}
        }
    }

    let (left, right, numpad, space) = match locale {
        Locale::ZhCn => ("左 ", "右 ", "小键盘 ", "空格"),
        Locale::ZhTw => ("左 ", "右 ", "數字鍵盤 ", "空白鍵"),
        Locale::EnUs => ("Left ", "Right ", "Numpad ", "Space"),
        Locale::JaJp => ("左 ", "右 ", "テンキー ", "Space"),
        Locale::KoKr => ("왼쪽 ", "오른쪽 ", "숫자패드 ", "Space"),
        Locale::RuRu => ("Левый ", "Правый ", "Num ", "Пробел"),
    };
    match vk {
        0x15 => match locale {
            Locale::KoKr => "한/영",
            Locale::JaJp => "かな",
            Locale::ZhCn => "韩/英",
            Locale::ZhTw => "韓/英",
            Locale::RuRu => "Хангыль / Кана",
            Locale::EnUs => "Hangul / Kana",
        }
        .to_string(),
        0x19 => match locale {
            Locale::KoKr => "한자",
            Locale::JaJp => "漢字",
            Locale::ZhCn => "汉字",
            Locale::ZhTw => "漢字",
            Locale::RuRu => "Ханча / Кандзи",
            Locale::EnUs => "Hanja / Kanji",
        }
        .to_string(),
        0x1C => match locale {
            Locale::JaJp => "変換",
            Locale::ZhCn => "转换",
            Locale::ZhTw => "轉換",
            Locale::KoKr => "변환",
            Locale::RuRu => "Преобр.",
            Locale::EnUs => "Convert",
        }
        .to_string(),
        0x1D => match locale {
            Locale::JaJp => "無変換",
            Locale::ZhCn => "无转换",
            Locale::ZhTw => "無轉換",
            Locale::KoKr => "무변환",
            Locale::RuRu => "Без преобр.",
            Locale::EnUs => "NonConvert",
        }
        .to_string(),
        0x20 => space.to_string(),
        0xA0 => format!("{left}Shift"),
        0xA1 => format!("{right}Shift"),
        0xA2 => format!("{left}Ctrl"),
        0xA3 => format!("{right}Ctrl"),
        0xA4 => format!("{left}Alt"),
        0xA5 => format!("{right}Alt"),
        0x5B => format!("{left}Win"),
        0x5C => format!("{right}Win"),
        0x60..=0x69 => format!("{numpad}{}", vk - 0x60),
        0x6A => format!("{numpad}*"),
        0x6B => format!("{numpad}+"),
        0x6D => format!("{numpad}-"),
        0x6E => format!("{numpad}."),
        0x6F => format!("{numpad}/"),
        0x90 => "Num Lock".to_string(),
        0x91 => "Scroll Lock".to_string(),
        0x13 => "Pause".to_string(),
        0xE2 => "<>".to_string(),
        0xE8 => format!("{numpad}Enter"),
        0xF0 => match locale {
            Locale::JaJp => "英数",
            Locale::ZhCn => "英数",
            Locale::ZhTw => "英數",
            Locale::KoKr => "영수",
            Locale::RuRu => "Алфавит",
            Locale::EnUs => "Alphanumeric",
        }
        .to_string(),
        0xF1 => match locale {
            Locale::JaJp => "カタカナ",
            Locale::ZhCn => "片假名",
            Locale::ZhTw => "片假名",
            Locale::KoKr => "가타카나",
            Locale::RuRu => "Катакана",
            Locale::EnUs => "Katakana",
        }
        .to_string(),
        0xF2 => match locale {
            Locale::JaJp => "ひらがな",
            Locale::ZhCn => "平假名",
            Locale::ZhTw => "平假名",
            Locale::KoKr => "히라가나",
            Locale::RuRu => "Хирагана",
            Locale::EnUs => "Hiragana",
        }
        .to_string(),
        0xF3 | 0xF4 => match locale {
            Locale::JaJp => "半角/全角",
            Locale::ZhCn => "半角/全角",
            Locale::ZhTw => "半形/全形",
            Locale::KoKr => "반각/전각",
            Locale::RuRu => "Полу/Полн.",
            Locale::EnUs => "Half/Full",
        }
        .to_string(),
        0xF5 => match locale {
            Locale::JaJp => "ローマ字",
            Locale::ZhCn => "罗马字",
            Locale::ZhTw => "羅馬字",
            Locale::KoKr => "로마자",
            Locale::RuRu => "Ромадзи",
            Locale::EnUs => "Roman",
        }
        .to_string(),
        _ => stats::vk_name(vk)
            .map(str::to_string)
            .unwrap_or_else(|| format!("VK 0x{vk:02X}")),
    }
}

pub fn format_last_flush_label(
    last_flush: Option<i64>,
    now: i64,
    locale: Locale,
) -> Option<String> {
    let ts = last_flush?;
    let diff = (now - ts).max(0);
    Some(if diff < 5 {
        match locale {
            Locale::ZhCn => "刚刚",
            Locale::ZhTw => "剛剛",
            Locale::EnUs => "Just now",
            Locale::JaJp => "たった今",
            Locale::KoKr => "방금 전",
            Locale::RuRu => "Только что",
        }
        .to_string()
    } else if diff < 60 {
        match locale {
            Locale::ZhCn | Locale::ZhTw => format!("{diff} 秒前"),
            Locale::EnUs => format!("{diff}s ago"),
            Locale::JaJp => format!("{diff} 秒前"),
            Locale::KoKr => format!("{diff}초 전"),
            Locale::RuRu => format!("{diff} сек. назад"),
        }
    } else if diff < 3600 {
        let m = diff / 60;
        match locale {
            Locale::ZhCn => format!("{m} 分钟前"),
            Locale::ZhTw => format!("{m} 分鐘前"),
            Locale::EnUs => format!("{m}m ago"),
            Locale::JaJp => format!("{m} 分前"),
            Locale::KoKr => format!("{m}분 전"),
            Locale::RuRu => format!("{m} мин. назад"),
        }
    } else {
        let h = diff / 3600;
        match locale {
            Locale::ZhCn => format!("{h} 小时前"),
            Locale::ZhTw => format!("{h} 小時前"),
            Locale::EnUs => format!("{h}h ago"),
            Locale::JaJp => format!("{h} 時間前"),
            Locale::KoKr => format!("{h}시간 전"),
            Locale::RuRu => format!("{h} ч. назад"),
        }
    })
}

pub fn safe_keys_convert_text(keys: i64, day: Date, locale: Locale) -> String {
    if keys <= 0 {
        return match locale {
            Locale::ZhCn => "暂无键盘敲击记录",
            Locale::ZhTw => "暫無鍵盤敲擊記錄",
            Locale::EnUs => "No keystrokes recorded yet",
            Locale::JaJp => "キー入力の記録はまだありません",
            Locale::KoKr => "기록된 키 입력이 아직 없습니다",
            Locale::RuRu => "Записей нажатий клавиш пока нет",
        }
        .to_string();
    }
    if keys >= 400 {
        convert::pick_keys_in(keys, day, locale)
    } else {
        let cnt = format_count_in(keys, locale);
        match locale {
            Locale::ZhCn => format!("累计敲击 {cnt} 次（仅计数，不记录内容）"),
            Locale::ZhTw => format!("累計敲擊 {cnt} 次（僅計數，不記錄內容）"),
            Locale::EnUs => format!("{cnt} keystrokes recorded (counts only, never content)"),
            Locale::JaJp => format!("累計 {cnt} 回入力（回数のみ記録、内容は非保存）"),
            Locale::KoKr => format!("누적 {cnt}회 입력 (횟수만 기록, 내용은 저장 안 함)"),
            Locale::RuRu => format!("Нажатий: {cnt} (учитывается только количество)"),
        }
    }
}

pub fn safe_mouse_convert_text(mouse_mm: i64, day: Date, locale: Locale) -> String {
    if mouse_mm <= 0 {
        return match locale {
            Locale::ZhCn => "暂无鼠标移动记录",
            Locale::ZhTw => "暫無滑鼠移動記錄",
            Locale::EnUs => "No mouse movement recorded yet",
            Locale::JaJp => "マウス移動の記録はまだありません",
            Locale::KoKr => "기록된 마우스 이동이 아직 없습니다",
            Locale::RuRu => "Записей движения мыши пока нет",
        }
        .to_string();
    }
    if mouse_mm >= 800_000 {
        convert::pick_mouse_in(mouse_mm, day, locale)
    } else if mouse_mm >= 400_000 {
        let laps = mouse_mm as f64 / 400_000.0;
        match locale {
            Locale::ZhCn => format!("约相当于绕 400 米标准操场 {laps:.1} 圈"),
            Locale::ZhTw => format!("約相當於繞 400 公尺標準操場 {laps:.1} 圈"),
            Locale::EnUs => format!("About {laps:.1} laps around a 400m track"),
            Locale::JaJp => format!("400m トラック約 {laps:.1} 周分に相当"),
            Locale::KoKr => format!("400m 트랙 약 {laps:.1}바퀴에 해당"),
            Locale::RuRu => format!("Примерно {laps:.1} кругов по дорожке 400 м"),
        }
    } else if mouse_mm >= 50_000 {
        let lanes = (mouse_mm as f64 / 50_000.0).max(1.0);
        match locale {
            Locale::ZhCn => format!("约相当于穿过 {lanes:.1} 条 50 米标准泳道"),
            Locale::ZhTw => format!("約相當於穿過 {lanes:.1} 條 50 公尺標準泳道"),
            Locale::EnUs => format!("About {lanes:.1} lengths of a 50m pool"),
            Locale::JaJp => format!("50m プール約 {lanes:.1} 往復分に相当"),
            Locale::KoKr => format!("50m 수영장 레인 약 {lanes:.1}개 길이에 해당"),
            Locale::RuRu => format!("Примерно {lanes:.1} дорожек бассейна 50 м"),
        }
    } else {
        let dist = format_distance_in(mouse_mm, locale);
        match locale {
            Locale::ZhCn => format!("桌面累计移动 {dist}"),
            Locale::ZhTw => format!("桌面累計移動 {dist}"),
            Locale::EnUs => format!("Moved {dist} across the desktop"),
            Locale::JaJp => format!("デスクトップ上の累計移動距離 {dist}"),
            Locale::KoKr => format!("데스크톱 누적 이동 거리 {dist}"),
            Locale::RuRu => format!("Пройдено курсором: {dist}"),
        }
    }
}

pub fn safe_scroll_convert_text(scroll: i64, day: Date, locale: Locale) -> String {
    if scroll <= 0 {
        return match locale {
            Locale::ZhCn => "暂无滚轮滚动记录",
            Locale::ZhTw => "暫無滾輪捲動記錄",
            Locale::EnUs => "No wheel scrolling recorded yet",
            Locale::JaJp => "ホイールスクロールの記録はまだありません",
            Locale::KoKr => "기록된 휠 스크롤이 아직 없습니다",
            Locale::RuRu => "Записей прокрутки пока нет",
        }
        .to_string();
    }
    if convert::scroll_floors(scroll) >= 0.5 {
        convert::pick_scroll_in(scroll, day, locale)
    } else {
        let cnt = format_count_in(scroll, locale);
        match locale {
            Locale::ZhCn => format!("滚轮累计滚动 {cnt} 格"),
            Locale::ZhTw => format!("滾輪累計捲動 {cnt} 格"),
            Locale::EnUs => format!("Scrolled {cnt} wheel notches"),
            Locale::JaJp => format!("ホイール累計 {cnt} ノッチ"),
            Locale::KoKr => format!("휠 누적 {cnt}칸 스크롤"),
            Locale::RuRu => format!("Прокрутка колёсиком: {cnt} дел."),
        }
    }
}

pub fn safe_clicks_convert_text(input: &InputCounts, locale: Locale) -> String {
    let total = input.clicks();
    if total <= 0 {
        return match locale {
            Locale::ZhCn => "暂无鼠标点击记录",
            Locale::ZhTw => "暫無滑鼠點擊記錄",
            Locale::EnUs => "No mouse clicks recorded yet",
            Locale::JaJp => "マウスクリックの記録はまだありません",
            Locale::KoKr => "기록된 마우스 클릭이 아직 없습니다",
            Locale::RuRu => "Записей кликов мышью пока нет",
        }
        .to_string();
    }
    let l_pct = ((input.lclick.max(0) * 100) as f64 / total as f64).round() as i64;
    let r_pct = ((input.rclick.max(0) * 100) as f64 / total as f64).round() as i64;
    if input.scroll > 0 {
        let floors = convert::scroll_floors(input.scroll);
        if floors >= 0.5 {
            let f_txt = format_amount_in(floors, locale);
            return match locale {
                Locale::ZhCn => format!("左键 {l_pct}% · 右键 {r_pct}% · 滚轮约 {f_txt} 层楼高"),
                Locale::ZhTw => format!("左鍵 {l_pct}% · 右鍵 {r_pct}% · 滾輪約 {f_txt} 層樓高"),
                Locale::EnUs => format!("Left {l_pct}% · Right {r_pct}% · Scroll ~{f_txt} floors"),
                Locale::JaJp => format!("左 {l_pct}% · 右 {r_pct}% · スクロール約 {f_txt} 階分"),
                Locale::KoKr => format!("좌클릭 {l_pct}% · 우클릭 {r_pct}% · 휠 약 {f_txt}층"),
                Locale::RuRu => format!("ЛКМ {l_pct}% · ПКМ {r_pct}% · Прокрутка ~{f_txt} эт."),
            };
        }
        let s_cnt = format_count_in(input.scroll, locale);
        return match locale {
            Locale::ZhCn => format!("左键 {l_pct}% · 右键 {r_pct}% · 滚轮 {s_cnt} 格"),
            Locale::ZhTw => format!("左鍵 {l_pct}% · 右鍵 {r_pct}% · 滾輪 {s_cnt} 格"),
            Locale::EnUs => format!("Left {l_pct}% · Right {r_pct}% · {s_cnt} scroll notches"),
            Locale::JaJp => format!("左 {l_pct}% · 右 {r_pct}% · スクロール {s_cnt} ノッチ"),
            Locale::KoKr => format!("좌클릭 {l_pct}% · 우클릭 {r_pct}% · 휠 {s_cnt}칸"),
            Locale::RuRu => format!("ЛКМ {l_pct}% · ПКМ {r_pct}% · Прокрутка {s_cnt}"),
        };
    }
    match locale {
        Locale::ZhCn => format!("左键 {l_pct}% · 右键 {r_pct}%"),
        Locale::ZhTw => format!("左鍵 {l_pct}% · 右鍵 {r_pct}%"),
        Locale::EnUs => format!("Left {l_pct}% · Right {r_pct}%"),
        Locale::JaJp => format!("左 {l_pct}% · 右 {r_pct}%"),
        Locale::KoKr => format!("좌클릭 {l_pct}% · 우클릭 {r_pct}%"),
        Locale::RuRu => format!("ЛКМ {l_pct}% · ПКМ {r_pct}%"),
    }
}

pub fn pause_status_text(
    paused_until: Option<i64>,
    now: i64,
    tz: &dyn TimeZone,
    locale: Locale,
) -> String {
    let Some(until) = paused_until else {
        return match locale {
            Locale::ZhCn => "正在记录",
            Locale::ZhTw => "正在記錄",
            Locale::EnUs => "Recording",
            Locale::JaJp => "記録中",
            Locale::KoKr => "기록 중",
            Locale::RuRu => "Идёт учёт",
        }
        .to_string();
    };
    let secs = daytime::local_secs_of_day(until, tz);
    let (h, m) = (secs / 3600, (secs % 3600) / 60);
    let same_day = daytime::local_date(until, tz) == daytime::local_date(now, tz);
    match (same_day, locale) {
        (true, Locale::ZhCn) => format!("已暂停，{h:02}:{m:02} 恢复"),
        (false, Locale::ZhCn) => format!("已暂停，明天 {h:02}:{m:02} 恢复"),
        (true, Locale::ZhTw) => format!("已暫停，{h:02}:{m:02} 恢復"),
        (false, Locale::ZhTw) => format!("已暫停，明天 {h:02}:{m:02} 恢復"),
        (true, Locale::EnUs) => format!("Paused · resumes at {h:02}:{m:02}"),
        (false, Locale::EnUs) => format!("Paused · resumes tomorrow {h:02}:{m:02}"),
        (true, Locale::JaJp) => format!("一時停止中 · {h:02}:{m:02} 再開"),
        (false, Locale::JaJp) => format!("一時停止中 · 明日 {h:02}:{m:02} 再開"),
        (true, Locale::KoKr) => format!("일시 중지됨 · {h:02}:{m:02} 재개"),
        (false, Locale::KoKr) => format!("일시 중지됨 · 내일 {h:02}:{m:02} 재개"),
        (true, Locale::RuRu) => format!("Пауза · возобновление в {h:02}:{m:02}"),
        (false, Locale::RuRu) => format!("Пауза · возобновление завтра в {h:02}:{m:02}"),
    }
}

pub fn daemon_offline_status(locale: Locale) -> &'static str {
    match locale {
        Locale::ZhCn => "后台记录服务未运行",
        Locale::ZhTw => "背景記錄服務未執行",
        Locale::EnUs => "Background service is not running",
        Locale::JaJp => "バックグラウンドサービスは停止中です",
        Locale::KoKr => "백그라운드 서비스가 실행 중이 아닙니다",
        Locale::RuRu => "Фоновая служба не запущена",
    }
}

pub fn app_fallback_name(id: i64, locale: Locale) -> String {
    match locale {
        Locale::ZhCn => format!("应用 #{id}"),
        Locale::ZhTw => format!("應用程式 #{id}"),
        Locale::EnUs => format!("App #{id}"),
        Locale::JaJp => format!("アプリ #{id}"),
        Locale::KoKr => format!("앱 #{id}"),
        Locale::RuRu => format!("Приложение #{id}"),
    }
}

pub fn longest_focus_at_label(d: Date, hhmm: &str, locale: Locale) -> String {
    let md = format_month_day(d, locale);
    match locale {
        Locale::ZhCn => format!("{md} {hhmm} 开始"),
        Locale::ZhTw => format!("{md} {hhmm} 開始"),
        Locale::EnUs => format!("Started {md} at {hhmm}"),
        Locale::JaJp => format!("{md} {hhmm} 開始"),
        Locale::KoKr => format!("{md} {hhmm} 시작"),
        Locale::RuRu => format!("Начало: {md} в {hhmm}"),
    }
}

/// 小组件分类元数据（稳定 key、6 语言本地化标签、Fluent 数据可视化色板序号）。
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct WidgetCategoryMeta {
    pub key: String,
    pub label: String,
    pub color_index: i32,
}

/// 分类映射：开发/Dev -> 0, 浏览/Browser -> 1, 效率/Productivity -> 2,
/// 沟通/Communication -> 3, 媒体/Media -> 4, 游戏/Games -> 5, 设计/Design -> 6,
/// 系统/其他/Other 或自定义 -> 7。
pub fn widget_category_meta(raw_category: &str, locale: Locale) -> WidgetCategoryMeta {
    let trimmed = raw_category.trim();
    let lower = trimmed.to_ascii_lowercase();
    match (trimmed, lower.as_str()) {
        ("开发" | "開發", _) | (_, "dev" | "development") => WidgetCategoryMeta {
            key: "dev".to_string(),
            label: match locale {
                Locale::ZhCn => "开发",
                Locale::ZhTw => "開發",
                Locale::EnUs => "Dev",
                Locale::JaJp => "開発",
                Locale::KoKr => "개발",
                Locale::RuRu => "Разработка",
            }
            .to_string(),
            color_index: 0,
        },
        ("浏览" | "瀏覽", _) | (_, "browser" | "browsing") => WidgetCategoryMeta {
            key: "browser".to_string(),
            label: match locale {
                Locale::ZhCn => "浏览",
                Locale::ZhTw => "瀏覽",
                Locale::EnUs => "Browser",
                Locale::JaJp => "ブラウザ",
                Locale::KoKr => "브라우저",
                Locale::RuRu => "Браузер",
            }
            .to_string(),
            color_index: 1,
        },
        ("效率", _) | (_, "productivity") => WidgetCategoryMeta {
            key: "productivity".to_string(),
            label: match locale {
                Locale::ZhCn => "效率",
                Locale::ZhTw => "效率",
                Locale::EnUs => "Productivity",
                Locale::JaJp => "生産性",
                Locale::KoKr => "생산성",
                Locale::RuRu => "Продуктивность",
            }
            .to_string(),
            color_index: 2,
        },
        ("沟通" | "溝通", _) | (_, "communication" | "chat") => WidgetCategoryMeta {
            key: "communication".to_string(),
            label: match locale {
                Locale::ZhCn => "沟通",
                Locale::ZhTw => "溝通",
                Locale::EnUs => "Communication",
                Locale::JaJp => "連絡",
                Locale::KoKr => "소통",
                Locale::RuRu => "Общение",
            }
            .to_string(),
            color_index: 3,
        },
        ("媒体" | "媒體", _) | (_, "media") => WidgetCategoryMeta {
            key: "media".to_string(),
            label: match locale {
                Locale::ZhCn => "媒体",
                Locale::ZhTw => "媒體",
                Locale::EnUs => "Media",
                Locale::JaJp => "メディア",
                Locale::KoKr => "미디어",
                Locale::RuRu => "Медиа",
            }
            .to_string(),
            color_index: 4,
        },
        ("设计" | "設計", _) | (_, "design") => WidgetCategoryMeta {
            key: "design".to_string(),
            label: match locale {
                Locale::ZhCn => "设计",
                Locale::ZhTw => "設計",
                Locale::EnUs => "Design",
                Locale::JaJp => "デザイン",
                Locale::KoKr => "디자인",
                Locale::RuRu => "Дизайн",
            }
            .to_string(),
            color_index: 6,
        },
        ("游戏" | "遊戲", _) | (_, "game" | "games") => WidgetCategoryMeta {
            key: "game".to_string(),
            label: match locale {
                Locale::ZhCn => "游戏",
                Locale::ZhTw => "遊戲",
                Locale::EnUs => "Games",
                Locale::JaJp => "ゲーム",
                Locale::KoKr => "게임",
                Locale::RuRu => "Игры",
            }
            .to_string(),
            color_index: 5,
        },
        ("系统" | "系統", _) | (_, "system") => WidgetCategoryMeta {
            key: "system".to_string(),
            label: match locale {
                Locale::ZhCn => "系统",
                Locale::ZhTw => "系統",
                Locale::EnUs => "System",
                Locale::JaJp => "システム",
                Locale::KoKr => "시스템",
                Locale::RuRu => "Система",
            }
            .to_string(),
            color_index: 7,
        },
        ("", _) | ("其他", _) | (_, "other") => widget_other_category_meta(locale),
        _ => WidgetCategoryMeta {
            key: format!("custom:{}", trimmed.to_lowercase()),
            label: trimmed.to_string(),
            color_index: 7,
        },
    }
}

pub fn widget_other_category_meta(locale: Locale) -> WidgetCategoryMeta {
    WidgetCategoryMeta {
        key: "other".to_string(),
        label: match locale {
            Locale::ZhCn | Locale::ZhTw => "其他",
            Locale::EnUs => "Other",
            Locale::JaJp => "その他",
            Locale::KoKr => "기타",
            Locale::RuRu => "Другое",
        }
        .to_string(),
        color_index: 7,
    }
}

/// 小组件近 7 日日均较前 7 日日均的中性紧凑差值（如 `+18m` / `-12m` / `±0m`；前 7 日无记录时为 `None`）。
pub fn format_widget_week_delta_text(
    daily_avg_secs: i64,
    prev_daily_avg_secs: Option<i64>,
    locale: Locale,
) -> Option<String> {
    let prev = prev_daily_avg_secs?;
    let delta_secs = daily_avg_secs - prev;
    let mins = (delta_secs.abs() + 30) / 60;
    if mins == 0 {
        return Some(format!(
            "±{}",
            fluenttime_core::i18n::format_short_duration_in(0, locale)
        ));
    }
    let sign = if delta_secs > 0 { "+" } else { "-" };
    let dur = fluenttime_core::i18n::format_short_duration_in(mins * 60, locale);
    Some(format!("{sign}{dur}"))
}

/// 小组件今日按键较昨日同期按键的中性紧凑差值（昨日按键为 0 时返回 `None`）。
pub fn format_widget_keys_delta_text(
    today_keys: i64,
    yesterday_keys: i64,
    locale: Locale,
) -> Option<String> {
    format_widget_keys_delta_text_for_day(today_keys, yesterday_keys, true, locale)
}

/// 小组件目标逻辑日按键较前一日（今日为昨日同期，历史日为前一日全天）的中性紧凑差值。
pub fn format_widget_keys_delta_text_for_day(
    keys: i64,
    prev_keys: i64,
    is_today: bool,
    locale: Locale,
) -> Option<String> {
    if prev_keys <= 0 {
        return None;
    }
    let delta = keys - prev_keys;
    if delta == 0 {
        return Some(
            match (is_today, locale) {
                (true, Locale::ZhCn) => "较昨日同期 ±0",
                (false, Locale::ZhCn) => "较前一日 ±0",
                (true, Locale::ZhTw) => "較昨日同期 ±0",
                (false, Locale::ZhTw) => "較前一日 ±0",
                (true, Locale::EnUs) => "±0 vs yesterday",
                (false, Locale::EnUs) => "±0 vs prev day",
                (true, Locale::JaJp) => "昨日同時刻比 ±0",
                (false, Locale::JaJp) => "前日比 ±0",
                (true, Locale::KoKr) => "어제 대비 ±0",
                (false, Locale::KoKr) => "전날 대비 ±0",
                (true, Locale::RuRu) => "±0 к вчера",
                (false, Locale::RuRu) => "±0 к пред. дню",
            }
            .to_string(),
        );
    }
    let sign = if delta > 0 { "+" } else { "-" };
    let cnt = format_count_in(delta.abs(), locale);
    Some(match (is_today, locale) {
        (true, Locale::ZhCn) => format!("较昨日同期 {sign}{cnt}"),
        (false, Locale::ZhCn) => format!("较前一日 {sign}{cnt}"),
        (true, Locale::ZhTw) => format!("較昨日同期 {sign}{cnt}"),
        (false, Locale::ZhTw) => format!("較前一日 {sign}{cnt}"),
        (true, Locale::EnUs) => format!("{sign}{cnt} vs yesterday"),
        (false, Locale::EnUs) => format!("{sign}{cnt} vs prev day"),
        (true, Locale::JaJp) => format!("昨日同時刻比 {sign}{cnt}"),
        (false, Locale::JaJp) => format!("前日比 {sign}{cnt}"),
        (true, Locale::KoKr) => format!("어제 대비 {sign}{cnt}"),
        (false, Locale::KoKr) => format!("전날 대비 {sign}{cnt}"),
        (true, Locale::RuRu) => format!("{sign}{cnt} к вчера"),
        (false, Locale::RuRu) => format!("{sign}{cnt} к пред. дню"),
    })
}

pub fn format_widget_streak_text(days: i64, locale: Locale) -> String {
    let n = days.max(0);
    match locale {
        Locale::ZhCn | Locale::ZhTw => format!("{n} 天"),
        Locale::EnUs => format!("{n}d"),
        Locale::JaJp => format!("{n}日"),
        Locale::KoKr => format!("{n}일"),
        Locale::RuRu => format!("{n} дн."),
    }
}

pub fn format_widget_total_days_text(days: i64, locale: Locale) -> String {
    let n = days.max(0);
    match locale {
        Locale::ZhCn => format!("累计 {n} 天"),
        Locale::ZhTw => format!("累計 {n} 天"),
        Locale::EnUs => {
            if n == 1 {
                "1 day".to_string()
            } else {
                format!("{n} days")
            }
        }
        Locale::JaJp => format!("累計 {n} 日"),
        Locale::KoKr => format!("누적 {n}일"),
        Locale::RuRu => format!("Всего {n} дн."),
    }
}

pub fn widget_heatmap_row_labels(locale: Locale) -> [&'static str; 4] {
    match locale {
        Locale::ZhCn => ["3周前", "2周前", "上周", "本周"],
        Locale::ZhTw => ["3週前", "2週前", "上週", "本週"],
        Locale::EnUs => ["3w", "2w", "Last", "This"],
        Locale::JaJp => ["3週前", "2週前", "先週", "今週"],
        Locale::KoKr => ["3주전", "2주전", "지난주", "이번주"],
        Locale::RuRu => ["3н", "2н", "Прош.", "Эта"],
    }
}

/// 小组件 6 语言界面静态标签集（全部由 Rust 统一格式化输出，C# 侧零业务翻译逻辑）。
#[derive(Debug, Clone, Copy)]
pub struct WidgetStaticLabels {
    pub app_title: &'static str,
    pub today_heading: &'static str,
    pub today_short_heading: &'static str,
    pub yesterday_heading: &'static str,
    pub yesterday_short_heading: &'static str,
    pub toggle_day_tooltip: &'static str,
    pub toggle_view_tooltip: &'static str,
    pub avg_short_tab: &'static str,
    pub total_short_tab: &'static str,
    pub heatmap_short_tab: &'static str,
    pub hourly_short_tab: &'static str,
    pub view_all_label: &'static str,
    pub keys_label: &'static str,
    pub clicks_label: &'static str,
    pub mouse_label: &'static str,
    pub top_apps_heading: &'static str,
    pub trend_heading: &'static str,
    pub empty_today_text: &'static str,
    pub updated_prefix: &'static str,
    pub refresh_action: &'static str,
    pub pause_action: &'static str,
    pub resume_action: &'static str,
    pub start_daemon_action: &'static str,
    pub open_app_action: &'static str,
    pub status_recording_short: &'static str,
    pub status_paused_short: &'static str,
    pub status_offline_short: &'static str,
    pub active_apps_label: &'static str,
    pub top_category_label: &'static str,
    pub longest_app_label: &'static str,
    pub categories_heading: &'static str,
    pub daily_avg_label: &'static str,
    pub vs_last_week_label: &'static str,
    pub streak_label: &'static str,
    pub peak_hour_label: &'static str,
    pub heatmap_28d_heading: &'static str,
    pub week_categories_heading: &'static str,
    pub less_label: &'static str,
    pub more_label: &'static str,
    pub lclick_label: &'static str,
    pub rclick_label: &'static str,
    pub scroll_label: &'static str,
    pub hourly_keys_heading: &'static str,
    pub key_heatmap_heading: &'static str,
    pub shortcuts_heading: &'static str,
    pub privacy_keys_note: &'static str,
    pub hour_ticks: [&'static str; 4],
}

pub type WidgetLabels = WidgetStaticLabels;

pub fn widget_labels(locale: Locale) -> WidgetStaticLabels {
    match locale {
        Locale::ZhCn => WidgetStaticLabels {
            app_title: "FluentTime",
            today_heading: "今日屏幕使用",
            today_short_heading: "今日使用",
            yesterday_heading: "昨日屏幕使用",
            yesterday_short_heading: "昨日",
            toggle_day_tooltip: "切换今日 / 昨日数据",
            toggle_view_tooltip: "切换图表视图",
            avg_short_tab: "日均",
            total_short_tab: "总计",
            heatmap_short_tab: "热力",
            hourly_short_tab: "分时",
            view_all_label: "全部",
            keys_label: "按键",
            clicks_label: "点击",
            mouse_label: "鼠标",
            top_apps_heading: "常用应用",
            trend_heading: "近 7 日趋势",
            empty_today_text: "今天还没有记录",
            updated_prefix: "更新于",
            refresh_action: "刷新",
            pause_action: "暂停 30 分钟",
            resume_action: "恢复记录",
            start_daemon_action: "启动后台",
            open_app_action: "打开主页",
            status_recording_short: "记录中",
            status_paused_short: "已暂停",
            status_offline_short: "未运行",
            active_apps_label: "活跃应用",
            top_category_label: "主要分类",
            longest_app_label: "最久应用",
            categories_heading: "分类占比",
            daily_avg_label: "7日日均",
            vs_last_week_label: "较上周",
            streak_label: "连续记录",
            peak_hour_label: "峰值时段",
            heatmap_28d_heading: "近 28 日活跃",
            week_categories_heading: "分类构成",
            less_label: "少",
            more_label: "多",
            lclick_label: "左键",
            rclick_label: "右键",
            scroll_label: "滚轮",
            hourly_keys_heading: "24 小时按键分布",
            key_heatmap_heading: "键位热力分布",
            shortcuts_heading: "常用快捷键",
            privacy_keys_note: "仅统计按键频次，绝不记录输入内容",
            hour_ticks: ["0时", "6时", "12时", "18时"],
        },
        Locale::ZhTw => WidgetStaticLabels {
            app_title: "FluentTime",
            today_heading: "今日螢幕使用",
            today_short_heading: "今日使用",
            yesterday_heading: "昨日螢幕使用",
            yesterday_short_heading: "昨日",
            toggle_day_tooltip: "切換今日 / 昨日資料",
            toggle_view_tooltip: "切換圖表檢視",
            avg_short_tab: "日均",
            total_short_tab: "總計",
            heatmap_short_tab: "熱力",
            hourly_short_tab: "分時",
            view_all_label: "全部",
            keys_label: "按鍵",
            clicks_label: "點擊",
            mouse_label: "滑鼠",
            top_apps_heading: "常用應用程式",
            trend_heading: "近 7 日趨勢",
            empty_today_text: "今天還沒有記錄",
            updated_prefix: "更新於",
            refresh_action: "重新整理",
            pause_action: "暫停 30 分鐘",
            resume_action: "恢復記錄",
            start_daemon_action: "啟動背景",
            open_app_action: "開啟首頁",
            status_recording_short: "記錄中",
            status_paused_short: "已暫停",
            status_offline_short: "未執行",
            active_apps_label: "活躍應用",
            top_category_label: "主要分類",
            longest_app_label: "最久應用",
            categories_heading: "分類佔比",
            daily_avg_label: "7日日均",
            vs_last_week_label: "較上週",
            streak_label: "連續記錄",
            peak_hour_label: "峰值時段",
            heatmap_28d_heading: "近 28 日活躍",
            week_categories_heading: "分類構成",
            less_label: "少",
            more_label: "多",
            lclick_label: "左鍵",
            rclick_label: "右鍵",
            scroll_label: "滾輪",
            hourly_keys_heading: "24 小時按鍵分佈",
            key_heatmap_heading: "鍵位熱力分佈",
            shortcuts_heading: "常用快速鍵",
            privacy_keys_note: "僅統計按鍵頻次，絕不記錄輸入內容",
            hour_ticks: ["0時", "6時", "12時", "18時"],
        },
        Locale::EnUs => WidgetStaticLabels {
            app_title: "FluentTime",
            today_heading: "Today's screen time",
            today_short_heading: "Today",
            yesterday_heading: "Yesterday's screen time",
            yesterday_short_heading: "Yday",
            toggle_day_tooltip: "Switch Today / Yesterday",
            toggle_view_tooltip: "Switch chart view",
            avg_short_tab: "Avg",
            total_short_tab: "Total",
            heatmap_short_tab: "Keys",
            hourly_short_tab: "24h",
            view_all_label: "All",
            keys_label: "Keys",
            clicks_label: "Clicks",
            mouse_label: "Mouse",
            top_apps_heading: "Top apps",
            trend_heading: "7-day trend",
            empty_today_text: "No activity recorded today",
            updated_prefix: "Updated",
            refresh_action: "Refresh",
            pause_action: "Pause 30m",
            resume_action: "Resume",
            start_daemon_action: "Start service",
            open_app_action: "Open app",
            status_recording_short: "Active",
            status_paused_short: "Paused",
            status_offline_short: "Offline",
            active_apps_label: "Active apps",
            top_category_label: "Top category",
            longest_app_label: "Most used",
            categories_heading: "Categories",
            daily_avg_label: "7d avg",
            vs_last_week_label: "vs last week",
            streak_label: "Streak",
            peak_hour_label: "Peak hour",
            heatmap_28d_heading: "Last 28 days",
            week_categories_heading: "Category mix",
            less_label: "Less",
            more_label: "More",
            lclick_label: "Left click",
            rclick_label: "Right click",
            scroll_label: "Scroll",
            hourly_keys_heading: "24-hour keystrokes",
            key_heatmap_heading: "Key heatmap",
            shortcuts_heading: "Top shortcuts",
            privacy_keys_note: "Counts only · never records typed content",
            hour_ticks: ["0h", "6h", "12h", "18h"],
        },
        Locale::JaJp => WidgetStaticLabels {
            app_title: "FluentTime",
            today_heading: "今日のスクリーンタイム",
            today_short_heading: "今日",
            yesterday_heading: "昨日のスクリーンタイム",
            yesterday_short_heading: "昨日",
            toggle_day_tooltip: "今日 / 昨日のデータを切替",
            toggle_view_tooltip: "グラフ表示を切替",
            avg_short_tab: "日平均",
            total_short_tab: "合計",
            heatmap_short_tab: "ヒート",
            hourly_short_tab: "時間別",
            view_all_label: "すべて",
            keys_label: "キー",
            clicks_label: "クリック",
            mouse_label: "マウス",
            top_apps_heading: "よく使うアプリ",
            trend_heading: "直近 7 日間の推移",
            empty_today_text: "今日の記録はまだありません",
            updated_prefix: "更新",
            refresh_action: "更新",
            pause_action: "30分一時停止",
            resume_action: "再開",
            start_daemon_action: "サービス開始",
            open_app_action: "アプリを開く",
            status_recording_short: "記録中",
            status_paused_short: "一時停止",
            status_offline_short: "停止中",
            active_apps_label: "使用アプリ",
            top_category_label: "主な分類",
            longest_app_label: "最長アプリ",
            categories_heading: "カテゴリ構成",
            daily_avg_label: "7日平均",
            vs_last_week_label: "先週比",
            streak_label: "連続記録",
            peak_hour_label: "ピーク時間帯",
            heatmap_28d_heading: "直近 28 日間の活動",
            week_categories_heading: "カテゴリ内訳",
            less_label: "少",
            more_label: "多",
            lclick_label: "左クリック",
            rclick_label: "右クリック",
            scroll_label: "スクロール",
            hourly_keys_heading: "24 時間キー入力",
            key_heatmap_heading: "キーヒートマップ",
            shortcuts_heading: "よく使うショートカット",
            privacy_keys_note: "回数のみ集計・入力内容は記録しません",
            hour_ticks: ["0時", "6時", "12時", "18時"],
        },
        Locale::KoKr => WidgetStaticLabels {
            app_title: "FluentTime",
            today_heading: "오늘의 스크린 타임",
            today_short_heading: "오늘",
            yesterday_heading: "어제 스크린 타임",
            yesterday_short_heading: "어제",
            toggle_day_tooltip: "오늘 / 어제 데이터 전환",
            toggle_view_tooltip: "차트 보기 전환",
            avg_short_tab: "일평균",
            total_short_tab: "합계",
            heatmap_short_tab: "히트맵",
            hourly_short_tab: "시간별",
            view_all_label: "전체",
            keys_label: "키 입력",
            clicks_label: "클릭",
            mouse_label: "마우스",
            top_apps_heading: "주요 앱",
            trend_heading: "최근 7일 추이",
            empty_today_text: "오늘 기록된 활동이 없습니다",
            updated_prefix: "업데이트",
            refresh_action: "새로고침",
            pause_action: "30분 일시 중지",
            resume_action: "재개",
            start_daemon_action: "서비스 시작",
            open_app_action: "앱 열기",
            status_recording_short: "기록 중",
            status_paused_short: "일시 중지",
            status_offline_short: "중지됨",
            active_apps_label: "활성 앱",
            top_category_label: "주요 분류",
            longest_app_label: "최다 사용",
            categories_heading: "분류 비중",
            daily_avg_label: "7일 평균",
            vs_last_week_label: "지난주 대비",
            streak_label: "연속 기록",
            peak_hour_label: "피크 시간대",
            heatmap_28d_heading: "최근 28일 활동",
            week_categories_heading: "분류 구성",
            less_label: "적음",
            more_label: "많음",
            lclick_label: "좌클릭",
            rclick_label: "우클릭",
            scroll_label: "스크롤",
            hourly_keys_heading: "24시간 키 입력",
            key_heatmap_heading: "키 히트맵",
            shortcuts_heading: "주요 단축키",
            privacy_keys_note: "횟수만 집계 · 입력 내용은 기록하지 않음",
            hour_ticks: ["0시", "6시", "12시", "18시"],
        },
        Locale::RuRu => WidgetStaticLabels {
            app_title: "FluentTime",
            today_heading: "Экранное время сегодня",
            today_short_heading: "Сегодня",
            yesterday_heading: "Экранное время вчера",
            yesterday_short_heading: "Вчера",
            toggle_day_tooltip: "Переключить Сегодня / Вчера",
            toggle_view_tooltip: "Переключить вид графика",
            avg_short_tab: "Сред.",
            total_short_tab: "Всего",
            heatmap_short_tab: "Карта",
            hourly_short_tab: "24ч",
            view_all_label: "Все",
            keys_label: "Клавиши",
            clicks_label: "Клики",
            mouse_label: "Мышь",
            top_apps_heading: "Топ приложений",
            trend_heading: "Тренд за 7 дней",
            empty_today_text: "Сегодня записей пока нет",
            updated_prefix: "Обновлено",
            refresh_action: "Обновить",
            pause_action: "Пауза 30 мин",
            resume_action: "Возобновить",
            start_daemon_action: "Запустить",
            open_app_action: "Открыть",
            status_recording_short: "Учёт",
            status_paused_short: "Пауза",
            status_offline_short: "Офлайн",
            active_apps_label: "Приложения",
            top_category_label: "Категория",
            longest_app_label: "Лидер",
            categories_heading: "Категории",
            daily_avg_label: "Средн. 7д",
            vs_last_week_label: "К прош. нед.",
            streak_label: "Серия",
            peak_hour_label: "Пиковый час",
            heatmap_28d_heading: "Активность за 28 дн.",
            week_categories_heading: "По категориям",
            less_label: "Меньше",
            more_label: "Больше",
            lclick_label: "ЛКМ",
            rclick_label: "ПКМ",
            scroll_label: "Прокрутка",
            hourly_keys_heading: "Нажатия по часам",
            key_heatmap_heading: "Тепловая карта клавиш",
            shortcuts_heading: "Частые сочетания",
            privacy_keys_note: "Только счётчик · текст ввода не сохраняется",
            hour_ticks: ["0ч", "6ч", "12ч", "18ч"],
        },
    }
}

pub fn queued_snooze_detail(hhmm: &str, locale: Locale) -> String {
    match locale {
        Locale::ZhCn => format!("稍后提醒，预计 {hhmm} 再次推送"),
        Locale::ZhTw => format!("稍後提醒，預計 {hhmm} 再次推送"),
        Locale::EnUs => format!("Snoozed · scheduled for {hhmm}"),
        Locale::JaJp => format!("スヌーズ中 · {hhmm} に再通知予定"),
        Locale::KoKr => format!("다시 알림 예약됨 · {hhmm} 예정"),
        Locale::RuRu => format!("Отложено · повтор в {hhmm}"),
    }
}

pub fn queued_defer_detail(hhmm: &str, locale: Locale) -> String {
    match locale {
        Locale::ZhCn => format!("免打扰推迟中（原定 {hhmm}）"),
        Locale::ZhTw => format!("勿擾推遲中（原定 {hhmm}）"),
        Locale::EnUs => format!("Deferred by Do Not Disturb (originally {hhmm})"),
        Locale::JaJp => format!("集中モードにより保留中（予定 {hhmm}）"),
        Locale::KoKr => format!("방해 금지로 보류 중 (원래 {hhmm})"),
        Locale::RuRu => format!("Отложено режимом «Не беспокоить» (было в {hhmm})"),
    }
}

pub fn empty_report_title(
    kind_str: &str,
    last_month: (i32, u8),
    year: i32,
    locale: Locale,
) -> String {
    match kind_str {
        "month" => format_year_month(last_month.0, last_month.1, locale),
        "year" => match locale {
            Locale::ZhCn => format!("{year} 年度总结"),
            Locale::ZhTw => format!("{year} 年度總結"),
            Locale::EnUs => format!("{year} Year in Review"),
            Locale::JaJp => format!("{year} 年間まとめ"),
            Locale::KoKr => format!("{year} 연간 요약"),
            Locale::RuRu => format!("Итоги {year} года"),
        },
        _ => match locale {
            Locale::ZhCn => "上周周报",
            Locale::ZhTw => "上週週報",
            Locale::EnUs => "Last week's report",
            Locale::JaJp => "先週の週次レポート",
            Locale::KoKr => "지난주 주간 리포트",
            Locale::RuRu => "Отчёт за прошлую неделю",
        }
        .to_string(),
    }
}

pub fn empty_report_mouse_line(locale: Locale) -> &'static str {
    match locale {
        Locale::ZhCn => "当前周期暂无鼠标移动记录",
        Locale::ZhTw => "目前週期暫無滑鼠移動記錄",
        Locale::EnUs => "No mouse movement recorded in this period",
        Locale::JaJp => "この期間のマウス移動記録はありません",
        Locale::KoKr => "이 기간의 마우스 이동 기록이 없습니다",
        Locale::RuRu => "За этот период нет записей движения мыши",
    }
}

pub fn empty_report_summary_line(locale: Locale) -> &'static str {
    match locale {
        Locale::ZhCn => "尚无该周期的屏幕使用记录。",
        Locale::ZhTw => "尚無該週期的螢幕使用記錄。",
        Locale::EnUs => "No screen time recorded for this period yet.",
        Locale::JaJp => "この期間のスクリーン使用記録はまだありません。",
        Locale::KoKr => "이 기간의 화면 사용 기록이 아직 없습니다.",
        Locale::RuRu => "За этот период ещё нет записей экранного времени.",
    }
}

pub fn test_notification_sent_msg(locale: Locale) -> &'static str {
    match locale {
        Locale::ZhCn => "已通过后台服务发送测试通知至 Windows 通知中心",
        Locale::ZhTw => "已透過背景服務傳送測試通知至 Windows 通知中心",
        Locale::EnUs => {
            "Sent a test notification to Windows Notification Center via background service"
        }
        Locale::JaJp => {
            "バックグラウンドサービス経由で Windows 通知センターにテスト通知を送信しました"
        }
        Locale::KoKr => "백그라운드 서비스를 통해 Windows 알림 센터로 테스트 알림을 보냈습니다",
        Locale::RuRu => {
            "Тестовое уведомление отправлено в центр уведомлений Windows через фоновую службу"
        }
    }
}

/// FFI 错误与警告文案键。
#[derive(Debug, Clone, Copy)]
pub enum Msg {
    InvalidParams,
    InvalidConfigParams,
    InvalidReminderParams,
    InvalidExportParams,
    LocateDataDirFailed,
    CreateDataDirFailed,
    OpenDbFailed,
    SaveIntroStateFailed,
    QueryHomeFailed,
    QueryFocusSpansFailed,
    QueryInputTotalsFailed,
    QueryKeyCountsFailed,
    QueryHourlyKeysFailed,
    QueryShortcutsFailed,
    DayStartOutOfRange,
    IdleMinutesOutOfRange,
    UtcOffsetOutOfRange,
    ConfigCorruptRefused,
    SaveConfigFailed,
    SyncExcludedFailed,
    SavedDaemonOffline,
    SedentaryMinutesRange,
    SedentaryBreakRange,
    EyeIntervalRange,
    EyeLookAwayRange,
    MaxDeferRange,
    InvalidLateNightTime,
    InvalidQuietStartTime,
    InvalidQuietEndTime,
    InvalidWrapUpTime,
    EmptyExeName,
    AppLimitMinutesRange,
    SaveReminderConfigFailed,
    RulesSavedDaemonOffline,
    UnexpectedDaemonResponse,
    DaemonNotRunningForTest,
    ConnectDaemonFailed,
    QueryMilestonesFailed,
    ClearCelebrationsFailed,
    ClearNotifHistoryFailed,
    PauseDaemonFailed,
    ResumeDaemonFailed,
    DaemonExeNotFound,
    LaunchDaemonFailed,
    ExportDirNotFound,
    NoDbToExport,
    SnapshotFailed,
    ExportJsonFailed,
    ExportCsvFailed,
    DaemonCommErrorClearAborted,
    DaemonBadStatusClearAborted,
    DaemonPauseErrorClearAborted,
    DaemonPauseUnconfirmedClearAborted,
    DaemonPauseTimeoutClearAborted,
    ClearDbFailed,
    ClearedDaemonResetUnconfirmed,
    FolderNotFound,
    OpenExplorerFailed,
    SaveFilterRuleFailed,
    RuleSavedSyncDbFailed,
    FilterRuleSavedDaemonOffline,
    EmptyExeOrCategory,
    SaveCategoryFailed,
    SaveAppLimitFailed,
    AppLimitSavedDaemonOffline,
    UnsupportedQuickReminder,
    SaveQuickReminderFailed,
    ReminderStateSavedDaemonOffline,
    GenerateReportFailed,
    InvalidProtocolUri,
    ForwardSnoozeFailed,
    AutostartSetFailed,
    UnknownCommand,
}

pub fn text(msg: Msg, locale: Locale) -> &'static str {
    use Locale::*;
    use Msg::*;
    match (msg, locale) {
        (InvalidParams, ZhCn) => "参数错误",
        (InvalidParams, ZhTw) => "參數錯誤",
        (InvalidParams, EnUs) => "Invalid parameters",
        (InvalidParams, JaJp) => "パラメータエラー",
        (InvalidParams, KoKr) => "잘못된 매개변수",
        (InvalidParams, RuRu) => "Некорректные параметры",

        (InvalidConfigParams, ZhCn) => "配置参数无效",
        (InvalidConfigParams, ZhTw) => "設定參數無效",
        (InvalidConfigParams, EnUs) => "Invalid configuration parameters",
        (InvalidConfigParams, JaJp) => "設定パラメータが無効です",
        (InvalidConfigParams, KoKr) => "설정 매개변수가 올바르지 않습니다",
        (InvalidConfigParams, RuRu) => "Недопустимые параметры конфигурации",

        (InvalidReminderParams, ZhCn) => "提醒配置参数无效",
        (InvalidReminderParams, ZhTw) => "提醒設定參數無效",
        (InvalidReminderParams, EnUs) => "Invalid reminder parameters",
        (InvalidReminderParams, JaJp) => "リマインダー設定パラメータが無効です",
        (InvalidReminderParams, KoKr) => "알림 설정 매개변수가 올바르지 않습니다",
        (InvalidReminderParams, RuRu) => "Недопустимые параметры напоминаний",

        (InvalidExportParams, ZhCn) => "导出参数错误",
        (InvalidExportParams, ZhTw) => "匯出參數錯誤",
        (InvalidExportParams, EnUs) => "Invalid export parameters",
        (InvalidExportParams, JaJp) => "エクスポートパラメータが無効です",
        (InvalidExportParams, KoKr) => "내보내기 매개변수가 올바르지 않습니다",
        (InvalidExportParams, RuRu) => "Некорректные параметры экспорта",

        (LocateDataDirFailed, ZhCn) => "无法定位数据目录",
        (LocateDataDirFailed, ZhTw) => "無法定位資料目錄",
        (LocateDataDirFailed, EnUs) => "Unable to locate data directory",
        (LocateDataDirFailed, JaJp) => "データディレクトリを特定できません",
        (LocateDataDirFailed, KoKr) => "데이터 디렉터리를 찾을 수 없습니다",
        (LocateDataDirFailed, RuRu) => "Не удалось определить каталог данных",

        (CreateDataDirFailed, ZhCn) => "创建数据目录失败",
        (CreateDataDirFailed, ZhTw) => "建立資料目錄失敗",
        (CreateDataDirFailed, EnUs) => "Failed to create data directory",
        (CreateDataDirFailed, JaJp) => "データディレクトリの作成に失敗しました",
        (CreateDataDirFailed, KoKr) => "데이터 디렉터리 생성 실패",
        (CreateDataDirFailed, RuRu) => "Не удалось создать каталог данных",

        (OpenDbFailed, ZhCn) => "打开数据库失败",
        (OpenDbFailed, ZhTw) => "開啟資料庫失敗",
        (OpenDbFailed, EnUs) => "Failed to open database",
        (OpenDbFailed, JaJp) => "データベースを開けませんでした",
        (OpenDbFailed, KoKr) => "데이터베이스를 열지 못했습니다",
        (OpenDbFailed, RuRu) => "Не удалось открыть базу данных",

        (SaveIntroStateFailed, ZhCn) => "保存首次说明状态失败",
        (SaveIntroStateFailed, ZhTw) => "儲存首次說明狀態失敗",
        (SaveIntroStateFailed, EnUs) => "Failed to save onboarding state",
        (SaveIntroStateFailed, JaJp) => "初回案内状態の保存に失敗しました",
        (SaveIntroStateFailed, KoKr) => "초기 안내 상태 저장 실패",
        (SaveIntroStateFailed, RuRu) => "Не удалось сохранить состояние приветствия",

        (QueryHomeFailed, ZhCn) => "查询主页汇总失败",
        (QueryHomeFailed, ZhTw) => "查詢主頁彙總失敗",
        (QueryHomeFailed, EnUs) => "Failed to query home summary",
        (QueryHomeFailed, JaJp) => "ホーム集計の取得に失敗しました",
        (QueryHomeFailed, KoKr) => "홈 요약 조회 실패",
        (QueryHomeFailed, RuRu) => "Не удалось загрузить сводку главной страницы",

        (QueryFocusSpansFailed, ZhCn) => "查询前台区间失败",
        (QueryFocusSpansFailed, ZhTw) => "查詢前景區間失敗",
        (QueryFocusSpansFailed, EnUs) => "Failed to query foreground spans",
        (QueryFocusSpansFailed, JaJp) => "フォアグラウンド区間の取得に失敗しました",
        (QueryFocusSpansFailed, KoKr) => "포그라운드 구간 조회 실패",
        (QueryFocusSpansFailed, RuRu) => "Не удалось загрузить интервалы активности",

        (QueryInputTotalsFailed, ZhCn) => "查询键鼠合计失败",
        (QueryInputTotalsFailed, ZhTw) => "查詢鍵鼠合計失敗",
        (QueryInputTotalsFailed, EnUs) => "Failed to query input totals",
        (QueryInputTotalsFailed, JaJp) => "入力合計の取得に失敗しました",
        (QueryInputTotalsFailed, KoKr) => "입력 합계 조회 실패",
        (QueryInputTotalsFailed, RuRu) => "Не удалось загрузить итоги ввода",

        (QueryKeyCountsFailed, ZhCn) => "查询按键分布失败",
        (QueryKeyCountsFailed, ZhTw) => "查詢按鍵分佈失敗",
        (QueryKeyCountsFailed, EnUs) => "Failed to query key distribution",
        (QueryKeyCountsFailed, JaJp) => "キー分布の取得に失敗しました",
        (QueryKeyCountsFailed, KoKr) => "키 분포 조회 실패",
        (QueryKeyCountsFailed, RuRu) => "Не удалось загрузить распределение клавиш",

        (QueryHourlyKeysFailed, ZhCn) => "查询小时按键分布失败",
        (QueryHourlyKeysFailed, ZhTw) => "查詢小時按鍵分佈失敗",
        (QueryHourlyKeysFailed, EnUs) => "Failed to query hourly key distribution",
        (QueryHourlyKeysFailed, JaJp) => "時間帯別キー分布の取得に失敗しました",
        (QueryHourlyKeysFailed, KoKr) => "시간대별 키 분포 조회 실패",
        (QueryHourlyKeysFailed, RuRu) => "Не удалось загрузить почасовую статистику клавиш",

        (QueryShortcutsFailed, ZhCn) => "查询快捷键统计失败",
        (QueryShortcutsFailed, ZhTw) => "查詢快速鍵統計失敗",
        (QueryShortcutsFailed, EnUs) => "Failed to query shortcut statistics",
        (QueryShortcutsFailed, JaJp) => "ショートカット統計の取得に失敗しました",
        (QueryShortcutsFailed, KoKr) => "단축키 통계 조회 실패",
        (QueryShortcutsFailed, RuRu) => "Не удалось загрузить статистику сочетаний клавиш",

        (DayStartOutOfRange, ZhCn) => "一天的起点时间超出合法范围",
        (DayStartOutOfRange, ZhTw) => "一天的起點時間超出合法範圍",
        (DayStartOutOfRange, EnUs) => "Day start time is out of valid range",
        (DayStartOutOfRange, JaJp) => "1日の開始時刻が有効範囲外です",
        (DayStartOutOfRange, KoKr) => "하루 시작 시각이 유효 범위를 벗어났습니다",
        (DayStartOutOfRange, RuRu) => "Время начала дня выходит за допустимые пределы",

        (IdleMinutesOutOfRange, ZhCn) => "空闲判定时长需在 1 到 120 分钟之间",
        (IdleMinutesOutOfRange, ZhTw) => "閒置判定時長需在 1 到 120 分鐘之間",
        (IdleMinutesOutOfRange, EnUs) => "Idle timeout must be between 1 and 120 minutes",
        (IdleMinutesOutOfRange, JaJp) => "アイドル判定時間は 1〜120 分の範囲で指定してください",
        (IdleMinutesOutOfRange, KoKr) => "유휴 판정 시간은 1분에서 120분 사이여야 합니다",
        (IdleMinutesOutOfRange, RuRu) => "Порог бездействия должен быть от 1 до 120 минут",

        (UtcOffsetOutOfRange, ZhCn) => "UTC 偏移超出合法范围（-12:00 ~ +14:00）",
        (UtcOffsetOutOfRange, ZhTw) => "UTC 偏移超出合法範圍（-12:00 ~ +14:00）",
        (UtcOffsetOutOfRange, EnUs) => "UTC offset must be between -12:00 and +14:00",
        (UtcOffsetOutOfRange, JaJp) => "UTC オフセットは -12:00〜+14:00 の範囲で指定してください",
        (UtcOffsetOutOfRange, KoKr) => "UTC 오프셋은 -12:00 ~ +14:00 범위여야 합니다",
        (UtcOffsetOutOfRange, RuRu) => "Смещение UTC должно быть в пределах от -12:00 до +14:00",

        (ConfigCorruptRefused, ZhCn) => "现有配置文件损坏或不可读，已拒绝覆盖",
        (ConfigCorruptRefused, ZhTw) => "現有設定檔損壞或無法讀取，已拒絕覆寫",
        (ConfigCorruptRefused, EnUs) => {
            "Existing config file is corrupt or unreadable; refused to overwrite"
        }
        (ConfigCorruptRefused, JaJp) => {
            "既存の設定ファイルが破損または読み取れないため上書きを中止しました"
        }
        (ConfigCorruptRefused, KoKr) => {
            "기존 설정 파일이 손상되었거나 읽을 수 없어 덮어쓰기를 거부했습니다"
        }
        (ConfigCorruptRefused, RuRu) => {
            "Текущий файл конфигурации повреждён или недоступен; перезапись отменена"
        }

        (SaveConfigFailed, ZhCn) => "保存配置失败",
        (SaveConfigFailed, ZhTw) => "儲存設定失敗",
        (SaveConfigFailed, EnUs) => "Failed to save configuration",
        (SaveConfigFailed, JaJp) => "設定の保存に失敗しました",
        (SaveConfigFailed, KoKr) => "설정 저장 실패",
        (SaveConfigFailed, RuRu) => "Не удалось сохранить конфигурацию",

        (SyncExcludedFailed, ZhCn) => "配置已保存，但同步数据库排除标记失败",
        (SyncExcludedFailed, ZhTw) => "設定已儲存，但同步資料庫排除標記失敗",
        (SyncExcludedFailed, EnUs) => {
            "Settings saved, but syncing excluded flags to the database failed"
        }
        (SyncExcludedFailed, JaJp) => {
            "設定は保存されましたが、データベースの除外フラグ同期に失敗しました"
        }
        (SyncExcludedFailed, KoKr) => {
            "설정은 저장되었으나 데이터베이스 제외 플래그 동기화에 실패했습니다"
        }
        (SyncExcludedFailed, RuRu) => {
            "Настройки сохранены, но не удалось синхронизировать исключения в базе"
        }

        (SavedDaemonOffline, ZhCn) => {
            "设置已保存；后台服务当前未运行或未响应，将在下次启动时生效。"
        }
        (SavedDaemonOffline, ZhTw) => {
            "設定已儲存；背景服務目前未執行或未回應，將在下次啟動時生效。"
        }
        (SavedDaemonOffline, EnUs) => {
            "Settings saved. Background service is not running or did not respond; changes will apply on next start."
        }
        (SavedDaemonOffline, JaJp) => {
            "設定を保存しました。バックグラウンドサービスが未起動または無応答のため、次回起動時に反映されます。"
        }
        (SavedDaemonOffline, KoKr) => {
            "설정이 저장되었습니다. 백그라운드 서비스가 실행 중이 아니거나 응답하지 않아 다음 시작 시 적용됩니다."
        }
        (SavedDaemonOffline, RuRu) => {
            "Настройки сохранены. Фоновая служба не запущена или не отвечает; изменения применятся при следующем запуске."
        }

        (SedentaryMinutesRange, ZhCn) => "久坐提醒时长需在 5 到 480 分钟之间",
        (SedentaryMinutesRange, ZhTw) => "久坐提醒時長需在 5 到 480 分鐘之間",
        (SedentaryMinutesRange, EnUs) => "Break interval must be between 5 and 480 minutes",
        (SedentaryMinutesRange, JaJp) => {
            "休憩リマインダーの間隔は 5〜480 分の範囲で指定してください"
        }
        (SedentaryMinutesRange, KoKr) => "휴식 알림 간격은 5분에서 480분 사이여야 합니다",
        (SedentaryMinutesRange, RuRu) => {
            "Интервал напоминания о перерыве должен быть от 5 до 480 минут"
        }

        (SedentaryBreakRange, ZhCn) => "休息判定离开时长需在 1 到 60 分钟之间",
        (SedentaryBreakRange, ZhTw) => "休息判定離開時長需在 1 到 60 分鐘之間",
        (SedentaryBreakRange, EnUs) => "Break reset duration must be between 1 and 60 minutes",
        (SedentaryBreakRange, JaJp) => "休憩判定の離席時間は 1〜60 分の範囲で指定してください",
        (SedentaryBreakRange, KoKr) => "휴식 판정 자리 비움 시간은 1분에서 60분 사이여야 합니다",
        (SedentaryBreakRange, RuRu) => "Длительность паузы для сброса должна быть от 1 до 60 минут",

        (EyeIntervalRange, ZhCn) => "护眼提醒间隔需在 5 到 180 分钟之间",
        (EyeIntervalRange, ZhTw) => "護眼提醒間隔需在 5 到 180 分鐘之間",
        (EyeIntervalRange, EnUs) => "Eye care interval must be between 5 and 180 minutes",
        (EyeIntervalRange, JaJp) => "目の休憩間隔は 5〜180 分の範囲で指定してください",
        (EyeIntervalRange, KoKr) => "눈 휴식 알림 간격은 5분에서 180분 사이여야 합니다",
        (EyeIntervalRange, RuRu) => "Интервал отдыха для глаз должен быть от 5 до 180 минут",

        (EyeLookAwayRange, ZhCn) => "远眺时长需在 5 到 120 秒之间",
        (EyeLookAwayRange, ZhTw) => "遠眺時長需在 5 到 120 秒之間",
        (EyeLookAwayRange, EnUs) => "Look-away duration must be between 5 and 120 seconds",
        (EyeLookAwayRange, JaJp) => "遠くを見る時間は 5〜120 秒の範囲で指定してください",
        (EyeLookAwayRange, KoKr) => "먼 곳 응시 시간은 5초에서 120초 사이여야 합니다",
        (EyeLookAwayRange, RuRu) => "Время взгляда вдаль должно быть от 5 до 120 секунд",

        (MaxDeferRange, ZhCn) => "推迟提醒最长等待时长需在 5 到 240 分钟之间",
        (MaxDeferRange, ZhTw) => "推遲提醒最長等待時長需在 5 到 240 分鐘之間",
        (MaxDeferRange, EnUs) => "Maximum defer time must be between 5 and 240 minutes",
        (MaxDeferRange, JaJp) => {
            "保留リマインダーの最大待機時間は 5〜240 分の範囲で指定してください"
        }
        (MaxDeferRange, KoKr) => "알림 보류 최대 대기 시간은 5분에서 240분 사이여야 합니다",
        (MaxDeferRange, RuRu) => "Максимальное время откладывания должно быть от 5 до 240 минут",

        (InvalidLateNightTime, ZhCn) => "深夜提醒时间格式无效",
        (InvalidLateNightTime, ZhTw) => "深夜提醒時間格式無效",
        (InvalidLateNightTime, EnUs) => "Invalid late night reminder time",
        (InvalidLateNightTime, JaJp) => "深夜リマインダーの時刻形式が無効です",
        (InvalidLateNightTime, KoKr) => "심야 알림 시간 형식이 올바르지 않습니다",
        (InvalidLateNightTime, RuRu) => "Неверный формат времени позднего напоминания",

        (InvalidQuietStartTime, ZhCn) => "安静时段开始时间格式无效",
        (InvalidQuietStartTime, ZhTw) => "安靜時段開始時間格式無效",
        (InvalidQuietStartTime, EnUs) => "Invalid quiet hours start time",
        (InvalidQuietStartTime, JaJp) => "サイレント時間帯の開始時刻が無効です",
        (InvalidQuietStartTime, KoKr) => "방해 금지 시작 시간 형식이 올바르지 않습니다",
        (InvalidQuietStartTime, RuRu) => "Неверный формат времени начала тихих часов",

        (InvalidQuietEndTime, ZhCn) => "安静时段结束时间格式无效",
        (InvalidQuietEndTime, ZhTw) => "安靜時段結束時間格式無效",
        (InvalidQuietEndTime, EnUs) => "Invalid quiet hours end time",
        (InvalidQuietEndTime, JaJp) => "サイレント時間帯の終了時刻が無効です",
        (InvalidQuietEndTime, KoKr) => "방해 금지 종료 시간 형식이 올바르지 않습니다",
        (InvalidQuietEndTime, RuRu) => "Неверный формат времени окончания тихих часов",

        (InvalidWrapUpTime, ZhCn) => "收工总结时间格式无效",
        (InvalidWrapUpTime, ZhTw) => "收工總結時間格式無效",
        (InvalidWrapUpTime, EnUs) => "Invalid daily wrap-up time",
        (InvalidWrapUpTime, JaJp) => "一日のまとめ時刻の形式が無効です",
        (InvalidWrapUpTime, KoKr) => "하루 마무리 시간 형식이 올바르지 않습니다",
        (InvalidWrapUpTime, RuRu) => "Неверный формат времени итогов дня",

        (EmptyExeName, ZhCn) => "进程名不能为空",
        (EmptyExeName, ZhTw) => "處理程序名稱不可為空",
        (EmptyExeName, EnUs) => "Executable name cannot be empty",
        (EmptyExeName, JaJp) => "実行ファイル名は空にできません",
        (EmptyExeName, KoKr) => "실행 파일 이름은 비어 있을 수 없습니다",
        (EmptyExeName, RuRu) => "Имя исполняемого файла не может быть пустым",

        (AppLimitMinutesRange, ZhCn) => "每日限额需在 5 到 1440 分钟之间",
        (AppLimitMinutesRange, ZhTw) => "每日限額需在 5 到 1440 分鐘之間",
        (AppLimitMinutesRange, EnUs) => "Daily limit must be between 5 and 1440 minutes",
        (AppLimitMinutesRange, JaJp) => "1日の上限は 5〜1440 分の範囲で指定してください",
        (AppLimitMinutesRange, KoKr) => "일일 한도는 5분에서 1440분 사이여야 합니다",
        (AppLimitMinutesRange, RuRu) => "Дневной лимит должен быть от 5 до 1440 минут",

        (SaveReminderConfigFailed, ZhCn) => "保存提醒配置失败",
        (SaveReminderConfigFailed, ZhTw) => "儲存提醒設定失敗",
        (SaveReminderConfigFailed, EnUs) => "Failed to save reminder settings",
        (SaveReminderConfigFailed, JaJp) => "リマインダー設定の保存に失敗しました",
        (SaveReminderConfigFailed, KoKr) => "알림 설정 저장 실패",
        (SaveReminderConfigFailed, RuRu) => "Не удалось сохранить настройки напоминаний",

        (RulesSavedDaemonOffline, ZhCn) => {
            "规则已保存；后台服务当前未运行或未响应，将在启动后生效。"
        }
        (RulesSavedDaemonOffline, ZhTw) => {
            "規則已儲存；背景服務目前未執行或未回應，將在啟動後生效。"
        }
        (RulesSavedDaemonOffline, EnUs) => {
            "Rules saved. Background service is not running or did not respond; changes will apply after restart."
        }
        (RulesSavedDaemonOffline, JaJp) => {
            "ルールを保存しました。バックグラウンドサービスが未起動または無応答のため、起動後に反映されます。"
        }
        (RulesSavedDaemonOffline, KoKr) => {
            "규칙이 저장되었습니다. 백그라운드 서비스가 실행 중이 아니거나 응답하지 않아 시작 후 적용됩니다."
        }
        (RulesSavedDaemonOffline, RuRu) => {
            "Правила сохранены. Фоновая служба не запущена или не отвечает; изменения применятся после запуска."
        }

        (UnexpectedDaemonResponse, ZhCn) => "后台服务返回了意外响应",
        (UnexpectedDaemonResponse, ZhTw) => "背景服務傳回了非預期回應",
        (UnexpectedDaemonResponse, EnUs) => "Background service returned an unexpected response",
        (UnexpectedDaemonResponse, JaJp) => {
            "バックグラウンドサービスから予期しない応答がありました"
        }
        (UnexpectedDaemonResponse, KoKr) => "백그라운드 서비스가 예상치 못한 응답을 반환했습니다",
        (UnexpectedDaemonResponse, RuRu) => "Фоновая служба вернула неожиданный ответ",

        (DaemonNotRunningForTest, ZhCn) => {
            "后台记录服务未运行，请先前往「设置」启动后台服务后再测试通知"
        }
        (DaemonNotRunningForTest, ZhTw) => {
            "背景記錄服務未執行，請先前往「設定」啟動背景服務後再測試通知"
        }
        (DaemonNotRunningForTest, EnUs) => {
            "Background service is not running. Start it in Settings before sending a test notification."
        }
        (DaemonNotRunningForTest, JaJp) => {
            "バックグラウンドサービスが停止中です。設定から起動してからテスト通知をお試しください。"
        }
        (DaemonNotRunningForTest, KoKr) => {
            "백그라운드 서비스가 실행 중이 아닙니다. 설정에서 먼저 시작한 뒤 테스트해 주세요."
        }
        (DaemonNotRunningForTest, RuRu) => {
            "Фоновая служба не запущена. Запустите её в настройках перед проверкой уведомлений."
        }

        (ConnectDaemonFailed, ZhCn) => "连接后台服务失败",
        (ConnectDaemonFailed, ZhTw) => "連線背景服務失敗",
        (ConnectDaemonFailed, EnUs) => "Failed to connect to background service",
        (ConnectDaemonFailed, JaJp) => "バックグラウンドサービスへの接続に失敗しました",
        (ConnectDaemonFailed, KoKr) => "백그라운드 서비스 연결 실패",
        (ConnectDaemonFailed, RuRu) => "Не удалось подключиться к фоновой службе",

        (QueryMilestonesFailed, ZhCn) => "查询里程碑进度失败",
        (QueryMilestonesFailed, ZhTw) => "查詢里程碑進度失敗",
        (QueryMilestonesFailed, EnUs) => "Failed to query milestone progress",
        (QueryMilestonesFailed, JaJp) => "マイルストーン進捗の取得に失敗しました",
        (QueryMilestonesFailed, KoKr) => "마일스톤 진행 상태 조회 실패",
        (QueryMilestonesFailed, RuRu) => "Не удалось загрузить прогресс достижений",

        (ClearCelebrationsFailed, ZhCn) => "清空待展示里程碑队列失败",
        (ClearCelebrationsFailed, ZhTw) => "清空待顯示里程碑佇列失敗",
        (ClearCelebrationsFailed, EnUs) => "Failed to clear pending milestone celebrations",
        (ClearCelebrationsFailed, JaJp) => "未表示マイルストーンのクリアに失敗しました",
        (ClearCelebrationsFailed, KoKr) => "대기 중인 마일스톤 알림 초기화 실패",
        (ClearCelebrationsFailed, RuRu) => "Не удалось очистить очередь уведомлений о достижениях",

        (ClearNotifHistoryFailed, ZhCn) => "清空通知历史失败",
        (ClearNotifHistoryFailed, ZhTw) => "清空通知歷史失敗",
        (ClearNotifHistoryFailed, EnUs) => "Failed to clear notification history",
        (ClearNotifHistoryFailed, JaJp) => "通知履歴のクリアに失敗しました",
        (ClearNotifHistoryFailed, KoKr) => "알림 기록 삭제 실패",
        (ClearNotifHistoryFailed, RuRu) => "Не удалось очистить историю уведомлений",

        (PauseDaemonFailed, ZhCn) => "无法暂停后台记录",
        (PauseDaemonFailed, ZhTw) => "無法暫停背景記錄",
        (PauseDaemonFailed, EnUs) => "Unable to pause background tracking",
        (PauseDaemonFailed, JaJp) => "バックグラウンド記録を一時停止できません",
        (PauseDaemonFailed, KoKr) => "백그라운드 기록을 일시 중지할 수 없습니다",
        (PauseDaemonFailed, RuRu) => "Не удалось приостановить фоновый учёт",

        (ResumeDaemonFailed, ZhCn) => "无法恢复后台记录",
        (ResumeDaemonFailed, ZhTw) => "無法恢復背景記錄",
        (ResumeDaemonFailed, EnUs) => "Unable to resume background tracking",
        (ResumeDaemonFailed, JaJp) => "バックグラウンド記録を再開できません",
        (ResumeDaemonFailed, KoKr) => "백그라운드 기록을 재개할 수 없습니다",
        (ResumeDaemonFailed, RuRu) => "Не удалось возобновить фоновый учёт",

        (DaemonExeNotFound, ZhCn) => "未在程序同目录找到 FluentTimeDaemon.exe",
        (DaemonExeNotFound, ZhTw) => "未在程式同目錄找到 FluentTimeDaemon.exe",
        (DaemonExeNotFound, EnUs) => {
            "FluentTimeDaemon.exe was not found in the application directory"
        }
        (DaemonExeNotFound, JaJp) => "アプリディレクトリに FluentTimeDaemon.exe が見つかりません",
        (DaemonExeNotFound, KoKr) => "프로그램 폴더에서 FluentTimeDaemon.exe를 찾을 수 없습니다",
        (DaemonExeNotFound, RuRu) => "Файл FluentTimeDaemon.exe не найден в папке приложения",

        (LaunchDaemonFailed, ZhCn) => "启动后台服务失败",
        (LaunchDaemonFailed, ZhTw) => "啟動背景服務失敗",
        (LaunchDaemonFailed, EnUs) => "Failed to launch background service",
        (LaunchDaemonFailed, JaJp) => "バックグラウンドサービスの起動に失敗しました",
        (LaunchDaemonFailed, KoKr) => "백그라운드 서비스 실행 실패",
        (LaunchDaemonFailed, RuRu) => "Не удалось запустить фоновую службу",

        (ExportDirNotFound, ZhCn) => "目标导出目录不存在",
        (ExportDirNotFound, ZhTw) => "目標匯出目錄不存在",
        (ExportDirNotFound, EnUs) => "Target export directory does not exist",
        (ExportDirNotFound, JaJp) => "エクスポート先ディレクトリが存在しません",
        (ExportDirNotFound, KoKr) => "대상 내보내기 폴더가 존재하지 않습니다",
        (ExportDirNotFound, RuRu) => "Целевая папка экспорта не существует",

        (NoDbToExport, ZhCn) => "尚无可供导出的本地记录数据库",
        (NoDbToExport, ZhTw) => "尚無可供匯出的本機記錄資料庫",
        (NoDbToExport, EnUs) => "No local database available to export yet",
        (NoDbToExport, JaJp) => "エクスポート可能なローカルデータベースがありません",
        (NoDbToExport, KoKr) => "내보낼 로컬 데이터베이스가 아직 없습니다",
        (NoDbToExport, RuRu) => "Локальная база данных для экспорта отсутствует",

        (SnapshotFailed, ZhCn) => "建立一致性快照失败",
        (SnapshotFailed, ZhTw) => "建立一致性快照失敗",
        (SnapshotFailed, EnUs) => "Failed to create consistent read snapshot",
        (SnapshotFailed, JaJp) => "スナップショットの作成に失敗しました",
        (SnapshotFailed, KoKr) => "일관성 스냅샷 생성 실패",
        (SnapshotFailed, RuRu) => "Не удалось создать снимок базы данных",

        (ExportJsonFailed, ZhCn) => "导出 JSON 失败",
        (ExportJsonFailed, ZhTw) => "匯出 JSON 失敗",
        (ExportJsonFailed, EnUs) => "Failed to export JSON",
        (ExportJsonFailed, JaJp) => "JSON のエクスポートに失敗しました",
        (ExportJsonFailed, KoKr) => "JSON 내보내기 실패",
        (ExportJsonFailed, RuRu) => "Не удалось экспортировать JSON",

        (ExportCsvFailed, ZhCn) => "导出 CSV 失败",
        (ExportCsvFailed, ZhTw) => "匯出 CSV 失敗",
        (ExportCsvFailed, EnUs) => "Failed to export CSV",
        (ExportCsvFailed, JaJp) => "CSV のエクスポートに失敗しました",
        (ExportCsvFailed, KoKr) => "CSV 내보내기 실패",
        (ExportCsvFailed, RuRu) => "Не удалось экспортировать CSV",

        (DaemonCommErrorClearAborted, ZhCn) => {
            "后台服务通信异常，为防止旧记录回流已取消删除，请稍后重试"
        }
        (DaemonCommErrorClearAborted, ZhTw) => {
            "背景服務通訊異常，為防止舊記錄回流已取消刪除，請稍後重試"
        }
        (DaemonCommErrorClearAborted, EnUs) => {
            "Background service communication error; deletion aborted to prevent stale data write-back"
        }
        (DaemonCommErrorClearAborted, JaJp) => {
            "バックグラウンドサービスとの通信エラーのため、データ書き戻し防止で削除を中止しました"
        }
        (DaemonCommErrorClearAborted, KoKr) => {
            "백그라운드 서비스 통신 오류로 데이터 재유입을 막기 위해 삭제를 취소했습니다"
        }
        (DaemonCommErrorClearAborted, RuRu) => {
            "Ошибка связи с фоновой службой; удаление отменено во избежание возврата старых данных"
        }

        (DaemonBadStatusClearAborted, ZhCn) => "后台服务返回异常状态，已取消删除",
        (DaemonBadStatusClearAborted, ZhTw) => "背景服務傳回異常狀態，已取消刪除",
        (DaemonBadStatusClearAborted, EnUs) => {
            "Background service returned an invalid status; deletion aborted"
        }
        (DaemonBadStatusClearAborted, JaJp) => {
            "バックグラウンドサービスが異常な状態を返したため削除を中止しました"
        }
        (DaemonBadStatusClearAborted, KoKr) => {
            "백그라운드 서비스가 비정상 상태를 반환하여 삭제를 취소했습니다"
        }
        (DaemonBadStatusClearAborted, RuRu) => {
            "Фоновая служба вернула некорректный статус; удаление отменено"
        }

        (DaemonPauseErrorClearAborted, ZhCn) => "后台未能暂停记录，已取消删除",
        (DaemonPauseErrorClearAborted, ZhTw) => "背景未能暫停記錄，已取消刪除",
        (DaemonPauseErrorClearAborted, EnUs) => {
            "Background service could not pause recording; deletion aborted"
        }
        (DaemonPauseErrorClearAborted, JaJp) => {
            "バックグラウンド記録を一時停止できなかったため削除を中止しました"
        }
        (DaemonPauseErrorClearAborted, KoKr) => {
            "백그라운드 기록을 일시 중지할 수 없어 삭제를 취소했습니다"
        }
        (DaemonPauseErrorClearAborted, RuRu) => {
            "Не удалось приостановить фоновый учёт; удаление отменено"
        }

        (DaemonPauseUnconfirmedClearAborted, ZhCn) => "后台未能确认暂停，已取消删除",
        (DaemonPauseUnconfirmedClearAborted, ZhTw) => "背景未能確認暫停，已取消刪除",
        (DaemonPauseUnconfirmedClearAborted, EnUs) => {
            "Background service did not confirm pause; deletion aborted"
        }
        (DaemonPauseUnconfirmedClearAborted, JaJp) => {
            "バックグラウンドの一時停止確認を得られなかったため削除を中止しました"
        }
        (DaemonPauseUnconfirmedClearAborted, KoKr) => {
            "백그라운드 일시 중지 확인을 받지 못해 삭제를 취소했습니다"
        }
        (DaemonPauseUnconfirmedClearAborted, RuRu) => {
            "Фоновая служба не подтвердила паузу; удаление отменено"
        }

        (DaemonPauseTimeoutClearAborted, ZhCn) => "暂停后台记录超时或失败，已取消删除",
        (DaemonPauseTimeoutClearAborted, ZhTw) => "暫停背景記錄逾時或失敗，已取消刪除",
        (DaemonPauseTimeoutClearAborted, EnUs) => {
            "Timed out or failed while pausing background service; deletion aborted"
        }
        (DaemonPauseTimeoutClearAborted, JaJp) => {
            "バックグラウンド一時停止がタイムアウトまたは失敗したため削除を中止しました"
        }
        (DaemonPauseTimeoutClearAborted, KoKr) => {
            "백그라운드 일시 중지 시간 초과 또는 실패로 삭제를 취소했습니다"
        }
        (DaemonPauseTimeoutClearAborted, RuRu) => {
            "Таймаут или ошибка паузы фоновой службы; удаление отменено"
        }

        (ClearDbFailed, ZhCn) => "清空数据库失败",
        (ClearDbFailed, ZhTw) => "清空資料庫失敗",
        (ClearDbFailed, EnUs) => "Failed to clear database",
        (ClearDbFailed, JaJp) => "データベースの初期化に失敗しました",
        (ClearDbFailed, KoKr) => "데이터베이스 초기화 실패",
        (ClearDbFailed, RuRu) => "Не удалось очистить базу данных",

        (ClearedDaemonResetUnconfirmed, ZhCn) => {
            "数据库已清空，但后台内存缓存未确认重置，请重启后台服务以防旧记录回流。"
        }
        (ClearedDaemonResetUnconfirmed, ZhTw) => {
            "資料庫已清空，但背景記憶體快取未確認重設，請重新啟動背景服務以防舊記錄回流。"
        }
        (ClearedDaemonResetUnconfirmed, EnUs) => {
            "Database cleared, but background service cache reset was not confirmed. Restart the background service to prevent stale writes."
        }
        (ClearedDaemonResetUnconfirmed, JaJp) => {
            "データベースは削除されましたが、バックグラウンドのキャッシュ初期化を確認できませんでした。サービスを再起動してください。"
        }
        (ClearedDaemonResetUnconfirmed, KoKr) => {
            "데이터베이스가 삭제되었으나 백그라운드 캐시 초기화가 확인되지 않았습니다. 서비스를 다시 시작해 주세요."
        }
        (ClearedDaemonResetUnconfirmed, RuRu) => {
            "База очищена, но сброс кэша фоновой службы не подтверждён. Перезапустите службу."
        }

        (FolderNotFound, ZhCn) => "目录不存在",
        (FolderNotFound, ZhTw) => "目錄不存在",
        (FolderNotFound, EnUs) => "Directory does not exist",
        (FolderNotFound, JaJp) => "ディレクトリが存在しません",
        (FolderNotFound, KoKr) => "폴더가 존재하지 않습니다",
        (FolderNotFound, RuRu) => "Каталог не существует",

        (OpenExplorerFailed, ZhCn) => "无法打开资源管理器",
        (OpenExplorerFailed, ZhTw) => "無法開啟檔案總管",
        (OpenExplorerFailed, EnUs) => "Unable to open File Explorer",
        (OpenExplorerFailed, JaJp) => "エクスプローラーを開けませんでした",
        (OpenExplorerFailed, KoKr) => "파일 탐색기를 열 수 없습니다",
        (OpenExplorerFailed, RuRu) => "Не удалось открыть Проводник",

        (SaveFilterRuleFailed, ZhCn) => "保存过滤规则失败",
        (SaveFilterRuleFailed, ZhTw) => "儲存過濾規則失敗",
        (SaveFilterRuleFailed, EnUs) => "Failed to save filter rule",
        (SaveFilterRuleFailed, JaJp) => "フィルタールールの保存に失敗しました",
        (SaveFilterRuleFailed, KoKr) => "필터 규칙 저장 실패",
        (SaveFilterRuleFailed, RuRu) => "Не удалось сохранить правило фильтрации",

        (RuleSavedSyncDbFailed, ZhCn) => "规则已保存，但同步数据库标记失败",
        (RuleSavedSyncDbFailed, ZhTw) => "規則已儲存，但同步資料庫標記失敗",
        (RuleSavedSyncDbFailed, EnUs) => "Rule saved, but syncing database flags failed",
        (RuleSavedSyncDbFailed, JaJp) => "ルールは保存されましたが、データベース同期に失敗しました",
        (RuleSavedSyncDbFailed, KoKr) => {
            "규칙은 저장되었으나 데이터베이스 플래그 동기화에 실패했습니다"
        }
        (RuleSavedSyncDbFailed, RuRu) => "Правило сохранено, но синхронизация с базой не удалась",

        (FilterRuleSavedDaemonOffline, ZhCn) => {
            "过滤规则已保存；后台服务未运行或未响应，将在启动后生效。"
        }
        (FilterRuleSavedDaemonOffline, ZhTw) => {
            "過濾規則已儲存；背景服務未執行或未回應，將在啟動後生效。"
        }
        (FilterRuleSavedDaemonOffline, EnUs) => {
            "Filter rule saved. Background service is not running or did not respond; changes will apply on next start."
        }
        (FilterRuleSavedDaemonOffline, JaJp) => {
            "フィルタールールを保存しました。バックグラウンドサービスが未起動のため次回起動時に反映されます。"
        }
        (FilterRuleSavedDaemonOffline, KoKr) => {
            "필터 규칙이 저장되었습니다. 백그라운드 서비스 시작 후 적용됩니다."
        }
        (FilterRuleSavedDaemonOffline, RuRu) => {
            "Правило сохранено. Изменения вступят в силу после запуска фоновой службы."
        }

        (EmptyExeOrCategory, ZhCn) => "进程名与分类名称均不能为空",
        (EmptyExeOrCategory, ZhTw) => "處理程序名稱與分類名稱均不可為空",
        (EmptyExeOrCategory, EnUs) => "Executable name and category cannot be empty",
        (EmptyExeOrCategory, JaJp) => "実行ファイル名とカテゴリ名は空にできません",
        (EmptyExeOrCategory, KoKr) => "실행 파일 이름과 분류 이름은 비어 있을 수 없습니다",
        (EmptyExeOrCategory, RuRu) => "Имя файла и категория не могут быть пустыми",

        (SaveCategoryFailed, ZhCn) => "保存应用分类失败",
        (SaveCategoryFailed, ZhTw) => "儲存應用程式分類失敗",
        (SaveCategoryFailed, EnUs) => "Failed to save app category",
        (SaveCategoryFailed, JaJp) => "アプリカテゴリの保存に失敗しました",
        (SaveCategoryFailed, KoKr) => "앱 분류 저장 실패",
        (SaveCategoryFailed, RuRu) => "Не удалось сохранить категорию приложения",

        (SaveAppLimitFailed, ZhCn) => "保存应用限额失败",
        (SaveAppLimitFailed, ZhTw) => "儲存應用程式限額失敗",
        (SaveAppLimitFailed, EnUs) => "Failed to save app limit",
        (SaveAppLimitFailed, JaJp) => "アプリ上限の保存に失敗しました",
        (SaveAppLimitFailed, KoKr) => "앱 사용 한도 저장 실패",
        (SaveAppLimitFailed, RuRu) => "Не удалось сохранить лимит приложения",

        (AppLimitSavedDaemonOffline, ZhCn) => {
            "应用限额已保存；后台服务未运行或未响应，将在启动后生效。"
        }
        (AppLimitSavedDaemonOffline, ZhTw) => {
            "應用程式限額已儲存；背景服務未執行或未回應，將在啟動後生效。"
        }
        (AppLimitSavedDaemonOffline, EnUs) => {
            "App limit saved. Background service is not running or did not respond; changes will apply on next start."
        }
        (AppLimitSavedDaemonOffline, JaJp) => {
            "アプリ上限を保存しました。バックグラウンドサービス起動後に反映されます。"
        }
        (AppLimitSavedDaemonOffline, KoKr) => {
            "앱 한도가 저장되었습니다. 백그라운드 서비스 시작 후 적용됩니다."
        }
        (AppLimitSavedDaemonOffline, RuRu) => {
            "Лимит сохранён. Изменения применятся после запуска фоновой службы."
        }

        (UnsupportedQuickReminder, ZhCn) => "不支持的快捷提醒类型",
        (UnsupportedQuickReminder, ZhTw) => "不支援的快速提醒類型",
        (UnsupportedQuickReminder, EnUs) => "Unsupported reminder type",
        (UnsupportedQuickReminder, JaJp) => "未対応のクイックリマインダー種別です",
        (UnsupportedQuickReminder, KoKr) => "지원하지 않는 빠른 알림 유형입니다",
        (UnsupportedQuickReminder, RuRu) => "Неподдерживаемый тип напоминания",

        (SaveQuickReminderFailed, ZhCn) => "保存提醒开关失败",
        (SaveQuickReminderFailed, ZhTw) => "儲存提醒開關失敗",
        (SaveQuickReminderFailed, EnUs) => "Failed to save reminder toggle",
        (SaveQuickReminderFailed, JaJp) => "リマインダー切替の保存に失敗しました",
        (SaveQuickReminderFailed, KoKr) => "알림 상태 저장 실패",
        (SaveQuickReminderFailed, RuRu) => "Не удалось сохранить состояние напоминания",

        (ReminderStateSavedDaemonOffline, ZhCn) => {
            "提醒状态已保存；后台服务未运行或未响应，将在启动后生效。"
        }
        (ReminderStateSavedDaemonOffline, ZhTw) => {
            "提醒狀態已儲存；背景服務未執行或未回應，將在啟動後生效。"
        }
        (ReminderStateSavedDaemonOffline, EnUs) => {
            "Reminder state saved. Background service is not running or did not respond; changes will apply on next start."
        }
        (ReminderStateSavedDaemonOffline, JaJp) => {
            "リマインダー状態を保存しました。バックグラウンドサービス起動後に反映されます。"
        }
        (ReminderStateSavedDaemonOffline, KoKr) => {
            "알림 상태가 저장되었습니다. 백그라운드 서비스 시작 후 적용됩니다."
        }
        (ReminderStateSavedDaemonOffline, RuRu) => {
            "Состояние напоминания сохранено и применится после запуска фоновой службы."
        }

        (GenerateReportFailed, ZhCn) => "生成周期报告失败",
        (GenerateReportFailed, ZhTw) => "產生週期報告失敗",
        (GenerateReportFailed, EnUs) => "Failed to generate period report",
        (GenerateReportFailed, JaJp) => "期間レポートの生成に失敗しました",
        (GenerateReportFailed, KoKr) => "기간 리포트 생성 실패",
        (GenerateReportFailed, RuRu) => "Не удалось сформировать отчёт",

        (InvalidProtocolUri, ZhCn) => "无法解析协议 URI",
        (InvalidProtocolUri, ZhTw) => "無法解析通訊協定 URI",
        (InvalidProtocolUri, EnUs) => "Unable to parse protocol URI",
        (InvalidProtocolUri, JaJp) => "プロトコル URI を解析できません",
        (InvalidProtocolUri, KoKr) => "프로토콜 URI를 구문 분석할 수 없습니다",
        (InvalidProtocolUri, RuRu) => "Не удалось разобрать URI протокола",

        (ForwardSnoozeFailed, ZhCn) => "转发提醒指令失败",
        (ForwardSnoozeFailed, ZhTw) => "轉發提醒指令失敗",
        (ForwardSnoozeFailed, EnUs) => "Failed to forward reminder action",
        (ForwardSnoozeFailed, JaJp) => "リマインダー操作の転送に失敗しました",
        (ForwardSnoozeFailed, KoKr) => "알림 명령 전달 실패",
        (ForwardSnoozeFailed, RuRu) => "Не удалось передать команду напоминания",

        (AutostartSetFailed, ZhCn) => "修改开机自启失败",
        (AutostartSetFailed, ZhTw) => "修改開機自動啟動失敗",
        (AutostartSetFailed, EnUs) => "Failed to update launch at startup setting",
        (AutostartSetFailed, JaJp) => "自動起動設定の変更に失敗しました",
        (AutostartSetFailed, KoKr) => "시작 프로그램 설정 변경 실패",
        (AutostartSetFailed, RuRu) => "Не удалось изменить настройку автозапуска",

        (UnknownCommand, ZhCn) => "未知命令",
        (UnknownCommand, ZhTw) => "未知命令",
        (UnknownCommand, EnUs) => "Unknown command",
        (UnknownCommand, JaJp) => "不明なコマンド",
        (UnknownCommand, KoKr) => "알 수 없는 명령",
        (UnknownCommand, RuRu) => "Неизвестная команда",
    }
}

pub fn with_detail(msg: Msg, locale: Locale, detail: impl std::fmt::Display) -> String {
    let sep = match locale {
        Locale::ZhCn | Locale::ZhTw | Locale::JaJp => "：",
        Locale::EnUs | Locale::KoKr | Locale::RuRu => ": ",
    };
    format!("{}{sep}{detail}", text(msg, locale))
}

#[cfg(test)]
mod tests {
    use super::*;
    use fluenttime_core::daytime::FixedOffset;
    use time::macros::date;

    #[test]
    fn ffi_l10n_helpers_cover_all_six_locales() {
        let tz = FixedOffset(8 * 3600);
        let d = date!(2026 - 12 - 20);
        let input = InputCounts {
            keys: 1200,
            lclick: 180,
            rclick: 20,
            mclick: 5,
            scroll: 90,
            mouse_mm: 52_000,
        };
        let kinds = [
            nk::KIND_SEDENTARY,
            nk::KIND_EYE,
            nk::KIND_LATE_NIGHT,
            nk::KIND_APP_LIMIT,
            nk::KIND_MORNING,
            nk::KIND_WRAP_UP,
            nk::KIND_WELCOME,
            nk::KIND_MILESTONE,
            nk::KIND_ACHIEVEMENT,
            nk::KIND_TEST,
        ];
        for loc in Locale::ALL {
            for k in kinds {
                let (cat, label) = notification_kind_meta(k, loc);
                assert!(!cat.is_empty() && !label.is_empty());
            }
            let basis = basis_label("week", true, loc);
            assert!(!basis.is_empty());
            assert!(format_delta_text(600, 1200, basis, loc).is_some());
            assert!(format_count_delta_text(100, 200, basis, loc).is_some());
            assert!(format_distance_delta_text(5000, 10000, basis, loc).is_some());
            assert!(!vk_label(0x20, loc).is_empty());
            assert!(!vk_label(0xA0, loc).is_empty());
            assert!(!vk_label(0x61, loc).is_empty());
            for ime_vk in [
                0x15, 0x19, 0x1C, 0x1D, 0xE2, 0xF0, 0xF1, 0xF2, 0xF3, 0xF4, 0xF5,
            ] {
                let lbl = vk_label(ime_vk, loc);
                assert!(
                    !lbl.is_empty() && !lbl.starts_with("VK 0x"),
                    "vk=0x{ime_vk:02X} loc={loc:?} got={lbl}"
                );
            }
            assert_eq!(vk_label_for_layout(0xC0, loc, KeyboardLayout::Jis109), "@");
            assert_eq!(vk_label_for_layout(0xDE, loc, KeyboardLayout::Jis109), "^");
            assert_eq!(vk_label_for_layout(0xDC, loc, KeyboardLayout::Jis109), "¥");
            assert_eq!(vk_label_for_layout(0xBA, loc, KeyboardLayout::Jis109), ":");
            assert_eq!(vk_label_for_layout(0xBB, loc, KeyboardLayout::Jis109), ";");
            assert_eq!(vk_label_for_layout(0xE2, loc, KeyboardLayout::Jis109), "\\");
            assert_eq!(vk_label_for_layout(0xC0, loc, KeyboardLayout::Full104), "`");
            assert!(format_last_flush_label(Some(1000), 1002, loc).is_some());
            assert!(format_last_flush_label(Some(1000), 1030, loc).is_some());
            assert!(format_last_flush_label(Some(1000), 1300, loc).is_some());
            assert!(format_last_flush_label(Some(1000), 5000, loc).is_some());
            assert!(!safe_keys_convert_text(0, d, loc).is_empty());
            assert!(!safe_keys_convert_text(100, d, loc).is_empty());
            assert!(!safe_keys_convert_text(1200, d, loc).is_empty());
            assert!(!safe_mouse_convert_text(0, d, loc).is_empty());
            assert!(!safe_mouse_convert_text(10_000, d, loc).is_empty());
            assert!(!safe_mouse_convert_text(60_000, d, loc).is_empty());
            assert!(!safe_mouse_convert_text(500_000, d, loc).is_empty());
            assert!(!safe_mouse_convert_text(1_000_000, d, loc).is_empty());
            assert!(!safe_scroll_convert_text(0, d, loc).is_empty());
            assert!(!safe_scroll_convert_text(10, d, loc).is_empty());
            assert!(!safe_scroll_convert_text(500, d, loc).is_empty());
            assert!(!safe_clicks_convert_text(&input, loc).is_empty());
            assert!(!pause_status_text(None, 1000, &tz, loc).is_empty());
            assert!(!pause_status_text(Some(3600), 1000, &tz, loc).is_empty());
            assert!(!daemon_offline_status(loc).is_empty());
            assert!(!app_fallback_name(7, loc).is_empty());
            assert!(!longest_focus_at_label(d, "09:00", loc).is_empty());
            assert!(!queued_snooze_detail("14:30", loc).is_empty());
            assert!(!queued_defer_detail("14:30", loc).is_empty());
            assert!(!empty_report_title("week", (2026, 11), 2026, loc).is_empty());
            assert!(!empty_report_title("month", (2026, 11), 2026, loc).is_empty());
            assert!(!empty_report_title("year", (2026, 11), 2026, loc).is_empty());
            assert!(!test_notification_sent_msg(loc).is_empty());
            assert!(!text(Msg::UnknownCommand, loc).is_empty());
            let wl: WidgetLabels = widget_labels(loc);
            assert!(!wl.today_heading.is_empty());
            assert!(!wl.today_short_heading.is_empty());
            assert!(!wl.yesterday_heading.is_empty());
            assert!(!wl.yesterday_short_heading.is_empty());
            assert!(!wl.toggle_day_tooltip.is_empty());
            assert!(!wl.toggle_view_tooltip.is_empty());
            assert!(!wl.avg_short_tab.is_empty());
            assert!(!wl.total_short_tab.is_empty());
            assert!(!wl.heatmap_short_tab.is_empty());
            assert!(!wl.hourly_short_tab.is_empty());
            assert!(!wl.view_all_label.is_empty());
            assert!(!wl.keys_label.is_empty());
            assert!(!wl.clicks_label.is_empty());
            assert!(!wl.mouse_label.is_empty());
            assert!(!wl.top_apps_heading.is_empty());
            assert!(!wl.trend_heading.is_empty());
            assert!(!wl.empty_today_text.is_empty());
            assert!(!wl.updated_prefix.is_empty());
            assert!(!wl.refresh_action.is_empty());
            assert!(!wl.pause_action.is_empty());
            assert!(!wl.resume_action.is_empty());
            assert!(!wl.start_daemon_action.is_empty());
            assert!(!wl.open_app_action.is_empty());
            assert!(!wl.status_recording_short.is_empty());
            assert!(!wl.status_paused_short.is_empty());
            assert!(!wl.status_offline_short.is_empty());
            assert!(!wl.active_apps_label.is_empty());
            assert!(!wl.top_category_label.is_empty());
            assert!(!wl.longest_app_label.is_empty());
            assert!(!wl.categories_heading.is_empty());
            assert!(!wl.daily_avg_label.is_empty());
            assert!(!wl.vs_last_week_label.is_empty());
            assert!(!wl.streak_label.is_empty());
            assert!(!wl.peak_hour_label.is_empty());
            assert!(!wl.heatmap_28d_heading.is_empty());
            assert!(!wl.week_categories_heading.is_empty());
            assert!(!wl.less_label.is_empty());
            assert!(!wl.more_label.is_empty());
            assert!(!wl.lclick_label.is_empty());
            assert!(!wl.rclick_label.is_empty());
            assert!(!wl.scroll_label.is_empty());
            assert!(!wl.hourly_keys_heading.is_empty());
            assert!(!wl.key_heatmap_heading.is_empty());
            assert!(!wl.shortcuts_heading.is_empty());
            assert!(!wl.privacy_keys_note.is_empty());
            assert!(wl.hour_ticks.iter().all(|t| !t.is_empty()));

            assert_eq!(widget_category_meta("开发", loc).color_index, 0);
            assert_eq!(widget_category_meta("浏览", loc).color_index, 1);
            assert_eq!(widget_category_meta("效率", loc).color_index, 2);
            assert_eq!(widget_category_meta("沟通", loc).color_index, 3);
            assert_eq!(widget_category_meta("媒体", loc).color_index, 4);
            assert_eq!(widget_category_meta("游戏", loc).color_index, 5);
            assert_eq!(widget_category_meta("遊戲", loc).color_index, 5);
            assert_eq!(widget_category_meta("game", loc).color_index, 5);
            assert_eq!(widget_category_meta("games", loc).color_index, 5);
            assert_eq!(widget_category_meta("设计", loc).color_index, 6);
            assert_eq!(widget_category_meta("設計", loc).color_index, 6);
            assert_eq!(widget_category_meta("design", loc).color_index, 6);
            assert_eq!(widget_category_meta("系统", loc).color_index, 7);
            assert_eq!(widget_category_meta("其他", loc).color_index, 7);
            assert_eq!(widget_category_meta("自定义分组", loc).color_index, 7);
            assert!(widget_heatmap_row_labels(loc).iter().all(|s| !s.is_empty()));
            assert!(!format_widget_streak_text(14, loc).is_empty());
            assert!(!format_widget_total_days_text(42, loc).is_empty());
            assert!(format_widget_week_delta_text(1800, Some(720), loc).is_some());
            assert!(format_widget_week_delta_text(720, Some(1800), loc).is_some());
            assert!(format_widget_week_delta_text(720, Some(720), loc).is_some());
            assert_eq!(format_widget_week_delta_text(720, None, loc), None);
            assert_eq!(format_widget_keys_delta_text(500, 0, loc), None);
            assert!(format_widget_keys_delta_text(500, 300, loc).is_some());
            assert!(format_widget_keys_delta_text(300, 300, loc).is_some());
            assert_eq!(
                format_widget_keys_delta_text_for_day(500, 0, false, loc),
                None
            );
            assert!(format_widget_keys_delta_text_for_day(500, 300, false, loc).is_some());
            assert!(format_widget_keys_delta_text_for_day(300, 300, false, loc).is_some());
            assert!(!format_delta_compact_text(0, loc).is_empty());
            assert!(!format_delta_compact_text(4500, loc).is_empty());
            assert!(!format_delta_compact_text(-1200, loc).is_empty());
        }
        assert_eq!(format_delta_compact_text(0, Locale::ZhCn), "持平");
        assert_eq!(
            format_delta_compact_text(4500, Locale::ZhCn),
            "多 1小时15分"
        );
        assert_eq!(format_delta_compact_text(-1200, Locale::ZhCn), "少 20分");
        assert_eq!(format_delta_compact_text(4500, Locale::EnUs), "+1h 15m");
        assert_eq!(format_delta_compact_text(-1200, Locale::EnUs), "-20m");
        assert_eq!(
            format_widget_week_delta_text(30 * 60, Some(12 * 60), Locale::EnUs).as_deref(),
            Some("+18m")
        );
        assert_eq!(
            format_widget_week_delta_text(18 * 60, Some(30 * 60), Locale::EnUs).as_deref(),
            Some("-12m")
        );
        assert_eq!(
            format_widget_week_delta_text(18 * 60 + 10, Some(18 * 60), Locale::EnUs).as_deref(),
            Some("±0m")
        );
        assert_eq!(format_widget_streak_text(14, Locale::ZhCn), "14 天");
        assert_eq!(format_widget_streak_text(14, Locale::EnUs), "14d");
        assert_eq!(
            format_widget_total_days_text(42, Locale::ZhCn),
            "累计 42 天"
        );
        assert_eq!(format_widget_total_days_text(42, Locale::EnUs), "42 days");
    }
}
