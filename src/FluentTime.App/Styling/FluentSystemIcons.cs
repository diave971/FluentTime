using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using static Microsoft.UI.Reactor.Factories;

namespace FluentTime.App.Styling;

/// <summary>
/// Microsoft Fluent System Icons（MIT 许可）统一字形与光学字号封装。
/// 所有 12px / 16px / 20px 码位均从打包 TTF 的 cmap/post 表实测核验且全部位于 BMP 平面。
/// 小尺寸图标（≤13px 使用 12px 字形，≤17px 使用 16px 字形）自动匹配对应光学尺寸字形，不缩放 20px 版本。
/// </summary>
internal static class FluentSystemIcons
{
    public const string RegularFontUri = "ms-appx:///Assets/Fonts/FluentSystemIcons-Regular.ttf#FluentSystemIcons-Regular";
    public const string FilledFontUri = "ms-appx:///Assets/Fonts/FluentSystemIcons-Filled.ttf#FluentSystemIcons-Filled";
    public const string FallbackFontName = "Segoe Fluent Icons, Segoe MDL2 Assets";

    private static readonly string RegularFontFilePath =
        Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", "FluentSystemIcons-Regular.ttf");

    private static readonly string FilledFontFilePath =
        Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", "FluentSystemIcons-Filled.ttf");

    public static bool HasBundledFonts { get; } =
        File.Exists(RegularFontFilePath) && File.Exists(FilledFontFilePath);

    private static FontFamily? _regularFont;
    private static FontFamily? _filledFont;
    private static FontFamily? _fallbackFont;

    public static string RegularFontSource => HasBundledFonts ? RegularFontUri : FallbackFontName;
    public static string FilledFontSource => HasBundledFonts ? FilledFontUri : FallbackFontName;

    public static FontFamily RegularFont => HasBundledFonts
        ? (_regularFont ??= new FontFamily(RegularFontUri))
        : (_fallbackFont ??= new FontFamily(FallbackFontName));

    public static FontFamily FilledFont => HasBundledFonts
        ? (_filledFont ??= new FontFamily(FilledFontUri))
        : (_fallbackFont ??= new FontFamily(FallbackFontName));

    // ── 核心图标常量（20px 基准码位，全部经 TTF cmap 实测核验） ──

    public const string Home = "\uF480";
    public const string HomeFilled = "\uF487";

    public const string Desktop = "\uF359";
    public const string DesktopFilled = "\uF359";

    public const string Keyboard = "\uF4B8";
    public const string KeyboardFilled = "\uF4C2";

    public const string Alert = "\uF114";
    public const string AlertFilled = "\uF114";

    public const string Settings = "\uF6A9";
    public const string SettingsFilled = "\uF6B2";

    public const string Search = "\uF68F";
    public const string SearchFilled = "\uF699";

    public const string ArrowSync = "\uF190";
    public const string ArrowSyncFilled = "\uF190";

    public const string ChevronLeft = "\uF2AA";
    public const string ChevronLeftFilled = "\uF2AA";

    public const string ChevronRight = "\uF2B0";
    public const string ChevronRightFilled = "\uF2B0";

    public const string ArrowLeft = "\uF15B";
    public const string ArrowLeftFilled = "\uF15B";

    public const string Pause = "\uF5A1";
    public const string PauseFilled = "\uF5AB";

    public const string Play = "\uF605";
    public const string PlayFilled = "\uF60F";

    public const string Folder = "\uF418";
    public const string FolderFilled = "\uF41C";

    public const string Save = "\uF67F";
    public const string SaveFilled = "\uF689";

    public const string Delete = "\uF34C";
    public const string DeleteFilled = "\uF34C";

    public const string Add = "\uF109";
    public const string AddFilled = "\uF109";

    public const string Dismiss = "\uF369";
    public const string DismissFilled = "\uF369";

    public const string Shield = "\uF6BE";
    public const string ShieldFilled = "\uF6C7";

    public const string Clock = "\uF2DD";
    public const string ClockFilled = "\uF2DD";

    public const string Apps = "\uF133";
    public const string AppsFilled = "\uF133";

    public const string Info = "\uF4A3";
    public const string InfoFilled = "\uF4AA";

    public const string Filter = "\uF406";
    public const string FilterFilled = "\uF405";

    public const string DarkTheme = "\uE452";
    public const string DarkThemeFilled = "\uE45E";

    public const string Timer = "\uED88";
    public const string TimerFilled = "\uED88";

    public const string Globe = "\uF45A";
    public const string GlobeFilled = "\uF45E";

    public const string Calendar = "\uE24E";
    public const string CalendarFilled = "\uE262";

    public const string ArrowExport = "\uE0C7";
    public const string ArrowExportFilled = "\uE0C7";

    public const string Power = "\uF60E";
    public const string PowerFilled = "\uF618";

    public const string CheckmarkCircle = "\uF298";
    public const string CheckmarkCircleFilled = "\uF298";

    public const string Warning = "\uF869";
    public const string WarningFilled = "\uF881";

    public const string Sparkle = "\uEB33";
    public const string SparkleFilled = "\uEB3C";

    public const string Open = "\uF582";
    public const string OpenFilled = "\uF58C";

    public const string DataUsage = "\uE45F";
    public const string DataUsageFilled = "\uE46B";

    public const string Cursor = "\uE443";
    public const string CursorFilled = "\uE44F";

    public const string CursorClick = "\uE445";
    public const string CursorClickFilled = "\uE451";

    public const string Navigation = "\uF560";
    public const string NavigationFilled = "\uF56A";

    public const string ArrowDownload = "\uF150";
    public const string ArrowDownloadFilled = "\uF150";

    public const string Eye = "\uE5F2";
    public const string EyeFilled = "\uE5FF";

    public const string EyeOff = "\uE5F5";
    public const string EyeOffFilled = "\uE602";

    public const string WeatherMoon = "\uF87D";
    public const string WeatherMoonFilled = "\uF895";

    public const string WeatherSunny = "\uF8A1";
    public const string WeatherSunnyFilled = "\uF8B9";

    public const string DrinkCoffee = "\uF3C4";
    public const string DrinkCoffeeFilled = "\uF3C4";

    public const string DataBarVertical = "\uF33F";
    public const string DataBarVerticalFilled = "\uF33F";

    public const string DataTrending = "\uE45D";
    public const string DataTrendingFilled = "\uE469";

    public const string Trophy = "\uF836";
    public const string TrophyFilled = "\uF84E";

    public const string AlertOff = "\uF118";
    public const string AlertOffFilled = "\uF118";

    public const string AlertSnooze = "\uF11C";
    public const string AlertSnoozeFilled = "\uF11C";

    public const string Share = "\uF6AF";
    public const string ShareFilled = "\uF6B8";

    public const string DocumentData = "\uE4F7";
    public const string DocumentDataFilled = "\uE503";

    public const string ChartMultiple = "\uE2DD";
    public const string ChartMultipleFilled = "\uE2F1";

    public const string LockClosed = "\uE78F";
    public const string LockClosedFilled = "\uE79D";

    public const string Sleep = "\uEB0C";
    public const string SleepFilled = "\uEB15";

    public const string ChevronDown = "\uF2A3";
    public const string ChevronUp = "\uF2B6";

    public const string History = "\uF47E";
    public const string HistoryFilled = "\uF485";

    public const string Prohibited = "\uF62D";
    public const string ProhibitedFilled = "\uF637";

    public const string Tag = "\uF77C";
    public const string TagFilled = "\uF794";

    public const string Database = "\uE466";
    public const string DatabaseFilled = "\uE472";

    public const string FullScreenMaximize = "\uE684";
    public const string FullScreenMaximizeFilled = "\uE691";

    public const string Color = "\uF2F5";
    public const string ColorFilled = "\uF2F5";

    public const string Layer = "\uF4CB";
    public const string LayerFilled = "\uF4D5";

    public const string LayerDiagonal = "\uEF26";
    public const string LayerDiagonalFilled = "\uEF26";

    public const string Checkmark = "\uF294";
    public const string CheckmarkFilled = "\uF294";

    public const string Eyedropper = "\uE5FD";
    public const string EyedropperFilled = "\uE60A";

    // Regular -> Filled 基准码位映射（用于外部传 Regular 常量 + filled: true 时自动对齐到 Filled.ttf 正确码位）
    private static readonly Dictionary<string, string> RegularToFilled = new(StringComparer.Ordinal)
    {
        [Home] = HomeFilled,
        [Keyboard] = KeyboardFilled,
        [Settings] = SettingsFilled,
        [Search] = SearchFilled,
        [Pause] = PauseFilled,
        [Play] = PlayFilled,
        [Folder] = FolderFilled,
        [Save] = SaveFilled,
        [Shield] = ShieldFilled,
        [Info] = InfoFilled,
        [Filter] = FilterFilled,
        [DarkTheme] = DarkThemeFilled,
        [Globe] = GlobeFilled,
        [Calendar] = CalendarFilled,
        [Power] = PowerFilled,
        [Warning] = WarningFilled,
        [Sparkle] = SparkleFilled,
        [Open] = OpenFilled,
        [DataUsage] = DataUsageFilled,
        [Cursor] = CursorFilled,
        [CursorClick] = CursorClickFilled,
        [Navigation] = NavigationFilled,
        [Eye] = EyeFilled,
        [EyeOff] = EyeOffFilled,
        [WeatherMoon] = WeatherMoonFilled,
        [WeatherSunny] = WeatherSunnyFilled,
        [DataTrending] = DataTrendingFilled,
        [Trophy] = TrophyFilled,
        [Share] = ShareFilled,
        [DocumentData] = DocumentDataFilled,
        [ChartMultiple] = ChartMultipleFilled,
        [LockClosed] = LockClosedFilled,
        [Sleep] = SleepFilled,
        [History] = HistoryFilled,
        [Prohibited] = ProhibitedFilled,
        [Tag] = TagFilled,
        [Database] = DatabaseFilled,
        [FullScreenMaximize] = FullScreenMaximizeFilled,
        [Layer] = LayerFilled,
        [Eyedropper] = EyedropperFilled,
    };

    // 官方 12px / 16px 光学字形映射（全部经打包 TTF 实测核验）
    private readonly record struct OpticalPair(string? Size12, string? Size16);

    private static readonly Dictionary<string, OpticalPair> RegularOptical = new(StringComparer.Ordinal)
    {
        [Home] = new("\uE70E", "\uE70F"),
        [Desktop] = new(null, "\uF358"),
        [Keyboard] = new(null, "\uE74A"),
        [Alert] = new("\uE013", "\uE014"),
        [Settings] = new(null, "\uF6A8"),
        [Search] = new("\uEA7B", "\uEA7C"),
        [ArrowSync] = new("\uF18F", "\uE110"),
        [ChevronLeft] = new("\uF2A8", "\uF2A9"),
        [ChevronRight] = new("\uF2AE", "\uF2AF"),
        [ChevronDown] = new("\uF2A1", "\uF2A2"),
        [ChevronUp] = new("\uF2B4", "\uF2B5"),
        [ArrowLeft] = new("\uE0D7", "\uF184"),
        [Pause] = new("\uE8CC", "\uF5A0"),
        [Play] = new("\uE98F", "\uE990"),
        [Folder] = new(null, "\uE643"),
        [Save] = new(null, "\uEA43"),
        [Delete] = new("\uEEA5", "\uE47B"),
        [Add] = new("\uF107", "\uF108"),
        [Dismiss] = new("\uF367", "\uF368"),
        [Shield] = new("\uF21F", "\uEAC3"),
        [Clock] = new("\uF2DB", "\uF2DC"),
        [Apps] = new(null, "\uF132"),
        [Info] = new("\uE736", "\uF4A2"),
        [Filter] = new("\uE609", "\uE60A"),
        [Timer] = new("\uED85", "\uED86"),
        [Globe] = new(null, "\uE6B1"),
        [Calendar] = new("\uE24C", "\uE24D"),
        [ArrowExport] = new(null, "\uE0C6"),
        [CheckmarkCircle] = new("\uE307", "\uF297"),
        [Warning] = new("\uEE3B", "\uF868"),
        [Sparkle] = new(null, "\uEB32"),
        [Open] = new(null, "\uF581"),
        [Navigation] = new(null, "\uE85F"),
        [ArrowDownload] = new(null, "\uF14F"),
        [Eye] = new("\uE5F0", "\uE5F1"),
        [EyeOff] = new(null, "\uE5F4"),
        [WeatherMoon] = new(null, "\uEE44"),
        [WeatherSunny] = new(null, "\uEE4C"),
        [DrinkCoffee] = new(null, "\uE585"),
        [DataBarVertical] = new(null, "\uEEA4"),
        [DataTrending] = new(null, "\uE45C"),
        [Trophy] = new(null, "\uF835"),
        [AlertOff] = new(null, "\uF117"),
        [AlertSnooze] = new("\uE01B", "\uE01C"),
        [Share] = new(null, "\uEAA6"),
        [DocumentData] = new(null, "\uF0DD"),
        [LockClosed] = new("\uE78D", "\uE78E"),
        [History] = new(null, "\uE705"),
        [Prohibited] = new("\uE9CF", "\uF705"),
        [Tag] = new(null, "\uEC70"),
        [Database] = new(null, "\uF0D7"),
        [FullScreenMaximize] = new(null, "\uE683"),
        [Color] = new(null, "\uE3BC"),
        [Checkmark] = new("\uF293", "\uE305"),
        [Eyedropper] = new(null, "\uF0E6"),
    };

    private static readonly Dictionary<string, OpticalPair> FilledOptical = new(StringComparer.Ordinal)
    {
        [HomeFilled] = new("\uE71B", "\uE71C"),
        [DesktopFilled] = new(null, "\uF358"),
        [KeyboardFilled] = new(null, "\uE758"),
        [AlertFilled] = new("\uE013", "\uE014"),
        [SettingsFilled] = new(null, "\uF6B1"),
        [SearchFilled] = new("\uEA83", "\uEA84"),
        [ArrowSyncFilled] = new("\uF18F", "\uE110"),
        [ChevronLeftFilled] = new("\uF2A8", "\uF2A9"),
        [ChevronRightFilled] = new("\uF2AE", "\uF2AF"),
        [ChevronDown] = new("\uF2A1", "\uF2A2"),
        [ChevronUp] = new("\uF2B4", "\uF2B5"),
        [ArrowLeftFilled] = new("\uE0D7", "\uF184"),
        [PauseFilled] = new("\uE8DE", "\uF5AA"),
        [PlayFilled] = new("\uE9A1", "\uE9A2"),
        [FolderFilled] = new(null, "\uE650"),
        [SaveFilled] = new(null, "\uEA4B"),
        [DeleteFilled] = new("\uEEA5", "\uE487"),
        [AddFilled] = new("\uF107", "\uF108"),
        [DismissFilled] = new("\uF367", "\uF368"),
        [ShieldFilled] = new("\uF21F", "\uEACC"),
        [ClockFilled] = new("\uF2DB", "\uF2DC"),
        [AppsFilled] = new(null, "\uF132"),
        [InfoFilled] = new("\uE743", "\uF4A9"),
        [FilterFilled] = new("\uE616", "\uE617"),
        [TimerFilled] = new("\uED85", "\uED86"),
        [GlobeFilled] = new(null, "\uE6BE"),
        [CalendarFilled] = new("\uE260", "\uE261"),
        [ArrowExportFilled] = new(null, "\uE0C6"),
        [CheckmarkCircleFilled] = new("\uE31B", "\uF297"),
        [WarningFilled] = new("\uEE3B", "\uF880"),
        [SparkleFilled] = new(null, "\uEB3B"),
        [OpenFilled] = new(null, "\uF58B"),
        [NavigationFilled] = new(null, "\uE86D"),
        [ArrowDownloadFilled] = new(null, "\uF14F"),
        [EyeFilled] = new("\uE5FD", "\uE5FE"),
        [EyeOffFilled] = new(null, "\uE601"),
        [WeatherMoonFilled] = new(null, "\uEE44"),
        [WeatherSunnyFilled] = new(null, "\uEE4C"),
        [DrinkCoffeeFilled] = new(null, "\uE591"),
        [DataBarVerticalFilled] = new(null, "\uEEA4"),
        [DataTrendingFilled] = new(null, "\uE468"),
        [TrophyFilled] = new(null, "\uF84D"),
        [AlertOffFilled] = new(null, "\uF117"),
        [AlertSnoozeFilled] = new("\uE01B", "\uE01C"),
        [ShareFilled] = new(null, "\uEAAF"),
        [DocumentDataFilled] = new(null, "\uF0DD"),
        [LockClosedFilled] = new("\uE79B", "\uE79C"),
        [HistoryFilled] = new(null, "\uE712"),
        [ProhibitedFilled] = new("\uE9D7", "\uF70E"),
        [TagFilled] = new(null, "\uEC6A"),
        [DatabaseFilled] = new(null, "\uF0D7"),
        [FullScreenMaximizeFilled] = new(null, "\uE690"),
        [ColorFilled] = new(null, "\uE3D1"),
        [CheckmarkFilled] = new("\uF293", "\uE319"),
        [EyedropperFilled] = new(null, "\uF0E6"),
    };

    // 当字体文件意外缺失时的 Segoe Fluent Icons 安全降级映射
    private static readonly Dictionary<string, string> SegoeFallbacks = new(StringComparer.Ordinal)
    {
        [Home] = "\uE80F",
        [HomeFilled] = "\uE80F",
        [Desktop] = "\uE7F4",
        [Keyboard] = "\uE765",
        [KeyboardFilled] = "\uE765",
        [Alert] = "\uEA8F",
        [Settings] = "\uE713",
        [SettingsFilled] = "\uE713",
        [Search] = "\uE721",
        [SearchFilled] = "\uE721",
        [ArrowSync] = "\uE72C",
        [ChevronLeft] = "\uE76B",
        [ChevronRight] = "\uE76C",
        [ArrowLeft] = "\uE72B",
        [Pause] = "\uE769",
        [PauseFilled] = "\uE769",
        [Play] = "\uE768",
        [PlayFilled] = "\uE768",
        [Folder] = "\uE8B7",
        [FolderFilled] = "\uE8B7",
        [Save] = "\uE74E",
        [SaveFilled] = "\uE74E",
        [Delete] = "\uE74D",
        [Add] = "\uE710",
        [Dismiss] = "\uE711",
        [Shield] = "\uEA18",
        [ShieldFilled] = "\uEA18",
        [Clock] = "\uE823",
        [Apps] = "\uE74C",
        [Info] = "\uE946",
        [InfoFilled] = "\uE946",
        [Filter] = "\uE71C",
        [FilterFilled] = "\uE71C",
        [DarkTheme] = "\uE793",
        [DarkThemeFilled] = "\uE793",
        [Timer] = "\uE916",
        [Globe] = "\uE774",
        [GlobeFilled] = "\uE774",
        [Calendar] = "\uE787",
        [CalendarFilled] = "\uE787",
        [ArrowExport] = "\uEDE1",
        [Power] = "\uE7E8",
        [PowerFilled] = "\uE7E8",
        [CheckmarkCircle] = "\uE73E",
        [Warning] = "\uE7BA",
        [WarningFilled] = "\uE7BA",
        [Sparkle] = "\uE734",
        [SparkleFilled] = "\uE734",
        [Open] = "\uE8A7",
        [OpenFilled] = "\uE8A7",
        [DataUsage] = "\uE9D2",
        [DataUsageFilled] = "\uE9D2",
        [Cursor] = "\uE962",
        [CursorFilled] = "\uE962",
        [CursorClick] = "\uE8B0",
        [CursorClickFilled] = "\uE8B0",
        [Navigation] = "\uE700",
        [NavigationFilled] = "\uE700",
        [ArrowDownload] = "\uE896",
        [Eye] = "\uE7B3",
        [EyeFilled] = "\uE7B3",
        [EyeOff] = "\uED1A",
        [EyeOffFilled] = "\uED1A",
        [WeatherMoon] = "\uE708",
        [WeatherMoonFilled] = "\uE708",
        [WeatherSunny] = "\uE706",
        [WeatherSunnyFilled] = "\uE706",
        [DrinkCoffee] = "\uEC32",
        [DrinkCoffeeFilled] = "\uEC32",
        [DataBarVertical] = "\uE9D2",
        [DataBarVerticalFilled] = "\uE9D2",
        [DataTrending] = "\uE9D9",
        [DataTrendingFilled] = "\uE9D9",
        [Trophy] = "\uE734",
        [TrophyFilled] = "\uE734",
        [AlertOff] = "\uE7ED",
        [AlertOffFilled] = "\uE7ED",
        [AlertSnooze] = "\uE823",
        [AlertSnoozeFilled] = "\uE823",
        [Share] = "\uE72D",
        [ShareFilled] = "\uE72D",
        [DocumentData] = "\uE9F9",
        [DocumentDataFilled] = "\uE9F9",
        [ChartMultiple] = "\uE9D2",
        [ChartMultipleFilled] = "\uE9D2",
        [LockClosed] = "\uE72E",
        [LockClosedFilled] = "\uE72E",
        [Sleep] = "\uE708",
        [SleepFilled] = "\uE708",
        [ChevronDown] = "\uE70D",
        [ChevronUp] = "\uE70E",
        [History] = "\uE81C",
        [HistoryFilled] = "\uE81C",
        [Prohibited] = "\uF140",
        [ProhibitedFilled] = "\uF140",
        [Tag] = "\uE8EC",
        [TagFilled] = "\uE8EC",
        [Database] = "\uE968",
        [DatabaseFilled] = "\uE968",
        [FullScreenMaximize] = "\uE740",
        [FullScreenMaximizeFilled] = "\uE740",
        [Color] = "\uE790",
        [ColorFilled] = "\uE790",
        [Layer] = "\uE81E",
        [LayerFilled] = "\uE81E",
        [LayerDiagonal] = "\uE81E",
        [LayerDiagonalFilled] = "\uE81E",
        [Checkmark] = "\uE73E",
        [CheckmarkFilled] = "\uE73E",
        [Eyedropper] = "\uEF3C",
        [EyedropperFilled] = "\uEF3C",
    };

    private static string ResolveGlyph(string glyph, bool filled = false, double size = 20)
    {
        if (!HasBundledFonts)
        {
            return SegoeFallbacks.TryGetValue(glyph, out var fallback) ? fallback : glyph;
        }

        if (filled && RegularToFilled.TryGetValue(glyph, out var filledGlyph))
        {
            glyph = filledGlyph;
        }

        if (size < 18)
        {
            var map = filled ? FilledOptical : RegularOptical;
            if (map.TryGetValue(glyph, out var opt))
            {
                if (size <= 13 && opt.Size12 is not null) return opt.Size12;
                if (opt.Size16 is not null) return opt.Size16;
            }
        }

        return glyph;
    }

    public static string Resolve(string glyph, bool filled = false, double size = 20) =>
        ResolveGlyph(glyph, filled, size);

    /// <summary>
    /// 解析侧边栏一级菜单项对应的 (Regular, Filled) 单色官方矢量字形对。
    /// 侧边栏以 18px 渲染（抵消字体内边距以匹配原生 16px 设置齿轮），对应 20px 光学字形。
    /// </summary>
    public static (string Regular, string Filled) ResolveNavPair(string tag) => tag switch
    {
        "home" => (ResolveGlyph(Home, false, 18), ResolveGlyph(HomeFilled, true, 18)),
        "screen" => (ResolveGlyph(Desktop, false, 18), ResolveGlyph(DesktopFilled, true, 18)),
        "keyboard" => (ResolveGlyph(Keyboard, false, 18), ResolveGlyph(KeyboardFilled, true, 18)),
        "reports" => (ResolveGlyph(DataBarVertical, false, 18), ResolveGlyph(DataBarVerticalFilled, true, 18)),
        "achievements" => (ResolveGlyph(Trophy, false, 18), ResolveGlyph(TrophyFilled, true, 18)),
        "notifications" => (ResolveGlyph(Alert, false, 18), ResolveGlyph(AlertFilled, true, 18)),
        _ => (ResolveGlyph(Home, false, 18), ResolveGlyph(HomeFilled, true, 18))
    };

    /// <summary>
    /// 渲染 Fluent System Icon 矢量字形（按尺寸自动选择 12px/16px/20px 官方光学字形，并消除 OS/2 winAscent=545/winDescent=7 行高偏移）。
    /// </summary>
    public static Element Glyph(string glyph, bool filled = false, double size = 16, object? foreground = null)
    {
        var font = filled ? FilledFont : RegularFont;
        var tb = TextBlock(ResolveGlyph(glyph, filled, size))
            .FontFamily(font)
            .FontSize(size)
            .HAlign(HorizontalAlignment.Center)
            .VAlign(VerticalAlignment.Center)
            .Set(t => t.IsTextScaleFactorEnabled = false);

        if (HasBundledFonts)
        {
            tb = tb.Margin(0, -size * 0.09, 0, -size * 0.014);
        }

        return foreground switch
        {
            ThemeRef token => tb.Foreground(token),
            Brush brush => tb.Foreground(brush),
            string hex => tb.Foreground(hex),
            _ => tb
        };
    }

    /// <summary>
    /// 创建或同步持久原生字形 TextBlock（供高频原地重渲染按钮通过 .Set 托管，避免 Reactor 0.1.0-preview.18 拆卸 ContentControl 子树）。
    /// </summary>
    internal static Microsoft.UI.Xaml.Controls.TextBlock SyncNativeGlyph(
        Microsoft.UI.Xaml.Controls.TextBlock? existing,
        string glyph,
        bool filled = false,
        double size = 16)
    {
        var tb = existing ?? new Microsoft.UI.Xaml.Controls.TextBlock
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsTextScaleFactorEnabled = false
        };

        var targetFont = filled ? FilledFont : RegularFont;
        if (!ReferenceEquals(tb.FontFamily, targetFont))
        {
            tb.FontFamily = targetFont;
        }

        if (Math.Abs(tb.FontSize - size) > 0.01)
        {
            tb.FontSize = size;
        }

        var expectedMargin = HasBundledFonts
            ? new Thickness(0, -size * 0.09, 0, -size * 0.014)
            : default;
        if (tb.Margin != expectedMargin)
        {
            tb.Margin = expectedMargin;
        }

        var resolved = ResolveGlyph(glyph, filled, size);
        if (!string.Equals(tb.Text, resolved, StringComparison.Ordinal))
        {
            tb.Text = resolved;
        }

        return tb;
    }

    /// <summary>
    /// 生成供 NavigationViewItemData.IconElement / AutoSuggestBox.QueryIcon / InfoBar.IconSource 使用的 FontIconData。
    /// </summary>
    public static IconData IconData(string glyph, bool filled = false, double? size = 16)
    {
        var source = filled ? FilledFontSource : RegularFontSource;
        return FontIcon(ResolveGlyph(glyph, filled, size ?? 16), fontFamily: source, fontSize: size);
    }
}
