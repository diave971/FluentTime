//! 仪式（早安 / 收工 / 欢迎 / 里程碑）、成就解锁通知、通知历史。
//!
//! - 判定全部用 fluenttime-core：`ritual::on_session_event`（内部写 `ritual_log` 防重复）、`card::take_first_run`、
//!   `achievements::evaluate`；
//! - 所有欢迎、早安、收工与里程碑通知均统一通过系统 Toast 发出，点击经 `fluenttime://open/...` 唤起对应页面；
//! - 每条发出的通知都记进 `notification_log`。

use fluenttime_core::achievements::{self, Unlocked};
use fluenttime_core::daytime;
use fluenttime_core::i18n::Locale;
use fluenttime_core::ipc::uri::EchoUri;
use fluenttime_core::notifications as nk;
use fluenttime_core::reminder::card::{self, CardKind};
use fluenttime_core::reminder::copy::Message;
use fluenttime_core::reminder::ritual::{
    self, MorningCard, RITUAL_MORNING, Ritual, SessionEvent, WrapUpCard,
};

use crate::app::Daemon;
use crate::toast::{Action, Toast};

/// 按里程碑类别通知的成就。
const MILESTONES: &[&str] = &["hundred_days", "old_friend", "keys_1m", "marathon"];

fn open_uri(page: &str) -> String {
    EchoUri::Open { page: page.into() }.to_uri()
}

fn morning_page(c: &MorningCard) -> &'static str {
    if c.weekly_report.is_some() {
        "reports"
    } else {
        "home"
    }
}

impl Daemon {
    pub fn log_notification(&self, now: i64, kind: &str, title: &str, body: &str) {
        if let Err(e) = nk::log_notification(self.db.conn(), now, kind, title, body) {
            fluenttime_core::log_warn!("写通知历史失败：{e}");
        }
    }

    /// 统一通过系统 Toast 发送仪式通知，并记进通知历史。
    fn show_ritual_toast(&mut self, kind: CardKind, msg: &Message, page: &str) {
        let now = crate::win::now_unix();
        let uri = open_uri(page);
        let toast = Toast {
            tag: kind.as_arg(),
            title: &msg.title,
            body: &msg.body,
            launch: uri.clone(),
            actions: vec![Action::Protocol {
                label: msg.button.into(),
                uri,
            }],
        };
        self.toaster.show(&toast);
        self.log_notification(now, kind.as_arg(), &msg.title, &msg.body);
    }

    /// 安装后第一次运行：欢迎通知（同时算作今天的早安，不再重复弹早安）。
    pub fn check_welcome(&mut self, now: i64) {
        match card::take_first_run(&self.db, now) {
            Ok(true) => {}
            Ok(false) => return,
            Err(e) => {
                fluenttime_core::log_warn!("读取首次运行标记失败：{e}");
                return;
            }
        }
        let day = daytime::logical_day(now, self.config.day_start(), &self.tz);
        let _ = ritual::record_ritual(&self.db, day, RITUAL_MORNING);
        let locale = self.current_locale();
        let (title, body, button) = match locale {
            Locale::ZhCn => (
                "FluentTime 已开始后台记录",
                "所有屏幕使用时间与键鼠统计仅保存在本机\n随时可从托盘或主窗口查看、暂停或导出",
                "打开 FluentTime",
            ),
            Locale::ZhTw => (
                "FluentTime 已開始背景記錄",
                "所有螢幕使用時間與鍵鼠統計僅儲存在本機\n隨時可從系統匣或主視窗檢視、暫停或匯出",
                "開啟 FluentTime",
            ),
            Locale::EnUs => (
                "FluentTime is now tracking in the background",
                "All screen time and input statistics stay on this PC.\nView, pause, or export anytime from the tray or main window.",
                "Open FluentTime",
            ),
            Locale::JaJp => (
                "FluentTime がバックグラウンド記録を開始しました",
                "スクリーン時間と入力統計はすべてローカルにのみ保存されます。\nトレイまたはメインウィンドウからいつでも確認・一時停止・エクスポートできます。",
                "FluentTime を開く",
            ),
            Locale::KoKr => (
                "FluentTime 백그라운드 기록을 시작했습니다",
                "모든 화면 사용 시간과 입력 통계는 이 PC에만 저장됩니다.\n트레이 또는 기본 창에서 언제든 확인, 일시 중지, 내보내기가 가능합니다.",
                "FluentTime 열기",
            ),
            Locale::RuRu => (
                "FluentTime начал фоновый учёт",
                "Вся статистика экранного времени и ввода хранится только локально.\nПросмотр, пауза и экспорт доступны в трее или главном окне.",
                "Открыть FluentTime",
            ),
        };
        let msg = Message {
            title: title.into(),
            body: body.into(),
            button,
            illustration: "",
        };
        self.show_ritual_toast(CardKind::Welcome, &msg, "home");
    }

    /// 会话事件 → 仪式。暂停记录期间不打扰。
    pub fn on_ritual_event(&mut self, ev: SessionEvent) {
        if self.rec.is_paused() {
            return;
        }
        let now = crate::win::now_unix();
        match ritual::on_session_event(&self.db, ev, now, &self.config, &self.tz) {
            Ok(Some(Ritual::Morning(c))) => self.show_morning(&c, now),
            Ok(Some(Ritual::WrapUp(c))) => self.show_wrap_up(&c),
            Ok(None) => {}
            Err(e) => fluenttime_core::log_warn!("仪式判定失败：{e}"),
        }
    }

    fn show_morning(&mut self, c: &MorningCard, now: i64) {
        let locale = self.current_locale();
        let msg =
            ritual::morning_message_in(self.db.conn(), c, now, &self.config, &self.tz, locale)
                .unwrap_or_else(|e| {
                    fluenttime_core::log_warn!("生成早安文案失败：{e}");
                    let (title, body, button) = match locale {
                        Locale::ZhCn => ("早上好", "新的一天已开始记录", "查看概览"),
                        Locale::ZhTw => ("早安", "新的一天已開始記錄", "檢視概覽"),
                        Locale::EnUs => (
                            "Good morning",
                            "Tracking started for a new day",
                            "View overview",
                        ),
                        Locale::JaJp => (
                            "おはようございます",
                            "新しい一日の記録を開始しました",
                            "概要を見る",
                        ),
                        Locale::KoKr => (
                            "좋은 아침입니다",
                            "새로운 하루의 기록을 시작했습니다",
                            "개요 보기",
                        ),
                        Locale::RuRu => ("Доброе утро", "Учёт нового дня запущен", "Открыть обзор"),
                    };
                    Message {
                        title: title.into(),
                        body: body.into(),
                        button,
                        illustration: "",
                    }
                });
        self.show_ritual_toast(CardKind::Morning, &msg, morning_page(c));
    }

    fn show_wrap_up(&mut self, c: &WrapUpCard) {
        let locale = self.current_locale();
        let msg = ritual::wrap_up_message_in(self.db.conn(), c, &self.config, &self.tz, locale)
            .unwrap_or_else(|e| {
                fluenttime_core::log_warn!("生成收工文案失败：{e}");
                let (title, body, button) = match locale {
                    Locale::ZhCn => ("今日总结", "今天的屏幕使用记录已整理完毕", "查看总结"),
                    Locale::ZhTw => ("今日總結", "今天的螢幕使用記錄已整理完畢", "檢視總結"),
                    Locale::EnUs => (
                        "Daily wrap-up",
                        "Today's screen time summary is ready",
                        "View summary",
                    ),
                    Locale::JaJp => (
                        "本日のまとめ",
                        "本日のスクリーン使用記録がまとまりました",
                        "まとめを見る",
                    ),
                    Locale::KoKr => (
                        "오늘의 요약",
                        "오늘의 화면 사용 기록이 정리되었습니다",
                        "요약 보기",
                    ),
                    Locale::RuRu => (
                        "Итоги дня",
                        "Сводка экранного времени за сегодня готова",
                        "Открыть итоги",
                    ),
                };
                Message {
                    title: title.into(),
                    body: body.into(),
                    button,
                    illustration: "",
                }
            });
        self.show_ritual_toast(CardKind::WrapUp, &msg, "home");
    }

    /// 落盘成功后：增量评估成就，新解锁的发通知并记进「待庆祝」。
    pub fn evaluate_achievements(&mut self, now: i64) {
        let unlocked =
            match achievements::evaluate(&self.db, now, self.config.day_start(), &self.tz) {
                Ok(v) => v,
                Err(e) => {
                    fluenttime_core::log_warn!("成就评估失败：{e}");
                    return;
                }
            };
        if unlocked.is_empty() {
            return;
        }
        let ids: Vec<&str> = unlocked.iter().map(|u| u.def.id).collect();
        if let Err(e) = achievements::push_pending_celebrations(&self.db, &ids) {
            fluenttime_core::log_warn!("记录待庆祝成就失败：{e}");
        }
        for u in &unlocked {
            self.announce_achievement(u, now);
        }
    }

    fn announce_achievement(&mut self, u: &Unlocked, now: i64) {
        let d = u.def;
        fluenttime_core::log_info!("解锁成就 {}", d.id);
        let locale = self.current_locale();
        let (name, description, _) = d.localized(locale);
        let title = match locale {
            Locale::ZhCn => format!("解锁成就：{name}"),
            Locale::ZhTw => format!("解鎖成就：{name}"),
            Locale::EnUs => format!("Milestone unlocked: {name}"),
            Locale::JaJp => format!("実績解除：{name}"),
            Locale::KoKr => format!("업적 달성: {name}"),
            Locale::RuRu => format!("Достижение открыто: {name}"),
        };
        let btn_label = match locale {
            Locale::ZhCn => "查看里程碑",
            Locale::ZhTw => "檢視里程碑",
            Locale::EnUs => "View milestones",
            Locale::JaJp => "マイルストーンを見る",
            Locale::KoKr => "마일스톤 보기",
            Locale::RuRu => "Открыть достижения",
        };
        let is_milestone = self.config.rituals.milestones && MILESTONES.contains(&d.id);
        let (tag, kind) = if is_milestone {
            (CardKind::Milestone.as_arg(), nk::KIND_MILESTONE)
        } else {
            (d.id, nk::KIND_ACHIEVEMENT)
        };
        let uri = open_uri("achievements");
        let toast = Toast {
            tag,
            title: &title,
            body: description,
            launch: uri.clone(),
            actions: vec![Action::Protocol {
                label: btn_label.into(),
                uri,
            }],
        };
        self.toaster.show(&toast);
        self.log_notification(now, kind, &title, description);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn ritual_uris_and_tags_match_app_routes() {
        assert_eq!(open_uri("home"), "fluenttime://open/home");
        assert_eq!(open_uri("reports"), "fluenttime://open/reports");
        assert_eq!(open_uri("achievements"), "fluenttime://open/achievements");

        let d = daytime::parse_day_key("2026-01-01").unwrap();
        let plain = MorningCard {
            day: d,
            days_together: 1,
            weekly_report: None,
            recap: None,
        };
        let weekly = MorningCard {
            weekly_report: Some(d),
            ..plain
        };
        assert_eq!(morning_page(&plain), "home");
        assert_eq!(morning_page(&weekly), "reports");
        assert_eq!(CardKind::Welcome.as_arg(), "welcome");
        assert_eq!(CardKind::Morning.as_arg(), "morning");
        assert_eq!(CardKind::WrapUp.as_arg(), "wrapup");
        assert_eq!(CardKind::Milestone.as_arg(), "milestone");
    }
}
