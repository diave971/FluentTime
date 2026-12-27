//! 仪式触发判定（PRODUCT 2.3）和 `ritual_log` 读写。
//!
//! - 早安：过了一天起点后，第一次开机 / 解锁 / 唤醒，且当天还没触发过；周一附带上周周报入口；
//!   前一天没有触发收工卡片（而且那天有使用）时，附带昨日回顾。
//! - 收工：过了设定的收工时间后，第一次锁屏，且当天还没触发过。
//!
//! 触发即写入 `ritual_log`（同一天同一种仪式只会返回一次）。

use rusqlite::{Connection, params};
use time::{Date, Duration, Weekday};

use super::copy::Message;
use crate::config::Config;
use crate::convert::{self, lines};
use crate::daytime::{self, TimeZone};
use crate::db::{Db, Result};
use crate::i18n::{Locale, format_duration_in};
use crate::model::TimeRange;
use crate::stats;

pub const RITUAL_MORNING: &str = "morning";
pub const RITUAL_WRAP_UP: &str = "wrap_up";

/// daemon 收到的会话事件。
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum SessionEvent {
    Boot,
    Unlock,
    Wake,
    Lock,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct MorningCard {
    pub day: Date,
    pub days_together: i64,
    /// 周一：上周周报的周一
    pub weekly_report: Option<Date>,
    /// 昨天没收工：补昨日回顾
    pub recap: Option<Date>,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct WrapUpCard {
    pub day: Date,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Ritual {
    Morning(MorningCard),
    WrapUp(WrapUpCard),
}

/// 某天某种仪式是否已经触发过。
pub fn ritual_done(conn: &Connection, day: Date, kind: &str) -> Result<bool> {
    Ok(conn.query_row(
        "SELECT EXISTS(SELECT 1 FROM ritual_log WHERE day = ?1 AND kind = ?2)",
        params![daytime::day_key(day), kind],
        |r| r.get(0),
    )?)
}

/// 记录触发；返回 `true` 表示是当天第一次。
pub fn record_ritual(db: &Db, day: Date, kind: &str) -> Result<bool> {
    db.mark_ritual(&daytime::day_key(day), kind)
}

/// `[first, last]` 内的仪式记录（按日期排序）。
pub fn ritual_log(conn: &Connection, first: Date, last: Date) -> Result<Vec<(Date, String)>> {
    let mut stmt = conn.prepare_cached(
        "SELECT day, kind FROM ritual_log WHERE day >= ?1 AND day <= ?2 ORDER BY day, kind",
    )?;
    let rows = stmt.query_map(
        params![daytime::day_key(first), daytime::day_key(last)],
        |r| Ok((r.get::<_, String>(0)?, r.get::<_, String>(1)?)),
    )?;
    let mut out = Vec::new();
    for row in rows {
        let (day, kind) = row?;
        if let Some(d) = daytime::parse_day_key(&day) {
            out.push((d, kind));
        }
    }
    Ok(out)
}

/// 处理一次会话事件，需要展示仪式卡片时返回它（并已写入 `ritual_log`）。
pub fn on_session_event(
    db: &Db,
    event: SessionEvent,
    now: i64,
    cfg: &Config,
    tz: &dyn TimeZone,
) -> Result<Option<Ritual>> {
    let conn = db.conn();
    let start = cfg.day_start();
    let day = daytime::logical_day(now, start, tz);
    let r = &cfg.rituals;
    match event {
        SessionEvent::Boot | SessionEvent::Unlock | SessionEvent::Wake => {
            if !r.morning || ritual_done(conn, day, RITUAL_MORNING)? {
                return Ok(None);
            }
            let yesterday = daytime::prev_day(day);
            let recap = if r.recap_missed_wrap_up && !ritual_done(conn, yesterday, RITUAL_WRAP_UP)?
            {
                let range = TimeRange::from(daytime::day_range(yesterday, start, tz));
                (stats::screen_secs(conn, range)? > 0).then_some(yesterday)
            } else {
                None
            };
            let weekly_report = (r.weekly_report && day.weekday() == Weekday::Monday)
                .then(|| day - Duration::days(7));
            if !record_ritual(db, day, RITUAL_MORNING)? {
                return Ok(None);
            }
            Ok(Some(Ritual::Morning(MorningCard {
                day,
                days_together: stats::days_together(conn, now, start, tz)?,
                weekly_report,
                recap,
            })))
        }
        SessionEvent::Lock => {
            if !r.wrap_up {
                return Ok(None);
            }
            let threshold = (i64::from(r.wrap_up_after.minutes_of_day()) * 60 - start.secs())
                .rem_euclid(daytime::SECS_PER_DAY);
            if daytime::secs_since_day_start(now, start, tz) < threshold
                || ritual_done(conn, day, RITUAL_WRAP_UP)?
                || !record_ritual(db, day, RITUAL_WRAP_UP)?
            {
                return Ok(None);
            }
            Ok(Some(Ritual::WrapUp(WrapUpCard { day })))
        }
    }
}

/// 一天的回顾：时长 + 最常用的应用 + 一项数值换算。
fn day_recap_lines_in(
    conn: &Connection,
    day: Date,
    cfg: &Config,
    tz: &dyn TimeZone,
    is_today: bool,
    locale: Locale,
) -> Result<Vec<String>> {
    let range = TimeRange::from(daytime::day_range(day, cfg.day_start(), tz));
    let secs = stats::screen_secs(conn, range)?;
    let input = stats::input_totals(conn, range)?;
    let dur = format_duration_in(secs, locale);
    let mut out = vec![match (is_today, locale) {
        (true, Locale::ZhCn) => format!("今日累计屏幕使用 {dur}"),
        (false, Locale::ZhCn) => format!("昨日累计屏幕使用 {dur}"),
        (true, Locale::ZhTw) => format!("今日累計螢幕使用 {dur}"),
        (false, Locale::ZhTw) => format!("昨日累計螢幕使用 {dur}"),
        (true, Locale::EnUs) => format!("Today's total screen time: {dur}"),
        (false, Locale::EnUs) => format!("Yesterday's total screen time: {dur}"),
        (true, Locale::JaJp) => format!("本日の累計スクリーン時間：{dur}"),
        (false, Locale::JaJp) => format!("昨日の累計スクリーン時間：{dur}"),
        (true, Locale::KoKr) => format!("오늘 누적 화면 사용 시간: {dur}"),
        (false, Locale::KoKr) => format!("어제 누적 화면 사용 시간: {dur}"),
        (true, Locale::RuRu) => format!("Экранное время за сегодня: {dur}"),
        (false, Locale::RuRu) => format!("Экранное время за вчера: {dur}"),
    }];
    if let Some(top) = stats::top_apps(conn, range, 1)?.first() {
        let name = crate::report::app_label(conn, top.app_id)?;
        if !name.is_empty() {
            out.push(match locale {
                Locale::ZhCn => format!("最常使用：{name}"),
                Locale::ZhTw => format!("最常使用：{name}"),
                Locale::EnUs => format!("Most used: {name}"),
                Locale::JaJp => format!("最も使用したアプリ：{name}"),
                Locale::KoKr => format!("가장 많이 사용한 앱: {name}"),
                Locale::RuRu => format!("Чаще всего: {name}"),
            });
        }
    }
    if let Some(fun) = convert::pick_fun_in(&input, secs, day, locale) {
        out.push(fun);
    }
    Ok(out)
}

/// 早安概览通知文案。
pub fn morning_message(
    conn: &Connection,
    card: &MorningCard,
    now: i64,
    cfg: &Config,
    tz: &dyn TimeZone,
) -> Result<Message> {
    morning_message_in(conn, card, now, cfg, tz, Locale::ZhCn)
}

pub fn morning_message_in(
    conn: &Connection,
    card: &MorningCard,
    now: i64,
    cfg: &Config,
    tz: &dyn TimeZone,
    locale: Locale,
) -> Result<Message> {
    let mut body = vec![lines::days_together_line_in(card.days_together, locale)];
    if let Some(y) = card.recap {
        body.extend(day_recap_lines_in(conn, y, cfg, tz, false, locale)?);
    }
    if card.weekly_report.is_some() {
        body.push(
            match locale {
                Locale::ZhCn => "上周使用周报已整理完毕",
                Locale::ZhTw => "上週使用週報已整理完畢",
                Locale::EnUs => "Last week's report is ready",
                Locale::JaJp => "先週の週次レポートがまとまりました",
                Locale::KoKr => "지난주 주간 리포트가 준비되었습니다",
                Locale::RuRu => "Отчёт за прошлую неделю готов",
            }
            .to_string(),
        );
    }
    let button = match locale {
        Locale::ZhCn => "查看概览",
        Locale::ZhTw => "檢視概覽",
        Locale::EnUs => "View overview",
        Locale::JaJp => "概要を見る",
        Locale::KoKr => "개요 보기",
        Locale::RuRu => "Открыть обзор",
    };
    Ok(Message {
        title: lines::greeting_in(now, tz, locale).to_string(),
        body: body.join("\n"),
        button,
        illustration: "",
    })
}

/// 收工总结通知文案。
pub fn wrap_up_message(
    conn: &Connection,
    card: &WrapUpCard,
    cfg: &Config,
    tz: &dyn TimeZone,
) -> Result<Message> {
    wrap_up_message_in(conn, card, cfg, tz, Locale::ZhCn)
}

pub fn wrap_up_message_in(
    conn: &Connection,
    card: &WrapUpCard,
    cfg: &Config,
    tz: &dyn TimeZone,
    locale: Locale,
) -> Result<Message> {
    let (title, button) = match locale {
        Locale::ZhCn => ("今日总结", "查看总结"),
        Locale::ZhTw => ("今日總結", "檢視總結"),
        Locale::EnUs => ("Daily wrap-up", "View summary"),
        Locale::JaJp => ("本日のまとめ", "まとめを見る"),
        Locale::KoKr => ("오늘의 요약", "요약 보기"),
        Locale::RuRu => ("Итоги дня", "Открыть итоги"),
    };
    Ok(Message {
        title: title.to_string(),
        body: day_recap_lines_in(conn, card.day, cfg, tz, true, locale)?.join("\n"),
        button,
        illustration: "",
    })
}
