//! 提醒通知文案：简洁、清晰、中性的 Windows 11 系统提示风格。

use time::Date;

use super::ReminderKind;
use crate::convert::stable_index;
use crate::i18n::{Locale, format_duration_in};

/// 一条提醒 / 通知的文字。
#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Message {
    pub title: String,
    pub body: String,
    /// 按钮文字
    pub button: &'static str,
    /// 保留字段（无吉祥物插画，统一空字符串）
    pub illustration: &'static str,
}

fn pick<'a>(options: &[&'a str], day: Date, salt: u64) -> &'a str {
    options[stable_index(day, salt, options.len())]
}

fn got_it_button(locale: Locale) -> &'static str {
    match locale {
        Locale::ZhCn => "知道了",
        Locale::ZhTw => "知道了",
        Locale::EnUs => "Got it",
        Locale::JaJp => "了解",
        Locale::KoKr => "확인",
        Locale::RuRu => "Понятно",
    }
}

/// 提醒文案（默认简体中文）。
pub fn reminder_message(kind: &ReminderKind, day: Date) -> Message {
    reminder_message_in(kind, day, Locale::ZhCn)
}

/// 多语言提醒文案。
pub fn reminder_message_in(kind: &ReminderKind, day: Date, locale: Locale) -> Message {
    let button = got_it_button(locale);
    match kind {
        ReminderKind::Sedentary { minutes } => {
            let dur = format_duration_in(i64::from(*minutes) * 60, locale);
            let title = match locale {
                Locale::ZhCn => "休息提醒",
                Locale::ZhTw => "休息提醒",
                Locale::EnUs => "Break reminder",
                Locale::JaJp => "休憩リマインダー",
                Locale::KoKr => "휴식 알림",
                Locale::RuRu => "Напоминание о перерыве",
            }
            .to_string();
            let body = match locale {
                Locale::ZhCn => format!(
                    "已连续活跃 {dur}，{}",
                    pick(
                        &[
                            "建议起身活动片刻",
                            "建议暂时离开屏幕放松肩颈",
                            "建议补充水分并短暂休息",
                        ],
                        day,
                        301,
                    )
                ),
                Locale::ZhTw => format!(
                    "已連續活躍 {dur}，{}",
                    pick(
                        &[
                            "建議起身活動片刻",
                            "建議暫時離開螢幕放鬆肩頸",
                            "建議補充水分並短暫休息",
                        ],
                        day,
                        301,
                    )
                ),
                Locale::EnUs => format!(
                    "Active for {dur}. {}",
                    pick(
                        &[
                            "Consider standing up and moving around.",
                            "Take a brief break away from the screen.",
                            "Have some water and rest for a few minutes.",
                        ],
                        day,
                        301,
                    )
                ),
                Locale::JaJp => format!(
                    "{dur} 連続でアクティブです。{}",
                    pick(
                        &[
                            "少し立ち上がって体を動かしましょう。",
                            "画面から目を離して肩や首を休めましょう。",
                            "水分補給と短い休憩をおすすめします。",
                        ],
                        day,
                        301,
                    )
                ),
                Locale::KoKr => format!(
                    "{dur} 연속 활동 중입니다. {}",
                    pick(
                        &[
                            "잠시 일어나 가볍게 움직여 보세요.",
                            "화면에서 눈을 떼고 어깨와 목을 풀어 보세요.",
                            "수분을 보충하고 잠시 휴식해 보세요.",
                        ],
                        day,
                        301,
                    )
                ),
                Locale::RuRu => format!(
                    "Непрерывная активность {dur}. {}",
                    pick(
                        &[
                            "Рекомендуется встать и немного размяться.",
                            "Сделайте короткий перерыв от экрана.",
                            "Выпейте воды и дайте глазам отдохнуть.",
                        ],
                        day,
                        301,
                    )
                ),
            };
            Message {
                title,
                body,
                button,
                illustration: "",
            }
        }
        ReminderKind::EyeCare => {
            let (title, body) = match locale {
                Locale::ZhCn => (
                    "护眼提醒 (20-20-20)",
                    "建议远眺 6 米外景物 20 秒，缓解用眼疲劳",
                ),
                Locale::ZhTw => (
                    "護眼提醒 (20-20-20)",
                    "建議遠眺 6 公尺外景物 20 秒，舒緩用眼疲勞",
                ),
                Locale::EnUs => (
                    "Eye care reminder (20-20-20)",
                    "Look at something 20 feet (6 m) away for 20 seconds to rest your eyes.",
                ),
                Locale::JaJp => (
                    "目の休憩 (20-20-20)",
                    "6 メートル先を 20 秒ほど眺めて目の疲れを和らげましょう。",
                ),
                Locale::KoKr => (
                    "눈 휴식 알림 (20-20-20)",
                    "6미터 이상 먼 곳을 20초간 바라보며 눈의 피로를 풀어 보세요.",
                ),
                Locale::RuRu => (
                    "Отдых для глаз (20-20-20)",
                    "Посмотрите вдаль (на 6 м) в течение 20 секунд, чтобы снять напряжение глаз.",
                ),
            };
            Message {
                title: title.to_string(),
                body: body.to_string(),
                button,
                illustration: "",
            }
        }
        ReminderKind::LateNight { after } => {
            let (title, body) = match locale {
                Locale::ZhCn => (
                    "深夜使用提醒",
                    format!("当前已过 {after}，注意合理安排作息"),
                ),
                Locale::ZhTw => (
                    "深夜使用提醒",
                    format!("目前已過 {after}，注意合理安排作息"),
                ),
                Locale::EnUs => (
                    "Late night reminder",
                    format!("It is past {after}. Consider wrapping up for the night."),
                ),
                Locale::JaJp => (
                    "深夜使用リマインダー",
                    format!("{after} を過ぎました。無理のない休息を心がけましょう。"),
                ),
                Locale::KoKr => (
                    "심야 사용 알림",
                    format!("{after}가 지났습니다. 충분한 수면을 위해 마무리해 보세요."),
                ),
                Locale::RuRu => (
                    "Позднее время",
                    format!("Уже позже {after}. Пора завершать работу и отдохнуть."),
                ),
            };
            Message {
                title: title.to_string(),
                body,
                button,
                illustration: "",
            }
        }
        ReminderKind::AppLimit {
            exe_name,
            limit_minutes,
            used_minutes,
            percent,
        } => {
            let app = exe_name
                .strip_suffix(".exe")
                .or_else(|| exe_name.strip_suffix(".EXE"))
                .unwrap_or(exe_name);
            let used = format_duration_in(i64::from(*used_minutes) * 60, locale);
            if *percent >= 100 {
                let (title, body) = match locale {
                    Locale::ZhCn => (
                        format!("{app} 已达到今日使用限额"),
                        format!("今日已使用 {used}（限额 {limit_minutes} 分钟）"),
                    ),
                    Locale::ZhTw => (
                        format!("{app} 已達到今日使用限額"),
                        format!("今日已使用 {used}（限額 {limit_minutes} 分鐘）"),
                    ),
                    Locale::EnUs => (
                        format!("{app} reached today's daily limit"),
                        format!("Used {used} today (limit: {limit_minutes} min)"),
                    ),
                    Locale::JaJp => (
                        format!("{app} が本日の利用上限に達しました"),
                        format!("本日の使用時間：{used}（上限 {limit_minutes} 分）"),
                    ),
                    Locale::KoKr => (
                        format!("{app} 일일 사용 한도에 도달했습니다"),
                        format!("오늘 사용 시간: {used} (한도 {limit_minutes}분)"),
                    ),
                    Locale::RuRu => (
                        format!("{app}: достигнут дневной лимит"),
                        format!("Использовано {used} сегодня (лимит {limit_minutes} мин)"),
                    ),
                };
                Message {
                    title,
                    body,
                    button,
                    illustration: "",
                }
            } else {
                let left = limit_minutes.saturating_sub(*used_minutes);
                let (title, body) = match locale {
                    Locale::ZhCn => (
                        format!("{app} 接近今日使用限额"),
                        format!("今日已使用 {used}，距离限额还剩 {left} 分钟"),
                    ),
                    Locale::ZhTw => (
                        format!("{app} 接近今日使用限額"),
                        format!("今日已使用 {used}，距離限額還剩 {left} 分鐘"),
                    ),
                    Locale::EnUs => (
                        format!("{app} is approaching today's limit"),
                        format!("Used {used} today, {left} min remaining"),
                    ),
                    Locale::JaJp => (
                        format!("{app} が本日の利用上限に近づいています"),
                        format!("本日の使用時間：{used}（残り {left} 分）"),
                    ),
                    Locale::KoKr => (
                        format!("{app} 일일 한도에 가까워졌습니다"),
                        format!("오늘 사용 시간: {used}, 남은 한도 {left}분"),
                    ),
                    Locale::RuRu => (
                        format!("{app}: близко к дневному лимиту"),
                        format!("Использовано {used} сегодня, осталось {left} мин"),
                    ),
                };
                Message {
                    title,
                    body,
                    button,
                    illustration: "",
                }
            }
        }
    }
}
