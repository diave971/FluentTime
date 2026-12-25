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
/// Microsoft Fluent System Icons（MIT 许可）统一字形与字体封装。
/// 字体文件来自 microsoft/fluentui-system-icons 官方 TTF：
///   Assets/Fonts/FluentSystemIcons-Regular.ttf (Family: FluentSystemIcons-Regular)
///   Assets/Fonts/FluentSystemIcons-Filled.ttf  (Family: FluentSystemIcons-Filled)
/// 所有码位均对照官方 FluentSystemIcons-*.json 与 TTF cmap 逐一核验，全部位于 BMP 平面（≤ U+FFFF）。
/// 若运行目录缺少字体文件，自动降级至系统 Segoe Fluent Icons 并映射等价码位，杜绝乱码方块。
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

    // ── 锁定核心图标常量（20px 光学字号，Regular & Filled 均经 TTF cmap 实测核验） ──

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

    // ic_fluent_calendar_ltr_20_regular / filled（BMP 平面，无代理对风险）
    public const string Calendar = "\uE24E";
    public const string CalendarFilled = "\uE262";

    // ic_fluent_arrow_export_ltr_20_regular / filled（BMP 平面，无代理对风险）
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

    // ── 常用扩展图标 ──

    public const string Cursor = "\uE443";
    public const string CursorFilled = "\uE44F";

    public const string CursorClick = "\uE445";
    public const string CursorClickFilled = "\uE451";

    public const string Navigation = "\uF560";
    public const string NavigationFilled = "\uF56A";

    public const string ArrowDownload = "\uF150";
    public const string ArrowDownloadFilled = "\uF150";

    // ── 通知分类、周期报告与微动效扩展图标（全部经 TTF cmap 实测验证位于 BMP 平面） ──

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
    };

    private static string ResolveGlyph(string glyph)
    {
        if (HasBundledFonts) return glyph;
        return SegoeFallbacks.TryGetValue(glyph, out var fallback) ? fallback : glyph;
    }

    /// <summary>
    /// 解析官方 Fluent System Icons 字形（缺少打包 TTF 时自动映射至 Segoe Fluent Icons 等价码位）。
    /// </summary>
    public static string Resolve(string glyph) => ResolveGlyph(glyph);

    /// <summary>
    /// 解析侧边栏一级菜单项对应的 (Regular, Filled) 20px 官方矢量字形对。
    /// </summary>
    public static (string Regular, string Filled) ResolveNavPair(string tag) => tag switch
    {
        "home" => (ResolveGlyph(Home), ResolveGlyph(HomeFilled)),
        "screen" => (ResolveGlyph(Desktop), ResolveGlyph(DesktopFilled)),
        "keyboard" => (ResolveGlyph(Keyboard), ResolveGlyph(KeyboardFilled)),
        "reports" => (ResolveGlyph(DataBarVertical), ResolveGlyph(DataBarVerticalFilled)),
        "achievements" => (ResolveGlyph(Sparkle), ResolveGlyph(SparkleFilled)),
        "notifications" => (ResolveGlyph(Alert), ResolveGlyph(AlertFilled)),
        _ => (ResolveGlyph(Home), ResolveGlyph(HomeFilled))
    };

    /// <summary>
    /// 渲染 Fluent System Icon 矢量字形（支持 ThemeRef / Brush / hex string 前景色）。
    /// </summary>
    public static Element Glyph(string glyph, bool filled = false, double size = 16, object? foreground = null)
    {
        var font = filled ? FilledFont : RegularFont;
        var tb = TextBlock(ResolveGlyph(glyph))
            .FontFamily(font)
            .FontSize(size)
            .HAlign(HorizontalAlignment.Center)
            .VAlign(VerticalAlignment.Center);

        return foreground switch
        {
            ThemeRef token => tb.Foreground(token),
            Brush brush => tb.Foreground(brush),
            string hex => tb.Foreground(hex),
            _ => tb
        };
    }

    /// <summary>
    /// 生成供 NavigationViewItemData.IconElement / AutoSuggestBox.QueryIcon / InfoBar.IconSource 使用的 FontIconData。
    /// </summary>
    public static IconData IconData(string glyph, bool filled = false, double? size = 16)
    {
        var source = filled ? FilledFontSource : RegularFontSource;
        return FontIcon(ResolveGlyph(glyph), fontFamily: source, fontSize: size);
    }
}
