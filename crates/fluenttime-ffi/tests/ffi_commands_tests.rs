use std::ffi::CString;
use std::path::PathBuf;

use fluenttime_core::daytime::{self, DayStart, FixedOffset};
use fluenttime_core::model::{
    FlushBatch, FocusSpan, InputCounts, InputMinute, KeyHourCount, NewApp, ShortcutCount,
};
use fluenttime_core::{Db, paths};
use fluenttime_ffi::commands::{
    AchievementsOverviewDto, AppDetailDto, ClearAllResultDto, ClearHistoryResultDto,
    ExportResultDto, HomeSummaryDto, KeyboardPeriodDto, NotificationsOverviewDto,
    ReportOverviewDto, ScreenPeriodDto, SettingsDto, SettingsSaveResultDto, WidgetSummaryDto,
};
use fluenttime_ffi::envelope::FfiEnvelope;
use fluenttime_ffi::{FfiBuffer, fluenttime_free_buffer, fluenttime_init_core, fluenttime_invoke};
use serde::de::DeserializeOwned;
use time::macros::datetime;

fn invoke_json<T: DeserializeOwned>(cmd: &str, payload: &str) -> FfiEnvelope<T> {
    let c_cmd = CString::new(cmd).unwrap();
    let mut out = FfiBuffer::empty();
    let code = fluenttime_invoke(
        c_cmd.as_ptr(),
        payload.as_ptr(),
        payload.len(),
        &raw mut out,
    );
    assert_eq!(code, 0, "ffi invoke returned {code}");
    assert!(!out.ptr.is_null() && out.len > 0);
    // SAFETY: out.ptr 由 fluenttime_invoke 分配且长度为 out.len
    let bytes = unsafe { std::slice::from_raw_parts(out.ptr, out.len).to_vec() };
    fluenttime_free_buffer(out);
    serde_json::from_slice(&bytes).expect("valid FfiEnvelope JSON")
}

fn setup_temp_env(tag: &str) -> PathBuf {
    let dir =
        std::env::temp_dir().join(format!("fluenttime-ffi-test-{tag}-{}", std::process::id()));
    let _ = std::fs::remove_dir_all(&dir);
    std::fs::create_dir_all(&dir).unwrap();

    let db_path = dir.join(paths::DB_FILE);
    let mut db = Db::open(&db_path).unwrap();
    let code_id = db
        .ensure_app(
            &NewApp {
                exe_path: r"C:\Apps\Code.exe".into(),
                exe_name: "Code.exe".into(),
                display_name: Some("Visual Studio Code".into()),
                icon: Some(vec![0x89, b'P', b'N', b'G', 0x0D, 0x0A, 0x1A, 0x0A]),
            },
            1_700_000_000,
        )
        .unwrap();
    let edge_id = db
        .ensure_app(
            &NewApp {
                exe_path: r"C:\Apps\msedge.exe".into(),
                exe_name: "msedge.exe".into(),
                display_name: Some("Microsoft Edge".into()),
                icon: None,
            },
            1_700_000_000,
        )
        .unwrap();

    let tz = FixedOffset(8 * 3600);
    let ts = |dt: time::PrimitiveDateTime| {
        dt.assume_offset(time::UtcOffset::from_hms(8, 0, 0).unwrap())
            .unix_timestamp()
    };

    db.write_batch(&FlushBatch {
        focus: vec![
            FocusSpan {
                app_id: code_id,
                start_ts: ts(datetime!(2026-12-20 09:00)),
                end_ts: ts(datetime!(2026-12-20 11:00)),
            },
            FocusSpan {
                app_id: edge_id,
                start_ts: ts(datetime!(2026-12-20 11:10)),
                end_ts: ts(datetime!(2026-12-20 12:00)),
            },
        ],
        input: vec![
            InputMinute {
                minute_ts: ts(datetime!(2026-12-20 09:30)),
                app_id: code_id,
                counts: InputCounts {
                    keys: 1200,
                    lclick: 180,
                    rclick: 20,
                    mclick: 5,
                    scroll: 90,
                    mouse_mm: 52_000,
                },
            },
            InputMinute {
                minute_ts: ts(datetime!(2026-12-19 10:00)),
                app_id: code_id,
                counts: InputCounts {
                    keys: 800,
                    lclick: 100,
                    rclick: 10,
                    mclick: 0,
                    scroll: 40,
                    mouse_mm: 30_000,
                },
            },
        ],
        key_hours: vec![
            KeyHourCount {
                hour_ts: ts(datetime!(2026-12-20 09:00)),
                vk: 0x20,
                count: 300,
            },
            KeyHourCount {
                hour_ts: ts(datetime!(2026-12-20 10:00)),
                vk: 0x45,
                count: 500,
            },
            KeyHourCount {
                hour_ts: ts(datetime!(2026-12-20 10:00)),
                vk: 0x10, // generic shift -> folded to 0xA0
                count: 100,
            },
        ],
        shortcuts: vec![
            ShortcutCount {
                day: "2026-12-20".into(),
                combo: "Ctrl+S".into(),
                count: 25,
            },
            ShortcutCount {
                day: "2026-12-20".into(),
                combo: "Ctrl+C".into(),
                count: 15,
            },
        ],
        ..Default::default()
    })
    .unwrap();

    let cfg = fluenttime_core::config::Config {
        record: fluenttime_core::config::Record {
            utc_offset_minutes: Some(480),
            ..Default::default()
        },
        ..Default::default()
    };
    cfg.save(&dir.join(paths::CONFIG_FILE)).unwrap();

    let c_dir = CString::new(dir.to_string_lossy().as_ref()).unwrap();
    let mut init_out = FfiBuffer::empty();
    let code = fluenttime_init_core(c_dir.as_ptr(), &raw mut init_out);
    assert_eq!(code, 0);
    fluenttime_free_buffer(init_out);

    let _ = daytime::day_range(
        time::macros::date!(2026 - 12 - 20),
        DayStart::default(),
        &tz,
    );
    dir
}

#[test]
fn ffi_mvp_end_to_end_offline() {
    let dir = setup_temp_env("e2e");

    // 1. home.summary.get + home.intro.get / home.intro.set
    let intro_init: FfiEnvelope<bool> = invoke_json("home.intro.get", "{}");
    assert!(intro_init.ok && intro_init.data == Some(false));

    let home: FfiEnvelope<HomeSummaryDto> =
        invoke_json("home.summary.get", r#"{"day":"2026-12-20"}"#);
    assert!(home.ok, "home err: {:?}", home.error);
    let h = home.data.unwrap();
    assert!(!h.intro_dismissed);
    assert_eq!(h.screen_secs, 170 * 60);
    assert_eq!(h.top_apps.len(), 2);
    assert_eq!(h.top_apps[0].name, "Visual Studio Code");
    assert!(h.top_apps[0].icon_path.is_some());
    assert_eq!(h.input.keys, 1200);
    assert_eq!(h.input.clicks, 205);
    assert!(!h.week_total_text.is_empty());
    assert!(!h.week_avg_text.is_empty());
    assert!(h.week_peak_text.is_some());
    assert_eq!(h.delta_compact_text, None);

    // 验证原始 JSON 契约键名严格一致
    let home_raw: FfiEnvelope<serde_json::Value> =
        invoke_json("home.summary.get", r#"{"day":"2026-12-20"}"#);
    let hv_json = home_raw.data.unwrap();
    for key in [
        "week_total_text",
        "week_avg_text",
        "week_peak_text",
        "delta_compact_text",
    ] {
        assert!(hv_json.get(key).is_some(), "HomeSummaryDto 缺少字段 {key}");
    }

    // 1.1 widget.summary.get C-ABI 端到端链路校验（默认区域 + day_offset + 全 6 语扩展字段）
    let widget_default: FfiEnvelope<WidgetSummaryDto> = invoke_json("widget.summary.get", "{}");
    assert!(widget_default.ok, "widget err: {:?}", widget_default.error);
    let wd = widget_default.data.unwrap();
    assert_eq!(wd.day_offset, 0);
    assert!(wd.is_today);
    assert_eq!(wd.trend_7d.len(), 7);
    assert!(wd.trend_7d[6].is_today);
    assert_eq!(wd.hourly_bars.len(), 24);
    assert_eq!(wd.trends.heatmap_28d.len(), 4);
    assert_eq!(wd.keyboard.hourly_keys.len(), 24);
    assert_eq!(wd.keyboard.ansi_heat_levels.len(), 61);
    assert!(!wd.labels.today_heading.is_empty());
    assert!(!wd.labels.yesterday_heading.is_empty());
    assert!(!wd.labels.refresh_action.is_empty());

    for tag in ["zh-CN", "zh-TW", "en-US", "ja-JP", "ko-KR", "ru-RU"] {
        let env_loc: FfiEnvelope<WidgetSummaryDto> = invoke_json(
            "widget.summary.get",
            &format!(r#"{{"locale":"{tag}","day_offset":-1}}"#),
        );
        assert!(env_loc.ok);
        let dto = env_loc.data.unwrap();
        assert_eq!(dto.locale, tag);
        assert_eq!(dto.day_offset, -1);
        assert!(!dto.is_today);
        assert_eq!(dto.hourly_bars.len(), 24);
        assert_eq!(dto.trends.heatmap_28d.len(), 4);
        assert_eq!(dto.keyboard.ansi_heat_levels.len(), 61);
        assert_eq!(dto.labels.hour_ticks.len(), 4);
        assert!(!dto.labels.privacy_keys_note.is_empty());
        assert!(!dto.labels.yesterday_heading.is_empty());
        assert!(!dto.labels.yesterday_short_heading.is_empty());
        assert!(!dto.labels.toggle_day_tooltip.is_empty());
        assert!(!dto.labels.toggle_view_tooltip.is_empty());
        assert!(!dto.labels.avg_short_tab.is_empty());
        assert!(!dto.labels.total_short_tab.is_empty());
        assert!(!dto.labels.heatmap_short_tab.is_empty());
        assert!(!dto.labels.hourly_short_tab.is_empty());
        assert!(!dto.labels.view_all_label.is_empty());
    }

    let widget_en: FfiEnvelope<WidgetSummaryDto> =
        invoke_json("widget.summary.get", r#"{"locale":"en-US"}"#);
    assert!(widget_en.ok);
    let we = widget_en.data.unwrap();
    assert_eq!(we.locale, "en-US");
    assert_eq!(we.labels.refresh_action, "Refresh");
    assert_eq!(we.labels.hour_ticks, ["0h", "6h", "12h", "18h"]);

    let intro_set: FfiEnvelope<bool> = invoke_json("home.intro.set", r#"{"dismissed":true}"#);
    assert!(intro_set.ok && intro_set.data == Some(true));
    let intro_after: FfiEnvelope<bool> = invoke_json("home.intro.get", "{}");
    assert!(intro_after.ok && intro_after.data == Some(true));
    let home_after_intro: FfiEnvelope<HomeSummaryDto> =
        invoke_json("home.summary.get", r#"{"day":"2026-12-20"}"#);
    assert!(home_after_intro.ok && home_after_intro.data.unwrap().intro_dismissed);

    // 2. screen.period.get (day / week / month)
    let day_p: FfiEnvelope<ScreenPeriodDto> = invoke_json(
        "screen.period.get",
        r#"{"mode":"day","anchor":"2026-12-20"}"#,
    );
    assert!(day_p.ok);
    let day_pd = day_p.data.as_ref().unwrap();
    assert_eq!(day_pd.day_timeline.len(), 2);
    assert!(!day_pd.prev_duration_text.is_empty());

    let screen_raw: FfiEnvelope<serde_json::Value> = invoke_json(
        "screen.period.get",
        r#"{"mode":"day","anchor":"2026-12-20"}"#,
    );
    assert!(
        screen_raw.data.unwrap().get("prev_duration_text").is_some(),
        "ScreenPeriodDto 缺少字段 prev_duration_text"
    );

    let week_p: FfiEnvelope<ScreenPeriodDto> = invoke_json(
        "screen.period.get",
        r#"{"mode":"week","anchor":"2026-12-20"}"#,
    );
    assert!(week_p.ok);
    assert_eq!(week_p.data.as_ref().unwrap().stacked_days.len(), 7);

    let month_p: FfiEnvelope<ScreenPeriodDto> = invoke_json(
        "screen.period.get",
        r#"{"mode":"month","anchor":"2026-12-20"}"#,
    );
    assert!(month_p.ok);
    assert_eq!(month_p.data.as_ref().unwrap().month_heatmap.len(), 31);

    // 3. screen.app_detail.get
    let code_id = h.top_apps[0].app_id;
    let detail: FfiEnvelope<AppDetailDto> = invoke_json(
        "screen.app_detail.get",
        &format!(r#"{{"app_id":{code_id},"mode":"day","anchor":"2026-12-20"}}"#),
    );
    assert!(detail.ok);
    let d = detail.data.unwrap();
    assert_eq!(d.anchor, "2026-12-20");
    assert!(!d.range_label.is_empty());
    assert_eq!(d.day_start_hour, 4);
    assert_eq!(d.day_start_minute, 0);
    assert_eq!(d.total_secs, 120 * 60);
    assert_eq!(d.category, "开发");
    assert!(
        d.longest_focus_at_label
            .as_deref()
            .unwrap_or("")
            .contains("09:00")
    );
    assert_eq!(d.hourly_secs.len(), 24);
    assert_eq!(d.hourly_secs[9], 3600);
    assert_eq!(d.hourly_secs[10], 3600);

    let detail_raw: FfiEnvelope<serde_json::Value> = invoke_json(
        "screen.app_detail.get",
        &format!(r#"{{"app_id":{code_id},"mode":"day","anchor":"2026-12-20"}}"#),
    );
    let dv_json = detail_raw.data.unwrap();
    for key in [
        "anchor",
        "range_label",
        "can_go_next",
        "day_start_hour",
        "day_start_minute",
    ] {
        assert!(dv_json.get(key).is_some(), "AppDetailDto 缺少字段 {key}");
    }

    // 3.2 就地管理新命令：分类 / 每日限额 / 一键排除 / 快捷开关 / 周期报告
    let cat_res: FfiEnvelope<SettingsSaveResultDto> = invoke_json(
        "settings.set_app_category",
        r#"{"exe_name":"Code.exe","category":"效率"}"#,
    );
    assert!(cat_res.ok && cat_res.data.unwrap().saved);

    let lim_res: FfiEnvelope<SettingsSaveResultDto> = invoke_json(
        "notifications.set_app_limit",
        r#"{"exe_name":"Code.exe","enabled":true,"minutes_per_day":120}"#,
    );
    assert!(lim_res.ok && lim_res.data.unwrap().saved);

    let qt_res: FfiEnvelope<SettingsSaveResultDto> = invoke_json(
        "notifications.toggle_quick",
        r#"{"kind":"eye","enabled":true}"#,
    );
    assert!(qt_res.ok && qt_res.data.unwrap().saved);

    let home_eye: FfiEnvelope<HomeSummaryDto> =
        invoke_json("home.summary.get", r#"{"day":"2026-12-20"}"#);
    assert!(home_eye.ok && home_eye.data.unwrap().eye_enabled);

    let qt_reset: FfiEnvelope<SettingsSaveResultDto> = invoke_json(
        "notifications.toggle_quick",
        r#"{"kind":"eye","enabled":false}"#,
    );
    assert!(qt_reset.ok && qt_reset.data.unwrap().saved);

    let detail2: FfiEnvelope<AppDetailDto> = invoke_json(
        "screen.app_detail.get",
        &format!(r#"{{"app_id":{code_id},"mode":"day","anchor":"2026-12-20"}}"#),
    );
    let d2 = detail2.data.unwrap();
    assert_eq!(d2.category, "效率");
    assert!(d2.limit_enabled);
    assert_eq!(d2.limit_minutes, 120);

    let tog_res: FfiEnvelope<SettingsSaveResultDto> = invoke_json(
        "settings.toggle_app_rule",
        r#"{"exe_name":"msedge.exe","excluded":true}"#,
    );
    assert!(tog_res.ok && tog_res.data.unwrap().saved);

    // UX-03：被排除应用的单应用详情仍保留历史 focus_span，仅 period_share 为 0.0
    let edge_id = h.top_apps[1].app_id;
    let excl_detail: FfiEnvelope<AppDetailDto> = invoke_json(
        "screen.app_detail.get",
        &format!(r#"{{"app_id":{edge_id},"mode":"day","anchor":"2026-12-20"}}"#),
    );
    let ed = excl_detail.data.unwrap();
    assert!(ed.excluded);
    assert_eq!(ed.total_secs, 50 * 60);
    assert_eq!(ed.period_share, 0.0);

    let tog_back: FfiEnvelope<SettingsSaveResultDto> = invoke_json(
        "settings.toggle_app_rule",
        r#"{"exe_name":"msedge.exe","excluded":false}"#,
    );
    assert!(tog_back.ok && tog_back.data.unwrap().saved);

    let rep_res: FfiEnvelope<ReportOverviewDto> =
        invoke_json("report.get", r#"{"kind":"week","anchor":"2026-12-20"}"#);
    assert!(rep_res.ok, "report.get err: {:?}", rep_res.error);
    let rep = rep_res.data.unwrap();
    assert!(rep.has_data);
    assert_eq!(rep.total_secs, 170 * 60);
    assert!(!rep.top_apps.is_empty());

    // 3.5 keyboard.period.get (day / week / month)
    let kb_day: FfiEnvelope<KeyboardPeriodDto> = invoke_json(
        "keyboard.period.get",
        r#"{"mode":"day","anchor":"2026-12-20"}"#,
    );
    assert!(kb_day.ok, "kb_day err: {:?}", kb_day.error);
    let kd = kb_day.data.unwrap();
    assert_eq!(kd.input.keys, 1200);
    assert_eq!(kd.keyboard_layout, "full104");
    assert_eq!(kd.input.clicks, 205);
    assert_eq!(kd.prev_keys, 800);
    assert!(kd.keys_delta_text.as_deref().unwrap_or("").contains("400"));
    assert_eq!(kd.top_key_label.as_deref(), Some("E"));
    assert_eq!(kd.top_key_count, 500);
    assert_eq!(kd.keys.len(), 3);
    assert!(kd.keys.iter().any(|k| k.vk == 0xA0 && k.count == 100));
    assert_eq!(kd.shortcuts.len(), 2);
    assert_eq!(kd.shortcuts[0].combo, "Ctrl+S");
    assert_eq!(kd.total_shortcuts, 40);
    assert_eq!(kd.hourly_keys.len(), 24);
    assert_eq!(kd.hourly_keys[9], 300);
    assert_eq!(kd.hourly_keys[10], 600);
    assert_eq!(kd.peak_hour, Some(10));
    assert_eq!(kd.app_inputs.len(), 1);
    assert_eq!(kd.app_inputs[0].name, "Visual Studio Code");

    let kb_week: FfiEnvelope<KeyboardPeriodDto> = invoke_json(
        "keyboard.period.get",
        r#"{"mode":"week","anchor":"2026-12-20"}"#,
    );
    assert!(kb_week.ok);
    assert_eq!(kb_week.data.unwrap().input.keys, 2000);

    // 4. settings.get + settings.save (exclude msedge.exe + persist keyboard_layout + language)
    let settings: FfiEnvelope<SettingsDto> = invoke_json("settings.get", "{}");
    assert!(settings.ok);
    assert_eq!(settings.data.as_ref().unwrap().keyboard_layout, "full104");
    assert_eq!(settings.data.as_ref().unwrap().language, "system");
    assert_eq!(settings.data.as_ref().unwrap().known_apps.len(), 2);

    // 验证 6 种语言保存读取与核心 FFI 接口本地化输出
    for (lang, expected_dur_substr, expected_ach_first) in [
        ("zh-CN", "小时", "初次记录"),
        ("zh-TW", "小時", "初次記錄"),
        ("en-US", "h", "First Record"),
        ("ja-JP", "時間", "初回記録"),
        ("ko-KR", "시간", "첫 기록"),
        ("ru-RU", "ч", "Первая запись"),
    ] {
        let save_lang: FfiEnvelope<SettingsSaveResultDto> = invoke_json(
            "settings.save",
            &format!(
                r#"{{"theme":"system","keyboard_layout":"full104","language":"{lang}","day_start_hour":4,"day_start_minute":0,"utc_offset_minutes":480,"idle_minutes":5,"allowlist_enabled":false,"excluded_apps":[],"allowed_apps":[]}}"#
            ),
        );
        assert!(save_lang.ok && save_lang.data.unwrap().saved);

        let st: FfiEnvelope<SettingsDto> = invoke_json("settings.get", "{}");
        assert_eq!(st.data.unwrap().language, lang);

        let hm: FfiEnvelope<HomeSummaryDto> =
            invoke_json("home.summary.get", r#"{"day":"2026-12-20"}"#);
        let hmd = hm.data.unwrap();
        assert!(
            hmd.screen_duration_text.contains(expected_dur_substr),
            "lang={lang} got={}",
            hmd.screen_duration_text
        );
        assert!(!hmd.date_label.is_empty());
        assert!(!hmd.keys_convert_text.is_empty());
        assert!(!hmd.mouse_convert_text.is_empty());
        assert!(!hmd.clicks_convert_text.is_empty());

        let rp: FfiEnvelope<ReportOverviewDto> =
            invoke_json("report.get", r#"{"kind":"week","anchor":"2026-12-20"}"#);
        let rpd = rp.data.unwrap();
        assert!(!rpd.title.is_empty() && !rpd.summary_line.is_empty());

        let ac: FfiEnvelope<AchievementsOverviewDto> = invoke_json("achievements.list", "{}");
        let acd = ac.data.unwrap();
        assert_eq!(acd.items[0].name, expected_ach_first);
        assert!(
            acd.items
                .iter()
                .all(|i| !i.kind_label.is_empty() && !i.unit.is_empty())
        );
    }

    let save_res: FfiEnvelope<SettingsSaveResultDto> = invoke_json(
        "settings.save",
        r#"{"theme":"dark","keyboard_layout":"tkl87","language":"zh-CN","day_start_hour":4,"day_start_minute":0,"utc_offset_minutes":480,"idle_minutes":10,"allowlist_enabled":false,"excluded_apps":["msedge.exe"],"allowed_apps":[]}"#,
    );
    assert!(save_res.ok && save_res.data.unwrap().saved);

    // 排除生效后，屏幕总时长只剩 Code.exe 的 120 分钟
    let home_after: FfiEnvelope<HomeSummaryDto> =
        invoke_json("home.summary.get", r#"{"day":"2026-12-20"}"#);
    assert_eq!(home_after.data.unwrap().screen_secs, 120 * 60);

    // 4.5 notifications.get + notifications.save + notifications.history.clear
    {
        let db = Db::open(&dir.join(paths::DB_FILE)).unwrap();
        fluenttime_core::notifications::log_notification(
            db.conn(),
            1_797_730_000,
            fluenttime_core::notifications::KIND_SEDENTARY,
            "休息提醒",
            "已连续活跃 50 分钟，建议起身活动片刻",
        )
        .unwrap();
        fluenttime_core::notifications::log_notification(
            db.conn(),
            1_797_735_000,
            fluenttime_core::notifications::KIND_EYE,
            "护眼提醒 (20-20-20)",
            "建议远眺 6 米外景物 20 秒",
        )
        .unwrap();
    }

    let notif_init: FfiEnvelope<NotificationsOverviewDto> = invoke_json("notifications.get", "{}");
    assert!(notif_init.ok, "notif_init err: {:?}", notif_init.error);
    let ni = notif_init.data.unwrap();
    assert!(ni.sedentary.enabled);
    assert_eq!(ni.sedentary.minutes, 50);
    assert!(!ni.eye.enabled);
    assert_eq!(ni.total_notification_count, 2);
    assert_eq!(ni.history.len(), 2);
    assert_eq!(ni.history[0].kind, "eye");
    assert_eq!(ni.history[0].category, "health");

    let notif_save: FfiEnvelope<SettingsSaveResultDto> = invoke_json(
        "notifications.save",
        r#"{
            "sedentary":{"enabled":true,"minutes":45,"break_minutes":8},
            "eye":{"enabled":true,"interval_minutes":25,"look_away_secs":20},
            "late_night":{"enabled":true,"after":"23:30"},
            "app_limits":[
                {"exe_name":"Code.exe","minutes_per_day":90,"enabled":true},
                {"exe_name":"msedge.exe","minutes_per_day":60,"enabled":true}
            ],
            "dnd":{"when_fullscreen":true,"follow_focus_assist":true,"quiet_hours":true,"quiet_start":"22:30","quiet_end":"07:30","max_defer_minutes":45},
            "rituals":{"morning":false,"wrap_up":true,"wrap_up_after":"19:00","weekly_report":false,"milestones":true,"recap_missed_wrap_up":false}
        }"#,
    );
    assert!(notif_save.ok && notif_save.data.unwrap().saved);

    // 验证配置持久化且未破坏 settings.save 刚保存的主题/键盘布局/过滤规则
    let settings_check: FfiEnvelope<SettingsDto> = invoke_json("settings.get", "{}");
    let sc = settings_check.data.unwrap();
    assert_eq!(sc.theme, "dark");
    assert_eq!(sc.keyboard_layout, "tkl87");
    assert_eq!(sc.idle_minutes, 10);
    assert_eq!(sc.excluded_apps, vec!["msedge.exe".to_string()]);

    let kb_after_layout: FfiEnvelope<KeyboardPeriodDto> = invoke_json(
        "keyboard.period.get",
        r#"{"mode":"day","anchor":"2026-12-20"}"#,
    );
    assert_eq!(kb_after_layout.data.unwrap().keyboard_layout, "tkl87");

    // 验证 JIS 109 布局：半角/全角 (0xF3+0xF4) 归并、英数+Caps (0xF0+0x14) 归并、仮名 (0xF1+0xF2+0xF5) 归并、JIS OEM 符号标签与韩语 한/영 标签
    {
        let mut db = Db::open(&dir.join(paths::DB_FILE)).unwrap();
        let h10 = datetime!(2026-12-20 10:00)
            .assume_offset(time::UtcOffset::from_hms(8, 0, 0).unwrap())
            .unix_timestamp();
        db.write_batch(&FlushBatch {
            key_hours: vec![
                KeyHourCount {
                    hour_ts: h10,
                    vk: 0xF3,
                    count: 12,
                },
                KeyHourCount {
                    hour_ts: h10,
                    vk: 0xF4,
                    count: 18,
                },
                KeyHourCount {
                    hour_ts: h10,
                    vk: 0xF0,
                    count: 25,
                },
                KeyHourCount {
                    hour_ts: h10,
                    vk: 0x14,
                    count: 5,
                },
                KeyHourCount {
                    hour_ts: h10,
                    vk: 0xF1,
                    count: 4,
                },
                KeyHourCount {
                    hour_ts: h10,
                    vk: 0xF2,
                    count: 9,
                },
                KeyHourCount {
                    hour_ts: h10,
                    vk: 0xF5,
                    count: 2,
                },
                KeyHourCount {
                    hour_ts: h10,
                    vk: 0xC0,
                    count: 11,
                },
                KeyHourCount {
                    hour_ts: h10,
                    vk: 0xDE,
                    count: 8,
                },
                KeyHourCount {
                    hour_ts: h10,
                    vk: 0xDC,
                    count: 7,
                },
                KeyHourCount {
                    hour_ts: h10,
                    vk: 0xBA,
                    count: 6,
                },
                KeyHourCount {
                    hour_ts: h10,
                    vk: 0xBB,
                    count: 5,
                },
                KeyHourCount {
                    hour_ts: h10,
                    vk: 0xE2,
                    count: 4,
                },
                KeyHourCount {
                    hour_ts: h10,
                    vk: 0x15,
                    count: 33,
                },
            ],
            ..Default::default()
        })
        .unwrap();
    }
    let save_jis: FfiEnvelope<SettingsSaveResultDto> = invoke_json(
        "settings.save",
        r#"{"theme":"dark","keyboard_layout":"jis109","language":"ja-JP","day_start_hour":4,"day_start_minute":0,"utc_offset_minutes":480,"idle_minutes":10,"allowlist_enabled":false,"excluded_apps":["msedge.exe"],"allowed_apps":[]}"#,
    );
    assert!(save_jis.ok && save_jis.data.unwrap().saved);

    let kb_jis: FfiEnvelope<KeyboardPeriodDto> = invoke_json(
        "keyboard.period.get",
        r#"{"mode":"day","anchor":"2026-12-20"}"#,
    );
    let kj = kb_jis.data.unwrap();
    assert_eq!(kj.keyboard_layout, "jis109");
    assert!(
        kj.keys
            .iter()
            .any(|k| k.vk == 0xF3 && k.count == 30 && k.label == "半角/全角")
    );
    assert!(!kj.keys.iter().any(|k| k.vk == 0xF4));
    assert!(
        kj.keys
            .iter()
            .any(|k| k.vk == 0x14 && k.count == 30 && k.label == "Caps Lock / 英数")
    );
    assert!(!kj.keys.iter().any(|k| k.vk == 0xF0));
    assert!(
        kj.keys
            .iter()
            .any(|k| k.vk == 0xF2 && k.count == 15 && k.label == "ひらがな")
    );
    assert!(!kj.keys.iter().any(|k| k.vk == 0xF1 || k.vk == 0xF5));
    assert!(kj.keys.iter().any(|k| k.vk == 0xC0 && k.label == "@"));
    assert!(kj.keys.iter().any(|k| k.vk == 0xDE && k.label == "^"));
    assert!(kj.keys.iter().any(|k| k.vk == 0xDC && k.label == "¥"));
    assert!(kj.keys.iter().any(|k| k.vk == 0xBA && k.label == ":"));
    assert!(kj.keys.iter().any(|k| k.vk == 0xBB && k.label == ";"));
    assert!(kj.keys.iter().any(|k| k.vk == 0xE2 && k.label == "\\"));

    // 切到 ko-KR + full104 验证韩语 한/영 标签与 ANSI 符号还原
    let save_ko: FfiEnvelope<SettingsSaveResultDto> = invoke_json(
        "settings.save",
        r#"{"theme":"dark","keyboard_layout":"full104","language":"ko-KR","day_start_hour":4,"day_start_minute":0,"utc_offset_minutes":480,"idle_minutes":10,"allowlist_enabled":false,"excluded_apps":["msedge.exe"],"allowed_apps":[]}"#,
    );
    assert!(save_ko.ok && save_ko.data.unwrap().saved);
    let kb_ko: FfiEnvelope<KeyboardPeriodDto> = invoke_json(
        "keyboard.period.get",
        r#"{"mode":"day","anchor":"2026-12-20"}"#,
    );
    let kk = kb_ko.data.unwrap();
    assert!(
        kk.keys
            .iter()
            .any(|k| k.vk == 0x15 && k.count == 33 && k.label == "한/영")
    );
    assert!(kk.keys.iter().any(|k| k.vk == 0xC0 && k.label == "`"));

    // 还原为 tkl87 + zh-CN，不干扰后续断言
    let restore_cfg: FfiEnvelope<SettingsSaveResultDto> = invoke_json(
        "settings.save",
        r#"{"theme":"dark","keyboard_layout":"tkl87","language":"zh-CN","day_start_hour":4,"day_start_minute":0,"utc_offset_minutes":480,"idle_minutes":10,"allowlist_enabled":false,"excluded_apps":["msedge.exe"],"allowed_apps":[]}"#,
    );
    assert!(restore_cfg.ok && restore_cfg.data.unwrap().saved);

    let notif_after: FfiEnvelope<NotificationsOverviewDto> = invoke_json("notifications.get", "{}");
    let na = notif_after.data.unwrap();
    assert_eq!(na.sedentary.minutes, 45);
    assert_eq!(na.sedentary.break_minutes, 8);
    assert!(na.eye.enabled);
    assert_eq!(na.eye.interval_minutes, 25);
    assert_eq!(na.late_night.after, "23:30");
    assert!(na.dnd.quiet_hours);
    assert_eq!(na.dnd.quiet_start, "22:30");
    assert_eq!(na.dnd.max_defer_minutes, 45);
    assert!(!na.rituals.morning);
    assert_eq!(na.rituals.wrap_up_after, "19:00");
    assert_eq!(na.app_limits.len(), 2);
    assert_eq!(na.app_limits[0].display_name, "Visual Studio Code");
    assert!(!na.app_limits[0].excluded_by_filter);
    assert!(na.app_limits[1].excluded_by_filter);

    // 非法时间格式必须被 Rust 边界拒绝
    let bad_save: FfiEnvelope<SettingsSaveResultDto> = invoke_json(
        "notifications.save",
        r#"{
            "sedentary":{"enabled":true,"minutes":45,"break_minutes":5},
            "eye":{"enabled":false,"interval_minutes":20,"look_away_secs":20},
            "late_night":{"enabled":true,"after":"25:99"},
            "app_limits":[],
            "dnd":{"when_fullscreen":true,"follow_focus_assist":true,"quiet_hours":false,"quiet_start":"22:00","quiet_end":"08:00","max_defer_minutes":30},
            "rituals":{"morning":true,"wrap_up":true,"wrap_up_after":"18:00","weekly_report":true,"milestones":true,"recap_missed_wrap_up":true}
        }"#,
    );
    assert!(!bad_save.ok);

    // 清空通知历史
    let clear_hist: FfiEnvelope<ClearHistoryResultDto> =
        invoke_json("notifications.history.clear", "{}");
    assert!(clear_hist.ok);
    assert_eq!(clear_hist.data.unwrap().cleared_count, 2);
    let notif_empty_hist: FfiEnvelope<NotificationsOverviewDto> =
        invoke_json("notifications.get", "{}");
    assert_eq!(notif_empty_hist.data.unwrap().total_notification_count, 0);

    // 4.6 achievements.list + achievements.celebrate.clear
    {
        let db = Db::open(&dir.join(paths::DB_FILE)).unwrap();
        let unlocked = fluenttime_core::achievements::evaluate(
            &db,
            1_797_735_000,
            DayStart::default(),
            &FixedOffset(8 * 3600),
        )
        .unwrap();
        let ids: Vec<&str> = unlocked.iter().map(|u| u.def.id).collect();
        fluenttime_core::achievements::push_pending_celebrations(&db, &ids).unwrap();
    }

    let ach_res: FfiEnvelope<AchievementsOverviewDto> = invoke_json("achievements.list", "{}");
    assert!(ach_res.ok, "ach_res err: {:?}", ach_res.error);
    let ach = ach_res.data.unwrap();
    assert_eq!(ach.total_count, 20);
    assert!(ach.unlocked_count >= 1);
    assert!(!ach.pending_celebrations.is_empty());
    assert!(
        ach.pending_celebrations
            .iter()
            .any(|a| a.id == "first_echo")
    );
    assert!(
        ach.items
            .iter()
            .any(|a| a.id == "new_year" && a.masked && a.name == "???")
    );

    let clr_cel: FfiEnvelope<bool> = invoke_json("achievements.celebrate.clear", "{}");
    assert!(clr_cel.ok && clr_cel.data == Some(true));
    let ach_after: FfiEnvelope<AchievementsOverviewDto> = invoke_json("achievements.list", "{}");
    assert!(ach_after.data.unwrap().pending_celebrations.is_empty());

    // 5. data.export (json)
    let exp_dir = dir.join("exports");
    std::fs::create_dir_all(&exp_dir).unwrap();
    let exp_payload = serde_json::json!({
        "format": "json",
        "target_dir": exp_dir.to_string_lossy()
    })
    .to_string();
    let exp_res: FfiEnvelope<ExportResultDto> = invoke_json("data.export", &exp_payload);
    assert!(exp_res.ok, "export err: {:?}", exp_res.error);
    assert!(std::path::Path::new(&exp_res.data.unwrap().output_path).is_file());

    // 6. data.clear_all（首次说明关闭标记必须跨清库保留）
    let clear_res: FfiEnvelope<ClearAllResultDto> = invoke_json("data.clear_all", "{}");
    assert!(clear_res.ok && clear_res.data.unwrap().cleared);
    let home_empty: FfiEnvelope<HomeSummaryDto> =
        invoke_json("home.summary.get", r#"{"day":"2026-12-20"}"#);
    let he = home_empty.data.unwrap();
    assert_eq!(he.screen_secs, 0);
    assert!(he.intro_dismissed);
    let intro_kept: FfiEnvelope<bool> = invoke_json("home.intro.get", "{}");
    assert!(intro_kept.ok && intro_kept.data == Some(true));

    // 可显式复位为 false
    let intro_reset: FfiEnvelope<bool> = invoke_json("home.intro.set", r#"{"dismissed":false}"#);
    assert!(intro_reset.ok && intro_reset.data == Some(false));
    let intro_after_reset: FfiEnvelope<bool> = invoke_json("home.intro.get", "{}");
    assert!(intro_after_reset.ok && intro_after_reset.data == Some(false));

    // 老库（已累计超过 1 天）即使未点击“知道了”，主页也不再弹出首次说明条
    {
        let db = Db::open(&dir.join(paths::DB_FILE)).unwrap();
        let ten_days_ago = time::OffsetDateTime::now_utc().unix_timestamp() - 10 * 86_400;
        fluenttime_core::stats::set_installed_at(db.conn(), ten_days_ago).unwrap();
    }
    let home_veteran: FfiEnvelope<HomeSummaryDto> =
        invoke_json("home.summary.get", r#"{"day":"2026-12-20"}"#);
    let hv = home_veteran.data.unwrap();
    assert!(hv.days_recorded > 1);
    assert!(hv.intro_dismissed);

    let _ = std::fs::remove_dir_all(&dir);
}
