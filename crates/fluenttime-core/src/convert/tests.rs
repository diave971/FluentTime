use super::lines::*;
use super::*;
use crate::daytime::FixedOffset;
use crate::model::InputCounts;
use time::macros::date;

const PARTICLES: &[char] = &['啦', '～', '呀', '吧', '哦', '呢'];

fn particle_count(s: &str) -> usize {
    s.chars().filter(|c| PARTICLES.contains(c)).count()
}

#[test]
fn conversions_match_documented_assumptions() {
    // 750 键 = 300 字 = 1 页
    assert!((book_pages(750) - 1.0).abs() < 1e-9);
    assert!((track_laps(400_000) - 1.0).abs() < 1e-9);
    assert!((palace_walks(1_200_000) - 2.0).abs() < 1e-9);
    // 3000 / 26.5 ≈ 113.2 格一层楼
    assert!((scroll_floors(1132) - 10.0).abs() < 0.01);
    assert_eq!(likes(42), 42.0);
    assert!((movies(3 * 7200) - 3.0).abs() < 1e-9);
    assert_eq!(book_pages(-5), 0.0);
}

#[test]
fn formatting() {
    assert_eq!(format_amount(0.0), "0");
    assert_eq!(format_amount(1.34), "1.3");
    assert_eq!(format_amount(3.0), "3");
    assert_eq!(format_amount(123.6), "124");
    assert_eq!(format_amount(25_000.0), "2.5 万");
    assert_eq!(format_amount(f64::NAN), "0");
    assert_eq!(format_count(1234567), "123.5 万");
    assert_eq!(format_count(12345), "12,345");
    assert_eq!(format_count(999), "999");
    assert_eq!(format_count(-1000), "-1,000");
    assert_eq!(format_duration(30), "不到 1 分钟");
    assert_eq!(format_duration(45 * 60), "45 分钟");
    assert_eq!(format_duration(3 * 3600), "3 小时");
    assert_eq!(format_duration(3 * 3600 + 12 * 60 + 5), "3 小时 12 分");
    assert_eq!(format_distance(820_400), "820 m");
    assert_eq!(format_distance(1_300_000), "1.3 km");
    assert_eq!(format_distance(2_000_000), "2 km");
}

#[test]
fn pick_is_stable_per_day_and_varies_across_days() {
    let d = date!(2026 - 12 - 11);
    assert_eq!(pick_keys(30_000, d), pick_keys(30_000, d));
    let all: std::collections::HashSet<String> = (0..60)
        .map(|i| pick_keys(30_000, d + time::Duration::days(i)))
        .collect();
    assert!(all.len() > 1, "不同日期应该能选到不同模板");
    for s in &all {
        assert!(!s.contains("{n}"));
    }
}

#[test]
fn pick_sentences_are_complete() {
    let d = date!(2026 - 12 - 11);
    for i in 0..30 {
        let day = d + time::Duration::days(i);
        let s = pick_mouse(1_300_000, day);
        assert!(
            s.contains("操场") || s.contains("故宫") || s.contains("足球场"),
            "{s}"
        );
        assert!(pick_scroll(2000, day).contains("层楼"));
        assert!(pick_clicks(321, day).contains("321"));
        assert!(!pick_screen(9 * 3600, day).is_empty());
    }
    assert_eq!(pick_keys(0, d), "今日暂无按键记录");
    assert_eq!(pick_mouse(0, d), "今日暂无鼠标移动记录");
    assert_eq!(pick_scroll(0, d), "今日暂无滚轮滚动记录");
    assert_eq!(pick_clicks(0, d), "今日暂无鼠标点击记录");
    assert_eq!(pick_screen(0, d), "今日暂无屏幕使用记录");
    assert_eq!(pick_fun(&InputCounts::default(), 0, d), None);
    let c = InputCounts {
        keys: 5000,
        ..Default::default()
    };
    assert!(pick_fun(&c, 0, d).is_some());
}

#[test]
fn greeting_by_hour() {
    let tz = FixedOffset(8 * 3600);
    let base = time::macros::datetime!(2026-12-11 00:00 +8).unix_timestamp();
    let at = |h: i64| base + h * 3600;
    assert_eq!(greeting(at(7), &tz), "早上好");
    assert_eq!(greeting(at(12), &tz), "中午好");
    assert_eq!(greeting(at(15), &tz), "下午好");
    assert_eq!(greeting(at(20), &tz), "晚上好");
    assert_eq!(greeting(at(23), &tz), "夜深了");
    assert_eq!(greeting(at(2), &tz), "夜深了");
    assert_eq!(TimeOfDay::from_hour(5), TimeOfDay::Morning);
}

#[test]
fn daily_line_follows_tone_rules() {
    let base = DailyContext {
        day: Some(date!(2026 - 12 - 11)),
        screen_secs: 5 * 3600,
        input: InputCounts {
            keys: 20_000,
            lclick: 900,
            scroll: 3000,
            mouse_mm: 800_000,
            ..Default::default()
        },
        top_app: Some("Visual Studio Code".into()),
        days_together: 42,
    };
    let tods = [
        TimeOfDay::Morning,
        TimeOfDay::Noon,
        TimeOfDay::Afternoon,
        TimeOfDay::Evening,
        TimeOfDay::LateNight,
    ];
    for i in 0..40 {
        for tod in tods {
            let mut ctx = base.clone();
            ctx.day = Some(date!(2026 - 12 - 11) + time::Duration::days(i));
            let line = daily_summary_line(&ctx, tod);
            assert!(!line.is_empty());
            assert_eq!(particle_count(&line), 0, "不应包含拟人语气词：{line}");
            assert!(
                !line.contains('！') && !line.contains("我们") && !line.contains("波波"),
                "应保持客观中性：{line}"
            );
            // 同一天同一时段稳定
            assert_eq!(line, daily_summary_line(&ctx, tod));
            ctx.screen_secs = 0;
            ctx.input = InputCounts::default();
            assert_eq!(particle_count(&daily_summary_line(&ctx, tod)), 0);
        }
    }
    let mut ctx = base;
    ctx.days_together = 200;
    assert_eq!(
        daily_summary_line(&ctx, TimeOfDay::Afternoon),
        "已累计记录第 200 天"
    );
    assert_eq!(days_together_line(1), "开始本地记录的第 1 天");
    assert_eq!(days_together_line(42), "已累计记录第 42 天");
}

#[test]
fn report_summary_lines() {
    let d = date!(2026 - 12 - 07);
    let input = InputCounts {
        keys: 100_000,
        mouse_mm: 5_000_000,
        ..Default::default()
    };
    for i in 0..20 {
        let day = d + time::Duration::days(i);
        let s = report_summary_line(Period::Week, 30 * 3600, &input, Some("Code"), day);
        assert!(s.starts_with("本周"), "{s}");
        assert_eq!(particle_count(&s), 0, "{s}");
        assert!(!s.contains("我们") && !s.contains("辛苦"), "{s}");
    }
    let s = report_summary_line(Period::Year, 0, &InputCounts::default(), None, d);
    assert_eq!(s, "今年暂无屏幕使用记录");
}

#[test]
fn convert_and_lines_all_six_locales() {
    use crate::i18n::Locale;
    let d = date!(2026 - 12 - 11);
    let input = InputCounts {
        keys: 20_000,
        lclick: 900,
        scroll: 3000,
        mouse_mm: 800_000,
        ..Default::default()
    };
    let ctx = DailyContext {
        day: Some(d),
        screen_secs: 5 * 3600,
        input,
        top_app: Some("Code".into()),
        days_together: 42,
    };
    for loc in Locale::ALL {
        assert!(!pick_keys_in(0, d, loc).is_empty());
        assert!(!pick_keys_in(30_000, d, loc).contains("{n}"));
        assert!(!pick_mouse_in(0, d, loc).is_empty());
        assert!(!pick_mouse_in(1_300_000, d, loc).contains("{n}"));
        assert!(!pick_scroll_in(0, d, loc).is_empty());
        assert!(!pick_scroll_in(2000, d, loc).contains("{n}"));
        assert!(!pick_clicks_in(0, d, loc).is_empty());
        assert!(!pick_clicks_in(321, d, loc).contains("{n}"));
        assert!(!pick_screen_in(0, d, loc).is_empty());
        assert!(!pick_screen_in(9 * 3600, d, loc).contains("{n}"));
        assert!(pick_fun_in(&input, 5 * 3600, d, loc).is_some());
        assert!(!TimeOfDay::Morning.greeting_in(loc).is_empty());
        assert!(!days_together_line_in(1, loc).is_empty());
        assert!(!days_together_line_in(42, loc).is_empty());
        assert!(!daily_summary_line_in(&ctx, TimeOfDay::Afternoon, loc).is_empty());
        for period in [Period::Week, Period::Month, Period::Year] {
            assert!(
                !report_summary_line_in(period, 30 * 3600, &input, Some("Code"), d, loc).is_empty()
            );
            assert!(
                !report_summary_line_in(period, 0, &InputCounts::default(), None, d, loc)
                    .is_empty()
            );
        }
    }
}
