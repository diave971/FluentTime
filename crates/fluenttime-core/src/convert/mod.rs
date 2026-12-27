//! 数值换算与格式化：将底层计数转化为易读的文本表达。
//!
//! - 本文件：换算常量、换算函数、数字 / 时长 / 距离的格式化，以及 `pick_*`（按日期稳定选取一条客观换算描述）；
//! - [`lines`]：按时段的问候语、每日摘要与周期报告总结句。
//!
//! 所有换算假设都写在常量的注释里，改数字只改这里。
//! 「稳定」的意思是：同一天、同一个输入，选到的模板永远相同（不会每次刷新界面都换一句）。

pub mod lines;

use time::Date;

use crate::i18n::{
    Locale, format_amount_in, format_count_in, format_distance_in, format_duration_in,
};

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
    format_amount_in(v, Locale::ZhCn)
}

/// 计数：千分位（`12,345`），≥ 100 万用「万」（`123.4 万`）。
pub fn format_count(n: i64) -> String {
    format_count_in(n, Locale::ZhCn)
}

/// 时长：`3 小时 12 分`、`45 分钟`、`不到 1 分钟`。
pub fn format_duration(secs: i64) -> String {
    format_duration_in(secs, Locale::ZhCn)
}

/// 距离（毫米）：`820 m`、`1.3 km`。
pub fn format_distance(mm: i64) -> String {
    format_distance_in(mm, Locale::ZhCn)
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
    (
        "今日鼠标移动距离约相当于天安门至故宫步行 {n} 次",
        palace_walks,
    ),
    (
        "今日鼠标移动距离约相当于 {n} 个足球场长度",
        football_pitches,
    ),
];
const SCROLL_TEMPLATES: &[&str] = &[
    "今日滚轮累计滚动约 {n} 层楼高的页面",
    "今日页面滚动距离约相当于 {n} 层楼高",
];
const CLICK_TEMPLATES: &[&str] = &["今日累计鼠标点击 {n} 次", "今日共完成 {n} 次鼠标点击"];
const SCREEN_TEMPLATES: &[Conv] = &[
    ("今日屏幕使用时长约相当于 {n} 部电影", movies),
    ("今日屏幕使用时长约相当于 {n} 首歌曲", songs),
];

fn keys_templates(locale: Locale) -> &'static [Conv] {
    const ZH_TW: &[Conv] = &[
        ("今日按鍵量約相當於 {n} 頁《小王子》的文字輸入", book_pages),
        ("今日按鍵量約相當於 {n} 則短文的文字輸入", weibo_posts),
        ("今日按鍵量約相當於 {n} 篇 800 字文稿", essays),
        ("今日按鍵量約相當於彈奏 {n} 遍《卡農》", canon_plays),
    ];
    const EN_US: &[Conv] = &[
        (
            "Today's keystrokes equal about {n} pages of The Little Prince",
            book_pages,
        ),
        (
            "Today's keystrokes equal about {n} short posts",
            weibo_posts,
        ),
        ("Today's keystrokes equal about {n} short essays", essays),
        (
            "Today's keystrokes equal playing Canon in D {n} times",
            canon_plays,
        ),
    ];
    const JA_JP: &[Conv] = &[
        (
            "本日のキー入力量は『星の王子さま』約 {n} ページ相当です",
            book_pages,
        ),
        ("本日のキー入力量は短文投稿約 {n} 件相当です", weibo_posts),
        ("本日のキー入力量は 800 字原稿約 {n} 編相当です", essays),
        (
            "本日のキー入力量は『カノン』約 {n} 回分の演奏相当です",
            canon_plays,
        ),
    ];
    const KO_KR: &[Conv] = &[
        (
            "오늘 키 입력량은 『어린 왕자』 약 {n}페이지 분량입니다",
            book_pages,
        ),
        ("오늘 키 입력량은 짧은 글 약 {n}개 분량입니다", weibo_posts),
        ("오늘 키 입력량은 800자 원고 약 {n}편 분량입니다", essays),
        (
            "오늘 키 입력량은 『캐논』 약 {n}회 연주 분량입니다",
            canon_plays,
        ),
    ];
    const RU_RU: &[Conv] = &[
        (
            "Нажатия клавиш сегодня — примерно {n} стр. «Маленького принца»",
            book_pages,
        ),
        (
            "Нажатия клавиш сегодня — примерно {n} коротких заметок",
            weibo_posts,
        ),
        (
            "Нажатия клавиш сегодня — примерно {n} небольших эссе",
            essays,
        ),
        (
            "Нажатия клавиш сегодня — как сыграть «Канон» {n} раз",
            canon_plays,
        ),
    ];
    match locale {
        Locale::ZhCn => KEYS_TEMPLATES,
        Locale::ZhTw => ZH_TW,
        Locale::EnUs => EN_US,
        Locale::JaJp => JA_JP,
        Locale::KoKr => KO_KR,
        Locale::RuRu => RU_RU,
    }
}

fn mouse_templates(locale: Locale) -> &'static [Conv] {
    const ZH_TW: &[Conv] = &[
        ("今日滑鼠移動距離約相當於標準操場 {n} 圈", track_laps),
        (
            "今日滑鼠移動距離約相當於天安門至故宮步行 {n} 次",
            palace_walks,
        ),
        (
            "今日滑鼠移動距離約相當於 {n} 個足球場長度",
            football_pitches,
        ),
    ];
    const EN_US: &[Conv] = &[
        (
            "Today's mouse travel equals about {n} laps around a 400m track",
            track_laps,
        ),
        (
            "Today's mouse travel equals about {n} walks of 600m",
            palace_walks,
        ),
        (
            "Today's mouse travel equals about {n} football pitches in length",
            football_pitches,
        ),
    ];
    const JA_JP: &[Conv] = &[
        (
            "本日のマウス移動距離は 400m トラック約 {n} 周分です",
            track_laps,
        ),
        (
            "本日のマウス移動距離は 600m 歩行約 {n} 回分です",
            palace_walks,
        ),
        (
            "本日のマウス移動距離はサッカー場約 {n} 面分の長さです",
            football_pitches,
        ),
    ];
    const KO_KR: &[Conv] = &[
        (
            "오늘 마우스 이동 거리는 400m 트랙 약 {n}바퀴 분량입니다",
            track_laps,
        ),
        (
            "오늘 마우스 이동 거리는 600m 도보 약 {n}회 분량입니다",
            palace_walks,
        ),
        (
            "오늘 마우스 이동 거리는 축구장 약 {n}개 길이입니다",
            football_pitches,
        ),
    ];
    const RU_RU: &[Conv] = &[
        (
            "Путь курсора сегодня — примерно {n} кругов по стадиону 400 м",
            track_laps,
        ),
        (
            "Путь курсора сегодня — примерно {n} прогулок по 600 м",
            palace_walks,
        ),
        (
            "Путь курсора сегодня — примерно {n} футбольных полей в длину",
            football_pitches,
        ),
    ];
    match locale {
        Locale::ZhCn => MOUSE_TEMPLATES,
        Locale::ZhTw => ZH_TW,
        Locale::EnUs => EN_US,
        Locale::JaJp => JA_JP,
        Locale::KoKr => KO_KR,
        Locale::RuRu => RU_RU,
    }
}

fn scroll_templates(locale: Locale) -> &'static [&'static str] {
    const ZH_TW: &[&str] = &[
        "今日滾輪累計捲動約 {n} 層樓高的頁面",
        "今日頁面捲動距離約相當於 {n} 層樓高",
    ];
    const EN_US: &[&str] = &[
        "Today's wheel scrolling equals about {n} building floors in height",
        "Today's page scroll distance equals about {n} stories tall",
    ];
    const JA_JP: &[&str] = &[
        ("本日のホイールスクロールはビル約 {n} 階分の高さです"),
        ("本日のページスクロール距離は約 {n} 階相当です"),
    ];
    const KO_KR: &[&str] = &[
        "오늘 휠 스크롤은 건물 약 {n}층 높이 분량입니다",
        "오늘 페이지 스크롤 거리는 약 {n}층 높이에 해당합니다",
    ];
    const RU_RU: &[&str] = &[
        "Прокрутка колёсиком сегодня — примерно {n} этажей в высоту",
        "Дистанция прокрутки страниц сегодня — около {n} этажей",
    ];
    match locale {
        Locale::ZhCn => SCROLL_TEMPLATES,
        Locale::ZhTw => ZH_TW,
        Locale::EnUs => EN_US,
        Locale::JaJp => JA_JP,
        Locale::KoKr => KO_KR,
        Locale::RuRu => RU_RU,
    }
}

fn click_templates(locale: Locale) -> &'static [&'static str] {
    const ZH_TW: &[&str] = &["今日累計滑鼠點擊 {n} 次", "今日共完成 {n} 次滑鼠點擊"];
    const EN_US: &[&str] = &[
        "Total mouse clicks today: {n}",
        "Recorded {n} mouse clicks today",
    ];
    const JA_JP: &[&str] = &[
        "本日の累計マウスクリックは {n} 回です",
        "本日 {n} 回のマウスクリックを記録しました",
    ];
    const KO_KR: &[&str] = &[
        "오늘 누적 마우스 클릭은 {n}회입니다",
        "오늘 총 {n}회의 마우스 클릭을 기록했습니다",
    ];
    const RU_RU: &[&str] = &[
        "Всего кликов мышью сегодня: {n}",
        "За сегодня зафиксировано {n} кликов мышью",
    ];
    match locale {
        Locale::ZhCn => CLICK_TEMPLATES,
        Locale::ZhTw => ZH_TW,
        Locale::EnUs => EN_US,
        Locale::JaJp => JA_JP,
        Locale::KoKr => KO_KR,
        Locale::RuRu => RU_RU,
    }
}

fn screen_templates(locale: Locale) -> &'static [Conv] {
    const ZH_TW: &[Conv] = &[
        ("今日螢幕使用時長約相當於 {n} 部電影", movies),
        ("今日螢幕使用時長約相當於 {n} 首歌曲", songs),
    ];
    const EN_US: &[Conv] = &[
        ("Today's screen time equals about {n} movies", movies),
        ("Today's screen time equals about {n} songs", songs),
    ];
    const JA_JP: &[Conv] = &[
        ("本日のスクリーン時間は映画約 {n} 本分です", movies),
        ("本日のスクリーン時間は楽曲約 {n} 曲分です", songs),
    ];
    const KO_KR: &[Conv] = &[
        ("오늘 화면 사용 시간은 영화 약 {n}편 분량입니다", movies),
        ("오늘 화면 사용 시간은 노래 약 {n}곡 분량입니다", songs),
    ];
    const RU_RU: &[Conv] = &[
        ("Экранное время сегодня — примерно {n} фильмов", movies),
        ("Экранное время сегодня — примерно {n} песен", songs),
    ];
    match locale {
        Locale::ZhCn => SCREEN_TEMPLATES,
        Locale::ZhTw => ZH_TW,
        Locale::EnUs => EN_US,
        Locale::JaJp => JA_JP,
        Locale::KoKr => KO_KR,
        Locale::RuRu => RU_RU,
    }
}

fn pick_fn_in(templates: &[Conv], v: i64, day: Date, salt: u64, locale: Locale) -> String {
    let (t, f) = templates[stable_index(day, salt, templates.len())];
    t.replace("{n}", &format_amount_in(f(v), locale))
}

/// 按键换算成一句客观描述（《小王子》页数 / 短文 / 文稿 / 卡农）。
pub fn pick_keys(keys: i64, day: Date) -> String {
    pick_keys_in(keys, day, Locale::ZhCn)
}

pub fn pick_keys_in(keys: i64, day: Date, locale: Locale) -> String {
    if keys <= 0 {
        return match locale {
            Locale::ZhCn => "今日暂无按键记录",
            Locale::ZhTw => "今日暫無按鍵記錄",
            Locale::EnUs => "No keystrokes recorded today",
            Locale::JaJp => "本日のキー入力記録はありません",
            Locale::KoKr => "오늘 기록된 키 입력이 없습니다",
            Locale::RuRu => "За сегодня нет записей нажатий клавиш",
        }
        .to_string();
    }
    pick_fn_in(keys_templates(locale), keys, day, 1, locale)
}

/// 鼠标距离换算成一句客观描述（操场 / 天安门到故宫 / 足球场）。
pub fn pick_mouse(mouse_mm: i64, day: Date) -> String {
    pick_mouse_in(mouse_mm, day, Locale::ZhCn)
}

pub fn pick_mouse_in(mouse_mm: i64, day: Date, locale: Locale) -> String {
    if mouse_mm <= 0 {
        return match locale {
            Locale::ZhCn => "今日暂无鼠标移动记录",
            Locale::ZhTw => "今日暫無滑鼠移動記錄",
            Locale::EnUs => "No mouse movement recorded today",
            Locale::JaJp => "本日のマウス移動記録はありません",
            Locale::KoKr => "오늘 기록된 마우스 이동이 없습니다",
            Locale::RuRu => "За сегодня нет записей движения мыши",
        }
        .to_string();
    }
    pick_fn_in(mouse_templates(locale), mouse_mm, day, 2, locale)
}

/// 滚轮格数换算成一句客观描述（网页楼层）。
pub fn pick_scroll(notches: i64, day: Date) -> String {
    pick_scroll_in(notches, day, Locale::ZhCn)
}

pub fn pick_scroll_in(notches: i64, day: Date, locale: Locale) -> String {
    if notches <= 0 {
        return match locale {
            Locale::ZhCn => "今日暂无滚轮滚动记录",
            Locale::ZhTw => "今日暫無滾輪捲動記錄",
            Locale::EnUs => "No wheel scrolling recorded today",
            Locale::JaJp => "本日のスクロール記録はありません",
            Locale::KoKr => "오늘 기록된 휠 스크롤이 없습니다",
            Locale::RuRu => "За сегодня нет записей прокрутки",
        }
        .to_string();
    }
    pick_template(
        scroll_templates(locale),
        day,
        3,
        &format_amount_in(scroll_floors(notches), locale),
    )
}

/// 点击次数描述。
pub fn pick_clicks(clicks: i64, day: Date) -> String {
    pick_clicks_in(clicks, day, Locale::ZhCn)
}

pub fn pick_clicks_in(clicks: i64, day: Date, locale: Locale) -> String {
    if clicks <= 0 {
        return match locale {
            Locale::ZhCn => "今日暂无鼠标点击记录",
            Locale::ZhTw => "今日暫無滑鼠點擊記錄",
            Locale::EnUs => "No mouse clicks recorded today",
            Locale::JaJp => "本日のマウスクリック記録はありません",
            Locale::KoKr => "오늘 기록된 마우스 클릭이 없습니다",
            Locale::RuRu => "За сегодня нет записей кликов мышью",
        }
        .to_string();
    }
    pick_template(
        click_templates(locale),
        day,
        4,
        &format_amount_in(likes(clicks), locale),
    )
}

/// 屏幕时间换算成一句客观描述（电影 / 歌曲）。
pub fn pick_screen(secs: i64, day: Date) -> String {
    pick_screen_in(secs, day, Locale::ZhCn)
}

pub fn pick_screen_in(secs: i64, day: Date, locale: Locale) -> String {
    if secs <= 0 {
        return match locale {
            Locale::ZhCn => "今日暂无屏幕使用记录",
            Locale::ZhTw => "今日暫無螢幕使用記錄",
            Locale::EnUs => "No screen time recorded today",
            Locale::JaJp => "本日のスクリーン時間記録はありません",
            Locale::KoKr => "오늘 기록된 화면 사용 시간이 없습니다",
            Locale::RuRu => "За сегодня нет записей экранного времени",
        }
        .to_string();
    }
    pick_fn_in(screen_templates(locale), secs, day, 5, locale)
}

/// 从有数据的几类里稳定地挑一个有趣的换算（收工卡片、报告用）。全为 0 时返回 `None`。
pub fn pick_fun(input: &crate::model::InputCounts, screen_secs: i64, day: Date) -> Option<String> {
    pick_fun_in(input, screen_secs, day, Locale::ZhCn)
}

pub fn pick_fun_in(
    input: &crate::model::InputCounts,
    screen_secs: i64,
    day: Date,
    locale: Locale,
) -> Option<String> {
    let mut pool: Vec<String> = Vec::new();
    if input.keys > 0 {
        pool.push(pick_keys_in(input.keys, day, locale));
    }
    if input.mouse_mm > 0 {
        pool.push(pick_mouse_in(input.mouse_mm, day, locale));
    }
    if input.scroll > 0 {
        pool.push(pick_scroll_in(input.scroll, day, locale));
    }
    if input.clicks() > 0 {
        pool.push(pick_clicks_in(input.clicks(), day, locale));
    }
    if screen_secs > 0 {
        pool.push(pick_screen_in(screen_secs, day, locale));
    }
    let i = stable_index(day, 6, pool.len());
    (!pool.is_empty()).then(|| pool.swap_remove(i))
}

#[cfg(test)]
mod tests;
