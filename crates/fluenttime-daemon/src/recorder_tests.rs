use super::*;
use fluenttime_core::daytime::FixedOffset;
use fluenttime_core::model::InputCounts;

const TZ: FixedOffset = FixedOffset(8 * 3600);

fn rec() -> Recorder {
    Recorder::new(DayStart::default())
}

fn focus(app_id: AppId, s: i64, e: i64) -> FocusSpan {
    FocusSpan {
        app_id,
        start_ts: s,
        end_ts: e,
    }
}

fn presence(state: PresenceState, s: i64, e: i64) -> PresenceSpan {
    PresenceSpan {
        start_ts: s,
        end_ts: e,
        state,
    }
}

#[test]
fn foreground_switch_and_flush_split() {
    let mut r = rec();
    r.set_foreground(Some(1), 100);
    r.set_foreground(Some(2), 160);
    r.prepare_flush(200, 210);
    assert_eq!(
        r.pending().focus,
        vec![focus(1, 100, 160), focus(2, 160, 200)]
    );
    assert_eq!(
        r.pending().presence,
        vec![presence(PresenceState::Active, 100, 200)]
    );
    r.clear_pending();
    // 进行中的区间从切点继续
    let d = r.live_delta(250);
    assert_eq!(d.focus, vec![focus(2, 200, 250)]);
    assert_eq!(d.current_app, Some(2));
}

#[test]
fn away_backdates_to_last_input_and_returns() {
    let mut r = rec();
    r.set_foreground(Some(1), 100);
    assert!(r.go_away(150, 400));
    assert!(r.is_away());
    assert_eq!(r.current_app(), None);
    assert!(r.activity(500));
    r.prepare_flush(600, 600);
    let p = r.pending();
    assert_eq!(p.focus, vec![focus(1, 100, 150), focus(1, 500, 600)]);
    assert_eq!(
        p.presence,
        vec![
            presence(PresenceState::Active, 100, 150),
            presence(PresenceState::Away, 150, 500),
            presence(PresenceState::Active, 500, 600),
        ]
    );
}

#[test]
fn away_never_starts_before_flushed_part() {
    let mut r = rec();
    r.set_foreground(Some(1), 100);
    // 全屏看视频时按 now 落盘
    r.prepare_flush(300, 300);
    r.clear_pending();
    r.go_away(150, 400);
    assert!(r.pending().focus.is_empty() && r.pending().presence.is_empty());
    assert!(r.activity(450));
    assert_eq!(
        r.pending().presence,
        vec![presence(PresenceState::Away, 300, 450)]
    );
}

#[test]
fn lock_and_pause_stop_everything() {
    let mut r = rec();
    r.set_foreground(Some(1), 100);
    r.go_away(120, 200);
    r.set_locked(true, 300);
    assert!(!r.is_recording() && !r.is_away());
    // 锁屏期间的活动和前台变化都不记录
    assert!(!r.activity(310));
    r.set_foreground(Some(2), 320);
    r.add_key(0x41, None, 330, &TZ);
    r.set_locked(false, 400);
    assert_eq!(r.current_app(), None);
    r.set_foreground(Some(2), 400);
    r.set_paused(true, 450);
    r.add_key(0x41, None, 460, &TZ);
    r.set_paused(false, 500);
    assert_eq!(r.current_app(), None);
    r.set_foreground(Some(2), 500);
    r.prepare_flush(520, 520);
    let p = r.pending();
    assert_eq!(
        p.focus,
        vec![focus(1, 100, 120), focus(2, 400, 450), focus(2, 500, 520)]
    );
    assert_eq!(
        p.presence,
        vec![
            presence(PresenceState::Active, 100, 120),
            presence(PresenceState::Away, 120, 300),
            presence(PresenceState::Active, 400, 450),
            presence(PresenceState::Active, 500, 520),
        ]
    );
    assert!(p.input.is_empty() && p.key_hours.is_empty());
}

#[test]
fn excluded_app_records_nothing() {
    let mut r = rec();
    r.set_foreground(None, 100);
    r.add_key(0x41, Some(0), 110, &TZ);
    r.add_click(Button::Left, 110);
    r.add_mouse_mm(50.0, 110);
    r.prepare_flush(200, 200);
    let p = r.pending();
    assert!(p.focus.is_empty() && p.input.is_empty() && p.key_hours.is_empty());
    assert!(p.shortcuts.is_empty());
    assert_eq!(p.presence, vec![presence(PresenceState::Active, 100, 200)]);
}

#[test]
fn input_buckets_by_minute_app_hour_and_day() {
    let mut r = rec();
    let t0 = 1_765_500_000; // 整分钟（能被 60 整除）
    r.set_foreground(Some(1), t0);
    r.add_key(0x41, None, t0 + 1, &TZ);
    r.add_key(0x41, Some(0), t0 + 2, &TZ);
    r.add_click(Button::Left, t0 + 3);
    r.add_scroll(2, t0 + 4);
    r.add_mouse_mm(10.6, t0 + 5);
    r.add_key(0x42, None, t0 + 61, &TZ);
    r.add_mouse_mm(0.6, t0 + 62);
    // 直播增量里有桶里的数据
    let d = r.live_delta(t0 + 63);
    assert_eq!(d.input.len(), 2);
    assert_eq!(d.key_hours.iter().map(|k| k.count).sum::<i64>(), 3);
    assert_eq!(d.shortcuts.len(), 1);
    assert_eq!(d.shortcuts[0].combo, "Ctrl+C");
    assert!(r.pending().key_hours.is_empty());

    r.prepare_flush(t0 + 63, t0 + 63);
    let p = r.pending();
    assert_eq!(p.input.len(), 2);
    assert_eq!(p.input[0].minute_ts, t0);
    assert_eq!(
        p.input[0].counts,
        InputCounts {
            keys: 2,
            lclick: 1,
            scroll: 2,
            mouse_mm: 10,
            ..Default::default()
        }
    );
    // 0.6 的余数带到下一分钟：0.6 + 0.6 = 1.2 → 1
    assert_eq!(p.input[1].counts.keys, 1);
    assert_eq!(p.input[1].counts.mouse_mm, 1);
    let hour = fluenttime_core::daytime::local_hour_floor(t0, &TZ);
    assert!(p.key_hours.iter().all(|k| k.hour_ts == hour));
    assert_eq!(p.shortcuts[0].count, 1);
    assert_eq!(p.shortcuts[0].day.len(), 10);
}

#[test]
fn sys_events_are_pending() {
    let mut r = rec();
    r.push_event(SysEventKind::DaemonStart, 5);
    assert_eq!(r.pending().sys_events.len(), 1);
    assert_eq!(r.pending_len(), 0);
    r.clear_pending();
    assert!(r.pending().is_empty());
}

#[test]
fn reset_data_drops_everything_and_forgets_app() {
    let mut r = rec();
    let t0 = 1_765_500_000;
    r.set_foreground(Some(7), t0);
    r.add_key(0x41, Some(0), t0 + 1, &TZ);
    r.set_foreground(Some(8), t0 + 30);
    r.push_event(SysEventKind::Lock, t0 + 31);
    r.reset_data(t0 + 40);
    assert!(r.pending().is_empty());
    assert_eq!(r.current_app(), None);
    assert!(r.app_ids().is_empty());
    let d = r.live_delta(t0 + 50);
    assert!(d.focus.is_empty() && d.input.is_empty() && d.key_hours.is_empty());
    // 活跃区间从重置时刻重新开始
    r.set_foreground(Some(1), t0 + 45);
    r.prepare_flush(t0 + 60, t0 + 60);
    assert_eq!(r.pending().focus, vec![focus(1, t0 + 45, t0 + 60)]);
    assert_eq!(
        r.pending().presence,
        vec![presence(PresenceState::Active, t0 + 40, t0 + 60)]
    );
}

#[test]
fn remap_app_rewrites_or_drops_ids() {
    let mut r = rec();
    let t0 = 1_765_500_000;
    r.set_foreground(Some(3), t0);
    r.add_click(Button::Left, t0 + 1);
    r.set_foreground(Some(4), t0 + 10);
    r.add_click(Button::Left, t0 + 11);
    assert_eq!(r.app_ids(), vec![3, 4]);
    r.remap_app(4, Some(9));
    r.remap_app(3, None);
    assert_eq!(r.app_ids(), vec![9]);
    assert_eq!(r.current_app(), Some(9));
    r.prepare_flush(t0 + 20, t0 + 20);
    assert_eq!(r.pending().focus, vec![focus(9, t0 + 10, t0 + 20)]);
    assert!(r.pending().input.iter().all(|m| m.app_id == 9));
    assert_eq!(r.pending().input.len(), 1);
}

#[test]
fn idle_undoes_automatic_switches_even_across_flushes() {
    let mut r = rec();
    r.set_foreground(Some(1), 0);
    r.note_input(60, 300);
    r.set_foreground(Some(2), 97);
    r.prepare_flush(60, 120);
    assert_eq!(r.pending().focus, vec![focus(1, 0, 60)]);
    r.clear_pending();
    r.set_foreground(None, 140);
    r.set_foreground(Some(3), 240);
    r.prepare_flush(60, 300);
    assert!(r.pending().focus.is_empty());
    assert_eq!(
        r.live_delta(300).focus,
        vec![focus(1, 60, 97), focus(2, 97, 140), focus(3, 240, 300)]
    );
    r.go_away(60, 360);
    assert_eq!(r.away_since(), Some(60));
    assert!(r.live_delta(360).focus.is_empty());
    r.note_input(450, 300);
    r.prepare_flush(460, 460);
    assert_eq!(r.pending().focus, vec![focus(3, 450, 460)]);
}

#[test]
fn short_break_confirms_all_apps_once_and_ignores_excluded_time() {
    let mut r = rec();
    r.set_foreground(Some(1), 0);
    r.note_input(60, 300);
    r.set_foreground(None, 105);
    r.set_foreground(Some(2), 135);
    r.prepare_flush(60, 150);
    r.clear_pending();
    r.note_input(200, 300);
    r.prepare_flush(200, 210);
    assert_eq!(
        r.pending().focus,
        vec![focus(1, 60, 105), focus(2, 135, 200)]
    );
    r.clear_pending();
    assert_eq!(r.live_delta(220).focus, vec![focus(2, 200, 220)]);
}

#[test]
fn first_input_after_threshold_cannot_resurrect_an_idle_period() {
    let mut r = rec();
    r.set_foreground(Some(1), 0);
    r.note_input(10, 300);
    r.note_input(312, 300);
    assert_eq!(
        r.live_delta(320).focus,
        vec![focus(1, 0, 10), focus(1, 312, 320)]
    );
    assert!(
        r.pending()
            .presence
            .contains(&presence(PresenceState::Away, 10, 312))
    );
}

#[test]
fn missing_suspend_is_cut_before_first_foreground_change_or_input() {
    let mut r = rec();
    r.set_foreground(Some(1), 0);
    r.interrupt(60, 3660);
    assert_eq!(r.current_app(), None);
    r.set_foreground(Some(2), 3660);
    r.note_input(3660, 300);
    r.prepare_flush(3670, 3670);
    assert_eq!(
        r.pending().focus,
        vec![focus(1, 0, 60), focus(2, 3660, 3670)]
    );
}

#[test]
fn display_lock_and_pause_must_all_clear_before_counting() {
    let mut r = rec();
    r.set_foreground(Some(1), 0);
    r.set_display_off(true, 30);
    r.set_locked(true, 60);
    r.set_paused(true, 70);
    r.set_display_off(false, 80);
    r.set_locked(false, 90);
    r.set_foreground(Some(2), 100);
    r.add_key(65, None, 105, &TZ);
    r.set_paused(false, 110);
    assert_eq!(r.current_app(), None);
    r.set_foreground(Some(3), 120);
    r.prepare_flush(150, 150);
    assert_eq!(r.pending().focus, vec![focus(1, 0, 30), focus(3, 120, 150)]);
    assert!(r.pending().input.is_empty());
}

#[test]
fn playback_confirmation_survives_automatic_pause_and_old_input() {
    let mut r = rec();
    r.set_foreground(Some(1), 0);
    r.note_input(10, 300);
    r.confirm(900);
    r.set_foreground(Some(2), 902);
    r.go_away(10, 905);
    assert_eq!(r.pending().focus, vec![focus(1, 0, 900)]);
    assert_eq!(r.away_since(), Some(900));
}

#[test]
fn same_app_windows_and_simultaneous_switches_never_double_count() {
    let mut r = rec();
    r.set_foreground(Some(1), 0);
    r.set_foreground(Some(1), 20);
    r.set_foreground(Some(2), 40);
    r.set_foreground(Some(3), 40);
    r.set_foreground(Some(3), 50);
    r.prepare_flush(60, 60);
    assert_eq!(r.pending().focus, vec![focus(1, 0, 40), focus(3, 40, 60)]);
}

struct Lcg(u64);

impl Lcg {
    fn next_u64(&mut self) -> u64 {
        self.0 = self
            .0
            .wrapping_mul(6_364_136_223_846_793_005)
            .wrapping_add(1_442_695_040_888_963_407);
        self.0
    }

    fn range(&mut self, bound: u64) -> u64 {
        (self.next_u64() >> 16) % bound
    }
}

fn sum_focus_by_app(spans: &[FocusSpan]) -> std::collections::BTreeMap<AppId, i64> {
    let mut map = std::collections::BTreeMap::new();
    for s in spans {
        *map.entry(s.app_id).or_insert(0) += s.end_ts - s.start_ts;
    }
    map
}

fn assert_focus_invariants(flushed: &[FocusSpan], live: &[FocusSpan], t0: i64, now: i64) {
    let mut all = Vec::with_capacity(flushed.len() + live.len());
    all.extend_from_slice(flushed);
    all.extend_from_slice(live);
    all.sort_by_key(|s| (s.start_ts, s.end_ts));

    let mut total_secs = 0i64;
    let mut prev_end = t0;
    for s in &all {
        assert!(
            s.start_ts < s.end_ts,
            "非法空或倒置 focus_span: {s:?} (now={now})"
        );
        assert!(
            s.start_ts >= t0 && s.end_ts <= now,
            "focus_span 超出时间边界 [{t0}, {now}]: {s:?}"
        );
        assert!(
            s.start_ts >= prev_end,
            "检测到重叠 focus_span: prev_end={prev_end}, cur={s:?}"
        );
        total_secs += s.end_ts - s.start_ts;
        prev_end = s.end_ts;
    }
    assert!(
        total_secs <= now - t0,
        "总活跃时长 {total_secs} 不得超过经过总时间 {}",
        now - t0
    );
}

#[test]
fn deterministic_lcg_state_machine_invariants_over_2500_steps() {
    // 2026-12-20 03:50:00 +08:00，起点紧邻 04:00 逻辑日切换点，零外部时间库依赖。
    let t0 = 1_797_709_800i64;

    for seed in [
        0x2026_1220_0001u64,
        0xDEAD_BEEF_CAFE_0002,
        0x9E37_79B9_7F4A_7C15,
    ] {
        let mut rng = Lcg(seed);
        let mut r = Recorder::new(DayStart::new(4, 0));
        let idle_secs = 300i64;
        let mut now = t0;
        let mut last_input = t0;
        let mut flushed_focus: Vec<FocusSpan> = Vec::new();
        let mut flushed_presence: Vec<PresenceSpan> = Vec::new();
        let mut flushed_keys: i64 = 0;

        let commit_point = |rec: &Recorder, last_inp: i64, cur: i64| -> i64 {
            if !rec.is_recording() || rec.is_away() {
                cur
            } else {
                rec.cut_at(last_inp, cur)
            }
        };

        let do_flush = |rec: &mut Recorder,
                        cut: i64,
                        cur: i64,
                        flushed_f: &mut Vec<FocusSpan>,
                        flushed_p: &mut Vec<PresenceSpan>,
                        flushed_k: &mut i64| {
            // 落盘前快照：已落盘 + LiveDelta
            let live_before = rec.live_delta(cur);
            let mut before_all = flushed_f.clone();
            before_all.extend_from_slice(&live_before.focus);
            let before_by_app = sum_focus_by_app(&before_all);
            let before_total: i64 = before_by_app.values().sum();
            let before_keys =
                *flushed_k + live_before.input.iter().map(|m| m.counts.keys).sum::<i64>();

            rec.prepare_flush(cut, cur);
            flushed_f.extend_from_slice(&rec.pending().focus);
            flushed_p.extend_from_slice(&rec.pending().presence);
            *flushed_k += rec
                .pending()
                .input
                .iter()
                .map(|m| m.counts.keys)
                .sum::<i64>();
            rec.clear_pending();

            // 落盘后快照：已落盘 + LiveDelta 必须与落盘前严格守恒
            let live_after = rec.live_delta(cur);
            let mut after_all = flushed_f.clone();
            after_all.extend_from_slice(&live_after.focus);
            let after_by_app = sum_focus_by_app(&after_all);
            let after_total: i64 = after_by_app.values().sum();
            let after_keys =
                *flushed_k + live_after.input.iter().map(|m| m.counts.keys).sum::<i64>();

            assert_eq!(
                before_total, after_total,
                "seed={seed:#x} t={cur} 落盘前后总专注时长不守恒"
            );
            assert_eq!(
                before_by_app, after_by_app,
                "seed={seed:#x} t={cur} 落盘前后分应用时长不守恒"
            );
            assert_eq!(
                before_keys, after_keys,
                "seed={seed:#x} t={cur} 落盘前后按键总数不守恒"
            );
        };

        for step in 0..2500 {
            // 推进时间：覆盖 0 秒同时事件、常规秒级推进，以及偶发跨越逻辑日/空闲阈值的长间隔
            let dt = match rng.range(100) {
                0..=7 => 0,
                8..=74 => 1 + rng.range(25) as i64,
                75..=92 => 30 + rng.range(180) as i64,
                _ => 300 + rng.range(1800) as i64,
            };
            let prev_now = now;
            now += dt;

            // 模拟现代待机静默间隙中断
            if dt >= 900 && r.is_recording() && rng.range(2) == 0 {
                r.interrupt(prev_now, now);
            }

            match rng.range(12) {
                // 切窗（含排除应用 None 与多个应用 1..=4）
                0 | 1 => {
                    let app = match rng.range(5) {
                        0 => None,
                        n => Some(n as AppId),
                    };
                    r.set_foreground(app, now);
                }
                // 键盘 / 鼠标输入
                2 | 3 => {
                    last_input = now;
                    r.note_input(now, idle_secs);
                    let vk = 0x41 + (rng.range(26) as u8);
                    let combo = (rng.range(5) == 0).then(|| rng.range(4) as usize);
                    r.add_key(vk, combo, now, &TZ);
                    r.add_click(Button::Left, now);
                    r.add_scroll(1, now);
                    r.add_mouse_mm(3.4, now);
                }
                // 媒体播放确认在场
                4 => {
                    r.confirm(now);
                }
                // 空闲检测
                5 => {
                    if r.is_recording() && !r.is_away() && now - last_input >= idle_secs {
                        r.go_away(last_input, now);
                    }
                }
                // 暂停 / 恢复
                6 => {
                    let next = !r.is_paused();
                    r.set_paused(next, now);
                    if next {
                        do_flush(
                            &mut r,
                            now,
                            now,
                            &mut flushed_focus,
                            &mut flushed_presence,
                            &mut flushed_keys,
                        );
                    }
                }
                // 锁屏 / 解锁
                7 => {
                    let next = !r.is_locked();
                    let cut = if next {
                        commit_point(&r, last_input, now)
                    } else {
                        now
                    };
                    r.set_locked(next, cut);
                    if next {
                        do_flush(
                            &mut r,
                            now,
                            now,
                            &mut flushed_focus,
                            &mut flushed_presence,
                            &mut flushed_keys,
                        );
                    }
                }
                // 睡眠 / 唤醒
                8 => {
                    let next = !r.is_sleeping();
                    let cut = if next {
                        commit_point(&r, last_input, now)
                    } else {
                        now
                    };
                    r.set_sleeping(next, cut);
                    if next {
                        do_flush(
                            &mut r,
                            now,
                            now,
                            &mut flushed_focus,
                            &mut flushed_presence,
                            &mut flushed_keys,
                        );
                    }
                }
                // 显示器熄屏 / 亮屏
                9 => {
                    let off = rng.range(2) == 0;
                    let cut = if off {
                        commit_point(&r, last_input, now)
                    } else {
                        now
                    };
                    r.set_display_off(off, cut);
                    if off {
                        do_flush(
                            &mut r,
                            now,
                            now,
                            &mut flushed_focus,
                            &mut flushed_presence,
                            &mut flushed_keys,
                        );
                    }
                }
                // 定期落盘 + 守恒断言
                10 => {
                    let cut = commit_point(&r, last_input, now);
                    do_flush(
                        &mut r,
                        cut,
                        now,
                        &mut flushed_focus,
                        &mut flushed_presence,
                        &mut flushed_keys,
                    );
                }
                // 跨逻辑日 / 动态切换 day_start 与时区失效
                _ => {
                    if step % 2 == 0 {
                        let hour = (rng.range(6)) as u8;
                        r.set_day_start(DayStart::new(hour, 0));
                    } else {
                        r.invalidate_time();
                    }
                }
            }

            // 每步检查无重叠与总活跃时长不越界
            let live = r.live_delta(now);
            assert_focus_invariants(&flushed_focus, &live.focus, t0, now);
        }

        // 收尾：停录并落盘，验证已落盘 focus 总时长 <= Active presence 总时长 <= 经过总时间
        let final_cut = commit_point(&r, last_input, now);
        r.set_sleeping(true, final_cut);
        do_flush(
            &mut r,
            now,
            now,
            &mut flushed_focus,
            &mut flushed_presence,
            &mut flushed_keys,
        );
        assert!(r.live_delta(now).focus.is_empty());
        assert_focus_invariants(&flushed_focus, &[], t0, now);
        let focus_total: i64 = flushed_focus.iter().map(|s| s.end_ts - s.start_ts).sum();
        let active_total: i64 = flushed_presence
            .iter()
            .filter(|p| p.state == PresenceState::Active)
            .map(|p| p.end_ts - p.start_ts)
            .sum();
        assert!(
            focus_total <= active_total && active_total <= now - t0,
            "seed={seed:#x}: focus_total={focus_total}, active_total={active_total}, elapsed={}",
            now - t0
        );
        assert!(
            now - t0 > 86_400,
            "随机事件流应跨越超过 1 个逻辑日，实际跨度 {} 秒",
            now - t0
        );
    }
}
