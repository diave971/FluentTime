//! 时段问候语、每日摘要与周期报告总结句。
//!
//! 语气规范：简洁、客观、中性，无拟人说教与感叹评判，只陈述客观使用数据。

use time::Date;

use super::{pick_fun_in, stable_index};
use crate::daytime::{TimeZone, local_hour};
use crate::i18n::{Locale, format_amount_in, format_duration_in};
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
        self.greeting_in(Locale::ZhCn)
    }

    pub fn greeting_in(self, locale: Locale) -> &'static str {
        match (self, locale) {
            (TimeOfDay::Morning, Locale::ZhCn) => "早上好",
            (TimeOfDay::Morning, Locale::ZhTw) => "早安",
            (TimeOfDay::Morning, Locale::EnUs) => "Good morning",
            (TimeOfDay::Morning, Locale::JaJp) => "おはようございます",
            (TimeOfDay::Morning, Locale::KoKr) => "좋은 아침입니다",
            (TimeOfDay::Morning, Locale::RuRu) => "Доброе утро",

            (TimeOfDay::Noon, Locale::ZhCn) => "中午好",
            (TimeOfDay::Noon, Locale::ZhTw) => "午安",
            (TimeOfDay::Noon, Locale::EnUs) => "Good midday",
            (TimeOfDay::Noon, Locale::JaJp) => "こんにちは",
            (TimeOfDay::Noon, Locale::KoKr) => "점심시간입니다",
            (TimeOfDay::Noon, Locale::RuRu) => "Добрый день",

            (TimeOfDay::Afternoon, Locale::ZhCn) => "下午好",
            (TimeOfDay::Afternoon, Locale::ZhTw) => "下午好",
            (TimeOfDay::Afternoon, Locale::EnUs) => "Good afternoon",
            (TimeOfDay::Afternoon, Locale::JaJp) => "こんにちは",
            (TimeOfDay::Afternoon, Locale::KoKr) => "좋은 오후입니다",
            (TimeOfDay::Afternoon, Locale::RuRu) => "Добрый день",

            (TimeOfDay::Evening, Locale::ZhCn) => "晚上好",
            (TimeOfDay::Evening, Locale::ZhTw) => "晚安",
            (TimeOfDay::Evening, Locale::EnUs) => "Good evening",
            (TimeOfDay::Evening, Locale::JaJp) => "こんばんは",
            (TimeOfDay::Evening, Locale::KoKr) => "좋은 저녁입니다",
            (TimeOfDay::Evening, Locale::RuRu) => "Добрый вечер",

            (TimeOfDay::LateNight, Locale::ZhCn) => "夜深了",
            (TimeOfDay::LateNight, Locale::ZhTw) => "夜深了",
            (TimeOfDay::LateNight, Locale::EnUs) => "Late night",
            (TimeOfDay::LateNight, Locale::JaJp) => "深夜です",
            (TimeOfDay::LateNight, Locale::KoKr) => "늦은 밤입니다",
            (TimeOfDay::LateNight, Locale::RuRu) => "Поздний час",
        }
    }

    fn salt(self) -> u64 {
        self as u64 + 100
    }
}

/// 问候语（按本地时间）。
pub fn greeting(ts: i64, tz: &dyn TimeZone) -> &'static str {
    greeting_in(ts, tz, Locale::ZhCn)
}

pub fn greeting_in(ts: i64, tz: &dyn TimeZone, locale: Locale) -> &'static str {
    TimeOfDay::at(ts, tz).greeting_in(locale)
}

/// 累计记录天数摘要。
pub fn days_together_line(days: i64) -> String {
    days_together_line_in(days, Locale::ZhCn)
}

pub fn days_together_line_in(days: i64, locale: Locale) -> String {
    if days <= 1 {
        match locale {
            Locale::ZhCn => "开始本地记录的第 1 天",
            Locale::ZhTw => "開始本機記錄的第 1 天",
            Locale::EnUs => "Day 1 of local tracking",
            Locale::JaJp => "ローカル記録 1 日目",
            Locale::KoKr => "로컬 기록 1일째",
            Locale::RuRu => "День 1 локального учёта",
        }
        .to_string()
    } else {
        match locale {
            Locale::ZhCn => format!("已累计记录第 {days} 天"),
            Locale::ZhTw => format!("已累計記錄第 {days} 天"),
            Locale::EnUs => format!("Day {days} of local tracking"),
            Locale::JaJp => format!("累計記録 {days} 日目"),
            Locale::KoKr => format!("누적 기록 {days}일째"),
            Locale::RuRu => format!("День {days} локального учёта"),
        }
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

fn morning_empty_lines(locale: Locale) -> &'static [&'static str] {
    match locale {
        Locale::ZhCn => &["新的一天已开始记录", "今日尚无活跃使用记录"],
        Locale::ZhTw => &["新的一天已開始記錄", "今日尚無活躍使用記錄"],
        Locale::EnUs => &[
            "Tracking started for a new day",
            "No active screen time recorded yet today",
        ],
        Locale::JaJp => &[
            "新しい一日の記録を開始しました",
            "本日のアクティブ記録はまだありません",
        ],
        Locale::KoKr => &[
            "새로운 하루의 기록을 시작했습니다",
            "오늘 활성 사용 기록이 아직 없습니다",
        ],
        Locale::RuRu => &[
            "Учёт нового дня запущен",
            "За сегодня пока нет активного времени",
        ],
    }
}

fn noon_lines(locale: Locale) -> &'static [&'static str] {
    match locale {
        Locale::ZhCn => &["已进入午间时段", "午间时段，注意适时休息"],
        Locale::ZhTw => &["已進入午間時段", "午間時段，注意適時休息"],
        Locale::EnUs => &["Midday period", "Midday break is a good time to rest"],
        Locale::JaJp => &["昼の時間帯です", "昼休みは適度に休憩を取りましょう"],
        Locale::KoKr => &["점심 시간대입니다", "점심 시간에는 잠시 휴식을 취해 보세요"],
        Locale::RuRu => &["Дневное время", "Днём полезно сделать короткий перерыв"],
    }
}

fn evening_lines(locale: Locale) -> &'static [&'static str] {
    match locale {
        Locale::ZhCn => &["已进入晚间时段", "晚间时段，注意合理安排休息"],
        Locale::ZhTw => &["已進入晚間時段", "晚間時段，注意合理安排休息"],
        Locale::EnUs => &["Evening period", "Evening hours, plan time to rest"],
        Locale::JaJp => &["夜の時間帯です", "夜は無理のないペースで過ごしましょう"],
        Locale::KoKr => &[
            "저녁 시간대입니다",
            "저녁 시간에는 적절한 휴식을 계획해 보세요",
        ],
        Locale::RuRu => &["Вечернее время", "Вечером стоит запланировать отдых"],
    }
}

fn late_lines(locale: Locale) -> &'static [&'static str] {
    match locale {
        Locale::ZhCn => &["当前为深夜时段", "已进入深夜时段，注意合理作息"],
        Locale::ZhTw => &["目前為深夜時段", "已進入深夜時段，注意合理作息"],
        Locale::EnUs => &[
            "Late night hours",
            "Late night hours, keep a balanced sleep schedule",
        ],
        Locale::JaJp => &[
            "深夜の時間帯です",
            "深夜帯に入っています。休息を意識しましょう",
        ],
        Locale::KoKr => &[
            "심야 시간대입니다",
            "늦은 시간입니다. 수면 일정을 고려해 보세요",
        ],
        Locale::RuRu => &[
            "Позднее время суток",
            "Сейчас поздний час, следите за режимом сна",
        ],
    }
}

/// 每日摘要句：根据时段与当日数据，按「日期 + 时段」稳定地生成一句客观摘要。
pub fn daily_summary_line(ctx: &DailyContext, tod: TimeOfDay) -> String {
    daily_summary_line_in(ctx, tod, Locale::ZhCn)
}

pub fn daily_summary_line_in(ctx: &DailyContext, tod: TimeOfDay, locale: Locale) -> String {
    let day = ctx.day.unwrap_or(Date::MIN);
    let mut pool: Vec<String> = Vec::new();
    let has_data = ctx.screen_secs > 0 || !ctx.input.is_zero();
    match tod {
        TimeOfDay::LateNight => pool.extend(late_lines(locale).iter().map(|s| (*s).to_string())),
        TimeOfDay::Morning if !has_data => {
            pool.extend(morning_empty_lines(locale).iter().map(|s| (*s).to_string()));
        }
        TimeOfDay::Noon => pool.extend(noon_lines(locale).iter().map(|s| (*s).to_string())),
        TimeOfDay::Evening => pool.extend(evening_lines(locale).iter().map(|s| (*s).to_string())),
        _ => {}
    }
    if has_data {
        if let Some(fun) = pick_fun_in(&ctx.input, ctx.screen_secs, day, locale) {
            pool.push(fun);
        }
        if let Some(app) = ctx.top_app.as_deref().filter(|a| !a.is_empty()) {
            pool.push(match locale {
                Locale::ZhCn => format!("今日使用时长最长的是 {app}"),
                Locale::ZhTw => format!("今日使用時長最長的是 {app}"),
                Locale::EnUs => format!("Most used app today: {app}"),
                Locale::JaJp => format!("本日最も長く使用したアプリは {app} です"),
                Locale::KoKr => format!("오늘 가장 오래 사용한 앱은 {app}입니다"),
                Locale::RuRu => format!("Самое используемое приложение сегодня: {app}"),
            });
        }
        if ctx.screen_secs >= 60 {
            let dur = format_duration_in(ctx.screen_secs, locale);
            pool.push(match locale {
                Locale::ZhCn => format!("今日累计屏幕使用 {dur}"),
                Locale::ZhTw => format!("今日累計螢幕使用 {dur}"),
                Locale::EnUs => format!("Total screen time today: {dur}"),
                Locale::JaJp => format!("本日の累計スクリーン時間は {dur} です"),
                Locale::KoKr => format!("오늘 누적 화면 사용 시간: {dur}"),
                Locale::RuRu => format!("Экранное время за сегодня: {dur}"),
            });
        }
    }
    if ctx.days_together > 1 && ctx.days_together % 100 == 0 {
        // 整百天优先
        return days_together_line_in(ctx.days_together, locale);
    }
    if pool.is_empty() {
        pool.push(
            match locale {
                Locale::ZhCn => "后台统计运行中",
                Locale::ZhTw => "背景統計執行中",
                Locale::EnUs => "Background tracking is running",
                Locale::JaJp => "バックグラウンド統計が稼働中",
                Locale::KoKr => "백그라운드 통계 실행 중",
                Locale::RuRu => "Фоновый учёт активен",
            }
            .to_string(),
        );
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
        self.noun_in(Locale::ZhCn)
    }

    pub fn noun_in(self, locale: Locale) -> &'static str {
        match (self, locale) {
            (Period::Week, Locale::ZhCn) => "本周",
            (Period::Week, Locale::ZhTw) => "本週",
            (Period::Week, Locale::EnUs) => "This week",
            (Period::Week, Locale::JaJp) => "今週",
            (Period::Week, Locale::KoKr) => "이번 주",
            (Period::Week, Locale::RuRu) => "За эту неделю",

            (Period::Month, Locale::ZhCn) => "本月",
            (Period::Month, Locale::ZhTw) => "本月",
            (Period::Month, Locale::EnUs) => "This month",
            (Period::Month, Locale::JaJp) => "今月",
            (Period::Month, Locale::KoKr) => "이번 달",
            (Period::Month, Locale::RuRu) => "За этот месяц",

            (Period::Year, Locale::ZhCn) => "今年",
            (Period::Year, Locale::ZhTw) => "今年",
            (Period::Year, Locale::EnUs) => "This year",
            (Period::Year, Locale::JaJp) => "今年",
            (Period::Year, Locale::KoKr) => "올해",
            (Period::Year, Locale::RuRu) => "За этот год",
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
    report_summary_line_in(period, total_secs, input, top_app, seed_day, Locale::ZhCn)
}

pub fn report_summary_line_in(
    period: Period,
    total_secs: i64,
    input: &InputCounts,
    top_app: Option<&str>,
    seed_day: Date,
    locale: Locale,
) -> String {
    let noun = period.noun_in(locale);
    if total_secs <= 0 && input.is_zero() {
        return match locale {
            Locale::ZhCn => format!("{noun}暂无屏幕使用记录"),
            Locale::ZhTw => format!("{noun}暫無螢幕使用記錄"),
            Locale::EnUs => format!("No screen time recorded for {}", noun.to_ascii_lowercase()),
            Locale::JaJp => format!("{noun}のスクリーン使用記録はありません"),
            Locale::KoKr => format!("{noun} 화면 사용 기록이 없습니다"),
            Locale::RuRu => format!("{noun} нет записей экранного времени"),
        };
    }
    let dur = format_duration_in(total_secs, locale);
    let mut pool = vec![match locale {
        Locale::ZhCn => format!("{noun}累计屏幕使用 {dur}"),
        Locale::ZhTw => format!("{noun}累計螢幕使用 {dur}"),
        Locale::EnUs => format!("{noun}'s total screen time: {dur}"),
        Locale::JaJp => format!("{noun}の累計スクリーン時間は {dur} です"),
        Locale::KoKr => format!("{noun} 누적 화면 사용 시간은 {dur}입니다"),
        Locale::RuRu => format!("{noun} экранное время составило {dur}"),
    }];
    if let Some(app) = top_app.filter(|a| !a.is_empty()) {
        pool.push(match locale {
            Locale::ZhCn => format!("{noun}最常使用的应用是 {app}"),
            Locale::ZhTw => format!("{noun}最常使用的應用程式是 {app}"),
            Locale::EnUs => format!("Top app {}: {app}", noun.to_ascii_lowercase()),
            Locale::JaJp => format!("{noun}最も多く使用したアプリは {app} です"),
            Locale::KoKr => format!("{noun} 가장 많이 사용한 앱은 {app}입니다"),
            Locale::RuRu => format!("{noun} чаще всего использовалось приложение {app}"),
        });
    }
    if input.keys > 0 {
        let pages = format_amount_in(super::book_pages(input.keys), locale);
        pool.push(match locale {
            Locale::ZhCn => format!("{noun}按键总量约相当于 {pages} 页《小王子》"),
            Locale::ZhTw => format!("{noun}按鍵總量約相當於 {pages} 頁《小王子》"),
            Locale::EnUs => {
                format!("{noun}'s keystrokes equal about {pages} pages of The Little Prince")
            }
            Locale::JaJp => {
                format!("{noun}のキー入力量は『星の王子さま』約 {pages} ページ相当です")
            }
            Locale::KoKr => format!("{noun} 키 입력량은 『어린 왕자』 약 {pages}페이지 분량입니다"),
            Locale::RuRu => {
                format!("{noun} нажатия клавиш — около {pages} стр. «Маленького принца»")
            }
        });
    }
    if input.mouse_mm > 0 {
        let laps = format_amount_in(super::track_laps(input.mouse_mm), locale);
        pool.push(match locale {
            Locale::ZhCn => format!("{noun}鼠标移动距离约相当于操场 {laps} 圈"),
            Locale::ZhTw => format!("{noun}滑鼠移動距離約相當於操場 {laps} 圈"),
            Locale::EnUs => format!("{noun}'s mouse travel equals about {laps} track laps"),
            Locale::JaJp => format!("{noun}のマウス移動距離はトラック約 {laps} 周分です"),
            Locale::KoKr => format!("{noun} 마우스 이동 거리는 트랙 약 {laps}바퀴 분량입니다"),
            Locale::RuRu => format!("{noun} путь курсора составил около {laps} кругов по стадиону"),
        });
    }
    let i = stable_index(seed_day, 200 + period as u64, pool.len());
    pool.swap_remove(i)
}
