//! 提醒通知文案：简洁、清晰、中性的 Windows 11 系统提示风格。

use time::Date;

use super::ReminderKind;
use crate::convert::{format_duration, stable_index};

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

/// 提醒文案。
pub fn reminder_message(kind: &ReminderKind, day: Date) -> Message {
    match kind {
        ReminderKind::Sedentary { minutes } => Message {
            title: "休息提醒".to_string(),
            body: format!(
                "已连续活跃 {}，{}",
                format_duration(i64::from(*minutes) * 60),
                pick(
                    &[
                        "建议起身活动片刻",
                        "建议暂时离开屏幕放松肩颈",
                        "建议补充水分并短暂休息"
                    ],
                    day,
                    301,
                )
            ),
            button: "知道了",
            illustration: "",
        },
        ReminderKind::EyeCare => Message {
            title: "护眼提醒 (20-20-20)".to_string(),
            body: "建议远眺 6 米外景物 20 秒，缓解用眼疲劳".to_string(),
            button: "知道了",
            illustration: "",
        },
        ReminderKind::LateNight { after } => Message {
            title: "深夜使用提醒".to_string(),
            body: format!("当前已过 {after}，注意合理安排作息"),
            button: "知道了",
            illustration: "",
        },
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
            let used = format_duration(i64::from(*used_minutes) * 60);
            if *percent >= 100 {
                Message {
                    title: format!("{app} 已达到今日使用限额"),
                    body: format!("今日已使用 {used}（限额 {limit_minutes} 分钟）"),
                    button: "知道了",
                    illustration: "",
                }
            } else {
                let left = limit_minutes.saturating_sub(*used_minutes);
                Message {
                    title: format!("{app} 接近今日使用限额"),
                    body: format!("今日已使用 {used}，距离限额还剩 {left} 分钟"),
                    button: "知道了",
                    illustration: "",
                }
            }
        }
    }
}
