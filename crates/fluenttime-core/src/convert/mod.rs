//! 数值换算与格式化：将底层计数转化为易读的文本表达。
//!
//! - 本文件：换算常量、换算函数、数字 / 时长 / 距离的格式化，以及 `pick_*`（按日期稳定选取一条客观换算描述）；
//! - [`lines`]：按时段的问候语、每日摘要与周期报告总结句。
//!
//! 所有换算假设都写在常量的注释里，改数字只改这里。
//! 「稳定」的意思是：同一天、同一个输入，选到的模板永远相同（不会每次刷新界面都换一句）。

pub mod lines;

use time::Date;

// ---------------------------------------------------------------- 换算常量

/// 拼音输入平均每个汉字约 2.5 次按键（含选词的空格 / 数字键和少量退格）。
pub const KEYS_PER_CHAR: f64 = 2.5;
/// 《小王子》中文版正文约 3 万字、约 100 页，按每页 300 字算。
pub const CHARS_PER_PAGE: f64 = 300.0;
/// 一条微博的字数上限 140 字（按写满算）。
pub const CHARS_PER_WEIBO: f64 = 140.0;
/// 一篇中学作文 800 字。
pub const CHARS_PER_ESSAY: f64 = 800.0;
/// 《卡农》钢琴简易版约 1000 个音，按一次按键 = 一个音粗略估算。
pub const NOTES_PER_CANON: f64 = 1000.0;

/// 标准田径场一圈 400 米。
pub const TRACK_LAP_MM: f64 = 400_000.0;
/// 天安门城楼沿中轴线走到午门（故宫博物院南入口）约 600 米。
pub const TIANANMEN_TO_PALACE_MM: f64 = 600_000.0;
/// 标准足球场长度 105 米（国际足联推荐尺寸）。
pub const FOOTBALL_PITCH_MM: f64 = 105_000.0;

/// 浏览器里滚轮一格默认滚动 100 个 CSS 像素；96 DPI 下 1 像素 ≈ 0.2646 毫米，所以一格 ≈ 26.5 毫米。
pub const SCROLL_MM_PER_NOTCH: f64 = 26.5;
/// 一层楼按 3 米算。
pub const FLOOR_HEIGHT_MM: f64 = 3000.0;

/// 一部电影按 2 小时算。
pub const MOVIE_SECS: f64 = 7200.0;
/// 一首歌按 4 分钟算。
pub const SONG_SECS: f64 = 240.0;

// ---------------------------------------------------------------- 换算函数

pub fn chars_typed(keys: i64) -> f64 {
    keys.max(0) as f64 / KEYS_PER_CHAR
}
/// 按键 → 《小王子》页数。
pub fn book_pages(keys: i64) -> f64 {
    chars_typed(keys) / CHARS_PER_PAGE
}
/// 按键 → 写满 140 字的微博条数。
pub fn weibo_posts(keys: i64) -> f64 {
    chars_typed(keys) / CHARS_PER_WEIBO
}
/// 按键 → 800 字作文篇数。
pub fn essays(keys: i64) -> f64 {
    chars_typed(keys) / CHARS_PER_ESSAY
}
/// 按键 → 弹《卡农》的遍数。
pub fn canon_plays(keys: i64) -> f64 {
    keys.max(0) as f64 / NOTES_PER_CANON
}
/// 鼠标毫米 → 400 米操场圈数。
pub fn track_laps(mouse_mm: i64) -> f64 {
    mouse_mm.max(0) as f64 / TRACK_LAP_MM
}
/// 鼠标毫米 → 从天安门走到故宫的次数。
pub fn palace_walks(mouse_mm: i64) -> f64 {
    mouse_mm.max(0) as f64 / TIANANMEN_TO_PALACE_MM
}
/// 鼠标毫米 → 足球场长度的个数。
pub fn football_pitches(mouse_mm: i64) -> f64 {
    mouse_mm.max(0) as f64 / FOOTBALL_PITCH_MM
}
/// 滚轮格数 → 网页的「楼层」高度。
pub fn scroll_floors(notches: i64) -> f64 {
    notches.max(0) as f64 * SCROLL_MM_PER_NOTCH / FLOOR_HEIGHT_MM
}
/// 点击 → 点赞次数（一次点击就是一次点赞的力气）。
pub fn likes(clicks: i64) -> f64 {
    clicks.max(0) as f64
}
/// 屏幕秒数 → 电影部数。
pub fn movies(secs: i64) -> f64 {
    secs.max(0) as f64 / MOVIE_SECS
}
/// 屏幕秒数 → 歌曲首数。
pub fn songs(secs: i64) -> f64 {
    secs.max(0) as f64 / SONG_SECS
}

// ---------------------------------------------------------------- 格式化

/// 换算结果的数字：< 10 保留一位小数（去掉 `.0`），< 1 万取整，≥ 1 万用「万」。
pub fn format_amount(v: f64) -> String {
    let v = if v.is_finite() { v.max(0.0) } else { 0.0 };
    if v < 10.0 {
        let s = format!("{:.1}", v);
        s.strip_suffix(".0").map(str::to_string).unwrap_or(s)
    } else if v < 10_000.0 {
        format!("{}", v.round() as i64)
    } else {
        let w = format!("{:.1}", v / 10_000.0);
        format!("{} 万", w.strip_suffix(".0").unwrap_or(&w))
    }
}

/// 计数：千分位（`12,345`），≥ 100 万用「万」（`123.4 万`）。
pub fn format_count(n: i64) -> String {
    if n.abs() >= 1_000_000 {
        let w = format!("{:.1}", n as f64 / 10_000.0);
        return format!("{} 万", w.strip_suffix(".0").unwrap_or(&w));
    }
    let digits = n.unsigned_abs().to_string();
    let mut out = String::new();
    for (i, c) in digits.chars().enumerate() {
        if i > 0 && (digits.len() - i).is_multiple_of(3) {
            out.push(',');
        }
        out.push(c);
    }
    if n < 0 { format!("-{out}") } else { out }
}

/// 时长：`3 小时 12 分`、`45 分钟`、`不到 1 分钟`。
pub fn format_duration(secs: i64) -> String {
    let mins = secs.max(0) / 60;
    match (mins / 60, mins % 60) {
        (0, 0) => "不到 1 分钟".to_string(),
        (0, m) => format!("{m} 分钟"),
        (h, 0) => format!("{h} 小时"),
        (h, m) => format!("{h} 小时 {m} 分"),
    }
}

/// 距离（毫米）：`820 m`、`1.3 km`。
pub fn format_distance(mm: i64) -> String {
    let m = mm.max(0) as f64 / 1000.0;
    if m < 1000.0 {
        format!("{} m", m.round() as i64)
    } else {
        let s = format!("{:.1}", m / 1000.0);
        format!("{} km", s.strip_suffix(".0").unwrap_or(&s))
    }
}

// ---------------------------------------------------------------- 稳定选取

/// splitmix64：把种子打散，保证相邻日期选到的模板也不一样。
fn mix(mut x: u64) -> u64 {
    x = x.wrapping_add(0x9E37_79B9_7F4A_7C15);
    x = (x ^ (x >> 30)).wrapping_mul(0xBF58_476D_1CE4_E5B9);
    x = (x ^ (x >> 27)).wrapping_mul(0x94D0_49BB_1331_11EB);
    x ^ (x >> 31)
}

/// 按日期 + 盐值稳定地选一个下标。`len == 0` 时返回 0。
pub fn stable_index(day: Date, salt: u64, len: usize) -> usize {
    if len == 0 {
        return 0;
    }
    let seed = (day.to_julian_day() as i64 as u64)
        .wrapping_mul(31)
        .wrapping_add(salt);
    (mix(seed) % len as u64) as usize
}

/// 从模板里稳定地选一条，把 `{n}` 替换成数字。
pub fn pick_template(templates: &[&str], day: Date, salt: u64, n: &str) -> String {
    templates
        .get(stable_index(day, salt, templates.len()))
        .map_or_else(String::new, |t| t.replace("{n}", n))
}

/// (模板, 换算函数)
type Conv = (&'static str, fn(i64) -> f64);

const KEYS_TEMPLATES: &[Conv] = &[
    ("今日按键量约相当于 {n} 页《小王子》的文字输入", book_pages),
    ("今日按键量约相当于 {n} 条短文的文字输入", weibo_posts),
    ("今日按键量约相当于 {n} 篇 800 字文稿", essays),
    ("今日按键量约相当于弹奏 {n} 遍《卡农》", canon_plays),
];
const MOUSE_TEMPLATES: &[Conv] = &[
    ("今日鼠标移动距离约相当于标准操场 {n} 圈", track_laps),
    ("今日鼠标移动距离约相当于天安门至故宫步行 {n} 次", palace_walks),
    ("今日鼠标移动距离约相当于 {n} 个足球场长度", football_pitches),
];
const SCROLL_TEMPLATES: &[&str] = &[
    "今日滚轮累计滚动约 {n} 层楼高的页面",
    "今日页面滚动距离约相当于 {n} 层楼高",
];
const CLICK_TEMPLATES: &[&str] = &[
    "今日累计鼠标点击 {n} 次",
    "今日共完成 {n} 次鼠标点击",
];
const SCREEN_TEMPLATES: &[Conv] = &[
    ("今日屏幕使用时长约相当于 {n} 部电影", movies),
    ("今日屏幕使用时长约相当于 {n} 首歌曲", songs),
];

fn pick_fn(templates: &[Conv], v: i64, day: Date, salt: u64) -> String {
    let (t, f) = templates[stable_index(day, salt, templates.len())];
    t.replace("{n}", &format_amount(f(v)))
}

/// 按键换算成一句客观描述（《小王子》页数 / 短文 / 文稿 / 卡农）。
pub fn pick_keys(keys: i64, day: Date) -> String {
    if keys <= 0 {
        return "今日暂无按键记录".to_string();
    }
    pick_fn(KEYS_TEMPLATES, keys, day, 1)
}

/// 鼠标距离换算成一句客观描述（操场 / 天安门到故宫 / 足球场）。
pub fn pick_mouse(mouse_mm: i64, day: Date) -> String {
    if mouse_mm <= 0 {
        return "今日暂无鼠标移动记录".to_string();
    }
    pick_fn(MOUSE_TEMPLATES, mouse_mm, day, 2)
}

/// 滚轮格数换算成一句客观描述（网页楼层）。
pub fn pick_scroll(notches: i64, day: Date) -> String {
    if notches <= 0 {
        return "今日暂无滚轮滚动记录".to_string();
    }
    pick_template(
        SCROLL_TEMPLATES,
        day,
        3,
        &format_amount(scroll_floors(notches)),
    )
}

/// 点击次数描述。
pub fn pick_clicks(clicks: i64, day: Date) -> String {
    if clicks <= 0 {
        return "今日暂无鼠标点击记录".to_string();
    }
    pick_template(CLICK_TEMPLATES, day, 4, &format_amount(likes(clicks)))
}

/// 屏幕时间换算成一句客观描述（电影 / 歌曲）。
pub fn pick_screen(secs: i64, day: Date) -> String {
    if secs <= 0 {
        return "今日暂无屏幕使用记录".to_string();
    }
    pick_fn(SCREEN_TEMPLATES, secs, day, 5)
}

/// 从有数据的几类里稳定地挑一个有趣的换算（收工卡片、报告用）。全为 0 时返回 `None`。
pub fn pick_fun(input: &crate::model::InputCounts, screen_secs: i64, day: Date) -> Option<String> {
    let mut pool: Vec<String> = Vec::new();
    if input.keys > 0 {
        pool.push(pick_keys(input.keys, day));
    }
    if input.mouse_mm > 0 {
        pool.push(pick_mouse(input.mouse_mm, day));
    }
    if input.scroll > 0 {
        pool.push(pick_scroll(input.scroll, day));
    }
    if input.clicks() > 0 {
        pool.push(pick_clicks(input.clicks(), day));
    }
    if screen_secs > 0 {
        pool.push(pick_screen(screen_secs, day));
    }
    let i = stable_index(day, 6, pool.len());
    (!pool.is_empty()).then(|| pool.swap_remove(i))
}

#[cfg(test)]
mod tests;
