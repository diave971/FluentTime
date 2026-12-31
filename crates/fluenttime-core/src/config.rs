//! 用户设置：`<data_dir>\config.toml`。
//!
//! - 缺少的字段一律用默认值，未知字段忽略（老版本 / 新版本的配置文件都能读）；
//! - 枚举值写错（例如 `accent = "purple"`）时回落到默认值，不会让整个文件失效；
//! - 写入用「临时文件 + 改名」，避免写一半断电。
//!
//! 修改后 UI 通过 [`crate::ipc::Request::ReloadConfig`] 通知 daemon 重新读取。

use std::collections::BTreeMap;
use std::fmt;
use std::io;
use std::path::Path;

use serde::{Deserialize, Deserializer, Serialize, Serializer};

use crate::daytime::{ConfiguredTz, DayStart, FixedOffset, SystemTz};

#[derive(Debug, Clone, PartialEq, Eq, Default, Serialize, Deserialize)]
#[serde(default)]
pub struct Config {
    pub appearance: Appearance,
    pub record: Record,
    pub reminders: Reminders,
    pub rituals: Rituals,
    pub dnd: Dnd,
    pub update: Update,
}

// ---------------------------------------------------------------- 更新

/// 检查更新（唯一的联网功能，可以关闭）：只请求 GitHub Releases，不上传任何数据。
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(default)]
pub struct Update {
    /// 每天在后台检查一次新版本
    pub auto_check: bool,
    /// 发现新版本后，在没有打开主窗口时静默下载并安装
    pub auto_install: bool,
}

impl Default for Update {
    fn default() -> Self {
        Update {
            auto_check: true,
            auto_install: true,
        }
    }
}

// ---------------------------------------------------------------- 外观

/// 强调色预设（保留用于兼容旧版 config.toml 字段；Fluent 2 UI 默认跟随 Windows 11 系统强调色）。
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, Default)]
pub enum AccentPreset {
    /// 杏橘（默认）
    #[default]
    Apricot,
    /// 薄荷
    Mint,
    /// 晴空
    Sky,
    /// 莓果
    Berry,
    /// 琥珀
    Amber,
    /// 石墨
    Graphite,
}

impl AccentPreset {
    pub const ALL: [AccentPreset; 6] = [
        AccentPreset::Apricot,
        AccentPreset::Mint,
        AccentPreset::Sky,
        AccentPreset::Berry,
        AccentPreset::Amber,
        AccentPreset::Graphite,
    ];

    pub fn as_str(self) -> &'static str {
        match self {
            AccentPreset::Apricot => "apricot",
            AccentPreset::Mint => "mint",
            AccentPreset::Sky => "sky",
            AccentPreset::Berry => "berry",
            AccentPreset::Amber => "amber",
            AccentPreset::Graphite => "graphite",
        }
    }

    /// 未知名字返回 `None`。
    pub fn parse(s: &str) -> Option<Self> {
        Self::ALL
            .into_iter()
            .find(|p| p.as_str().eq_ignore_ascii_case(s.trim()))
    }

    /// 在 Theme 里的序号（0–5）。
    pub fn index(self) -> usize {
        Self::ALL.iter().position(|p| *p == self).unwrap_or(0)
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, Default)]
pub enum ThemeMode {
    Light,
    Dark,
    #[default]
    System,
}

impl ThemeMode {
    pub const ALL: [ThemeMode; 3] = [ThemeMode::Light, ThemeMode::Dark, ThemeMode::System];

    pub fn as_str(self) -> &'static str {
        match self {
            ThemeMode::Light => "light",
            ThemeMode::Dark => "dark",
            ThemeMode::System => "system",
        }
    }

    pub fn parse(s: &str) -> Option<Self> {
        Self::ALL
            .into_iter()
            .find(|p| p.as_str().eq_ignore_ascii_case(s.trim()))
    }
}

/// 键盘热力图配列布局：默认 ANSI 104 全键盘，可切换为 ANSI 87 键 TKL 或 JIS 109 日文键盘。
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, Default)]
pub enum KeyboardLayout {
    #[default]
    Full104,
    Tkl87,
    Jis109,
}

impl KeyboardLayout {
    pub const ALL: [KeyboardLayout; 3] = [
        KeyboardLayout::Full104,
        KeyboardLayout::Tkl87,
        KeyboardLayout::Jis109,
    ];

    pub fn as_str(self) -> &'static str {
        match self {
            KeyboardLayout::Full104 => "full104",
            KeyboardLayout::Tkl87 => "tkl87",
            KeyboardLayout::Jis109 => "jis109",
        }
    }

    pub fn is_jis(self) -> bool {
        matches!(self, KeyboardLayout::Jis109)
    }

    pub fn parse(s: &str) -> Option<Self> {
        match s.trim().to_ascii_lowercase().as_str() {
            "full104" | "full" | "104" => Some(KeyboardLayout::Full104),
            "tkl87" | "tkl" | "87" => Some(KeyboardLayout::Tkl87),
            "jis109" | "jis" | "109" | "jp" => Some(KeyboardLayout::Jis109),
            _ => None,
        }
    }
}

/// 界面语言设置：默认跟随 Windows 系统 UI 语言。
#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, Default)]
pub enum Language {
    #[default]
    System,
    ZhCn,
    ZhTw,
    EnUs,
    JaJp,
    KoKr,
    RuRu,
}

impl Language {
    pub const ALL: [Language; 7] = [
        Language::System,
        Language::ZhCn,
        Language::ZhTw,
        Language::EnUs,
        Language::JaJp,
        Language::KoKr,
        Language::RuRu,
    ];

    pub fn as_str(self) -> &'static str {
        match self {
            Language::System => "system",
            Language::ZhCn => "zh-CN",
            Language::ZhTw => "zh-TW",
            Language::EnUs => "en-US",
            Language::JaJp => "ja-JP",
            Language::KoKr => "ko-KR",
            Language::RuRu => "ru-RU",
        }
    }

    pub fn parse(s: &str) -> Option<Self> {
        let normalized = s.trim().to_ascii_lowercase().replace('_', "-");
        match normalized.as_str() {
            "system" | "auto" => Some(Language::System),
            "zh" | "zh-cn" | "zh-hans" | "zh-sg" => Some(Language::ZhCn),
            "zh-tw" | "zh-hk" | "zh-mo" | "zh-hant" => Some(Language::ZhTw),
            "en" | "en-us" | "en-gb" => Some(Language::EnUs),
            "ja" | "ja-jp" => Some(Language::JaJp),
            "ko" | "ko-kr" => Some(Language::KoKr),
            "ru" | "ru-ru" => Some(Language::RuRu),
            _ => None,
        }
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, Default)]
pub enum BackdropMode {
    #[default]
    Mica,
    MicaAlt,
    Acrylic,
    AcrylicThin,
    None,
}

impl BackdropMode {
    pub const ALL: [BackdropMode; 5] = [
        BackdropMode::Mica,
        BackdropMode::MicaAlt,
        BackdropMode::Acrylic,
        BackdropMode::AcrylicThin,
        BackdropMode::None,
    ];

    pub fn as_str(self) -> &'static str {
        match self {
            BackdropMode::Mica => "mica",
            BackdropMode::MicaAlt => "mica_alt",
            BackdropMode::Acrylic => "acrylic",
            BackdropMode::AcrylicThin => "acrylic_thin",
            BackdropMode::None => "none",
        }
    }

    pub fn parse(s: &str) -> Option<Self> {
        match s.trim().to_ascii_lowercase().as_str() {
            "mica" => Some(BackdropMode::Mica),
            "mica_alt" | "micaalt" | "mica-alt" => Some(BackdropMode::MicaAlt),
            "acrylic" | "desktop_acrylic" | "desktopacrylic" | "desktop-acrylic" => {
                Some(BackdropMode::Acrylic)
            }
            "acrylic_thin" | "acrylicthin" | "acrylic-thin" => Some(BackdropMode::AcrylicThin),
            "none" | "solid" => Some(BackdropMode::None),
            _ => None,
        }
    }
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, Default)]
pub enum AccentMode {
    #[default]
    System,
    Manual,
}

impl AccentMode {
    pub const ALL: [AccentMode; 2] = [AccentMode::System, AccentMode::Manual];

    pub fn as_str(self) -> &'static str {
        match self {
            AccentMode::System => "system",
            AccentMode::Manual => "manual",
        }
    }

    pub fn parse(s: &str) -> Option<Self> {
        match s.trim().to_ascii_lowercase().as_str() {
            "system" | "auto" => Some(AccentMode::System),
            "manual" | "custom" => Some(AccentMode::Manual),
            _ => None,
        }
    }
}

/// 规范化 6 位十六进制颜色字符串（接受 `#RRGGBB` 或 `RRGGBB`，输出大写 `#RRGGBB`）。
pub fn normalize_hex_color(raw: &str) -> Option<String> {
    let trimmed = raw.trim();
    let hex = trimmed.strip_prefix('#').unwrap_or(trimmed);
    if hex.len() != 6 || !hex.bytes().all(|b| b.is_ascii_hexdigit()) {
        return None;
    }
    Some(format!("#{}", hex.to_ascii_uppercase()))
}

/// 规范化并去重最近使用的强调色列表（保序、大写 `#RRGGBB`，最多保留 `max_len` 项）。
pub fn normalize_recent_accent_colors(list: &[String], max_len: usize) -> Vec<String> {
    let mut out = Vec::with_capacity(list.len().min(max_len));
    for item in list {
        if out.len() >= max_len {
            break;
        }
        if let Some(norm) = normalize_hex_color(item)
            && !out.contains(&norm)
        {
            out.push(norm);
        }
    }
    out
}
/// 写成字符串、读的时候认不出就用默认值的枚举。
macro_rules! lenient_str_enum {
    ($t:ty) => {
        impl Serialize for $t {
            fn serialize<S: Serializer>(&self, s: S) -> Result<S::Ok, S::Error> {
                s.serialize_str(self.as_str())
            }
        }
        impl<'de> Deserialize<'de> for $t {
            fn deserialize<D: Deserializer<'de>>(d: D) -> Result<Self, D::Error> {
                let s = String::deserialize(d)?;
                Ok(<$t>::parse(&s).unwrap_or_default())
            }
        }
    };
}
lenient_str_enum!(AccentPreset);
lenient_str_enum!(ThemeMode);
lenient_str_enum!(KeyboardLayout);
lenient_str_enum!(Language);
lenient_str_enum!(BackdropMode);
lenient_str_enum!(AccentMode);

pub const MAX_RECENT_ACCENT_COLORS: usize = 5;

#[derive(Debug, Clone, PartialEq, Eq, Default, Serialize, Deserialize)]
#[serde(default)]
pub struct Appearance {
    pub accent: AccentPreset,
    pub theme: ThemeMode,
    pub keyboard_layout: KeyboardLayout,
    pub language: Language,
    pub backdrop: BackdropMode,
    pub accent_mode: AccentMode,
    /// 手动主题色（规范化 `#RRGGBB`）；`None` 表示尚未手动选色。
    pub accent_color: Option<String>,
    /// 最近使用过的主题色（最多 5 个，最新在前）。
    pub recent_accent_colors: Vec<String>,
}

impl Appearance {
    pub fn normalized_accent_color(&self) -> Option<String> {
        self.accent_color.as_deref().and_then(normalize_hex_color)
    }

    pub fn normalized_recent_accent_colors(&self) -> Vec<String> {
        normalize_recent_accent_colors(&self.recent_accent_colors, MAX_RECENT_ACCENT_COLORS)
    }
}

// ---------------------------------------------------------------- 记录

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(default)]
pub struct Record {
    /// 一天的起点（本地时间），默认 4:00
    pub day_start_hour: u8,
    pub day_start_minute: u8,
    /// 固定 UTC 偏移（分钟，东为正），省略时跟随系统。
    pub utc_offset_minutes: Option<i32>,
    /// 多少分钟无输入算离开
    pub idle_minutes: u32,
    /// 不记录的应用（exe 名，大小写不敏感，例如 `KeePass.exe`）
    pub excluded_apps: Vec<String>,
    /// 两份名单独立保存。白名单为空时不记录任何应用。
    pub allowlist_enabled: bool,
    pub allowed_apps: Vec<String>,
    /// 用户自定义应用分类（key 为小写 exe_name，value 为分类标签，如「开发」「浏览」「沟通」「效率」「媒体」「其他」）。
    #[serde(default)]
    pub app_categories: BTreeMap<String, String>,
}

impl Default for Record {
    fn default() -> Self {
        Record {
            day_start_hour: 4,
            day_start_minute: 0,
            idle_minutes: 5,
            utc_offset_minutes: None,
            excluded_apps: Vec::new(),
            allowlist_enabled: false,
            allowed_apps: Vec::new(),
            app_categories: BTreeMap::new(),
        }
    }
}

impl Record {
    pub fn day_start(&self) -> DayStart {
        DayStart::new(self.day_start_hour, self.day_start_minute)
    }

    /// 离开判定阈值（秒），至少 1 分钟。
    pub fn idle_secs(&self) -> u32 {
        self.idle_minutes.max(1) * 60
    }

    pub fn time_zone(&self) -> ConfiguredTz {
        let fixed = self
            .utc_offset_minutes
            .filter(|m| (-720..=840).contains(m))
            .map(|m| FixedOffset(m * 60));
        ConfiguredTz {
            system: SystemTz,
            fixed,
        }
    }

    pub fn app_list(&self) -> &[String] {
        if self.allowlist_enabled {
            &self.allowed_apps
        } else {
            &self.excluded_apps
        }
    }

    pub fn app_list_mut(&mut self) -> &mut Vec<String> {
        if self.allowlist_enabled {
            &mut self.allowed_apps
        } else {
            &mut self.excluded_apps
        }
    }

    pub fn same_app_filter(&self, other: &Self) -> bool {
        self.allowlist_enabled == other.allowlist_enabled && self.app_list() == other.app_list()
    }

    pub fn is_excluded(&self, exe_name: &str) -> bool {
        self.is_listed(exe_name) != self.allowlist_enabled
    }

    pub fn is_listed(&self, exe_name: &str) -> bool {
        self.app_list()
            .iter()
            .any(|e| e.trim().eq_ignore_ascii_case(exe_name.trim()))
    }

    /// 返回应用所属分类（无路径上下文时兼容调用）：等价于 `category_for_app(exe_name, "")`。
    pub fn category_for(&self, exe_name: &str) -> String {
        self.category_for_app(exe_name, "")
    }

    /// 返回应用所属分类，严格按优先级判定：
    /// 1. 用户手动 `app_categories`（按小写 `exe_name` 匹配）；
    /// 2. 内置显式分类表（含常见游戏/启动器与非游戏工具）；
    /// 3. `exe_path` 游戏安装目录启发式；
    /// 4. 兜底「其他」。
    pub fn category_for_app(&self, exe_name: &str, exe_path: &str) -> String {
        let key = exe_name.trim().to_ascii_lowercase();
        if let Some(custom) = self.app_categories.get(&key) {
            let trimmed = custom.trim();
            if !trimmed.is_empty() {
                return trimmed.to_string();
            }
        }
        if let Some(explicit) = explicit_default_category_for(&key) {
            return explicit.to_string();
        }
        if is_game_install_path(exe_path) {
            return "游戏".to_string();
        }
        "其他".to_string()
    }
}

fn explicit_default_category_for(exe_lower: &str) -> Option<&'static str> {
    match exe_lower {
        "code.exe"
        | "code - insiders.exe"
        | "cursor.exe"
        | "windsurf.exe"
        | "devenv.exe"
        | "idea64.exe"
        | "clion64.exe"
        | "rustrover64.exe"
        | "pycharm64.exe"
        | "webstorm64.exe"
        | "goland64.exe"
        | "rider64.exe"
        | "windowsterminal.exe"
        | "wt.exe"
        | "powershell.exe"
        | "pwsh.exe"
        | "cmd.exe"
        | "wsl.exe"
        | "git-bash.exe"
        | "mintty.exe"
        | "zed.exe"
        | "antigravity.exe"
        | "postman.exe"
        | "apifox.exe"
        | "datagrip64.exe"
        | "dbeaver.exe"
        | "docker desktop.exe"
        | "githubdesktop.exe" => Some("开发"),

        "msedge.exe" | "chrome.exe" | "firefox.exe" | "brave.exe" | "arc.exe" | "opera.exe"
        | "vivaldi.exe" | "zen.exe" => Some("浏览"),

        "wechat.exe" | "weixin.exe" | "qq.exe" | "tim.exe" | "feishu.exe" | "lark.exe"
        | "dingtalk.exe" | "wxwork.exe" | "slack.exe" | "discord.exe" | "telegram.exe"
        | "ms-teams.exe" | "teams.exe" | "olk.exe" | "outlook.exe" | "thunderbird.exe"
        | "zoom.exe" | "wemeetapp.exe" => Some("沟通"),

        "obsidian.exe" | "notion.exe" | "typora.exe" | "logseq.exe" | "winword.exe"
        | "excel.exe" | "powerpnt.exe" | "onenote.exe" | "wps.exe" | "et.exe" | "wpp.exe"
        | "figma.exe" | "blender.exe" | "photoshop.exe" | "notepad.exe" | "notepad++.exe"
        | "powertoys.exe" | "explorer.exe" | "everything.exe" | "mstsc.exe" => Some("效率"),

        "aseprite.exe" => Some("设计"),

        "spotify.exe"
        | "cloudmusic.exe"
        | "qqmusic.exe"
        | "lx-music-desktop.exe"
        | "potplayermini64.exe"
        | "vlc.exe"
        | "mpv.exe"
        | "bilibili.exe"
        | "obs64.exe" => Some("媒体"),

        "wallpaper32.exe" | "wallpaper64.exe" => Some("系统"),

        "steam.exe"
        | "steamwebhelper.exe"
        | "epicgameslauncher.exe"
        | "wegame.exe"
        | "pallas.exe"
        | "riotclientservices.exe"
        | "riotclientux.exe"
        | "battlenet.exe"
        | "battle.net.exe"
        | "league of legends.exe"
        | "leagueclientux.exe"
        | "ubisoftconnect.exe"
        | "eadesktop.exe"
        | "galaxyclient.exe"
        | "playnite.desktopapp.exe" => Some("游戏"),

        _ => None,
    }
}

fn is_game_install_path(exe_path: &str) -> bool {
    let trimmed = exe_path.trim();
    if trimmed.is_empty() {
        return false;
    }
    let normalized = trimmed.to_ascii_lowercase().replace('/', "\\");
    const GAME_PATH_MARKERS: [&str; 14] = [
        "\\steamapps\\common\\",
        "\\epic games\\",
        "\\riot games\\",
        "\\wegameapps\\",
        "\\xboxgames\\",
        "\\gog galaxy\\games\\",
        "\\ubisoft game launcher\\games\\",
        "\\battle.net\\",
        "\\ea games\\",
        "\\origin games\\",
        "\\mihoyo\\",
        "\\hoyogame\\",
        "\\genshin impact\\",
        "\\honkai",
    ];
    GAME_PATH_MARKERS.iter().any(|m| normalized.contains(m))
}

/// 内置常见 Windows 进程默认分类映射（纯离线规则，用户随时可覆盖）。
pub fn default_category_for(exe_lower: &str) -> &'static str {
    explicit_default_category_for(exe_lower).unwrap_or("其他")
}

// ---------------------------------------------------------------- 提醒

/// 本地时刻 `HH:MM`，在 TOML 里写成字符串。
#[derive(Debug, Clone, Copy, PartialEq, Eq, PartialOrd, Ord, Hash)]
pub struct ClockTime {
    pub hour: u8,
    pub minute: u8,
}

impl ClockTime {
    pub const fn new(hour: u8, minute: u8) -> Self {
        ClockTime { hour, minute }
    }

    pub fn parse(s: &str) -> Option<Self> {
        let (h, m) = s.trim().split_once(':')?;
        let (hour, minute): (u8, u8) = (h.parse().ok()?, m.parse().ok()?);
        (hour < 24 && minute < 60).then_some(ClockTime { hour, minute })
    }

    pub fn minutes_of_day(self) -> u32 {
        u32::from(self.hour) * 60 + u32::from(self.minute)
    }
}

impl fmt::Display for ClockTime {
    fn fmt(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
        write!(f, "{:02}:{:02}", self.hour, self.minute)
    }
}

impl Serialize for ClockTime {
    fn serialize<S: Serializer>(&self, s: S) -> Result<S::Ok, S::Error> {
        s.collect_str(self)
    }
}

impl<'de> Deserialize<'de> for ClockTime {
    fn deserialize<D: Deserializer<'de>>(d: D) -> Result<Self, D::Error> {
        let s = String::deserialize(d)?;
        ClockTime::parse(&s).ok_or_else(|| serde::de::Error::custom(format!("无效的时间 {s:?}")))
    }
}

#[derive(Debug, Clone, PartialEq, Eq, Default, Serialize, Deserialize)]
#[serde(default)]
pub struct Reminders {
    pub sedentary: Sedentary,
    pub eye: EyeCare,
    pub late_night: LateNight,
    /// 应用额度
    pub app_limits: Vec<AppLimit>,
}

/// 久坐：连续活跃 `minutes` 分钟，中间没有 ≥ `break_minutes` 的离开。
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(default)]
pub struct Sedentary {
    pub enabled: bool,
    pub minutes: u32,
    pub break_minutes: u32,
}

impl Default for Sedentary {
    fn default() -> Self {
        Sedentary {
            enabled: true,
            minutes: 50,
            break_minutes: 5,
        }
    }
}

/// 护眼 20-20-20（默认关闭）。
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(default)]
pub struct EyeCare {
    pub enabled: bool,
    pub interval_minutes: u32,
    /// 每次看远处多少秒（文案里用）
    pub look_away_secs: u32,
}

impl Default for EyeCare {
    fn default() -> Self {
        EyeCare {
            enabled: false,
            interval_minutes: 20,
            look_away_secs: 20,
        }
    }
}

/// 深夜：过了 `after`（本地时间）仍在使用。
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(default)]
pub struct LateNight {
    pub enabled: bool,
    pub after: ClockTime,
}

impl Default for LateNight {
    fn default() -> Self {
        LateNight {
            enabled: true,
            after: ClockTime::new(0, 30),
        }
    }
}

/// 应用每日额度，到 80% 和 100% 各提醒一次。
#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(default)]
pub struct AppLimit {
    /// exe 名（大小写不敏感）
    pub exe_name: String,
    pub minutes_per_day: u32,
    pub enabled: bool,
}

impl Default for AppLimit {
    fn default() -> Self {
        AppLimit {
            exe_name: String::new(),
            minutes_per_day: 60,
            enabled: true,
        }
    }
}

// ---------------------------------------------------------------- 仪式

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(default)]
pub struct Rituals {
    /// 早安卡片
    pub morning: bool,
    /// 收工卡片
    pub wrap_up: bool,
    /// 收工时间：过了这个时间后第一次锁屏触发
    pub wrap_up_after: ClockTime,
    /// 周一早安附带周报入口
    pub weekly_report: bool,
    /// 里程碑卡片
    pub milestones: bool,
    /// 节日彩蛋
    pub holidays: bool,
    /// 生日（`MM-DD`），用于节日彩蛋；不填就不触发
    pub birthday: Option<String>,
    /// 前一天没有触发收工卡片时，在早安卡片里补上昨日回顾
    pub recap_missed_wrap_up: bool,
}

impl Default for Rituals {
    fn default() -> Self {
        Rituals {
            morning: true,
            wrap_up: true,
            wrap_up_after: ClockTime::new(18, 0),
            weekly_report: true,
            milestones: true,
            holidays: true,
            birthday: None,
            recap_missed_wrap_up: true,
        }
    }
}

// ---------------------------------------------------------------- 免打扰

#[derive(Debug, Clone, PartialEq, Eq, Serialize, Deserialize)]
#[serde(default)]
pub struct Dnd {
    /// 全屏 / 演示 / 游戏时推迟提醒
    pub when_fullscreen: bool,
    /// 遵从系统「专注」模式
    pub follow_focus_assist: bool,
    /// 固定的安静时段
    pub quiet_hours: bool,
    pub quiet_start: ClockTime,
    pub quiet_end: ClockTime,
    /// 推迟的提醒最多等多少分钟，过期就不再弹（避免看完一部电影后弹出两小时前的久坐提醒）
    pub max_defer_minutes: u32,
}

impl Dnd {
    /// 本地时刻（当天第几分钟）是否在安静时段内（支持跨午夜，例如 22:00–8:00）。
    pub fn in_quiet_hours(&self, minute_of_day: u32) -> bool {
        if !self.quiet_hours {
            return false;
        }
        let (a, b) = (
            self.quiet_start.minutes_of_day(),
            self.quiet_end.minutes_of_day(),
        );
        if a <= b {
            (a..b).contains(&minute_of_day)
        } else {
            minute_of_day >= a || minute_of_day < b
        }
    }
}

impl Default for Dnd {
    fn default() -> Self {
        Dnd {
            when_fullscreen: true,
            follow_focus_assist: true,
            quiet_hours: false,
            quiet_start: ClockTime::new(22, 0),
            quiet_end: ClockTime::new(8, 0),
            max_defer_minutes: 30,
        }
    }
}

// ---------------------------------------------------------------- 读写

impl Config {
    pub fn day_start(&self) -> DayStart {
        self.record.day_start()
    }

    pub fn from_toml(s: &str) -> Result<Self, toml::de::Error> {
        toml::from_str(s)
    }

    pub fn to_toml(&self) -> String {
        toml::to_string_pretty(self).unwrap_or_default()
    }

    /// 读取配置。文件不存在返回默认值；格式错误返回 `InvalidData`（调用方一般记日志后用默认值）。
    pub fn load(path: &Path) -> io::Result<Self> {
        match std::fs::read_to_string(path) {
            Ok(s) => Self::from_toml(&s).map_err(|e| io::Error::new(io::ErrorKind::InvalidData, e)),
            Err(e) if e.kind() == io::ErrorKind::NotFound => Ok(Config::default()),
            Err(e) => Err(e),
        }
    }

    /// 读取配置，任何错误都回落到默认值并写日志。
    pub fn load_or_default(path: &Path) -> Self {
        Self::load(path).unwrap_or_else(|e| {
            crate::log_warn!("读取配置失败，使用默认值：{e}");
            Config::default()
        })
    }

    /// 原子写入（临时文件 + 改名）。
    pub fn save(&self, path: &Path) -> io::Result<()> {
        if let Some(dir) = path.parent() {
            std::fs::create_dir_all(dir)?;
        }
        let tmp = path.with_extension("toml.tmp");
        std::fs::write(&tmp, self.to_toml())?;
        std::fs::rename(&tmp, path)
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn defaults() {
        let c = Config::default();
        assert_eq!(c.appearance.accent, AccentPreset::Apricot);
        assert_eq!(c.appearance.theme, ThemeMode::System);
        assert_eq!(c.appearance.keyboard_layout, KeyboardLayout::Full104);
        assert_eq!(c.appearance.language, Language::System);
        assert_eq!(c.appearance.backdrop, BackdropMode::Mica);
        assert_eq!(c.appearance.accent_mode, AccentMode::System);
        assert_eq!(c.appearance.accent_color, None);
        assert!(c.appearance.recent_accent_colors.is_empty());
        assert_eq!(c.day_start(), DayStart::new(4, 0));
        assert_eq!(c.record.idle_minutes, 5);
        assert_eq!(c.record.idle_secs(), 300);
        assert!(c.record.excluded_apps.is_empty());
        assert!(!c.record.allowlist_enabled);
        assert_eq!(c.record.time_zone().fixed, None);
        assert!(c.reminders.sedentary.enabled);
        assert_eq!(c.reminders.sedentary.minutes, 50);
        assert!(!c.reminders.eye.enabled);
        assert_eq!(c.reminders.eye.interval_minutes, 20);
        assert_eq!(c.reminders.late_night.after, ClockTime::new(0, 30));
        assert!(c.reminders.app_limits.is_empty());
        assert!(c.rituals.morning && c.rituals.wrap_up);
        assert!(c.dnd.when_fullscreen);
        assert_eq!(c.dnd.max_defer_minutes, 30);
        assert!(c.rituals.recap_missed_wrap_up);
        assert_eq!(c.reminders.eye.look_away_secs, 20);
    }

    #[test]
    fn quiet_hours_wrap_midnight() {
        let mut d = Dnd::default();
        assert!(!d.in_quiet_hours(23 * 60));
        d.quiet_hours = true;
        assert!(d.in_quiet_hours(23 * 60));
        assert!(d.in_quiet_hours(7 * 60 + 59));
        assert!(!d.in_quiet_hours(8 * 60));
        assert!(!d.in_quiet_hours(12 * 60));
        d.quiet_start = ClockTime::new(12, 0);
        d.quiet_end = ClockTime::new(13, 0);
        assert!(d.in_quiet_hours(12 * 60 + 30));
        assert!(!d.in_quiet_hours(23 * 60));
    }

    #[test]
    fn empty_file_is_default() {
        assert_eq!(Config::from_toml("").unwrap(), Config::default());
    }

    #[test]
    fn missing_fields_use_defaults_and_unknown_are_ignored() {
        let c = Config::from_toml(
            r#"
            future_key = 1
            [appearance]
            accent = "mint"
            shiny = true
            [record]
            day_start_hour = 5
            excluded_apps = ["KeePass.exe"]
            [reminders.late_night]
            after = "01:15"
            [[reminders.app_limits]]
            exe_name = "Game.exe"
            [unknown_section]
            x = "y"
            "#,
        )
        .unwrap();
        assert_eq!(c.appearance.accent, AccentPreset::Mint);
        assert_eq!(c.appearance.theme, ThemeMode::System);
        assert_eq!(c.day_start(), DayStart::new(5, 0));
        assert_eq!(c.record.idle_minutes, 5);
        assert!(c.record.is_excluded("keepass.EXE"));
        assert!(!c.record.is_excluded("code.exe"));
        assert!(c.reminders.late_night.enabled);
        assert_eq!(c.reminders.late_night.after, ClockTime::new(1, 15));
        assert_eq!(c.reminders.app_limits[0].minutes_per_day, 60);
        assert_eq!(c.reminders.sedentary, Sedentary::default());
    }

    #[test]
    fn unknown_enum_values_fall_back() {
        let c = Config::from_toml(
            "[appearance]\naccent = \"purple\"\ntheme = \"DARK\"\nkeyboard_layout = \"60pct\"",
        )
        .unwrap();
        assert_eq!(c.appearance.accent, AccentPreset::Apricot);
        assert_eq!(c.appearance.theme, ThemeMode::Dark);
        assert_eq!(c.appearance.keyboard_layout, KeyboardLayout::Full104);
    }

    #[test]
    fn invalid_values_are_errors() {
        assert!(Config::from_toml("[reminders.late_night]\nafter = \"25:00\"").is_err());
        assert!(Config::from_toml("[record]\nidle_minutes = \"five\"").is_err());
    }

    #[test]
    fn toml_roundtrip_and_file_io() {
        let mut c = Config::default();
        c.appearance.accent = AccentPreset::Graphite;
        c.appearance.theme = ThemeMode::Dark;
        c.appearance.keyboard_layout = KeyboardLayout::Tkl87;
        c.record.day_start_minute = 30;
        c.record.utc_offset_minutes = Some(345);
        c.record.allowlist_enabled = true;
        c.record.allowed_apps.push("Code.exe".into());
        c.record.excluded_apps = vec!["a.exe".into()];
        c.reminders.app_limits.push(AppLimit {
            exe_name: "b.exe".into(),
            minutes_per_day: 90,
            enabled: false,
        });
        c.rituals.birthday = Some("10-24".into());
        let text = c.to_toml();
        assert!(text.contains("accent = \"graphite\""));
        assert!(text.contains("keyboard_layout = \"tkl87\""));
        assert!(text.contains("after = \"00:30\""));
        assert_eq!(Config::from_toml(&text).unwrap(), c);

        let mut jis = Config::default();
        jis.appearance.keyboard_layout = KeyboardLayout::Jis109;
        assert!(jis.appearance.keyboard_layout.is_jis());
        assert_eq!(KeyboardLayout::parse("jis"), Some(KeyboardLayout::Jis109));
        assert_eq!(
            KeyboardLayout::parse("JIS109"),
            Some(KeyboardLayout::Jis109)
        );
        let jis_toml = jis.to_toml();
        assert!(jis_toml.contains("keyboard_layout = \"jis109\""));
        assert_eq!(Config::from_toml(&jis_toml).unwrap(), jis);

        let dir = std::env::temp_dir().join(format!("echo-config-test-{}", std::process::id()));
        let path = dir.join("config.toml");
        let _ = std::fs::remove_dir_all(&dir);
        assert_eq!(Config::load(&path).unwrap(), Config::default());
        c.save(&path).unwrap();
        assert_eq!(Config::load(&path).unwrap(), c);
        std::fs::write(&path, "not = [valid").unwrap();
        assert_eq!(
            Config::load(&path).unwrap_err().kind(),
            io::ErrorKind::InvalidData
        );
        assert_eq!(Config::load_or_default(&path), Config::default());
        let _ = std::fs::remove_dir_all(&dir);
    }

    #[test]
    fn accent_index_matches_design_order() {
        assert_eq!(AccentPreset::Apricot.index(), 0);
        assert_eq!(AccentPreset::Graphite.index(), 5);
        assert_eq!(AccentPreset::parse(" Sky "), Some(AccentPreset::Sky));
    }

    #[test]
    fn language_parse_and_roundtrip() {
        for lang in Language::ALL {
            assert_eq!(Language::parse(lang.as_str()), Some(lang));
        }
        assert_eq!(Language::parse("auto"), Some(Language::System));
        assert_eq!(Language::parse("zh"), Some(Language::ZhCn));
        assert_eq!(Language::parse("zh-Hans"), Some(Language::ZhCn));
        assert_eq!(Language::parse("zh_HK"), Some(Language::ZhTw));
        assert_eq!(Language::parse("zh-MO"), Some(Language::ZhTw));
        assert_eq!(Language::parse("zh-Hant"), Some(Language::ZhTw));
        assert_eq!(Language::parse("en"), Some(Language::EnUs));
        assert_eq!(Language::parse("ja"), Some(Language::JaJp));
        assert_eq!(Language::parse("ko"), Some(Language::KoKr));
        assert_eq!(Language::parse("ru"), Some(Language::RuRu));
        assert_eq!(Language::parse("unknown"), None);

        let mut cfg = Config::default();
        cfg.appearance.language = Language::JaJp;
        let toml = cfg.to_toml();
        assert!(toml.contains("language = \"ja-JP\""));
        assert_eq!(
            Config::from_toml(&toml).unwrap().appearance.language,
            Language::JaJp
        );

        // 未知语言回落到默认 System
        let fallback = Config::from_toml("[appearance]\nlanguage = \"fr-FR\"").unwrap();
        assert_eq!(fallback.appearance.language, Language::System);
    }

    #[test]
    fn backdrop_and_accent_appearance_roundtrip_and_lenient_parse() {
        assert_eq!(BackdropMode::parse("mica_alt"), Some(BackdropMode::MicaAlt));
        assert_eq!(
            BackdropMode::parse("DesktopAcrylic"),
            Some(BackdropMode::Acrylic)
        );
        assert_eq!(
            BackdropMode::parse("acrylic-thin"),
            Some(BackdropMode::AcrylicThin)
        );
        assert_eq!(BackdropMode::parse("solid"), Some(BackdropMode::None));
        assert_eq!(AccentMode::parse("auto"), Some(AccentMode::System));
        assert_eq!(AccentMode::parse("manual"), Some(AccentMode::Manual));

        assert_eq!(normalize_hex_color(" #0078d4 "), Some("#0078D4".into()));
        assert_eq!(normalize_hex_color("ff8c00"), Some("#FF8C00".into()));
        assert_eq!(normalize_hex_color("#GGGGGG"), None);
        assert_eq!(normalize_hex_color("#12345"), None);

        let recent = normalize_recent_accent_colors(
            &[
                "#da3b01".into(),
                "invalid".into(),
                "#0078D7".into(),
                "#DA3B01".into(),
                "#00B7C3".into(),
                "#4C4A48".into(),
                "#68768A".into(),
                "#10893E".into(),
            ],
            MAX_RECENT_ACCENT_COLORS,
        );
        assert_eq!(
            recent,
            vec!["#DA3B01", "#0078D7", "#00B7C3", "#4C4A48", "#68768A"]
        );

        let parsed = Config::from_toml(
            r##"
            [appearance]
            theme = "dark"
            backdrop = "acrylic_thin"
            accent_mode = "manual"
            accent_color = "#00b7c3"
            recent_accent_colors = ["#00b7c3", "#da3b01"]
            "##,
        )
        .unwrap();
        assert_eq!(parsed.appearance.theme, ThemeMode::Dark);
        assert_eq!(parsed.appearance.backdrop, BackdropMode::AcrylicThin);
        assert_eq!(parsed.appearance.accent_mode, AccentMode::Manual);
        assert_eq!(
            parsed.appearance.normalized_accent_color(),
            Some("#00B7C3".into())
        );
        assert_eq!(
            parsed.appearance.normalized_recent_accent_colors(),
            vec!["#00B7C3", "#DA3B01"]
        );

        // 未知值应平滑回落到默认值
        let fallback =
            Config::from_toml("[appearance]\nbackdrop = \"glass\"\naccent_mode = \"rainbow\"")
                .unwrap();
        assert_eq!(fallback.appearance.backdrop, BackdropMode::Mica);
        assert_eq!(fallback.appearance.accent_mode, AccentMode::System);
    }

    #[test]
    fn category_for_app_precedence_and_game_path_heuristics() {
        let mut rec = Record::default();
        rec.app_categories
            .insert("valorant.exe".into(), "开发".into());
        rec.app_categories.insert("steam.exe".into(), "媒体".into());

        // 1. 用户手动覆盖优先级最高（高于内置显式表与路径启发式）
        assert_eq!(
            rec.category_for_app("Valorant.exe", "C:\\Riot Games\\VALORANT\\Valorant.exe"),
            "开发"
        );
        assert_eq!(
            rec.category_for_app("STEAM.EXE", "C:\\Program Files (x86)\\Steam\\steam.exe"),
            "媒体"
        );

        // 2. 内置显式分类表优先于路径启发式：Steam 版非游戏工具保持非游戏分类
        let default_rec = Record::default();
        assert_eq!(
            default_rec.category_for_app(
                "blender.exe",
                "C:\\Program Files (x86)\\Steam\\steamapps\\common\\Blender\\blender.exe"
            ),
            "效率"
        );
        assert_eq!(
            default_rec.category_for_app(
                "obs64.exe",
                "D:\\SteamLibrary\\steamapps\\common\\OBS Studio\\bin\\64bit\\obs64.exe"
            ),
            "媒体"
        );
        assert_eq!(
            default_rec.category_for_app(
                "aseprite.exe",
                "D:\\SteamLibrary\\steamapps\\common\\Aseprite\\aseprite.exe"
            ),
            "设计"
        );
        assert_eq!(
            default_rec.category_for_app(
                "wallpaper32.exe",
                "D:\\SteamLibrary\\steamapps\\common\\wallpaper_engine\\wallpaper32.exe"
            ),
            "系统"
        );
        assert_eq!(
            default_rec.category_for_app(
                "wallpaper64.exe",
                "D:\\SteamLibrary\\steamapps\\common\\wallpaper_engine\\wallpaper64.exe"
            ),
            "系统"
        );
        assert_eq!(default_rec.category_for("mstsc.exe"), "效率");

        // 内置显式游戏/启动器（空路径与 category_for 兼容调用均命中「游戏」）
        for exe in [
            "steam.exe",
            "steamwebhelper.exe",
            "epicgameslauncher.exe",
            "wegame.exe",
            "pallas.exe",
            "riotclientservices.exe",
            "riotclientux.exe",
            "battlenet.exe",
            "battle.net.exe",
            "league of legends.exe",
            "leagueclientux.exe",
            "ubisoftconnect.exe",
            "eadesktop.exe",
            "galaxyclient.exe",
            "playnite.desktopapp.exe",
        ] {
            assert_eq!(default_rec.category_for(exe), "游戏", "exe={exe}");
            assert_eq!(default_rec.category_for_app(exe, ""), "游戏", "exe={exe}");
        }

        // 3. 未命中内置显式表时走 exe_path 安装目录启发式（大小写不敏感、正反斜杠统一）
        for path in [
            "C:\\Program Files (x86)\\Steam\\steamapps\\common\\Hades\\Hades.exe",
            "D:/Epic Games/Fortnite/FortniteClient.exe",
            "C:\\Riot Games\\VALORANT\\live\\ShooterGame\\Binaries\\Win64\\VALORANT-Win64-Shipping.exe",
            "E:\\WeGameApps\\rail_apps\\CF\\crossfire.exe",
            "C:\\XboxGames\\Halo Infinite\\Content\\game.exe",
            "D:\\GOG Galaxy\\Games\\Cyberpunk 2077\\bin\\x64\\Cyberpunk2077.exe",
            "D:\\Ubisoft Game Launcher\\games\\AC\\ac.exe",
            "C:\\Program Files (x86)\\Battle.net\\Overwatch\\Overwatch.exe",
            "D:\\EA Games\\Apex\\r5apex.exe",
            "D:\\Origin Games\\Titanfall2\\Titanfall2.exe",
            "D:\\miHoYo\\Launcher\\game.exe",
            "D:\\HoYoGame\\ZZZ\\ZenlessZoneZero.exe",
            "D:\\Games\\Genshin Impact\\GenshinImpact.exe",
            "D:\\Games\\Honkai Star Rail\\StarRail.exe",
        ] {
            assert_eq!(
                default_rec.category_for_app("UnknownGame.exe", path),
                "游戏",
                "path={path}"
            );
        }

        // 4. 均未命中时兜底「其他」
        assert_eq!(
            default_rec.category_for_app("CustomTool.exe", "C:\\Tools\\CustomTool.exe"),
            "其他"
        );
        assert_eq!(default_rec.category_for("CustomTool.exe"), "其他");
    }
}
