//! 提醒调度：每分钟（以及锁屏 / 解锁 / 唤醒时）推进 fluenttime-core 的 [`ReminderState`]，
//! 把要弹的提醒发成 Toast 并记进通知历史。
//!
//! - 状态每次 tick 后存进 meta（`reminder.state`），daemon 重启后接着算；
//! - 免打扰：`dnd::query()`（全屏 / 演示 / 游戏）+ 配置里的安静时段，由 `ReminderState` 推迟；
//! - 暂停记录期间照常推进（按「不在场」处理），但不弹任何提醒，推迟队列也清空；
//! - 应用额度需要各应用今日时长：落盘后才重新查库（`app_usage_by_exe`，只查配置了额度的 exe），
//!   再加上内存里还没落盘的前台区间。没有启用的额度时完全不查。

use fluenttime_core::config::Config;
use fluenttime_core::daytime;
use fluenttime_core::i18n::Locale;
use fluenttime_core::ipc::uri::EchoUri;
use fluenttime_core::model::TimeRange;
use fluenttime_core::notifications as nk;
use fluenttime_core::reminder::copy::reminder_message_in;
use fluenttime_core::reminder::{
    DEFAULT_SNOOZE_MINUTES, Decision, ReminderKind, ReminderState, SnoozeKind, Tick,
    app_usage_by_exe,
};

use crate::app::Daemon;
use crate::appinfo::file_name;
use crate::dnd;
use crate::toast::{Action, Toast};

/// 落盘后才失效的「已落盘部分」缓存。
struct UsageCache {
    range: TimeRange,
    flush: Option<i64>,
    names: Vec<String>,
    rows: Vec<(String, i64)>,
}

#[derive(Default)]
pub struct Scheduler {
    pub state: ReminderState,
    usage: Option<UsageCache>,
}

fn kind_tag(kind: &ReminderKind) -> &'static str {
    match kind {
        ReminderKind::Sedentary { .. } => nk::KIND_SEDENTARY,
        ReminderKind::EyeCare => nk::KIND_EYE,
        ReminderKind::LateNight { .. } => nk::KIND_LATE_NIGHT,
        ReminderKind::AppLimit { .. } => nk::KIND_APP_LIMIT,
    }
}

fn still_enabled(kind: &ReminderKind, cfg: &Config) -> bool {
    let r = &cfg.reminders;
    match kind {
        ReminderKind::Sedentary { .. } => r.sedentary.enabled,
        ReminderKind::EyeCare => r.eye.enabled,
        ReminderKind::LateNight { .. } => r.late_night.enabled,
        ReminderKind::AppLimit { exe_name, .. } => {
            !cfg.record.is_excluded(exe_name)
                && r.app_limits
                    .iter()
                    .any(|l| l.enabled && l.exe_name.eq_ignore_ascii_case(exe_name))
        }
    }
}

impl Scheduler {
    pub fn load(db: &fluenttime_core::Db) -> Scheduler {
        let state = ReminderState::load(db.conn()).unwrap_or_else(|e| {
            fluenttime_core::log_warn!("读取提醒状态失败：{e}");
            ReminderState::default()
        });
        Scheduler { state, usage: None }
    }

    /// 配置变了：额度列表可能变了，丢掉缓存；已关闭的提醒不再从推迟 / 稍后队列里弹出。
    pub fn on_config(&mut self, cfg: &Config) {
        self.usage = None;
        self.state.pending.retain(|p| still_enabled(&p.kind, cfg));
        self.state.snoozed.retain(|s| match s.kind {
            SnoozeKind::Sedentary => cfg.reminders.sedentary.enabled,
            SnoozeKind::Eye => cfg.reminders.eye.enabled,
            SnoozeKind::LateNight => cfg.reminders.late_night.enabled,
        });
    }
}

impl Daemon {
    /// 推进一次提醒状态机。
    pub fn run_reminders(&mut self, now: i64) {
        let paused = self.rec.is_paused();
        let active = self.rec.is_recording() && !self.rec.is_away();
        let usage = if active {
            self.limit_usage(now)
        } else {
            Vec::new()
        };
        let tick = Tick {
            now,
            active,
            away_since: self.rec.away_since(),
            dnd: if active {
                dnd::query()
            } else {
                Default::default()
            },
            app_usage_today: &usage,
        };
        let decisions = self.scheduler.state.tick(&tick, &self.config, &self.tz);
        if paused {
            self.scheduler.state.pending.clear();
        } else {
            for d in decisions {
                match d {
                    Decision::Show(kind) => self.show_reminder(&kind, now),
                    Decision::Defer(kind) => {
                        fluenttime_core::log_info!("免打扰中，推迟提醒：{}", kind_tag(&kind));
                    }
                }
            }
        }
        if let Err(e) = self.scheduler.state.save(self.db.conn()) {
            fluenttime_core::log_warn!("保存提醒状态失败：{e}");
        }
    }

    /// 「稍后提醒」（管道 `Snooze`）。
    pub fn snooze(&mut self, kind: SnoozeKind, minutes: u32) {
        let now = crate::win::now_unix();
        self.scheduler.state.snooze(kind, minutes, now);
        let _ = self.scheduler.state.save(self.db.conn());
        fluenttime_core::log_info!("{} 分钟后再提醒：{}", minutes, kind.as_str());
    }

    /// 发送一条测试通知（验证系统 Toast 通道），成功返回 `true` 并记入通知历史。
    pub fn send_test_notification(&mut self, now: i64) -> bool {
        let locale = self.current_locale();
        let (title, body, open_label, dismiss_label) = match locale {
            Locale::ZhCn => (
                "测试通知",
                "FluentTime 通知通道正常，后续提醒将按当前规则准时送达",
                "查看提醒设置",
                "知道了",
            ),
            Locale::ZhTw => (
                "測試通知",
                "FluentTime 通知通道正常，後續提醒將按目前規則準時送達",
                "檢視提醒設定",
                "知道了",
            ),
            Locale::EnUs => (
                "Test notification",
                "FluentTime notifications are working and will follow your current rules.",
                "Reminder settings",
                "Got it",
            ),
            Locale::JaJp => (
                "テスト通知",
                "FluentTime の通知チャネルは正常です。今後のリマインダーは現在のルールに従って配信されます。",
                "通知設定を見る",
                "了解",
            ),
            Locale::KoKr => (
                "테스트 알림",
                "FluentTime 알림 채널이 정상 작동 중이며 현재 규칙에 따라 알림이 전송됩니다.",
                "알림 설정 보기",
                "확인",
            ),
            Locale::RuRu => (
                "Тестовое уведомление",
                "Канал уведомлений FluentTime работает исправно, напоминания будут приходить по текущим правилам.",
                "Настройки напоминаний",
                "Понятно",
            ),
        };
        let toast = Toast {
            tag: nk::KIND_TEST,
            title,
            body,
            launch: EchoUri::Open {
                page: "notifications".into(),
            }
            .to_uri(),
            actions: vec![
                Action::Protocol {
                    label: open_label.into(),
                    uri: EchoUri::Open {
                        page: "notifications".into(),
                    }
                    .to_uri(),
                },
                Action::Dismiss {
                    label: dismiss_label.into(),
                },
            ],
        };
        let shown = self.toaster.show(&toast);
        fluenttime_core::log_info!("测试通知：{}", if shown { "已发送" } else { "发送失败" });
        if shown {
            self.log_notification(now, nk::KIND_TEST, title, body);
        }
        shown
    }

    fn show_reminder(&mut self, kind: &ReminderKind, now: i64) {
        let locale = self.current_locale();
        let day = daytime::logical_day(now, self.config.day_start(), &self.tz);
        let msg = reminder_message_in(kind, day, locale);
        let snooze_label = match locale {
            Locale::ZhCn => "稍后提醒",
            Locale::ZhTw => "稍後提醒",
            Locale::EnUs => "Snooze",
            Locale::JaJp => "あとで通知",
            Locale::KoKr => "나중에 다시 알림",
            Locale::RuRu => "Отложить",
        };
        let view_today_label = match locale {
            Locale::ZhCn => "看看今天",
            Locale::ZhTw => "查看今天",
            Locale::EnUs => "View today",
            Locale::JaJp => "今日を見る",
            Locale::KoKr => "오늘 보기",
            Locale::RuRu => "Сегодня",
        };
        let mut actions = Vec::new();
        match SnoozeKind::of(kind) {
            Some(k) => actions.push(Action::Protocol {
                label: snooze_label.into(),
                uri: EchoUri::Snooze {
                    kind: k,
                    minutes: DEFAULT_SNOOZE_MINUTES,
                }
                .to_uri(),
            }),
            None => actions.push(Action::Protocol {
                label: view_today_label.into(),
                uri: EchoUri::Open {
                    page: "screen".into(),
                }
                .to_uri(),
            }),
        }
        actions.push(Action::Dismiss {
            label: msg.button.into(),
        });
        let tag = kind_tag(kind);
        let toast = Toast {
            tag,
            title: &msg.title,
            body: &msg.body,
            launch: EchoUri::Open {
                page: "home".into(),
            }
            .to_uri(),
            actions,
        };
        // 应用限额提醒优先附带该应用自身缓存图标（Windows 11 原生 appLogoOverride），直观识别超额应用
        let app_icon = match kind {
            ReminderKind::AppLimit { exe_name, .. } => self.resolve_app_toast_icon(exe_name),
            _ => None,
        };
        let shown = self.toaster.show_with_image(&toast, app_icon.as_deref());
        fluenttime_core::log_info!("提醒 {tag}：{}", if shown { "已发送" } else { "发送失败" });
        self.log_notification(now, tag, &msg.title, &msg.body);
    }

    fn resolve_app_toast_icon(&self, exe_name: &str) -> Option<String> {
        let data_dir = self.config_path.parent()?;
        let apps = self.db.apps().ok()?;
        let app = apps
            .into_iter()
            .find(|a| a.exe_name.trim().eq_ignore_ascii_case(exe_name.trim()))?;
        let cache_dir = data_dir.join("icon-cache");
        let target = cache_dir.join(format!("app_{}.png", app.id));
        if target.is_file() {
            return Some(target.to_string_lossy().into_owned());
        }
        let bytes = self.db.app_icon(app.id).ok().flatten()?;
        if bytes.is_empty() || std::fs::create_dir_all(&cache_dir).is_err() {
            return None;
        }
        let tmp = cache_dir.join(format!("app_{}.d{}.tmp", app.id, std::process::id()));
        if std::fs::write(&tmp, &bytes).is_err() {
            return None;
        }
        if std::fs::rename(&tmp, &target).is_err() {
            let _ = std::fs::remove_file(&tmp);
            if !target.is_file() {
                return None;
            }
        }
        Some(target.to_string_lossy().into_owned())
    }

    /// 配置了额度的应用今天（逻辑日）各用了多少秒。
    fn limit_usage(&mut self, now: i64) -> Vec<(String, i64)> {
        let names: Vec<String> = self
            .config
            .reminders
            .app_limits
            .iter()
            .filter(|l| {
                l.enabled && l.minutes_per_day > 0 && !self.config.record.is_excluded(&l.exe_name)
            })
            .map(|l| l.exe_name.trim().to_string())
            .collect();
        if names.is_empty() {
            self.scheduler.usage = None;
            return Vec::new();
        }
        let ds = self.config.day_start();
        let day = daytime::logical_day(now, ds, &self.tz);
        let range = TimeRange::from(daytime::day_range(day, ds, &self.tz));
        let fresh =
            self.scheduler.usage.as_ref().is_some_and(|c| {
                c.range == range && c.flush == self.last_flush && c.names == names
            });
        if !fresh {
            let refs: Vec<&str> = names.iter().map(String::as_str).collect();
            let rows = app_usage_by_exe(self.db.conn(), range, &refs).unwrap_or_else(|e| {
                fluenttime_core::log_warn!("查询应用时长失败：{e}");
                Vec::new()
            });
            self.scheduler.usage = Some(UsageCache {
                range,
                flush: self.last_flush,
                names: names.clone(),
                rows,
            });
        }
        let mut out = self
            .scheduler
            .usage
            .as_ref()
            .map(|c| c.rows.clone())
            .unwrap_or_default();
        // 额度通知发出后无法撤回。只计已确认在场的部分，跳过仍可回退的空闲尾段。
        let cut = self.commit_point(now);
        for f in self.rec.live_delta(now).focus {
            let secs = range.overlap(f.start_ts, f.end_ts.min(cut));
            if secs <= 0 {
                continue;
            }
            let Some(exe) = self
                .apps
                .iter()
                .find(|(_, id)| **id == f.app_id)
                .map(|(path, _)| file_name(path).to_string())
            else {
                continue;
            };
            if !names.iter().any(|n| n.eq_ignore_ascii_case(&exe)) {
                continue;
            }
            match out.iter_mut().find(|(e, _)| e.eq_ignore_ascii_case(&exe)) {
                Some((_, s)) => *s += secs,
                None => out.push((exe, secs)),
            }
        }
        out
    }
}
