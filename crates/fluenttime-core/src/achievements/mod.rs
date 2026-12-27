//! 成就（PRODUCT 2.6）：规则写在代码里的静态表 [`ACHIEVEMENTS`]，daemon 每次落盘后调用 [`evaluate`] 增量评估。
//!
//! - 进度和解锁时间存在 `achievement` 表（`progress`、`unlocked_at`）；已解锁的不会重复解锁；
//! - 评估用到的游标存在 `meta["achievements.state"]`（JSON），删除全部数据时一起清掉；
//! - 徽章墙用 [`list_with_progress`]；隐藏成就未解锁时名字和描述显示为「???」。

mod celebrate;
mod eval;

pub use celebrate::{
    META_CELEBRATE, clear_pending_celebrations, pending_celebrations, push_pending_celebrations,
};
pub use eval::{META_STATE, evaluate};

use rusqlite::{Connection, OptionalExtension};

use crate::db::Result;
use crate::i18n::Locale;

#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, serde::Serialize, serde::Deserialize)]
pub enum AchievementKind {
    /// 累计型：数字慢慢攒到目标
    Cumulative,
    /// 时刻型：某个时刻发生过一次
    Moment,
    /// 习惯型：一段时间里保持某种状态
    Habit,
    /// 隐藏型：解锁时才揭晓
    Hidden,
}

impl AchievementKind {
    pub fn label(self) -> &'static str {
        self.label_in(Locale::ZhCn)
    }

    pub fn label_in(self, locale: Locale) -> &'static str {
        match (self, locale) {
            (AchievementKind::Cumulative, Locale::ZhCn) => "累计",
            (AchievementKind::Cumulative, Locale::ZhTw) => "累計",
            (AchievementKind::Cumulative, Locale::EnUs) => "Cumulative",
            (AchievementKind::Cumulative, Locale::JaJp) => "累計",
            (AchievementKind::Cumulative, Locale::KoKr) => "누적",
            (AchievementKind::Cumulative, Locale::RuRu) => "Накопительный",

            (AchievementKind::Moment, Locale::ZhCn) => "时刻",
            (AchievementKind::Moment, Locale::ZhTw) => "時刻",
            (AchievementKind::Moment, Locale::EnUs) => "Moment",
            (AchievementKind::Moment, Locale::JaJp) => "瞬間",
            (AchievementKind::Moment, Locale::KoKr) => "순간",
            (AchievementKind::Moment, Locale::RuRu) => "Момент",

            (AchievementKind::Habit, Locale::ZhCn) => "习惯",
            (AchievementKind::Habit, Locale::ZhTw) => "習慣",
            (AchievementKind::Habit, Locale::EnUs) => "Habit",
            (AchievementKind::Habit, Locale::JaJp) => "習慣",
            (AchievementKind::Habit, Locale::KoKr) => "습관",
            (AchievementKind::Habit, Locale::RuRu) => "Привычка",

            (AchievementKind::Hidden, Locale::ZhCn) => "隐藏",
            (AchievementKind::Hidden, Locale::ZhTw) => "隱藏",
            (AchievementKind::Hidden, Locale::EnUs) => "Hidden",
            (AchievementKind::Hidden, Locale::JaJp) => "シークレット",
            (AchievementKind::Hidden, Locale::KoKr) => "숨김",
            (AchievementKind::Hidden, Locale::RuRu) => "Скрытый",
        }
    }
}

/// 判定规则（内部用）。
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub(crate) enum Rule {
    /// 第一次评估就解锁
    FirstRun,
    TotalKeys,
    TotalClicks,
    TotalScroll,
    /// 鼠标累计米数
    MouseMeters,
    /// 某个快捷键的累计次数
    Shortcut(&'static str),
    /// 两个快捷键都达到目标（进度取较小的那个）
    ShortcutPair(&'static str, &'static str),
    /// 本地时间 `[from, to)`（时）有使用
    UsedBetween(u8, u8),
    /// 本地时间 `[from, to)`（时）开机
    BootBetween(u8, u8),
    /// 单个应用连续专注的分钟数
    FlowMinutes,
    /// 某个工作日的屏幕时长在 (0, 1 小时)
    LightWeekday,
    DaysTogether,
    /// 连续有使用记录的天数
    DayStreak,
    /// 在某个日历日（月, 日）使用过
    UsedOnDate(u8, u8),
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct AchievementDef {
    /// 稳定 id（存进数据库，不要改）
    pub id: &'static str,
    pub name: &'static str,
    pub description: &'static str,
    pub kind: AchievementKind,
    /// 目标值（时刻型 / 隐藏型多为 1）
    pub target: i64,
    /// 进度的单位（「次」「米」「天」「分钟」），界面显示「12,345 / 1,000,000 次」
    pub unit: &'static str,
    /// 保留字段（无吉祥物插画，统一空字符串）
    pub illustration: &'static str,
    pub(crate) rule: Rule,
}

#[allow(clippy::too_many_arguments)]
const fn def(
    id: &'static str,
    name: &'static str,
    description: &'static str,
    kind: AchievementKind,
    target: i64,
    unit: &'static str,
    illustration: &'static str,
    rule: Rule,
) -> AchievementDef {
    AchievementDef {
        id,
        name,
        description,
        kind,
        target,
        unit,
        illustration,
        rule,
    }
}

use AchievementKind::{Cumulative as C, Habit as H, Hidden as X, Moment as M};

/// 成就定义表（id 持久化于 SQLite `achievement` 表，保持向后兼容不变）。
#[rustfmt::skip]
pub const ACHIEVEMENTS: &[AchievementDef] = &[
    def("first_echo", "初次记录", "首次启动 FluentTime 并开始统计", M, 1, "次", "", Rule::FirstRun),
    def("keys_1m", "百万敲击", "累计键盘敲击达到 100 万次", C, 1_000_000, "次", "", Rule::TotalKeys),
    def("marathon", "马拉松里程", "鼠标累计移动达到 42.195 km", C, 42_195, "米", "", Rule::MouseMeters),
    def("undo_master", "高频撤销", "Ctrl+Z 累计触发 1 万次", C, 10_000, "次", "", Rule::Shortcut("Ctrl+Z")),
    def("copy_paste", "高频剪贴", "Ctrl+C 与 Ctrl+V 各累计触发 1 万次", C, 10_000, "次", "", Rule::ShortcutPair("Ctrl+C", "Ctrl+V")),
    def("night_owl", "深夜时段", "凌晨 3:00 后仍有活跃记录", M, 1, "次", "", Rule::UsedBetween(3, 5)),
    def("early_bird", "清晨启动", "早晨 6:00 前启动设备", M, 1, "次", "", Rule::BootBetween(4, 6)),
    def("flow", "深度专注", "单个应用连续专注达到 2 小时", H, 120, "分钟", "", Rule::FlowMinutes),
    def("digital_detox", "轻度工作日", "某个工作日活跃时长少于 1 小时", H, 1, "天", "", Rule::LightWeekday),
    def("old_friend", "年度记录", "累计记录跨度达到 365 天", C, 365, "天", "", Rule::DaysTogether),
    def("programmer_day", "1024 纪念", "在 10 月 24 日有活跃使用记录", X, 1, "次", "", Rule::UsedOnDate(10, 24)),
    // —— 补充成就
    def("keys_10k", "万次敲击", "累计键盘敲击达到 1 万次", C, 10_000, "次", "", Rule::TotalKeys),
    def("first_lap", "四百米里程", "鼠标累计移动达到 400 米", C, 400, "米", "", Rule::MouseMeters),
    def("hundred_days", "百日记录", "累计记录跨度达到 100 天", C, 100, "天", "", Rule::DaysTogether),
    def("scroll_100k", "十万滚轮", "鼠标滚轮累计滚动 10 万格", C, 100_000, "格", "", Rule::TotalScroll),
    def("clicks_100k", "十万点击", "鼠标累计点击 10 万次", C, 100_000, "次", "", Rule::TotalClicks),
    def("save_often", "高频保存", "Ctrl+S 累计触发 1000 次", C, 1_000, "次", "", Rule::Shortcut("Ctrl+S")),
    def("week_streak", "连续一周", "连续 7 天保持使用记录", H, 7, "天", "", Rule::DayStreak),
    def("time_travel", "标签恢复", "使用 Ctrl+Shift+T 恢复标签页 100 次", X, 100, "次", "", Rule::Shortcut("Ctrl+Shift+T")),
    def("new_year", "元旦记录", "在 1 月 1 日有活跃使用记录", X, 1, "次", "", Rule::UsedOnDate(1, 1)),
];

pub fn find(id: &str) -> Option<&'static AchievementDef> {
    ACHIEVEMENTS.iter().find(|a| a.id == id)
}

impl AchievementDef {
    /// 返回本地化的 `(名称, 描述, 进度单位)`。
    pub fn localized(&self, locale: Locale) -> (&'static str, &'static str, &'static str) {
        if locale == Locale::ZhCn {
            return (self.name, self.description, self.unit);
        }
        match (self.id, locale) {
            ("first_echo", Locale::ZhTw) => ("初次記錄", "首次啟動 FluentTime 並開始統計", "次"),
            ("first_echo", Locale::EnUs) => (
                "First Record",
                "Launch FluentTime and start local tracking",
                "times",
            ),
            ("first_echo", Locale::JaJp) => {
                ("初回記録", "FluentTime を初めて起動して記録を開始", "回")
            }
            ("first_echo", Locale::KoKr) => {
                ("첫 기록", "FluentTime을 처음 실행하고 기록을 시작함", "회")
            }
            ("first_echo", Locale::RuRu) => (
                "Первая запись",
                "Первый запуск FluentTime и начало учёта",
                "раз",
            ),

            ("keys_1m", Locale::ZhTw) => ("百萬敲擊", "累計鍵盤敲擊達到 100 萬次", "次"),
            ("keys_1m", Locale::EnUs) => (
                "One Million Keystrokes",
                "Reach 1,000,000 total keystrokes",
                "keys",
            ),
            ("keys_1m", Locale::JaJp) => ("100万打鍵", "累計キー入力が 100 万回に到達", "回"),
            ("keys_1m", Locale::KoKr) => ("100만 타", "누적 키보드 입력 100만 회 달성", "회"),
            ("keys_1m", Locale::RuRu) => {
                ("Миллион нажатий", "Всего 1 000 000 нажатий клавиш", "раз")
            }

            ("marathon", Locale::ZhTw) => ("馬拉松里程", "滑鼠累計移動達到 42.195 km", "公尺"),
            ("marathon", Locale::EnUs) => (
                "Mouse Marathon",
                "Move the mouse a total distance of 42.195 km",
                "m",
            ),
            ("marathon", Locale::JaJp) => (
                "マラソン距離",
                "マウスの累計移動距離が 42.195 km に到達",
                "m",
            ),
            ("marathon", Locale::KoKr) => {
                ("마라톤 거리", "마우스 누적 이동 거리 42.195 km 달성", "m")
            }
            ("marathon", Locale::RuRu) => ("Марафон мыши", "Суммарный путь курсора 42,195 км", "м"),

            ("undo_master", Locale::ZhTw) => ("高頻復原", "Ctrl+Z 累計觸發 1 萬次", "次"),
            ("undo_master", Locale::EnUs) => {
                ("Frequent Undo", "Use Ctrl+Z 10,000 times in total", "times")
            }
            ("undo_master", Locale::JaJp) => ("取り消し達人", "Ctrl+Z を累計 1 万回使用", "回"),
            ("undo_master", Locale::KoKr) => ("실행 취소 마스터", "Ctrl+Z 누적 1만 회 사용", "회"),
            ("undo_master", Locale::RuRu) => ("Мастер отмены", "Нажать Ctrl+Z 10 000 раз", "раз"),

            ("copy_paste", Locale::ZhTw) => {
                ("高頻剪貼", "Ctrl+C 與 Ctrl+V 各累計觸發 1 萬次", "次")
            }
            ("copy_paste", Locale::EnUs) => (
                "Copy & Paste",
                "Use both Ctrl+C and Ctrl+V 10,000 times each",
                "times",
            ),
            ("copy_paste", Locale::JaJp) => (
                "コピペ達人",
                "Ctrl+C と Ctrl+V をそれぞれ累計 1 万回使用",
                "回",
            ),
            ("copy_paste", Locale::KoKr) => (
                "복사·붙여넣기",
                "Ctrl+C와 Ctrl+V를 각각 누적 1만 회 사용",
                "회",
            ),
            ("copy_paste", Locale::RuRu) => (
                "Копировать и вставить",
                "Нажать Ctrl+C и Ctrl+V по 10 000 раз",
                "раз",
            ),

            ("night_owl", Locale::ZhTw) => ("深夜時段", "凌晨 3:00 後仍有活躍記錄", "次"),
            ("night_owl", Locale::EnUs) => (
                "Late Night Session",
                "Have active screen time after 3:00 AM",
                "times",
            ),
            ("night_owl", Locale::JaJp) => (
                "深夜セッション",
                "午前 3:00 以降にアクティブな記録がある",
                "回",
            ),
            ("night_owl", Locale::KoKr) => {
                ("심야 활동", "새벽 3:00 이후에도 활성 기록이 있음", "회")
            }
            ("night_owl", Locale::RuRu) => (
                "Ночная активность",
                "Активное использование после 03:00",
                "раз",
            ),

            ("early_bird", Locale::ZhTw) => ("清晨啟動", "早晨 6:00 前啟動裝置", "次"),
            ("early_bird", Locale::EnUs) => ("Early Start", "Start the PC before 6:00 AM", "times"),
            ("early_bird", Locale::JaJp) => ("早朝スタート", "午前 6:00 より前に PC を起動", "回"),
            ("early_bird", Locale::KoKr) => ("이른 시작", "오전 6:00 이전에 기기를 시작함", "회"),
            ("early_bird", Locale::RuRu) => {
                ("Ранний старт", "Включение компьютера до 06:00", "раз")
            }

            ("flow", Locale::ZhTw) => ("深度專注", "單一應用程式連續專注達到 2 小時", "分鐘"),
            ("flow", Locale::EnUs) => (
                "Deep Focus",
                "Stay focused in a single app for 2 continuous hours",
                "min",
            ),
            ("flow", Locale::JaJp) => ("ディープフォーカス", "単一アプリに連続 2 時間集中", "分"),
            ("flow", Locale::KoKr) => ("깊은 집중", "단일 앱에서 2시간 연속 집중", "분"),
            ("flow", Locale::RuRu) => (
                "Глубокий фокус",
                "Непрерывная работа в одном приложении 2 часа",
                "мин",
            ),

            ("digital_detox", Locale::ZhTw) => {
                ("輕度工作日", "某個工作日活躍時長少於 1 小時", "天")
            }
            ("digital_detox", Locale::EnUs) => (
                "Light Workday",
                "Record under 1 hour of active screen time on a weekday",
                "days",
            ),
            ("digital_detox", Locale::JaJp) => {
                ("軽めの平日", "平日のアクティブ時間が 1 時間未満", "日")
            }
            ("digital_detox", Locale::KoKr) => {
                ("가벼운 평일", "평일 활성 사용 시간이 1시간 미만", "일")
            }
            ("digital_detox", Locale::RuRu) => (
                "Лёгкий будний день",
                "Менее 1 часа экранного времени в будний день",
                "дн.",
            ),

            ("old_friend", Locale::ZhTw) => ("年度記錄", "累計記錄跨度達到 365 天", "天"),
            ("old_friend", Locale::EnUs) => (
                "One-Year Span",
                "Reach a 365-day local tracking span",
                "days",
            ),
            ("old_friend", Locale::JaJp) => ("年間記録", "記録期間が累計 365 日に到達", "日"),
            ("old_friend", Locale::KoKr) => ("1년 기록", "누적 기록 기간 365일 달성", "일"),
            ("old_friend", Locale::RuRu) => (
                "Год наблюдений",
                "365 дней локальной истории использования",
                "дн.",
            ),

            ("programmer_day", Locale::ZhTw) => ("1024 紀念", "在 10 月 24 日有活躍使用記錄", "次"),
            ("programmer_day", Locale::EnUs) => {
                ("1024 Day", "Have active screen time on October 24", "times")
            }
            ("programmer_day", Locale::JaJp) => {
                ("1024 の日", "10 月 24 日にアクティブな記録がある", "回")
            }
            ("programmer_day", Locale::KoKr) => {
                ("1024 기념", "10월 24일에 활성 사용 기록이 있음", "회")
            }
            ("programmer_day", Locale::RuRu) => {
                ("День 1024", "Активность за экраном 24 октября", "раз")
            }

            ("keys_10k", Locale::ZhTw) => ("萬次敲擊", "累計鍵盤敲擊達到 1 萬次", "次"),
            ("keys_10k", Locale::EnUs) => {
                ("Ten Thousand Keys", "Reach 10,000 total keystrokes", "keys")
            }
            ("keys_10k", Locale::JaJp) => ("1万打鍵", "累計キー入力が 1 万回に到達", "回"),
            ("keys_10k", Locale::KoKr) => ("1만 타", "누적 키보드 입력 1만 회 달성", "회"),
            ("keys_10k", Locale::RuRu) => {
                ("Десять тысяч нажатий", "Всего 10 000 нажатий клавиш", "раз")
            }

            ("first_lap", Locale::ZhTw) => ("四百公尺里程", "滑鼠累計移動達到 400 公尺", "公尺"),
            ("first_lap", Locale::EnUs) => (
                "First 400m Lap",
                "Move the mouse a total distance of 400 meters",
                "m",
            ),
            ("first_lap", Locale::JaJp) => (
                "最初の 400m",
                "マウスの累計移動距離が 400 メートルに到達",
                "m",
            ),
            ("first_lap", Locale::KoKr) => ("첫 400m", "마우스 누적 이동 거리 400m 달성", "m"),
            ("first_lap", Locale::RuRu) => {
                ("Первые 400 м", "Суммарный путь курсора 400 метров", "м")
            }

            ("hundred_days", Locale::ZhTw) => ("百日記錄", "累計記錄跨度達到 100 天", "天"),
            ("hundred_days", Locale::EnUs) => (
                "100-Day Span",
                "Reach a 100-day local tracking span",
                "days",
            ),
            ("hundred_days", Locale::JaJp) => ("100日記録", "記録期間が累計 100 日に到達", "日"),
            ("hundred_days", Locale::KoKr) => ("100일 기록", "누적 기록 기간 100일 달성", "일"),
            ("hundred_days", Locale::RuRu) => (
                "100 дней учёта",
                "100 дней локальной истории использования",
                "дн.",
            ),

            ("scroll_100k", Locale::ZhTw) => ("十萬滾輪", "滑鼠滾輪累計捲動 10 萬格", "格"),
            ("scroll_100k", Locale::EnUs) => (
                "100K Scrolls",
                "Scroll the mouse wheel 100,000 notches in total",
                "notches",
            ),
            ("scroll_100k", Locale::JaJp) => (
                "10万スクロール",
                "マウスホイールを累計 10 万ノッチ回転",
                "ノッチ",
            ),
            ("scroll_100k", Locale::KoKr) => ("10만 스크롤", "마우스 휠 누적 10만 칸 스크롤", "칸"),
            ("scroll_100k", Locale::RuRu) => (
                "100 000 прокруток",
                "Прокрутить колесо мыши на 100 000 делений",
                "дел.",
            ),

            ("clicks_100k", Locale::ZhTw) => ("十萬點擊", "滑鼠累計點擊 10 萬次", "次"),
            ("clicks_100k", Locale::EnUs) => {
                ("100K Clicks", "Reach 100,000 total mouse clicks", "clicks")
            }
            ("clicks_100k", Locale::JaJp) => {
                ("10万クリック", "累計マウスクリックが 10 万回に到達", "回")
            }
            ("clicks_100k", Locale::KoKr) => ("10만 클릭", "누적 마우스 클릭 10만 회 달성", "회"),
            ("clicks_100k", Locale::RuRu) => {
                ("100 000 кликов", "Всего 100 000 нажатий кнопок мыши", "раз")
            }

            ("save_often", Locale::ZhTw) => ("高頻儲存", "Ctrl+S 累計觸發 1000 次", "次"),
            ("save_often", Locale::EnUs) => {
                ("Save Habit", "Use Ctrl+S 1,000 times in total", "times")
            }
            ("save_often", Locale::JaJp) => ("こまめに保存", "Ctrl+S を累計 1,000 回使用", "回"),
            ("save_often", Locale::KoKr) => ("저장 습관", "Ctrl+S 누적 1,000회 사용", "회"),
            ("save_often", Locale::RuRu) => {
                ("Привычка сохранять", "Нажать Ctrl+S 1 000 раз", "раз")
            }

            ("week_streak", Locale::ZhTw) => ("連續一週", "連續 7 天保持使用記錄", "天"),
            ("week_streak", Locale::EnUs) => (
                "7-Day Streak",
                "Record activity for 7 consecutive days",
                "days",
            ),
            ("week_streak", Locale::JaJp) => ("7日連続", "7 日間連続で使用記録を保持", "日"),
            ("week_streak", Locale::KoKr) => ("7일 연속", "7일 연속 사용 기록 유지", "일"),
            ("week_streak", Locale::RuRu) => {
                ("Неделя подряд", "Записи активности 7 дней подряд", "дн.")
            }

            ("time_travel", Locale::ZhTw) => {
                ("分頁復原", "使用 Ctrl+Shift+T 復原分頁 100 次", "次")
            }
            ("time_travel", Locale::EnUs) => (
                "Tab Restorer",
                "Reopen closed tabs with Ctrl+Shift+T 100 times",
                "times",
            ),
            ("time_travel", Locale::JaJp) => ("タブ復元", "Ctrl+Shift+T でタブを 100 回復元", "回"),
            ("time_travel", Locale::KoKr) => ("탭 복구", "Ctrl+Shift+T로 탭을 100회 복구", "회"),
            ("time_travel", Locale::RuRu) => (
                "Возврат вкладок",
                "Восстановить вкладки через Ctrl+Shift+T 100 раз",
                "раз",
            ),

            ("new_year", Locale::ZhTw) => ("元旦記錄", "在 1 月 1 日有活躍使用記錄", "次"),
            ("new_year", Locale::EnUs) => (
                "New Year's Day",
                "Have active screen time on January 1",
                "times",
            ),
            ("new_year", Locale::JaJp) => ("元日の記録", "1 月 1 日にアクティブな記録がある", "回"),
            ("new_year", Locale::KoKr) => {
                ("새해 첫날 기록", "1월 1일에 활성 사용 기록이 있음", "회")
            }
            ("new_year", Locale::RuRu) => ("Новый год", "Активное использование 1 января", "раз"),

            _ => (self.name, self.description, self.unit),
        }
    }
}

/// 刚刚解锁的成就（daemon 据此弹 Toast，UI 下次打开时播放庆祝动画）。
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct Unlocked {
    pub def: &'static AchievementDef,
    pub unlocked_at: i64,
}

/// 徽章墙的一格。
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub struct AchievementStatus {
    pub def: &'static AchievementDef,
    /// 已夹到 `[0, target]`
    pub progress: i64,
    pub unlocked_at: Option<i64>,
}

impl AchievementStatus {
    pub fn is_unlocked(&self) -> bool {
        self.unlocked_at.is_some()
    }

    /// 0–1
    pub fn fraction(&self) -> f64 {
        if self.is_unlocked() {
            return 1.0;
        }
        (self.progress as f64 / self.def.target.max(1) as f64).clamp(0.0, 1.0)
    }

    fn masked(&self) -> bool {
        self.def.kind == AchievementKind::Hidden && !self.is_unlocked()
    }

    /// 界面上显示的名字（隐藏成就未解锁时是「???」）。
    pub fn shown_name(&self) -> &'static str {
        self.shown_name_in(Locale::ZhCn)
    }

    pub fn shown_name_in(&self, locale: Locale) -> &'static str {
        if self.masked() {
            "???"
        } else {
            self.def.localized(locale).0
        }
    }

    pub fn shown_description(&self) -> &'static str {
        self.shown_description_in(Locale::ZhCn)
    }

    pub fn shown_description_in(&self, locale: Locale) -> &'static str {
        if self.masked() {
            match locale {
                Locale::ZhCn => "达成后显示详情",
                Locale::ZhTw => "達成後顯示詳情",
                Locale::EnUs => "Unlock to reveal details",
                Locale::JaJp => "解除後に詳細を表示",
                Locale::KoKr => "달성 후 상세 정보 표시",
                Locale::RuRu => "Откройте, чтобы увидеть подробности",
            }
        } else {
            self.def.localized(locale).1
        }
    }
}

/// 读一个成就的 (progress, unlocked_at)。
pub(crate) fn read_row(conn: &Connection, id: &str) -> Result<Option<(i64, Option<i64>)>> {
    Ok(conn
        .query_row(
            "SELECT COALESCE(progress, 0), unlocked_at FROM achievement WHERE id = ?1",
            [id],
            |r| Ok((r.get(0)?, r.get(1)?)),
        )
        .optional()?)
}

/// 徽章墙：全部成就（按静态表顺序）+ 进度 + 解锁时间。
pub fn list_with_progress(conn: &Connection) -> Result<Vec<AchievementStatus>> {
    // 主页入口和成就墙都会读全表。一次读取同一份快照，避免每次切页逐枚查询。
    let mut stmt =
        conn.prepare("SELECT id, COALESCE(progress, 0), unlocked_at FROM achievement")?;
    let saved = stmt
        .query_map([], |row| {
            Ok((
                row.get::<_, String>(0)?,
                (row.get::<_, i64>(1)?, row.get(2)?),
            ))
        })?
        .collect::<rusqlite::Result<std::collections::HashMap<_, _>>>()?;
    Ok(ACHIEVEMENTS
        .iter()
        .map(|def| {
            let (progress, unlocked_at) = saved.get(def.id).copied().unwrap_or_default();
            AchievementStatus {
                def,
                progress: progress.clamp(0, def.target),
                unlocked_at,
            }
        })
        .collect())
}

/// 最近解锁的 `n` 个（主页入口卡片用），新的在前。
pub fn recent_unlocked(conn: &Connection, n: usize) -> Result<Vec<Unlocked>> {
    let mut v: Vec<Unlocked> = list_with_progress(conn)?
        .into_iter()
        .filter_map(|s| {
            s.unlocked_at.map(|t| Unlocked {
                def: s.def,
                unlocked_at: t,
            })
        })
        .collect();
    v.sort_by_key(|u| std::cmp::Reverse(u.unlocked_at));
    v.truncate(n);
    Ok(v)
}

#[cfg(test)]
mod tests;
