//! daemon 的全部状态，以及启动、定时 tick、落盘、托盘刷新。事件处理见 `events.rs`。

use std::collections::HashMap;
use std::path::PathBuf;

use fluenttime_core::config::Config;
use fluenttime_core::daytime;
use fluenttime_core::i18n::Locale;
use fluenttime_core::model::{AppId, SysEventKind, TimeRange};
use fluenttime_core::reminder::ritual::SessionEvent;
use fluenttime_core::{Db, stats};
use windows_sys::Win32::Foundation::HWND;
use windows_sys::Win32::System::Power::{
    HPOWERNOTIFY, RegisterPowerSettingNotification, RegisterSuspendResumeNotification,
    UnregisterPowerSettingNotification, UnregisterSuspendResumeNotification,
};
use windows_sys::Win32::System::RemoteDesktop::{
    NOTIFY_FOR_THIS_SESSION, WTSRegisterSessionNotification, WTSUnRegisterSessionNotification,
};
use windows_sys::Win32::System::SystemInformation::GetTickCount64;
use windows_sys::Win32::System::SystemServices::GUID_SESSION_DISPLAY_STATUS;
use windows_sys::Win32::UI::WindowsAndMessaging::{
    DEVICE_NOTIFY_WINDOW_HANDLE, GetForegroundWindow, KillTimer, SetCoalescableTimer,
};

use crate::foreground::Hook;
use crate::input::InputTracker;
use crate::pipe::PipeServer;
use crate::recorder::Recorder;
use crate::scheduler::Scheduler;
use crate::toast::Toaster;
use crate::tray::{Tray, format_duration_in};
use crate::tz::Win32Tz;
use crate::win::{now_unix, system_locale};
use crate::{appinfo, idle, input};

pub const TIMER_TICK: usize = 1;
pub const TIMER_UWP: usize = 2;
const TICK_MS: u32 = 5_000;
const FLUSH_SECS: i64 = 60;
/// 消息循环静默超过这么多秒，说明系统挂起过（例如现代待机没有发 PBT_APMSUSPEND）
const GAP_SECS: i64 = 60;
const MAX_PENDING: usize = 200_000;
const META_BOOT: &str = "daemon.boot_ts";
pub const META_PAUSE: &str = "daemon.paused_until";

pub struct Daemon {
    pub hwnd: HWND,
    pub own_pid: u32,
    pub db: Db,
    pub config: Config,
    pub config_path: PathBuf,
    pub tz: daytime::ConfiguredTz<Win32Tz>,
    pub rec: Recorder,
    pub input: InputTracker,
    /// 小写 exe 路径 → app_id（只缓存没被排除的应用）
    pub apps: HashMap<String, AppId>,
    pub tray: Tray,
    pub pipe: Option<PipeServer>,
    pub hook: Option<Hook>,
    pub scheduler: Scheduler,
    pub toaster: Toaster,
    pub started_at: i64,
    pub last_flush: Option<i64>,
    last_flush_try: i64,
    last_observed: i64,
    display_notify: HPOWERNOTIFY,
    suspend_notify: HPOWERNOTIFY,
    last_minute: i64,
    pub paused_until: Option<i64>,
    pub last_fg: HWND,
    pub media_source: Option<idle::Source>,
    pub uwp_retries: u32,
    pub quitting: bool,
    elevated: bool,
    last_idle_dw_time: Option<u32>,
    away_pending_dw_time: Option<u32>,
}

impl Daemon {
    pub fn new(hwnd: HWND, db: Db, config: Config, config_path: PathBuf) -> Self {
        let now = now_unix();
        Daemon {
            hwnd,
            own_pid: std::process::id(),
            db,
            rec: Recorder::new(config.day_start()),
            tz: daytime::ConfiguredTz {
                system: Win32Tz::load(),
                fixed: config.record.time_zone().fixed,
            },
            config,
            config_path,
            input: InputTracker::default(),
            apps: HashMap::new(),
            tray: Tray::new(hwnd),
            pipe: None,
            hook: None,
            scheduler: Scheduler::default(),
            toaster: Toaster::default(),
            started_at: now,
            last_flush: None,
            last_flush_try: now,
            last_observed: now,
            display_notify: 0,
            suspend_notify: 0,
            last_minute: now / 60,
            paused_until: None,
            last_fg: std::ptr::null_mut(),
            media_source: None,
            uwp_retries: 0,
            quitting: false,
            elevated: crate::security::is_elevated(),
            last_idle_dw_time: None,
            away_pending_dw_time: None,
        }
    }

    pub fn start(&mut self) {
        let now = now_unix();
        self.sync_app_filter();
        let hwnd = self.hwnd;
        if !input::register(hwnd) {
            fluenttime_core::log_error!("注册 Raw Input 失败");
        }
        self.hook = Hook::install(hwnd);
        if self.hook.is_none() {
            fluenttime_core::log_error!("SetWinEventHook 失败");
        }
        unsafe {
            WTSRegisterSessionNotification(hwnd, NOTIFY_FOR_THIS_SESSION);
            self.suspend_notify =
                RegisterSuspendResumeNotification(hwnd, DEVICE_NOTIFY_WINDOW_HANDLE);
            self.display_notify = RegisterPowerSettingNotification(
                hwnd,
                &GUID_SESSION_DISPLAY_STATUS,
                DEVICE_NOTIFY_WINDOW_HANDLE,
            );
            if self.display_notify == 0 {
                fluenttime_core::log_warn!("无法监听显示器电源状态，将依靠锁屏和空闲检测");
            }
            SetCoalescableTimer(hwnd, TIMER_TICK, TICK_MS, None, 1_000);
        }
        self.pipe = PipeServer::start(&fluenttime_core::ipc::pipe_name_for_current_user());
        self.tray.set_night(self.is_night(now));
        if !self.tray.add() {
            fluenttime_core::log_warn!(
                "添加托盘图标失败（Explorer 可能还没启动，等 TaskbarCreated）"
            );
        }

        // 开机 / daemon 启动事件
        let boot_ts = now - (unsafe { GetTickCount64() } / 1000) as i64;
        let known: Option<i64> = self
            .db
            .meta_get(META_BOOT)
            .ok()
            .flatten()
            .and_then(|v| v.parse().ok());
        if known.is_none_or(|k| (k - boot_ts).abs() > 120) {
            self.rec.push_event(SysEventKind::Boot, boot_ts);
            let _ = self.db.meta_set(META_BOOT, &boot_ts.to_string());
        }
        self.rec.push_event(SysEventKind::DaemonStart, now);

        // 恢复跨重启的暂停
        let paused: Option<i64> = self
            .db
            .meta_get(META_PAUSE)
            .ok()
            .flatten()
            .and_then(|v| v.parse().ok());
        if let Some(until) = paused.filter(|&u| u > now) {
            self.paused_until = Some(until);
            self.rec.set_paused(true, now);
        }

        // Toast / 提醒状态要在第一次落盘（会评估成就）之前就绪；WinRT 出错只记日志
        self.toaster = Toaster::init();
        idle::init_media();
        self.scheduler = Scheduler::load(&self.db);

        self.sync_foreground();
        self.flush(now, now);
        self.refresh_tray(now);

        // 安装后第一次运行弹欢迎卡片；否则按「开机」判定今天的早安
        self.check_welcome(now);
        self.on_ritual_event(SessionEvent::Boot);
        fluenttime_core::log_info!(
            "daemon 已启动，管道 {}",
            if self.pipe.is_some() {
                "就绪"
            } else {
                "不可用"
            }
        );
    }

    pub fn is_night(&self, now: i64) -> bool {
        let h = daytime::local_hour(now, &self.tz);
        !(6..23).contains(&h)
    }

    /// 已确认的在场时间可落盘，其后的区间留在内存等待下一次输入或离开判定。
    pub fn commit_point(&self, now: i64) -> i64 {
        if !self.rec.is_recording() || self.rec.is_away() {
            return now;
        }
        self.rec.cut_at(idle::last_input_ts(now), now)
    }

    fn watching(&self) -> bool {
        self.rec.current_app().is_some()
            && self
                .media_source
                .as_ref()
                .is_some_and(|source| idle::idle_exempt(self.last_fg, source))
    }

    /// 收到有效键鼠 `WM_INPUT` 后同步清零离开期单发跳变缓存，并刷新已观测的 `dwTime`。
    #[optimize(speed)]
    pub fn on_valid_wm_input(&mut self) {
        self.away_pending_dw_time = None;
        if let Some(dw_time) = idle::last_input_dw_time() {
            self.last_idle_dw_time = Some(dw_time);
        }
    }

    /// 必须早于前台、键鼠、管道和定时器消息执行，否则唤醒后的首次切窗会先结算睡眠时间。
    pub fn before_event(&mut self, now: i64) {
        let last = std::mem::replace(&mut self.last_observed, now);
        if now - last > GAP_SECS && self.rec.is_recording() {
            fluenttime_core::log_info!("检测到 {} 秒的挂起，按睡眠处理", now - last);
            self.rec.interrupt(last, now);
            self.input.reset();
            self.away_pending_dw_time = None;
            self.sync_foreground();
        }
    }

    pub fn flush(&mut self, now: i64, cut: i64) {
        self.last_flush_try = now;
        self.rec.prepare_flush(cut, now);
        if self.rec.pending().is_empty() {
            self.last_flush = Some(now);
            self.after_flush(now);
            return;
        }
        // 删除全部数据后没收到 DataReset 时，内存里的 app_id 可能已经失效或指向别的应用
        self.heal_app_ids(now);
        let mut result = self.db.write_batch(self.rec.pending());
        if result.is_err() && self.heal_app_ids(now) {
            result = self.db.write_batch(self.rec.pending());
        }
        match result {
            Ok(()) => {
                self.rec.clear_pending();
                self.last_flush = Some(now);
                self.after_flush(now);
            }
            Err(e) => {
                fluenttime_core::log_error!("落盘失败，下次重试：{e}");
                if self.rec.pending_len() > MAX_PENDING {
                    fluenttime_core::log_error!("待落盘数据过多，丢弃");
                    self.rec.clear_pending();
                }
            }
        }
    }

    /// 落盘成功后（退出途中不做）：增量评估成就。
    fn after_flush(&mut self, now: i64) {
        if !self.quitting {
            self.evaluate_achievements(now);
        }
    }

    /// 检查内存里引用的 app_id 是否还和库里一致（几次主键查询）。不一致说明数据被删过：
    /// 按缓存的路径重新登记、改写内存数据，并清空整个缓存（之后按需重新查库）。返回是否有改动。
    pub fn heal_app_ids(&mut self, now: i64) -> bool {
        let mut stale: Vec<(AppId, Option<String>)> = Vec::new();
        for id in self.rec.app_ids() {
            let path = self
                .apps
                .iter()
                .find(|(_, v)| **v == id)
                .map(|(k, _)| k.clone());
            let ok = match self.db.app(id) {
                Ok(Some(info)) => path
                    .as_ref()
                    .is_none_or(|p| info.exe_path.eq_ignore_ascii_case(p)),
                Ok(None) => false,
                Err(_) => true, // 查不了就不动
            };
            if !ok {
                stale.push((id, path));
            }
        }
        if stale.is_empty() {
            return false;
        }
        fluenttime_core::log_warn!("{} 个 app_id 已失效，重新登记", stale.len());
        self.apps.clear();
        // 先换成临时负数 id，避免新分配的 id 和另一个失效 id 撞车
        for (i, (id, _)) in stale.iter().enumerate() {
            self.rec.remap_app(*id, Some(-1 - i as AppId));
        }
        for (i, (_, path)) in stale.iter().enumerate() {
            let new = path
                .as_ref()
                .and_then(|p| self.db.ensure_app(&appinfo::describe(p), now).ok());
            if let (Some(p), Some(n)) = (path, new) {
                self.apps.insert(p.clone(), n);
            }
            self.rec.remap_app(-1 - i as AppId, new);
        }
        true
    }

    /// 今天（逻辑日）的屏幕时长：已落盘 + 内存中。
    pub fn today_secs(&self, now: i64) -> i64 {
        let ds = self.config.day_start();
        let day = daytime::logical_day(now, ds, &self.tz);
        let range = TimeRange::from(daytime::day_range(day, ds, &self.tz));
        let stored = stats::screen_secs(self.db.conn(), range).unwrap_or(0);
        let mut live = self.rec.live_delta(now);
        live.focus
            .retain(|span| self.apps.values().any(|id| *id == span.app_id));
        stored + live.focus_secs_in(range)
    }

    pub fn current_locale(&self) -> Locale {
        Locale::resolve_with_system(self.config.appearance.language, system_locale())
    }

    pub fn refresh_tray(&mut self, now: i64) {
        let locale = self.current_locale();
        let tip = if self.rec.is_paused() {
            match locale {
                Locale::ZhCn => "FluentTime · 已暂停",
                Locale::ZhTw => "FluentTime · 已暫停",
                Locale::EnUs => "FluentTime · Paused",
                Locale::JaJp => "FluentTime · 一時停止中",
                Locale::KoKr => "FluentTime · 일시 중지됨",
                Locale::RuRu => "FluentTime · Пауза",
            }
            .to_string()
        } else {
            let dur = format_duration_in(self.today_secs(now), locale);
            match locale {
                Locale::ZhCn => format!("FluentTime · 今天 {dur}"),
                Locale::ZhTw => format!("FluentTime · 今天 {dur}"),
                Locale::EnUs => format!("FluentTime · Today {dur}"),
                Locale::JaJp => format!("FluentTime · 今日 {dur}"),
                Locale::KoKr => format!("FluentTime · 오늘 {dur}"),
                Locale::RuRu => format!("FluentTime · Сегодня {dur}"),
            }
        };
        self.tray.set_tip(&tip);
    }

    pub fn tick(&mut self) {
        let now = now_unix();

        if self.paused_until.is_some_and(|u| now >= u) {
            self.resume(now);
        }
        let fg = unsafe { GetForegroundWindow() };
        if self.rec.is_recording() && fg != self.last_fg {
            self.on_foreground(fg);
        }

        if self.rec.is_recording() {
            if let Some((dw_time, last)) = idle::last_input_info(now) {
                let threshold = self.config.record.idle_secs() as i64;
                let ctx = IdleTickCtx {
                    is_away: self.rec.is_away(),
                    away_since: self.rec.away_since(),
                    now,
                    dw_time,
                    last_input: last,
                    threshold,
                    daemon_elevated: self.elevated,
                };
                let mut last_dw = self.last_idle_dw_time;
                let mut pending_dw = self.away_pending_dw_time;
                let last_fg = self.last_fg;
                let action = evaluate_idle_tick(
                    ctx,
                    &mut last_dw,
                    &mut pending_dw,
                    || self.watching(),
                    || idle::is_foreground_elevated(last_fg),
                );
                self.last_idle_dw_time = last_dw;
                self.away_pending_dw_time = pending_dw;
                match action {
                    IdleTickAction::None => {}
                    IdleTickAction::Confirm(t) => self.rec.confirm(t),
                    IdleTickAction::GoAway { last_input, now } => {
                        self.rec.go_away(last_input, now);
                    }
                    IdleTickAction::NoteInput(t) => self.rec.note_input(t, threshold),
                }
            }
        } else {
            self.away_pending_dw_time = None;
        }
        self.input.reconcile_keys();

        if now - self.last_flush_try >= FLUSH_SECS || now < self.last_flush_try {
            let cut = self.commit_point(now);
            self.flush(now, cut);
            self.refresh_tray(now);
        }
        if now / 60 != self.last_minute {
            self.last_minute = now / 60;
            self.tray.set_night(self.is_night(now));
            self.run_reminders(now);
        }
    }

    /// 退出前：记事件、结束区间、落盘、移除托盘。
    pub fn shutdown(&mut self, kind: SysEventKind) {
        if self.quitting {
            return;
        }
        self.quitting = true;
        let now = now_unix();
        self.rec.push_event(kind, now);
        let cut = self.commit_point(now);
        self.rec.set_sleeping(true, cut);
        self.flush(now, now);
        self.tray.remove();
        unsafe {
            KillTimer(self.hwnd, TIMER_TICK);
            KillTimer(self.hwnd, TIMER_UWP);
            WTSUnRegisterSessionNotification(self.hwnd);
            if self.display_notify != 0 {
                UnregisterPowerSettingNotification(self.display_notify);
            }
            if self.suspend_notify != 0 {
                UnregisterSuspendResumeNotification(self.suspend_notify);
            }
        }
        self.hook = None;
        fluenttime_core::log_info!("daemon 退出（{kind:?}）");
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum IdleTickAction {
    None,
    Confirm(i64),
    GoAway { last_input: i64, now: i64 },
    NoteInput(i64),
}

#[derive(Debug, Clone, Copy)]
struct IdleTickCtx {
    is_away: bool,
    away_since: Option<i64>,
    now: i64,
    dw_time: u32,
    last_input: i64,
    threshold: i64,
    daemon_elevated: bool,
}

/// 定时空闲检查的纯逻辑判定：
/// - 未离开时，`elapsed >= threshold` 必须无条件触发 `GoAway`（不得受 `dwTime` 是否变化门控）；
/// - 仅当 `dwTime` 相对上次已观测值发生变化时才触发 `NoteInput`，消除整秒换算的 +1s 抖动；
/// - 离开状态下若前台是受 UIPI 屏蔽的高权限窗口且 daemon 未提权，首次新 `dwTime` 立即唤醒；
///   普通窗口则需观测到连续两次不同的 `dwTime` 推进才唤醒，拦截单次外设休眠空包。
fn evaluate_idle_tick(
    ctx: IdleTickCtx,
    last_idle_dw_time: &mut Option<u32>,
    away_pending_dw_time: &mut Option<u32>,
    watching: impl FnOnce() -> bool,
    fg_elevated: impl FnOnce() -> bool,
) -> IdleTickAction {
    let elapsed = ctx.now - ctx.last_input;
    if ctx.is_away {
        if elapsed >= ctx.threshold {
            *last_idle_dw_time = Some(ctx.dw_time);
            *away_pending_dw_time = None;
            return IdleTickAction::None;
        }
        if *last_idle_dw_time == Some(ctx.dw_time) {
            return IdleTickAction::None;
        }
        if !ctx.away_since.is_some_and(|since| ctx.last_input > since) {
            return IdleTickAction::None;
        }
        if *away_pending_dw_time == Some(ctx.dw_time) {
            return IdleTickAction::None;
        }
        if away_pending_dw_time.is_some() || (!ctx.daemon_elevated && fg_elevated()) {
            *last_idle_dw_time = Some(ctx.dw_time);
            *away_pending_dw_time = None;
            return IdleTickAction::NoteInput(ctx.last_input);
        }
        *away_pending_dw_time = Some(ctx.dw_time);
        IdleTickAction::None
    } else if elapsed > 2 && watching() {
        IdleTickAction::Confirm(ctx.now)
    } else if elapsed >= ctx.threshold {
        *last_idle_dw_time = Some(ctx.dw_time);
        *away_pending_dw_time = None;
        IdleTickAction::GoAway {
            last_input: ctx.last_input,
            now: ctx.now,
        }
    } else if *last_idle_dw_time != Some(ctx.dw_time) {
        *last_idle_dw_time = Some(ctx.dw_time);
        *away_pending_dw_time = None;
        IdleTickAction::NoteInput(ctx.last_input)
    } else {
        IdleTickAction::None
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use fluenttime_core::daytime::DayStart;
    use fluenttime_core::model::{PresenceSpan, PresenceState};

    const THRESHOLD: i64 = 300;

    struct IdleHarness {
        rec: Recorder,
        last_dw: Option<u32>,
        pending_dw: Option<u32>,
        daemon_elevated: bool,
        watching: bool,
        fg_elevated: bool,
    }

    impl IdleHarness {
        fn new() -> Self {
            let mut rec = Recorder::new(DayStart::default());
            rec.set_foreground(Some(1), 0);
            Self {
                rec,
                last_dw: None,
                pending_dw: None,
                daemon_elevated: false,
                watching: false,
                fg_elevated: false,
            }
        }

        fn tick(&mut self, now: i64, dw_time: u32, last_input: i64) -> IdleTickAction {
            let ctx = IdleTickCtx {
                is_away: self.rec.is_away(),
                away_since: self.rec.away_since(),
                now,
                dw_time,
                last_input,
                threshold: THRESHOLD,
                daemon_elevated: self.daemon_elevated,
            };
            let watching = self.watching;
            let fg_elevated = self.fg_elevated;
            let action = evaluate_idle_tick(
                ctx,
                &mut self.last_dw,
                &mut self.pending_dw,
                || watching,
                || fg_elevated,
            );
            match action {
                IdleTickAction::None => {}
                IdleTickAction::Confirm(t) => self.rec.confirm(t),
                IdleTickAction::GoAway { last_input, now } => {
                    self.rec.go_away(last_input, now);
                }
                IdleTickAction::NoteInput(t) => self.rec.note_input(t, THRESHOLD),
            }
            action
        }
    }

    #[test]
    fn unchanged_dw_time_with_jitter_no_fake_active_and_still_goes_away() {
        let mut h = IdleHarness::new();

        // 首次观测到 dw_time=100_000 -> 记录输入
        assert_eq!(h.tick(100, 100_000, 100), IdleTickAction::NoteInput(100));
        assert_eq!(h.last_dw, Some(100_000));

        // 后续 tick 中 dw_time 未变，但整秒换算 +1s 抖动到 101：不得重复 note_input
        assert_eq!(h.tick(105, 100_000, 101), IdleTickAction::None);
        assert_eq!(h.tick(395, 100_000, 101), IdleTickAction::None);
        assert!(!h.rec.is_away());

        // dw_time 依然未变，但 elapsed 到达阈值 300：必须正常进入 go_away
        assert_eq!(
            h.tick(400, 100_000, 100),
            IdleTickAction::GoAway {
                last_input: 100,
                now: 400,
            }
        );
        assert!(h.rec.is_away());
        assert_eq!(h.rec.away_since(), Some(100));

        // 离开状态下同一 dw_time 即使 +1s 抖动且阈值未到，也不得产生 1s 假活跃毛刺
        let action = evaluate_idle_tick(
            IdleTickCtx {
                is_away: true,
                away_since: Some(100),
                now: 399,
                dw_time: 100_000,
                last_input: 101,
                threshold: THRESHOLD,
                daemon_elevated: false,
            },
            &mut h.last_dw,
            &mut h.pending_dw,
            || false,
            || false,
        );
        assert_eq!(action, IdleTickAction::None);
        assert!(h.rec.is_away());
        assert_eq!(
            h.rec.pending().presence,
            vec![PresenceSpan {
                start_ts: 0,
                end_ts: 100,
                state: PresenceState::Active,
            }]
        );
    }

    #[test]
    fn normal_window_blocks_single_dw_time_jump_and_wakes_on_second_advance() {
        let mut h = IdleHarness::new();
        h.last_dw = Some(100_000);

        assert_eq!(
            h.tick(400, 100_000, 100),
            IdleTickAction::GoAway {
                last_input: 100,
                now: 400,
            }
        );

        // 第 303s 外设休眠单发拨动 dwTime -> 非提权窗口仅记录 pending，不唤醒
        assert_eq!(h.tick(405, 403_000, 403), IdleTickAction::None);
        assert!(h.rec.is_away());
        assert_eq!(h.last_dw, Some(100_000));
        assert_eq!(h.pending_dw, Some(403_000));

        // 下一 tick 仍是同一个 dwTime（即使时间戳抖动 +1s）-> 仍不唤醒
        assert_eq!(h.tick(410, 403_000, 404), IdleTickAction::None);
        assert!(h.rec.is_away());
        assert_eq!(h.pending_dw, Some(403_000));

        // 后续 tick 观测到连续第二次不同的 dwTime 推进 -> 正常唤醒并清 pending
        assert_eq!(h.tick(415, 412_000, 412), IdleTickAction::NoteInput(412));
        assert!(!h.rec.is_away());
        assert_eq!(h.last_dw, Some(412_000));
        assert_eq!(h.pending_dw, None);
        assert_eq!(
            h.rec.pending().presence,
            vec![
                PresenceSpan {
                    start_ts: 0,
                    end_ts: 100,
                    state: PresenceState::Active,
                },
                PresenceSpan {
                    start_ts: 100,
                    end_ts: 412,
                    state: PresenceState::Away,
                },
            ]
        );
    }

    #[test]
    fn stale_pending_dw_time_clears_after_threshold() {
        let mut h = IdleHarness::new();
        assert!(h.rec.go_away(100, 400));
        h.last_dw = Some(100_000);

        // 第一次单发 303s 跳变被暂存
        assert_eq!(h.tick(405, 403_000, 403), IdleTickAction::None);
        assert_eq!(h.pending_dw, Some(403_000));

        // 超过阈值仍无后续推进：清零 pending 并吸收旧 dwTime
        assert_eq!(h.tick(705, 403_000, 403), IdleTickAction::None);
        assert!(h.rec.is_away());
        assert_eq!(h.last_dw, Some(403_000));
        assert_eq!(h.pending_dw, None);

        // 很久之后再出现另一次孤立跳变：依然不会误唤醒
        assert_eq!(h.tick(1005, 1_003_000, 1003), IdleTickAction::None);
        assert!(h.rec.is_away());
        assert_eq!(h.pending_dw, Some(1_003_000));
    }

    #[test]
    fn elevated_foreground_wakes_immediately_when_daemon_not_elevated() {
        let mut h = IdleHarness::new();
        assert!(h.rec.go_away(100, 400));
        h.last_dw = Some(100_000);
        h.fg_elevated = true;

        // daemon 未提权 + 前台为管理员窗口：单次 dwTime 跳变立即唤醒
        assert_eq!(h.tick(405, 403_000, 403), IdleTickAction::NoteInput(403));
        assert!(!h.rec.is_away());
        assert_eq!(h.last_dw, Some(403_000));
        assert_eq!(h.pending_dw, None);
    }

    #[test]
    fn elevated_daemon_does_not_bypass_single_jump_guard_or_query_fg_elevation() {
        let mut last_dw = Some(100_000);
        let mut pending_dw = None;
        let mut queried = false;

        let action = evaluate_idle_tick(
            IdleTickCtx {
                is_away: true,
                away_since: Some(100),
                now: 405,
                dw_time: 403_000,
                last_input: 403,
                threshold: THRESHOLD,
                daemon_elevated: true,
            },
            &mut last_dw,
            &mut pending_dw,
            || false,
            || {
                queried = true;
                true
            },
        );
        assert_eq!(action, IdleTickAction::None);
        assert!(!queried, "已提权 daemon 不应再查询前台提权状态");
        assert_eq!(pending_dw, Some(403_000));
    }

    #[test]
    fn watching_video_confirms_instead_of_going_away() {
        let mut h = IdleHarness::new();
        h.last_dw = Some(100_000);
        h.watching = true;
        assert_eq!(h.tick(500, 100_000, 100), IdleTickAction::Confirm(500));
        assert!(!h.rec.is_away());
    }
}
