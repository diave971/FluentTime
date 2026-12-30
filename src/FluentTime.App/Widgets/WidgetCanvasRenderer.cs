using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.Windows.Widgets;
using Windows.Foundation;
using Windows.Graphics.DirectX;
using Windows.UI;
using Windows.UI.Text;
using FluentTime.App.Interop;

namespace FluentTime.App.Widgets;

/// <summary>
/// 纯软件 Direct2D WARP + DirectWrite 2x Retina (192 DPI) 模块化悬浮 Bento 子块渲染器：
/// - 强制使用 new CanvasDevice(forceSoftwareRenderer: true) 纯 CPU WARP 光栅化并即时释放，
///   0 MB 常驻物理显存占用、睡眠唤醒零 DXGI_ERROR_DEVICE_REMOVED；
/// - 对标微软 Phone Link 小组件分层设计：根底板为分层微渐变，所有子块绘制在透明外角之上的独立圆角悬浮 Bento 卡片（Light #FFFFFF / Dark #30343C）；
/// - 每个子块绑定专属语义化 Tooltip、精确深链（fluenttime://open/...）或卡片内即时微交互（toggle_day / toggle_view / pause / resume / start_daemon / refresh）。
/// </summary>
public static class WidgetCanvasRenderer
{
    public const float CardWidthDip = 268f;
    public const float SmallHeightDip = 90f;
    public const float MediumHeightDip = 244f;
    public const float LargeHeightDip = 396f;
    public const float RetinaDpi = 192f;

    private const string FontStack = "Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI";
    private const int MaxIconCacheEntries = 128;
    private const int MaxIconFileBytes = 256 * 1024;

    private sealed record CachedIconPixels(int Width, int Height, byte[] PremultipliedBgra);

    private readonly record struct Palette(
        bool IsDark,
        Color TextPrimary,
        Color TextSecondary,
        Color TextTertiary,
        Color Accent,
        Color OnAccent,
        Color AccentSoftFill,
        Color AccentSoftStroke,
        Color AccentBar,
        Color BentoFill,
        Color BentoStroke,
        Color MutedBentoFill,
        Color MutedBentoStroke,
        Color SegTrackFill,
        Color SegTrackStroke,
        Color Hairline,
        Color GridLine,
        Color GridStrong,
        Color RingTrack,
        Color KeycapFill,
        Color KeycapBorder,
        Color KeycapShadow,
        Color KeyStroke,
        Color PauseAmber);

    private readonly record struct AnsiKeyDef(int QuarterUnits, string Legend);

    // 精确对应 fluenttime_core::stats::widget::WIDGET_ANSI_61_VKS 的 61 键行主序（每行严格 60 × 0.25u = 15.00u）
    private static readonly AnsiKeyDef[][] Ansi61Rows =
    [
        [
            new(4, ""), new(4, "1"), new(4, "2"), new(4, "3"), new(4, "4"), new(4, "5"), new(4, "6"),
            new(4, "7"), new(4, "8"), new(4, "9"), new(4, "0"), new(4, ""), new(4, ""), new(8, "←")
        ],
        [
            new(6, ""), new(4, "Q"), new(4, "W"), new(4, "E"), new(4, "R"), new(4, "T"), new(4, "Y"),
            new(4, "U"), new(4, "I"), new(4, "O"), new(4, "P"), new(4, ""), new(4, ""), new(6, "")
        ],
        [
            new(7, ""), new(4, "A"), new(4, "S"), new(4, "D"), new(4, "F"), new(4, "G"), new(4, "H"),
            new(4, "J"), new(4, "K"), new(4, "L"), new(4, ""), new(4, ""), new(9, "↵")
        ],
        [
            new(9, ""), new(4, "Z"), new(4, "X"), new(4, "C"), new(4, "V"), new(4, "B"),
            new(4, "N"), new(4, "M"), new(4, ""), new(4, ""), new(4, ""), new(11, "")
        ],
        [
            new(5, ""), new(5, ""), new(5, ""), new(25, ""), new(5, ""), new(5, ""), new(5, ""), new(5, "")
        ],
    ];

    private static readonly Color[] LightSeriesColors =
    [
        Color.FromArgb(255, 0x00, 0x78, 0xD4), // 0: Fluent Blue
        Color.FromArgb(255, 0x00, 0x99, 0xBC), // 1: Teal
        Color.FromArgb(255, 0x10, 0x89, 0x3E), // 2: Green
        Color.FromArgb(255, 0xCA, 0x50, 0x10), // 3: Orange
        Color.FromArgb(255, 0x87, 0x64, 0xB8), // 4: Purple
        Color.FromArgb(255, 0xC2, 0x39, 0xB3), // 5: Magenta
        Color.FromArgb(255, 0x49, 0x82, 0x05), // 6: Olive
        Color.FromArgb(255, 0x7A, 0x75, 0x74), // 7: Warm Gray
    ];

    private static readonly Color[] DarkSeriesColors =
    [
        Color.FromArgb(255, 0x3A, 0xA8, 0xF7), // 0: Lifted Fluent Blue
        Color.FromArgb(255, 0x00, 0xB7, 0xC3), // 1: Bright Teal
        Color.FromArgb(255, 0x5E, 0xC4, 0x54), // 2: Bright Green
        Color.FromArgb(255, 0xF7, 0x8C, 0x56), // 3: Warm Coral Orange
        Color.FromArgb(255, 0xB4, 0x94, 0xF6), // 4: Soft Lavender
        Color.FromArgb(255, 0xE3, 0x6C, 0xD5), // 5: Lifted Magenta
        Color.FromArgb(255, 0x84, 0xCC, 0x16), // 6: Lime Olive
        Color.FromArgb(255, 0xA1, 0x9F, 0x9D), // 7: Lifted Warm Gray
    ];

    private static readonly Palette LightPalette = new(
        IsDark: false,
        TextPrimary: Color.FromArgb(255, 0x1B, 0x1B, 0x1B),
        TextSecondary: Color.FromArgb(255, 0x56, 0x5C, 0x66),
        TextTertiary: Color.FromArgb(255, 0x7D, 0x84, 0x90),
        Accent: Color.FromArgb(255, 0x00, 0x67, 0xC0),
        OnAccent: Color.FromArgb(255, 0xFF, 0xFF, 0xFF),
        AccentSoftFill: Color.FromArgb(22, 0x00, 0x67, 0xC0),
        AccentSoftStroke: Color.FromArgb(64, 0x00, 0x67, 0xC0),
        AccentBar: Color.FromArgb(96, 0x00, 0x67, 0xC0),
        BentoFill: Color.FromArgb(255, 0xFF, 0xFF, 0xFF),
        BentoStroke: Color.FromArgb(21, 0x00, 0x00, 0x00),      // rgba(0,0,0,0.08)
        MutedBentoFill: Color.FromArgb(148, 0xFF, 0xFF, 0xFF),
        MutedBentoStroke: Color.FromArgb(13, 0x00, 0x00, 0x00),
        SegTrackFill: Color.FromArgb(255, 0xE1, 0xE7, 0xF1),
        SegTrackStroke: Color.FromArgb(20, 0x00, 0x00, 0x00),
        Hairline: Color.FromArgb(19, 0x00, 0x00, 0x00),
        GridLine: Color.FromArgb(20, 0x00, 0x00, 0x00),
        GridStrong: Color.FromArgb(38, 0x00, 0x00, 0x00),
        RingTrack: Color.FromArgb(20, 0x00, 0x00, 0x00),
        KeycapFill: Color.FromArgb(255, 0xF4, 0xF7, 0xFC),
        KeycapBorder: Color.FromArgb(42, 0x00, 0x00, 0x00),
        KeycapShadow: Color.FromArgb(30, 0x00, 0x00, 0x00),
        KeyStroke: Color.FromArgb(32, 0x00, 0x00, 0x00),
        PauseAmber: Color.FromArgb(255, 0x9D, 0x5D, 0x00));

    private static readonly Palette DarkPalette = new(
        IsDark: true,
        TextPrimary: Color.FromArgb(255, 0xFF, 0xFF, 0xFF),
        TextSecondary: Color.FromArgb(255, 0xC6, 0xCB, 0xD4),
        TextTertiary: Color.FromArgb(255, 0x94, 0x9B, 0xA6),
        Accent: Color.FromArgb(255, 0x4C, 0xC2, 0xFF),
        OnAccent: Color.FromArgb(255, 0x0B, 0x19, 0x26),
        AccentSoftFill: Color.FromArgb(30, 0x4C, 0xC2, 0xFF),
        AccentSoftStroke: Color.FromArgb(78, 0x4C, 0xC2, 0xFF),
        AccentBar: Color.FromArgb(104, 0x4C, 0xC2, 0xFF),
        BentoFill: Color.FromArgb(255, 0x30, 0x34, 0x3C),        // #30343C
        BentoStroke: Color.FromArgb(26, 0xFF, 0xFF, 0xFF),       // rgba(255,255,255,0.10)
        MutedBentoFill: Color.FromArgb(140, 0x30, 0x34, 0x3C),
        MutedBentoStroke: Color.FromArgb(15, 0xFF, 0xFF, 0xFF),
        SegTrackFill: Color.FromArgb(255, 0x19, 0x1C, 0x22),
        SegTrackStroke: Color.FromArgb(24, 0xFF, 0xFF, 0xFF),
        Hairline: Color.FromArgb(22, 0xFF, 0xFF, 0xFF),
        GridLine: Color.FromArgb(24, 0xFF, 0xFF, 0xFF),
        GridStrong: Color.FromArgb(44, 0xFF, 0xFF, 0xFF),
        RingTrack: Color.FromArgb(26, 0xFF, 0xFF, 0xFF),
        KeycapFill: Color.FromArgb(255, 0x3D, 0x42, 0x4D),
        KeycapBorder: Color.FromArgb(48, 0xFF, 0xFF, 0xFF),
        KeycapShadow: Color.FromArgb(132, 0x00, 0x00, 0x00),
        KeyStroke: Color.FromArgb(38, 0xFF, 0xFF, 0xFF),
        PauseAmber: Color.FromArgb(255, 0xFC, 0xE1, 0x00));

    private static readonly Lock IconCacheGate = new();
    private static readonly Dictionary<string, CachedIconPixels> IconCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Queue<string> IconCacheOrder = new();

    // ═══════════════════════════════════════════════════════════════════════════
    // 公共入口：模块化 Bento 卡片数据渲染 & 降级卡片 & Picker 预览图
    // ═══════════════════════════════════════════════════════════════════════════

    public static WidgetModularCardData RenderCardData(
        WidgetSummaryDto summary,
        string definitionId,
        WidgetSize size,
        WidgetInstanceStateDto? state = null)
    {
        var normDef = FluentTimeWidgetProvider.NormalizeDefinitionId(definitionId);
        var viewMode = state is { ViewMode: 1 } ? 1 : 0;
        var data = new WidgetModularCardData();

        var daemon = summary.Daemon;
        if (!daemon.Running)
        {
            data.CanStart = true;
        }
        else if (daemon.Paused)
        {
            data.CanResume = true;
        }
        else
        {
            data.CanPause = true;
        }

        data.DaemonTip = BuildDaemonTooltip(summary);
        data.RefreshTip = NonEmpty(summary.Labels.RefreshAction, "Refresh");

        try
        {
            using var device = new CanvasDevice(forceSoftwareRenderer: true);

            switch (normDef)
            {
                case FluentTimeWidgetProvider.RingDefinitionId:
                    PopulateRingCard(device, summary, size, data);
                    break;
                case FluentTimeWidgetProvider.TrendsDefinitionId:
                    PopulateTrendsCard(device, summary, size, viewMode, data);
                    break;
                case FluentTimeWidgetProvider.InputDefinitionId:
                    PopulateInputCard(device, summary, size, viewMode, data);
                    break;
                default:
                    PopulateBarsCard(device, summary, size, data);
                    break;
            }
        }
        catch (Exception ex)
        {
            WidgetComServer.Log($"WidgetCanvasRenderer.RenderCardData failed (def={normDef}, size={size}): {ex}");
        }

        return data;
    }

    public static WidgetModularCardData RenderFallbackCardData(
        string definitionId,
        WidgetSize size,
        string? message,
        WidgetInstanceStateDto? state = null)
    {
        var normDef = FluentTimeWidgetProvider.NormalizeDefinitionId(definitionId);
        var msg = NonEmpty(message, "FluentTime");
        var fallbackSummary = new WidgetSummaryDto
        {
            DayOffset = state is not null ? Math.Clamp(state.DayOffset, -7, 0) : 0,
            IsToday = state is null || state.DayOffset == 0,
            DateLabel = "FluentTime",
            ScreenDurationText = "—",
            ScreenShortDurationText = "—",
            DeltaText = msg,
            Labels = new WidgetLabelsDto
            {
                AppTitle = "FluentTime",
                TodayHeading = msg,
                TodayShortHeading = "Today",
                YesterdayHeading = msg,
                YesterdayShortHeading = "Yday",
                EmptyTodayText = msg,
                RefreshAction = "Refresh",
                StartDaemonAction = "Start",
                ToggleDayTooltip = "Today / Yesterday",
                ToggleViewTooltip = "Switch view",
                AvgShortTab = "Avg",
                TotalShortTab = "Total",
                HeatmapShortTab = "Keys",
                HourlyShortTab = "24h",
                ViewAllLabel = "All",
            },
            Daemon = new DaemonStatusDto { Running = false },
        };

        return RenderCardData(fallbackSummary, normDef, size, state);
    }

    /// <summary>
    /// 渲染精确 300x304 物理像素的 Windows 11 小组件选择器预览图：
    /// 采用与真实小组件完全一致的 Phone Link 分层微渐变外卡 + FluentTime 顶部品牌栏 + 模块化 Medium (268x244) 悬浮 Bento 布局。
    /// </summary>
    public static byte[] RenderPickerPreviewPngBytes(
        WidgetSummaryDto summary,
        string definitionId,
        bool isDark,
        int viewMode = 0)
    {
        var normDef = FluentTimeWidgetProvider.NormalizeDefinitionId(definitionId);
        var state = new WidgetInstanceStateDto
        {
            DayOffset = summary.DayOffset,
            ViewMode = viewMode == 1 ? 1 : 0,
        };

        using var device = new CanvasDevice(forceSoftwareRenderer: true);
        var p = isDark ? DarkPalette : LightPalette;

        var (rgba, w, h) = RenderTargetToRgba(
            device,
            300f,
            304f,
            96f,
            ds =>
            {
                var topBg = isDark ? Color.FromArgb(255, 0x1F, 0x22, 0x28) : Color.FromArgb(255, 0xEE, 0xF2, 0xF8);
                var botBg = isDark ? Color.FromArgb(255, 0x26, 0x2A, 0x31) : Color.FromArgb(255, 0xF5, 0xF8, 0xFC);
                var cardStroke = isDark ? Color.FromArgb(30, 0xFF, 0xFF, 0xFF) : Color.FromArgb(22, 0x00, 0x00, 0x00);

                var stops = new CanvasGradientStop[]
                {
                    new() { Position = 0f, Color = topBg },
                    new() { Position = 1f, Color = botBg },
                };
                using var bgGrad = new CanvasLinearGradientBrush(ds, stops)
                {
                    StartPoint = new Vector2(0f, 0f),
                    EndPoint = new Vector2(0f, 304f),
                };

                var outerRect = new Rect(0.5, 0.5, 299.0, 303.0);
                ds.FillRoundedRectangle(outerRect, 12f, 12f, bgGrad);
                ds.DrawRoundedRectangle(outerRect, 12f, 12f, cardStroke, 1f);

                // 顶部 FluentTime 迷你品牌栏（y = 0..44，左右对称 16px）
                DrawFluentTimeMiniLogo(ds, 16f, 13f, 16f);
                DrawTextTrimmed(ds, NonEmpty(summary.Labels.AppTitle, "FluentTime"), 38f, 12.5f, 128f, 12f, FontWeights.SemiBold, p.TextPrimary);

                var rightTag = NonEmpty(summary.DateLabel, ResolveDayShortLabel(summary));
                DrawTextRight(ds, rightTag, 284f, 13.5f, 110f, 10.5f, FontWeights.Normal, p.TextSecondary);

                // 内嵌精确 268x244 模块化 Medium Bento 子块矩阵（x = 16, y = 44，底部留白 16px：44 + 244 + 16 = 304）
                DrawMediumModularComposite(ds, device, summary, normDef, state.ViewMode, 16f, 44f, p);
            });

        return WidgetPngCharts.EncodePngBytes(rgba, w, h, allowIndexedPalette: false);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 深链 URI 与语义化 Tooltip 构建器（与 @app-deeplink 严格对齐）
    // ═══════════════════════════════════════════════════════════════════════════

    private static string DayAmpParam(WidgetSummaryDto s) =>
        s.IsToday || string.IsNullOrWhiteSpace(s.Day) ? string.Empty : $"&day={Uri.EscapeDataString(s.Day)}";

    private static string DayQueryParam(WidgetSummaryDto s) =>
        s.IsToday || string.IsNullOrWhiteSpace(s.Day) ? string.Empty : $"?day={Uri.EscapeDataString(s.Day)}";

    private static string BuildDonutDeepLink(WidgetSummaryDto s) =>
        s.IsToday || string.IsNullOrWhiteSpace(s.Day)
            ? "fluenttime://open/home"
            : $"fluenttime://open/screen?mode=day&day={Uri.EscapeDataString(s.Day)}";

    private static string BuildScreenDayDeepLink(WidgetSummaryDto s) =>
        $"fluenttime://open/screen?mode=day{DayAmpParam(s)}";

    private static string BuildCategoriesOverviewDeepLink(WidgetSummaryDto s) =>
        $"fluenttime://open/screen?mode=day{DayAmpParam(s)}&group=category";

    private static string BuildCategoryChipDeepLink(WidgetSummaryDto s, WidgetCategoryRowDto cat) =>
        string.IsNullOrWhiteSpace(cat.Label)
            ? BuildCategoriesOverviewDeepLink(s)
            : $"fluenttime://open/screen?mode=day{DayAmpParam(s)}&group=category&q={Uri.EscapeDataString(cat.Label)}";

    private static string BuildAppDeepLink(WidgetSummaryDto s, WidgetAppRowDto app) =>
        app.AppId > 0
            ? $"fluenttime://open/app/{app.AppId}{DayQueryParam(s)}"
            : BuildScreenDayDeepLink(s);

    private static string BuildKeyboardDeepLink(WidgetSummaryDto s) =>
        $"fluenttime://open/keyboard{DayQueryParam(s)}";

    private static string BuildAppTooltip(WidgetAppRowDto app)
    {
        var name = NonEmpty(app.Name, "App");
        var dur = NonEmpty(app.DurationText, NonEmpty(app.ShortDurationText, "0m"));
        return string.IsNullOrWhiteSpace(app.CategoryLabel)
            ? $"{name} · {dur} ({app.SharePercent}%)"
            : $"{name} · {app.CategoryLabel} · {dur} ({app.SharePercent}%)";
    }

    private static string BuildCategoryTooltip(WidgetCategoryRowDto cat)
    {
        var lbl = NonEmpty(cat.Label, "Category");
        var dur = NonEmpty(cat.DurationText, NonEmpty(cat.ShortDurationText, "0m"));
        return $"{lbl} · {dur} ({cat.SharePercent}%)";
    }

    private static string BuildScreenOverviewTooltip(WidgetSummaryDto s)
    {
        var heading = s.IsToday
            ? NonEmpty(s.Labels.TodayHeading, "Today")
            : NonEmpty(s.Labels.YesterdayHeading, NonEmpty(s.DateLabel, "Yesterday"));
        var dur = NonEmpty(s.ScreenDurationText, NonEmpty(s.ScreenShortDurationText, "0m"));
        return string.IsNullOrWhiteSpace(s.DeltaText)
            ? $"{heading}: {dur}"
            : $"{heading}: {dur} ({s.DeltaText})";
    }

    private static string BuildDayToggleTooltip(WidgetSummaryDto s)
    {
        var baseTip = NonEmpty(s.Labels.ToggleDayTooltip, "Switch Today / Yesterday");
        return string.IsNullOrWhiteSpace(s.DateLabel) ? baseTip : $"{baseTip} ({s.DateLabel})";
    }

    private static string BuildDaemonTooltip(WidgetSummaryDto s)
    {
        var d = s.Daemon;
        var l = s.Labels;
        if (!d.Running)
        {
            return $"{NonEmpty(l.StatusOfflineShort, "Offline")} · {NonEmpty(l.StartDaemonAction, "Start")}";
        }
        if (d.Paused)
        {
            var status = !string.IsNullOrWhiteSpace(d.PauseStatusText) ? d.PauseStatusText : NonEmpty(l.StatusPausedShort, "Paused");
            return $"{status} · {NonEmpty(l.ResumeAction, "Resume")}";
        }
        var live = NonEmpty(l.StatusRecordingShort, "Live");
        var pause = NonEmpty(l.PauseAction, "Pause");
        return string.IsNullOrWhiteSpace(s.UpdatedAtLabel)
            ? $"{live} · {pause}"
            : $"{live} ({s.UpdatedAtLabel}) · {pause}";
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 1. FluentTimeRing 模块化子块装配 (Small 268x90 | Medium 268x244 | Large 268x396)
    // ═══════════════════════════════════════════════════════════════════════════

    private static void PopulateRingCard(
        CanvasDevice device,
        WidgetSummaryDto s,
        WidgetSize size,
        WidgetModularCardData data)
    {
        var labels = s.Labels;
        var shortHero = NonEmpty(s.ScreenShortDurationText, NonEmpty(s.ScreenDurationText, "0m"));
        var dayShort = ResolveDayShortLabel(s);
        var todayTab = NonEmpty(labels.TodayShortHeading, "Today");
        var ydayTab = NonEmpty(labels.YesterdayShortHeading, "Yday");
        data.DayTip = BuildDayToggleTooltip(s);

        var donutUrl = BuildDonutDeepLink(s);
        var donutTip = BuildScreenOverviewTooltip(s);
        var catsUrl = BuildCategoriesOverviewDeepLink(s);
        var catsTip = s.Categories.Count > 0
            ? $"{NonEmpty(labels.CategoriesHeading, "Categories")}: {BuildCategoryTooltip(s.Categories[0])}"
            : NonEmpty(labels.CategoriesHeading, "Categories");

        if (size == WidgetSize.Small)
        {
            // Left Donut Bento 90x90 + Right (116x22 day + 26x22 daemon + 22x22 refresh, 2 x 172x30 App pills)
            (data.HeroLight, data.HeroDark) = RenderPair(device, 90f, 90f, (ds, p) =>
                DrawDonutBentoBlock(ds, device, s.Categories, 90f, 90f, donutDiameter: 76f, thickness: 8.8f, shortHero, dayShort, rx: 10f, p));
            data.HeroUrl = donutUrl;
            data.HeroTip = donutTip;

            var compactDayText = !string.IsNullOrWhiteSpace(s.DateLabel)
                ? $"{s.DateLabel} · {dayShort}"
                : dayShort;
            (data.DayLight, data.DayDark) = RenderPair(device, 116f, 22f, (ds, p) =>
                DrawCompactSwitchPill(ds, 116f, 22f, compactDayText, highlighted: !s.IsToday, p));
            (data.DaemonLight, data.DaemonDark) = RenderPair(device, 26f, 22f, (ds, p) =>
                DrawDaemonIconPill(ds, 26f, 22f, s.Daemon, p));
            (data.RefreshLight, data.RefreshDark) = RenderPair(device, 22f, 22f, (ds, p) =>
                DrawRefreshIconPill(ds, 22f, 22f, p));

            (string Light, string Dark)? emptyPill = null;
            for (var i = 0; i < 2; i++)
            {
                if (i < s.TopApps.Count)
                {
                    var app = s.TopApps[i];
                    var (al, ad) = RenderPair(device, 172f, 30f, (ds, p) =>
                        DrawRingSmallAppPill(ds, device, app, 172f, 30f, p));
                    data.SetItemSlot(i, true, al, ad, BuildAppDeepLink(s, app), BuildAppTooltip(app));
                }
                else
                {
                    emptyPill ??= RenderPair(device, 172f, 30f, (ds, p) =>
                        DrawEmptyPlaceholderBento(ds, 172f, 30f, 7.5f, i == 0 ? NonEmpty(labels.EmptyTodayText, "—") : "—", p));
                    data.SetItemSlot(i, false, emptyPill.Value.Light, emptyPill.Value.Dark, BuildScreenDayDeepLink(s), "FluentTime");
                }
            }
            return;
        }

        // Medium & Large shared Top micro-bar: 88x22 [今日|昨日] + 146x22 [Daemon] + 24x22 [↻]
        (data.DayLight, data.DayDark) = RenderPair(device, 88f, 22f, (ds, p) =>
            DrawSegmentedTogglePill(ds, 88f, 22f, todayTab, ydayTab, activeIndex: s.IsToday ? 0 : 1, p));
        (data.DaemonLight, data.DaemonDark) = RenderPair(device, 146f, 22f, (ds, p) =>
            DrawDaemonStatusPill(ds, 146f, 22f, s, compact: false, p));
        (data.RefreshLight, data.RefreshDark) = RenderPair(device, 24f, 22f, (ds, p) =>
            DrawRefreshIconPill(ds, 24f, 22f, p));

        if (size == WidgetSize.Medium)
        {
            // Overview row 97px: Donut 104x97 + 6 + Categories 158x97
            (data.HeroLight, data.HeroDark) = RenderPair(device, 104f, 97f, (ds, p) =>
                DrawDonutBentoBlock(ds, device, s.Categories, 104f, 97f, donutDiameter: 83f, thickness: 9.5f, shortHero, dayShort, rx: 10f, p));
            data.HeroUrl = donutUrl;
            data.HeroTip = donutTip;

            (data.SubHeroLight, data.SubHeroDark) = RenderPair(device, 158f, 97f, (ds, p) =>
                DrawRingCategoriesBentoBlock(ds, s, 158f, 97f, p));
            data.SubHeroUrl = catsUrl;
            data.SubHeroTip = catsTip;

            // 3 individual App Bento rows (268x35)
            (string Light, string Dark)? emptyRow = null;
            for (var i = 0; i < 3; i++)
            {
                if (i < s.TopApps.Count)
                {
                    var app = s.TopApps[i];
                    var (al, ad) = RenderPair(device, 268f, 35f, (ds, p) =>
                        DrawRingMediumAppRowBento(ds, device, app, 268f, 35f, p));
                    data.SetItemSlot(i, true, al, ad, BuildAppDeepLink(s, app), BuildAppTooltip(app));
                }
                else
                {
                    emptyRow ??= RenderPair(device, 268f, 35f, (ds, p) =>
                        DrawEmptyPlaceholderBento(ds, 268f, 35f, 8f, i == 0 ? NonEmpty(labels.EmptyTodayText, "—") : "—", p));
                    data.SetItemSlot(i, false, emptyRow.Value.Light, emptyRow.Value.Dark, BuildScreenDayDeepLink(s), "FluentTime");
                }
            }
            return;
        }

        // Large (268x396)
        {
            // Overview row 104px: Donut 110x104 + 6 + Categories 152x104
            (data.HeroLight, data.HeroDark) = RenderPair(device, 110f, 104f, (ds, p) =>
                DrawDonutBentoBlock(ds, device, s.Categories, 110f, 104f, donutDiameter: 88f, thickness: 10f, shortHero, dayShort, rx: 10f, p));
            data.HeroUrl = donutUrl;
            data.HeroTip = donutTip;

            (data.SubHeroLight, data.SubHeroDark) = RenderPair(device, 152f, 104f, (ds, p) =>
                DrawRingCategoriesBentoBlock(ds, s, 152f, 104f, p));
            data.SubHeroUrl = catsUrl;
            data.SubHeroTip = catsTip;

            // 3 individual KPI Bento cards (86x46)
            var activeCountStr = Math.Max(s.ActiveAppCount, s.TopApps.Count).ToString(CultureInfo.InvariantCulture);
            var activeLbl = NonEmpty(labels.ActiveAppsLabel, "Apps");
            (data.Kpi0Light, data.Kpi0Dark) = RenderPair(device, 86f, 46f, (ds, p) =>
                DrawKpiBentoBlock(ds, 86f, 46f, activeLbl, activeCountStr, useAccentValue: false, dotColorIndex: null, p));
            data.Kpi0Url = BuildScreenDayDeepLink(s);
            data.Kpi0Tip = $"{activeLbl}: {activeCountStr}";

            var topCatLbl = NonEmpty(labels.TopCategoryLabel, "Category");
            var topCatVal = s.Categories.Count > 0
                ? $"{NonEmpty(s.Categories[0].Label, "—")} {s.Categories[0].SharePercent}%"
                : "—";
            int? topCatColor = s.Categories.Count > 0 ? s.Categories[0].ColorIndex : null;
            (data.Kpi1Light, data.Kpi1Dark) = RenderPair(device, 86f, 46f, (ds, p) =>
                DrawKpiBentoBlock(ds, 86f, 46f, topCatLbl, topCatVal, useAccentValue: false, dotColorIndex: topCatColor, p));
            data.Kpi1Url = s.Categories.Count > 0 ? BuildCategoryChipDeepLink(s, s.Categories[0]) : catsUrl;
            data.Kpi1Tip = s.Categories.Count > 0 ? BuildCategoryTooltip(s.Categories[0]) : topCatLbl;

            var longestLbl = NonEmpty(labels.LongestAppLabel, "Top");
            var longestVal = s.TopApps.Count > 0 ? NonEmpty(s.TopApps[0].Name, "—") : "—";
            (data.Kpi2Light, data.Kpi2Dark) = RenderPair(device, 86f, 46f, (ds, p) =>
                DrawKpiBentoBlock(ds, 86f, 46f, longestLbl, longestVal, useAccentValue: false, dotColorIndex: null, p));
            data.Kpi2Url = s.TopApps.Count > 0 ? BuildAppDeepLink(s, s.TopApps[0]) : BuildScreenDayDeepLink(s);
            data.Kpi2Tip = s.TopApps.Count > 0 ? BuildAppTooltip(s.TopApps[0]) : longestLbl;

            // Section header bar (268x18): 常用应用 · 全部 ›
            var secLeft = NonEmpty(labels.TopAppsHeading, "Top apps");
            var secRight = $"{NonEmpty(labels.ViewAllLabel, "All")} ›";
            (data.SecLight, data.SecDark) = RenderPair(device, 268f, 18f, (ds, p) =>
                DrawSectionStripBento(ds, 268f, 18f, secLeft, secRight, accentRight: true, p));
            data.SecUrl = BuildScreenDayDeepLink(s);
            data.SecTip = $"{secLeft} · {NonEmpty(labels.ViewAllLabel, "All")}";

            // 2x3 Grid of 6 individual App Bento tiles (131x58)
            PopulateAppTileGrid(device, s, data, count: 6, tileW: 131f, tileH: 58f, tallProgressLayout: true);
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 2. FluentTimeBars 模块化子块装配 (Small 268x90 | Medium 268x244 | Large 268x396)
    // ═══════════════════════════════════════════════════════════════════════════

    private static void PopulateBarsCard(
        CanvasDevice device,
        WidgetSummaryDto s,
        WidgetSize size,
        WidgetModularCardData data)
    {
        var labels = s.Labels;
        var dayShort = ResolveDayShortLabel(s);
        var todayTab = NonEmpty(labels.TodayShortHeading, "Today");
        var ydayTab = NonEmpty(labels.YesterdayShortHeading, "Yday");
        data.DayTip = BuildDayToggleTooltip(s);

        var screenDayUrl = BuildScreenDayDeepLink(s);
        var screenDayTip = BuildScreenOverviewTooltip(s);

        if (size == WidgetSize.Small)
        {
            // Left 160x90 Hero+15h Stacked Bars Bento + Right (50x20 day + 22x20 daemon + 22x20 refresh + 3 x 102x20 App mini pills)
            (data.HeroLight, data.HeroDark) = RenderPair(device, 160f, 90f, (ds, p) =>
                DrawBarsHeroChartBento(ds, s, 160f, 90f, small15hMode: true, largeMode: false, p));
            data.HeroUrl = screenDayUrl;
            data.HeroTip = screenDayTip;

            (data.DayLight, data.DayDark) = RenderPair(device, 50f, 20f, (ds, p) =>
                DrawCompactSwitchPill(ds, 50f, 20f, dayShort, highlighted: !s.IsToday, p));
            (data.DaemonLight, data.DaemonDark) = RenderPair(device, 22f, 20f, (ds, p) =>
                DrawDaemonIconPill(ds, 22f, 20f, s.Daemon, p));
            (data.RefreshLight, data.RefreshDark) = RenderPair(device, 22f, 20f, (ds, p) =>
                DrawRefreshIconPill(ds, 22f, 20f, p));

            (string Light, string Dark)? emptyMini = null;
            for (var i = 0; i < 3; i++)
            {
                if (i < s.TopApps.Count)
                {
                    var app = s.TopApps[i];
                    var (al, ad) = RenderPair(device, 102f, 20f, (ds, p) =>
                        DrawBarsSmallMiniAppPill(ds, device, app, 102f, 20f, p));
                    data.SetItemSlot(i, true, al, ad, BuildAppDeepLink(s, app), BuildAppTooltip(app));
                }
                else
                {
                    emptyMini ??= RenderPair(device, 102f, 20f, (ds, p) =>
                        DrawEmptyPlaceholderBento(ds, 102f, 20f, 6f, "—", p));
                    data.SetItemSlot(i, false, emptyMini.Value.Light, emptyMini.Value.Dark, screenDayUrl, "FluentTime");
                }
            }
            return;
        }

        // Medium & Large Top micro-bar: 88x22 + 146x22 + 24x22
        (data.DayLight, data.DayDark) = RenderPair(device, 88f, 22f, (ds, p) =>
            DrawSegmentedTogglePill(ds, 88f, 22f, todayTab, ydayTab, activeIndex: s.IsToday ? 0 : 1, p));
        (data.DaemonLight, data.DaemonDark) = RenderPair(device, 146f, 22f, (ds, p) =>
            DrawDaemonStatusPill(ds, 146f, 22f, s, compact: false, p));
        (data.RefreshLight, data.RefreshDark) = RenderPair(device, 24f, 22f, (ds, p) =>
            DrawRefreshIconPill(ds, 24f, 22f, p));

        if (size == WidgetSize.Medium)
        {
            // Hero + 24h Stacked Bars Bento (268x86)
            (data.HeroLight, data.HeroDark) = RenderPair(device, 268f, 86f, (ds, p) =>
                DrawBarsHeroChartBento(ds, s, 268f, 86f, small15hMode: false, largeMode: false, p));
            data.HeroUrl = screenDayUrl;
            data.HeroTip = screenDayTip;

            // 3 individual Category Bento chips (86x36)
            PopulateCategoryChipsRow(device, s, data, chipW: 86f, chipH: 36f, withProgressBar: false);

            // 2x2 Grid of 4 individual App Bento tiles (131x40)
            PopulateAppTileGrid(device, s, data, count: 4, tileW: 131f, tileH: 40f, tallProgressLayout: false);
            return;
        }

        // Large (268x396)
        {
            // Hero + 24h Stacked Bars Bento (268x130)
            (data.HeroLight, data.HeroDark) = RenderPair(device, 268f, 130f, (ds, p) =>
                DrawBarsHeroChartBento(ds, s, 268f, 130f, small15hMode: false, largeMode: true, p));
            data.HeroUrl = screenDayUrl;
            data.HeroTip = screenDayTip;

            // 3 individual Category Bento chips (86x42)
            PopulateCategoryChipsRow(device, s, data, chipW: 86f, chipH: 42f, withProgressBar: true);

            // 2x3 Grid of 6 individual App Bento tiles (131x58)
            PopulateAppTileGrid(device, s, data, count: 6, tileW: 131f, tileH: 58f, tallProgressLayout: true);
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 3. FluentTimeTrends 模块化子块装配 (Small 268x90 | Medium 268x244 | Large 268x396)
    // ═══════════════════════════════════════════════════════════════════════════

    private static void PopulateTrendsCard(
        CanvasDevice device,
        WidgetSummaryDto s,
        WidgetSize size,
        int viewMode,
        WidgetModularCardData data)
    {
        var labels = s.Labels;
        var trends = s.Trends;
        var avgTab = NonEmpty(labels.AvgShortTab, "Avg");
        var totalTab = NonEmpty(labels.TotalShortTab, "Total");
        var avgShort = NonEmpty(trends.DailyAvgShortText, NonEmpty(trends.DailyAvgText, "0m"));
        var totalVal = NonEmpty(trends.WeekTotalText, avgShort);
        var activeHeroVal = viewMode == 1 ? totalVal : avgShort;
        var activeHeroLbl = viewMode == 1 ? totalTab : NonEmpty(labels.DailyAvgLabel, avgTab);
        var secondaryMeta = viewMode == 1
            ? $"{avgTab} {avgShort}"
            : $"{totalTab} {totalVal}";

        var weekDelta = !string.IsNullOrWhiteSpace(trends.WeekDeltaText) ? trends.WeekDeltaText! : "—";
        var streakText = NonEmpty(trends.StreakText, "0d");

        data.ViewTip = $"{NonEmpty(labels.ToggleViewTooltip, "Switch view")} ({avgTab}: {avgShort} / {totalTab}: {totalVal})";

        const string weekUrl = "fluenttime://open/screen?mode=week";
        const string reportsUrl = "fluenttime://open/reports?kind=week";
        const string achievementsUrl = "fluenttime://open/achievements";
        const string monthUrl = "fluenttime://open/screen?mode=month";
        const string weekCatsUrl = "fluenttime://open/screen?mode=week&group=category";

        var weekTip = $"{NonEmpty(labels.TrendHeading, "7-day trend")}: {avgTab} {avgShort} · {totalTab} {totalVal}";
        var heatTip = $"{NonEmpty(labels.Heatmap28dHeading, "28 days")}: {NonEmpty(trends.TotalDaysText, streakText)}";

        if (size == WidgetSize.Small)
        {
            (data.ViewLight, data.ViewDark) = RenderPair(device, 186f, 22f, (ds, p) =>
                DrawTrendsSmallToggleValuePill(ds, 186f, 22f, avgTab, totalTab, viewMode, activeHeroVal, p));
            (data.DaemonLight, data.DaemonDark) = RenderPair(device, 50f, 22f, (ds, p) =>
                DrawDaemonStatusPill(ds, 50f, 22f, s, compact: true, p));
            (data.RefreshLight, data.RefreshDark) = RenderPair(device, 22f, 22f, (ds, p) =>
                DrawRefreshIconPill(ds, 22f, 22f, p));

            (data.HeroLight, data.HeroDark) = RenderPair(device, 268f, 64f, (ds, p) =>
                DrawTrends7dBentoBlock(ds, s, 268f, 64f, showHeader: false, rightMeta: string.Empty, p));
            data.HeroUrl = weekUrl;
            data.HeroTip = weekTip;
            return;
        }

        // Medium & Large Top micro-bar: 92x22 [日均|总计] + 142x22 [Daemon] + 24x22 [↻]
        (data.ViewLight, data.ViewDark) = RenderPair(device, 92f, 22f, (ds, p) =>
            DrawSegmentedTogglePill(ds, 92f, 22f, avgTab, totalTab, activeIndex: viewMode, p));
        (data.DaemonLight, data.DaemonDark) = RenderPair(device, 142f, 22f, (ds, p) =>
            DrawDaemonStatusPill(ds, 142f, 22f, s, compact: false, p));
        (data.RefreshLight, data.RefreshDark) = RenderPair(device, 24f, 22f, (ds, p) =>
            DrawRefreshIconPill(ds, 24f, 22f, p));

        var kpiH = size == WidgetSize.Large ? 46f : 42f;
        (data.Kpi0Light, data.Kpi0Dark) = RenderPair(device, 86f, kpiH, (ds, p) =>
            DrawKpiBentoBlock(ds, 86f, kpiH, activeHeroLbl, activeHeroVal, useAccentValue: true, dotColorIndex: null, p));
        data.Kpi0Url = weekUrl;
        data.Kpi0Tip = $"{activeHeroLbl}: {activeHeroVal}";

        var vsLbl = NonEmpty(labels.VsLastWeekLabel, "vs last week");
        (data.Kpi1Light, data.Kpi1Dark) = RenderPair(device, 86f, kpiH, (ds, p) =>
            DrawKpiBentoBlock(ds, 86f, kpiH, vsLbl, weekDelta, useAccentValue: false, dotColorIndex: null, p));
        data.Kpi1Url = reportsUrl;
        data.Kpi1Tip = $"{vsLbl}: {weekDelta}";

        var streakLbl = NonEmpty(labels.StreakLabel, "Streak");
        (data.Kpi2Light, data.Kpi2Dark) = RenderPair(device, 86f, kpiH, (ds, p) =>
            DrawKpiBentoBlock(ds, 86f, kpiH, streakLbl, streakText, useAccentValue: true, dotColorIndex: null, p));
        data.Kpi2Url = achievementsUrl;
        data.Kpi2Tip = $"{streakLbl}: {streakText}";

        var peakPart = !string.IsNullOrWhiteSpace(trends.PeakHourLabel)
            ? $"{secondaryMeta} · {NonEmpty(labels.PeakHourLabel, "Peak")} {trends.PeakHourLabel}"
            : secondaryMeta;

        if (size == WidgetSize.Medium)
        {
            (data.HeroLight, data.HeroDark) = RenderPair(device, 268f, 76f, (ds, p) =>
                DrawTrends7dBentoBlock(ds, s, 268f, 76f, showHeader: true, rightMeta: secondaryMeta, p));
            data.HeroUrl = weekUrl;
            data.HeroTip = weekTip;

            (data.SubHeroLight, data.SubHeroDark) = RenderPair(device, 268f, 89f, (ds, p) =>
                DrawTrendsHeatmap28dBentoBlock(ds, s, 268f, 89f, showLegendFooter: false, p));
            data.SubHeroUrl = monthUrl;
            data.SubHeroTip = heatTip;
            return;
        }

        // Large (268x396)
        (data.HeroLight, data.HeroDark) = RenderPair(device, 268f, 102f, (ds, p) =>
            DrawTrends7dBentoBlock(ds, s, 268f, 102f, showHeader: true, rightMeta: peakPart, p));
        data.HeroUrl = weekUrl;
        data.HeroTip = weekTip;

        (data.SubHeroLight, data.SubHeroDark) = RenderPair(device, 268f, 142f, (ds, p) =>
            DrawTrendsHeatmap28dBentoBlock(ds, s, 268f, 142f, showLegendFooter: true, p));
        data.SubHeroUrl = monthUrl;
        data.SubHeroTip = heatTip;

        (data.ExtraLight, data.ExtraDark) = RenderPair(device, 268f, 60f, (ds, p) =>
            DrawTrendsCategoriesBentoBlock(ds, s, 268f, 60f, p));
        data.ExtraUrl = weekCatsUrl;
        data.ExtraTip = NonEmpty(labels.WeekCategoriesHeading, NonEmpty(labels.CategoriesHeading, "Categories"));
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 4. FluentTimeInput 模块化子块装配 (Small 268x90 | Medium 268x244 | Large 268x396)
    // ═══════════════════════════════════════════════════════════════════════════

    private static void PopulateInputCard(
        CanvasDevice device,
        WidgetSummaryDto s,
        WidgetSize size,
        int viewMode,
        WidgetModularCardData data)
    {
        var labels = s.Labels;
        var input = s.Input;
        var kb = s.Keyboard;

        var dayShort = ResolveDayShortLabel(s);
        var todayTab = NonEmpty(labels.TodayShortHeading, "Today");
        var ydayTab = NonEmpty(labels.YesterdayShortHeading, "Yday");
        var hourlyTab = NonEmpty(labels.HourlyShortTab, "24h");
        var heatTab = NonEmpty(labels.HeatmapShortTab, "Keys");

        data.DayTip = BuildDayToggleTooltip(s);
        data.ViewTip = NonEmpty(labels.ToggleViewTooltip, "Switch chart view");

        var kbUrl = BuildKeyboardDeepLink(s);
        var keysLbl = NonEmpty(labels.KeysLabel, "Keys");
        var clicksLbl = NonEmpty(labels.ClicksLabel, "Clicks");
        var mouseLbl = NonEmpty(labels.MouseLabel, "Mouse");
        var keysVal = NonEmpty(input.KeysText, "0");
        var clicksVal = NonEmpty(input.ClicksText, "0");
        var mouseVal = NonEmpty(input.MouseDistanceText, "0 m");

        if (size == WidgetSize.Small)
        {
            (data.Kpi0Light, data.Kpi0Dark) = RenderPair(device, 86f, 38f, (ds, p) =>
                DrawKpiBentoBlock(ds, 86f, 38f, keysLbl, keysVal, useAccentValue: true, dotColorIndex: null, p));
            data.Kpi0Url = kbUrl;
            data.Kpi0Tip = $"{keysLbl}: {keysVal}";

            (data.Kpi1Light, data.Kpi1Dark) = RenderPair(device, 86f, 38f, (ds, p) =>
                DrawKpiBentoBlock(ds, 86f, 38f, clicksLbl, clicksVal, useAccentValue: false, dotColorIndex: null, p));
            data.Kpi1Url = kbUrl;
            data.Kpi1Tip = $"{clicksLbl}: {clicksVal}";

            (data.Kpi2Light, data.Kpi2Dark) = RenderPair(device, 86f, 38f, (ds, p) =>
                DrawKpiBentoBlock(ds, 86f, 38f, mouseLbl, mouseVal, useAccentValue: false, dotColorIndex: null, p));
            data.Kpi2Url = kbUrl;
            data.Kpi2Tip = $"{mouseLbl}: {mouseVal}";

            (data.HeroLight, data.HeroDark) = RenderPair(device, 214f, 48f, (ds, p) =>
                DrawInputSmallRhythmBento(ds, s, 214f, 48f, p));
            data.HeroUrl = kbUrl;
            data.HeroTip = $"{NonEmpty(labels.HourlyKeysHeading, "24h")}: {keysVal}";

            (data.DayLight, data.DayDark) = RenderPair(device, 50f, 22f, (ds, p) =>
                DrawCompactSwitchPill(ds, 50f, 22f, dayShort, highlighted: !s.IsToday, p));
            (data.DaemonLight, data.DaemonDark) = RenderPair(device, 24f, 22f, (ds, p) =>
                DrawDaemonIconPill(ds, 24f, 22f, s.Daemon, p));
            (data.RefreshLight, data.RefreshDark) = RenderPair(device, 24f, 22f, (ds, p) =>
                DrawRefreshIconPill(ds, 24f, 22f, p));
            return;
        }

        // Medium & Large shared Top micro-controls: 72x22 [今日|昨日] + 80x22 [View] + 80x22 [Daemon] + 24x22 [↻]
        (data.DayLight, data.DayDark) = RenderPair(device, 72f, 22f, (ds, p) =>
            DrawSegmentedTogglePill(ds, 72f, 22f, todayTab, ydayTab, activeIndex: s.IsToday ? 0 : 1, p));
        (data.DaemonLight, data.DaemonDark) = RenderPair(device, 80f, 22f, (ds, p) =>
            DrawDaemonStatusPill(ds, 80f, 22f, s, compact: true, p));
        (data.RefreshLight, data.RefreshDark) = RenderPair(device, 24f, 22f, (ds, p) =>
            DrawRefreshIconPill(ds, 24f, 22f, p));

        if (size == WidgetSize.Medium)
        {
            // Medium: ViewMode == 0 -> 分时 (24h Rhythm); ViewMode == 1 -> 热力 (61-key ANSI Heatmap)
            (data.ViewLight, data.ViewDark) = RenderPair(device, 80f, 22f, (ds, p) =>
                DrawSegmentedTogglePill(ds, 80f, 22f, hourlyTab, heatTab, activeIndex: viewMode, p));

            (data.Kpi0Light, data.Kpi0Dark) = RenderPair(device, 86f, 42f, (ds, p) =>
                DrawKpiBentoBlock(ds, 86f, 42f, keysLbl, keysVal, useAccentValue: true, dotColorIndex: null, p));
            data.Kpi0Url = kbUrl;
            data.Kpi0Tip = string.IsNullOrWhiteSpace(kb.KeysDeltaText) ? $"{keysLbl}: {keysVal}" : $"{keysLbl}: {keysVal} ({kb.KeysDeltaText})";

            (data.Kpi1Light, data.Kpi1Dark) = RenderPair(device, 86f, 42f, (ds, p) =>
                DrawKpiBentoBlock(ds, 86f, 42f, clicksLbl, clicksVal, useAccentValue: false, dotColorIndex: null, p));
            data.Kpi1Url = kbUrl;
            data.Kpi1Tip = $"{clicksLbl}: {clicksVal}";

            (data.Kpi2Light, data.Kpi2Dark) = RenderPair(device, 86f, 42f, (ds, p) =>
                DrawKpiBentoBlock(ds, 86f, 42f, mouseLbl, mouseVal, useAccentValue: false, dotColorIndex: null, p));
            data.Kpi2Url = kbUrl;
            data.Kpi2Tip = $"{mouseLbl}: {mouseVal}";

            var showHeatmap = viewMode == 1;
            (data.HeroLight, data.HeroDark) = RenderPair(device, 268f, 82f, (ds, p) =>
                DrawInputSwitchableChartBento(ds, s, 268f, 82f, showHeatmap, tallFooter: false, p));
            data.HeroUrl = kbUrl;
            data.HeroTip = showHeatmap
                ? $"{NonEmpty(labels.KeyHeatmapHeading, "Key heatmap")} · {NonEmpty(labels.PrivacyKeysNote, keysVal)}"
                : $"{NonEmpty(labels.HourlyKeysHeading, "24h keystrokes")} · {NonEmpty(kb.PeakHourText, keysVal)}";

            PopulateShortcutTileGrid(device, s, data, count: 4, tileW: 131f, tileH: 39f, kbUrl);
            return;
        }

        // Large (268x396): ViewMode == 0 -> 热力 (full 61-key Heatmap); ViewMode == 1 -> 分时 (tall 24h Rhythm)
        {
            (data.ViewLight, data.ViewDark) = RenderPair(device, 80f, 22f, (ds, p) =>
                DrawSegmentedTogglePill(ds, 80f, 22f, heatTab, hourlyTab, activeIndex: viewMode, p));

            // Split Telemetry Row (52px): Left Keys Hero 104x52 + Right 4-Metric Mouse 158x52
            (data.Kpi0Light, data.Kpi0Dark) = RenderPair(device, 104f, 52f, (ds, p) =>
                DrawInputKeysHeroBento(ds, s, 104f, 52f, p));
            data.Kpi0Url = kbUrl;
            data.Kpi0Tip = string.IsNullOrWhiteSpace(kb.KeysDeltaText) ? $"{keysLbl}: {keysVal}" : $"{keysLbl}: {keysVal} ({kb.KeysDeltaText})";

            (data.Kpi1Light, data.Kpi1Dark) = RenderPair(device, 158f, 52f, (ds, p) =>
                DrawInputMouseQuadBento(ds, s, 158f, 52f, p));
            data.Kpi1Url = kbUrl;
            data.Kpi1Tip = $"{NonEmpty(labels.LclickLabel, "L")} {kb.LclickText} · {NonEmpty(labels.RclickLabel, "R")} {kb.RclickText} · {NonEmpty(labels.ScrollLabel, "Scroll")} {kb.ScrollText} · {mouseLbl} {mouseVal}";

            var showHeatmap = viewMode == 0;
            (data.HeroLight, data.HeroDark) = RenderPair(device, 268f, 146f, (ds, p) =>
                DrawInputSwitchableChartBento(ds, s, 268f, 146f, showHeatmap, tallFooter: true, p));
            data.HeroUrl = kbUrl;
            data.HeroTip = showHeatmap
                ? $"{NonEmpty(labels.KeyHeatmapHeading, "Key heatmap")} · {NonEmpty(labels.PrivacyKeysNote, keysVal)}"
                : $"{NonEmpty(labels.HourlyKeysHeading, "24h keystrokes")} · {NonEmpty(kb.PeakHourText, keysVal)}";

            // Section header bar (268x18): 常用快捷键 · 仅计频次 ›
            var scLeft = NonEmpty(labels.ShortcutsHeading, "Top shortcuts");
            var scRight = string.IsNullOrWhiteSpace(labels.PrivacyKeysNote)
                ? $"{NonEmpty(labels.ViewAllLabel, "All")} ›"
                : $"{labels.PrivacyKeysNote} ›";
            (data.SecLight, data.SecDark) = RenderPair(device, 268f, 18f, (ds, p) =>
                DrawSectionStripBento(ds, 268f, 18f, scLeft, scRight, accentRight: false, p));
            data.SecUrl = kbUrl;
            data.SecTip = scLeft;

            PopulateShortcutTileGrid(device, s, data, count: 6, tileW: 131f, tileH: 42f, kbUrl);
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // Picker Preview 模块化 Medium (268x244) 1:1 合成绘制
    // ═══════════════════════════════════════════════════════════════════════════

    private static void DrawMediumModularComposite(
        CanvasDrawingSession ds,
        CanvasDevice device,
        WidgetSummaryDto s,
        string normDef,
        int viewMode,
        float ox,
        float oy,
        Palette p)
    {
        var labels = s.Labels;
        var todayTab = NonEmpty(labels.TodayShortHeading, "Today");
        var ydayTab = NonEmpty(labels.YesterdayShortHeading, "Yday");
        var dayShort = ResolveDayShortLabel(s);
        var shortHero = NonEmpty(s.ScreenShortDurationText, NonEmpty(s.ScreenDurationText, "0m"));

        static void At(CanvasDrawingSession session, float x, float y, Action<CanvasDrawingSession> body)
        {
            var prev = session.Transform;
            session.Transform = Matrix3x2.CreateTranslation(x, y) * prev;
            try { body(session); }
            finally { session.Transform = prev; }
        }

        if (normDef == FluentTimeWidgetProvider.RingDefinitionId)
        {
            At(ds, ox, oy, d => DrawSegmentedTogglePill(d, 88f, 22f, todayTab, ydayTab, s.IsToday ? 0 : 1, p));
            At(ds, ox + 94f, oy, d => DrawDaemonStatusPill(d, 146f, 22f, s, compact: false, p));
            At(ds, ox + 244f, oy, d => DrawRefreshIconPill(d, 24f, 22f, p));

            At(ds, ox, oy + 27f, d => DrawDonutBentoBlock(d, device, s.Categories, 104f, 97f, 83f, 9.5f, shortHero, dayShort, 10f, p));
            At(ds, ox + 110f, oy + 27f, d => DrawRingCategoriesBentoBlock(d, s, 158f, 97f, p));

            for (var i = 0; i < 3; i++)
            {
                var ry = oy + 129f + i * 40f;
                var idx = i;
                if (idx < s.TopApps.Count)
                {
                    At(ds, ox, ry, d => DrawRingMediumAppRowBento(d, device, s.TopApps[idx], 268f, 35f, p));
                }
                else
                {
                    At(ds, ox, ry, d => DrawEmptyPlaceholderBento(d, 268f, 35f, 8f, "—", p));
                }
            }
            return;
        }

        if (normDef == FluentTimeWidgetProvider.TrendsDefinitionId)
        {
            var avgTab = NonEmpty(labels.AvgShortTab, "Avg");
            var totalTab = NonEmpty(labels.TotalShortTab, "Total");
            var avgShort = NonEmpty(s.Trends.DailyAvgShortText, NonEmpty(s.Trends.DailyAvgText, "0m"));
            var totalVal = NonEmpty(s.Trends.WeekTotalText, avgShort);
            var activeVal = viewMode == 1 ? totalVal : avgShort;
            var activeLbl = viewMode == 1 ? totalTab : NonEmpty(labels.DailyAvgLabel, avgTab);
            var secMeta = viewMode == 1 ? $"{avgTab} {avgShort}" : $"{totalTab} {totalVal}";
            var weekDelta = !string.IsNullOrWhiteSpace(s.Trends.WeekDeltaText) ? s.Trends.WeekDeltaText! : "—";
            var streakText = NonEmpty(s.Trends.StreakText, "0d");

            At(ds, ox, oy, d => DrawSegmentedTogglePill(d, 92f, 22f, avgTab, totalTab, viewMode, p));
            At(ds, ox + 98f, oy, d => DrawDaemonStatusPill(d, 142f, 22f, s, compact: false, p));
            At(ds, ox + 244f, oy, d => DrawRefreshIconPill(d, 24f, 22f, p));

            At(ds, ox, oy + 27f, d => DrawKpiBentoBlock(d, 86f, 42f, activeLbl, activeVal, true, null, p));
            At(ds, ox + 91f, oy + 27f, d => DrawKpiBentoBlock(d, 86f, 42f, NonEmpty(labels.VsLastWeekLabel, "vs last week"), weekDelta, false, null, p));
            At(ds, ox + 182f, oy + 27f, d => DrawKpiBentoBlock(d, 86f, 42f, NonEmpty(labels.StreakLabel, "Streak"), streakText, true, null, p));

            At(ds, ox, oy + 74f, d => DrawTrends7dBentoBlock(d, s, 268f, 76f, showHeader: true, rightMeta: secMeta, p));
            At(ds, ox, oy + 155f, d => DrawTrendsHeatmap28dBentoBlock(d, s, 268f, 89f, showLegendFooter: false, p));
            return;
        }

        if (normDef == FluentTimeWidgetProvider.InputDefinitionId)
        {
            var hourlyTab = NonEmpty(labels.HourlyShortTab, "24h");
            var heatTab = NonEmpty(labels.HeatmapShortTab, "Keys");

            At(ds, ox, oy, d => DrawSegmentedTogglePill(d, 72f, 22f, todayTab, ydayTab, s.IsToday ? 0 : 1, p));
            At(ds, ox + 76f, oy, d => DrawSegmentedTogglePill(d, 80f, 22f, hourlyTab, heatTab, viewMode, p));
            At(ds, ox + 160f, oy, d => DrawDaemonStatusPill(d, 80f, 22f, s, compact: true, p));
            At(ds, ox + 244f, oy, d => DrawRefreshIconPill(d, 24f, 22f, p));

            At(ds, ox, oy + 27f, d => DrawKpiBentoBlock(d, 86f, 42f, NonEmpty(labels.KeysLabel, "Keys"), NonEmpty(s.Input.KeysText, "0"), true, null, p));
            At(ds, ox + 91f, oy + 27f, d => DrawKpiBentoBlock(d, 86f, 42f, NonEmpty(labels.ClicksLabel, "Clicks"), NonEmpty(s.Input.ClicksText, "0"), false, null, p));
            At(ds, ox + 182f, oy + 27f, d => DrawKpiBentoBlock(d, 86f, 42f, NonEmpty(labels.MouseLabel, "Mouse"), NonEmpty(s.Input.MouseDistanceText, "0 m"), false, null, p));

            At(ds, ox, oy + 74f, d => DrawInputSwitchableChartBento(d, s, 268f, 82f, showHeatmap: viewMode == 1, tallFooter: false, p));

            for (var i = 0; i < 4; i++)
            {
                var cx = ox + (i % 2) * 137f;
                var cy = oy + 161f + (i / 2) * 44f;
                var idx = i;
                if (idx < s.Keyboard.TopShortcuts.Count)
                {
                    At(ds, cx, cy, d => DrawShortcutKeycapTileBento(d, s.Keyboard.TopShortcuts[idx], 131f, 39f, p));
                }
                else
                {
                    At(ds, cx, cy, d => DrawEmptyPlaceholderBento(d, 131f, 39f, 8f, "—", p));
                }
            }
            return;
        }

        // Default: FluentTimeBars Medium (268x244)
        {
            At(ds, ox, oy, d => DrawSegmentedTogglePill(d, 88f, 22f, todayTab, ydayTab, s.IsToday ? 0 : 1, p));
            At(ds, ox + 94f, oy, d => DrawDaemonStatusPill(d, 146f, 22f, s, compact: false, p));
            At(ds, ox + 244f, oy, d => DrawRefreshIconPill(d, 24f, 22f, p));

            At(ds, ox, oy + 27f, d => DrawBarsHeroChartBento(d, s, 268f, 86f, small15hMode: false, largeMode: false, p));

            for (var c = 0; c < 3; c++)
            {
                var cx = ox + c * 91f;
                var idx = c;
                if (idx < s.Categories.Count)
                {
                    At(ds, cx, oy + 118f, d => DrawCategoryChipBento(d, s.Categories[idx], 86f, 36f, withProgressBar: false, p));
                }
                else
                {
                    At(ds, cx, oy + 118f, d => DrawEmptyPlaceholderBento(d, 86f, 36f, 8f, "—", p));
                }
            }

            for (var i = 0; i < 4; i++)
            {
                var cx = ox + (i % 2) * 137f;
                var cy = oy + 159f + (i / 2) * 45f;
                var idx = i;
                if (idx < s.TopApps.Count)
                {
                    At(ds, cx, cy, d => DrawAppGridTileBento(d, device, s.TopApps[idx], 131f, 40f, tallProgressLayout: false, p));
                }
                else
                {
                    At(ds, cx, cy, d => DrawEmptyPlaceholderBento(d, 131f, 40f, 8f, "—", p));
                }
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 批量网格填充辅助（空槽位安全降级）
    // ═══════════════════════════════════════════════════════════════════════════

    private static void PopulateCategoryChipsRow(
        CanvasDevice device,
        WidgetSummaryDto s,
        WidgetModularCardData data,
        float chipW,
        float chipH,
        bool withProgressBar)
    {
        var fallbackUrl = BuildCategoriesOverviewDeepLink(s);
        (string Light, string Dark)? emptyChip = null;

        for (var i = 0; i < 3; i++)
        {
            if (i < s.Categories.Count)
            {
                var cat = s.Categories[i];
                var (cl, cd) = RenderPair(device, chipW, chipH, (ds, p) =>
                    DrawCategoryChipBento(ds, cat, chipW, chipH, withProgressBar, p));
                data.SetCategorySlot(i, true, cl, cd, BuildCategoryChipDeepLink(s, cat), BuildCategoryTooltip(cat));
            }
            else
            {
                emptyChip ??= RenderPair(device, chipW, chipH, (ds, p) =>
                    DrawEmptyPlaceholderBento(ds, chipW, chipH, 8f, "—", p));
                data.SetCategorySlot(i, false, emptyChip.Value.Light, emptyChip.Value.Dark, fallbackUrl, "FluentTime");
            }
        }
    }

    private static void PopulateAppTileGrid(
        CanvasDevice device,
        WidgetSummaryDto s,
        WidgetModularCardData data,
        int count,
        float tileW,
        float tileH,
        bool tallProgressLayout)
    {
        var fallbackUrl = BuildScreenDayDeepLink(s);
        var rx = tallProgressLayout ? 8.5f : 8f;
        (string Light, string Dark)? emptyTile = null;
        (string Light, string Dark)? firstEmptyTile = null;

        for (var i = 0; i < count; i++)
        {
            if (i < s.TopApps.Count)
            {
                var app = s.TopApps[i];
                var (al, ad) = RenderPair(device, tileW, tileH, (ds, p) =>
                    DrawAppGridTileBento(ds, device, app, tileW, tileH, tallProgressLayout, p));
                data.SetItemSlot(i, true, al, ad, BuildAppDeepLink(s, app), BuildAppTooltip(app));
            }
            else if (i == 0 && s.TopApps.Count == 0)
            {
                firstEmptyTile ??= RenderPair(device, tileW, tileH, (ds, p) =>
                    DrawEmptyPlaceholderBento(ds, tileW, tileH, rx, NonEmpty(s.Labels.EmptyTodayText, "—"), p));
                data.SetItemSlot(i, false, firstEmptyTile.Value.Light, firstEmptyTile.Value.Dark, fallbackUrl, "FluentTime");
            }
            else
            {
                emptyTile ??= RenderPair(device, tileW, tileH, (ds, p) =>
                    DrawEmptyPlaceholderBento(ds, tileW, tileH, rx, "—", p));
                data.SetItemSlot(i, false, emptyTile.Value.Light, emptyTile.Value.Dark, fallbackUrl, "FluentTime");
            }
        }
    }

    private static void PopulateShortcutTileGrid(
        CanvasDevice device,
        WidgetSummaryDto s,
        WidgetModularCardData data,
        int count,
        float tileW,
        float tileH,
        string kbUrl)
    {
        var list = s.Keyboard.TopShortcuts;
        (string Light, string Dark)? emptyTile = null;
        (string Light, string Dark)? firstEmptyTile = null;

        for (var i = 0; i < count; i++)
        {
            if (i < list.Count)
            {
                var sc = list[i];
                var (sl, sd) = RenderPair(device, tileW, tileH, (ds, p) =>
                    DrawShortcutKeycapTileBento(ds, sc, tileW, tileH, p));
                var tip = $"{NonEmpty(sc.Combo, "Shortcut")} · {NonEmpty(sc.CountText, sc.Count.ToString(CultureInfo.InvariantCulture))}";
                data.SetItemSlot(i, true, sl, sd, kbUrl, tip);
            }
            else if (i == 0 && list.Count == 0)
            {
                firstEmptyTile ??= RenderPair(device, tileW, tileH, (ds, p) =>
                    DrawEmptyPlaceholderBento(ds, tileW, tileH, 8f, NonEmpty(s.Labels.EmptyTodayText, "—"), p));
                data.SetItemSlot(i, false, firstEmptyTile.Value.Light, firstEmptyTile.Value.Dark, kbUrl, "FluentTime");
            }
            else
            {
                emptyTile ??= RenderPair(device, tileW, tileH, (ds, p) =>
                    DrawEmptyPlaceholderBento(ds, tileW, tileH, 8f, "—", p));
                data.SetItemSlot(i, false, emptyTile.Value.Light, emptyTile.Value.Dark, kbUrl, "FluentTime");
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 微交互胶囊控件（分段拨杆、紧凑切换胶囊、守护状态控制、矢量刷新按钮）
    // ═══════════════════════════════════════════════════════════════════════════

    private static void DrawSegmentedTogglePill(
        CanvasDrawingSession ds,
        float w,
        float h,
        string tab0,
        string tab1,
        int activeIndex,
        Palette p)
    {
        const float rx = 6.5f;
        var trackRect = new Rect(0.4, 0.4, Math.Max(1.0, w - 0.8), Math.Max(1.0, h - 0.8));
        ds.FillRoundedRectangle(trackRect, rx, rx, p.SegTrackFill);
        ds.DrawRoundedRectangle(trackRect, rx, rx, p.SegTrackStroke, 0.75f);

        const float inset = 2f;
        var halfW = (w - inset * 2f) * 0.5f;
        var thumbH = Math.Max(2f, h - inset * 2f);
        var thumbX = activeIndex == 1 ? (inset + halfW) : inset;

        ds.FillRoundedRectangle(new Rect(thumbX, inset, halfW, thumbH), 5f, 5f, p.Accent);

        var maxTabW = halfW - 3f;
        var font0 = FitFontSize(ds, tab0, maxTabW, 9.6f, 7.8f, activeIndex == 0 ? FontWeights.SemiBold : FontWeights.Medium);
        var font1 = FitFontSize(ds, tab1, maxTabW, 9.6f, 7.8f, activeIndex == 1 ? FontWeights.SemiBold : FontWeights.Medium);

        DrawTextCentered(
            ds,
            tab0,
            inset + halfW * 0.5f,
            h * 0.5f,
            maxTabW,
            font0,
            activeIndex == 0 ? FontWeights.SemiBold : FontWeights.Medium,
            activeIndex == 0 ? p.OnAccent : p.TextSecondary);

        DrawTextCentered(
            ds,
            tab1,
            inset + halfW * 1.5f,
            h * 0.5f,
            maxTabW,
            font1,
            activeIndex == 1 ? FontWeights.SemiBold : FontWeights.Medium,
            activeIndex == 1 ? p.OnAccent : p.TextSecondary);
    }

    private static void DrawTrendsSmallToggleValuePill(
        CanvasDrawingSession ds,
        float w,
        float h,
        string avgTab,
        string totalTab,
        int viewMode,
        string heroVal,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, 6.5f, p);

        // Left 78px mini segmented switch
        const float segW = 78f;
        const float segInsetY = 2f;
        var segH = h - segInsetY * 2f;
        var trackRect = new Rect(2.0, segInsetY, segW, segH);
        ds.FillRoundedRectangle(trackRect, 4.8f, 4.8f, p.SegTrackFill);

        var halfW = (segW - 2f) * 0.5f;
        var thumbX = viewMode == 1 ? (3f + halfW) : 3f;
        ds.FillRoundedRectangle(new Rect(thumbX, segInsetY + 1f, halfW, segH - 2f), 4f, 4f, p.Accent);

        var f0 = FitFontSize(ds, avgTab, halfW - 2f, 8.8f, 7.4f, FontWeights.SemiBold);
        var f1 = FitFontSize(ds, totalTab, halfW - 2f, 8.8f, 7.4f, FontWeights.SemiBold);
        DrawTextCentered(ds, avgTab, 3f + halfW * 0.5f, h * 0.5f, halfW - 2f, f0, viewMode == 0 ? FontWeights.SemiBold : FontWeights.Medium, viewMode == 0 ? p.OnAccent : p.TextSecondary);
        DrawTextCentered(ds, totalTab, 3f + halfW * 1.5f, h * 0.5f, halfW - 2f, f1, viewMode == 1 ? FontWeights.SemiBold : FontWeights.Medium, viewMode == 1 ? p.OnAccent : p.TextSecondary);

        // Right bold active hero value
        var valX = segW + 7f;
        var valMaxW = Math.Max(40f, w - valX - 7f);
        var valFont = FitFontSize(ds, heroVal, valMaxW, 11.8f, 9.2f, FontWeights.SemiBold);
        DrawTextCentered(ds, heroVal, valX + valMaxW * 0.5f, h * 0.5f, valMaxW, valFont, FontWeights.SemiBold, p.TextPrimary);
    }

    private static void DrawCompactSwitchPill(
        CanvasDrawingSession ds,
        float w,
        float h,
        string label,
        bool highlighted,
        Palette p)
    {
        const float rx = 6f;
        if (highlighted)
        {
            var rect = new Rect(0.4, 0.4, Math.Max(1.0, w - 0.8), Math.Max(1.0, h - 0.8));
            ds.FillRoundedRectangle(rect, rx, rx, p.BentoFill);
            ds.FillRoundedRectangle(rect, rx, rx, p.AccentSoftFill);
            ds.DrawRoundedRectangle(rect, rx, rx, p.AccentSoftStroke, 0.85f);
        }
        else
        {
            DrawElevatedBentoSurface(ds, 0f, 0f, w, h, rx, p);
        }

        // Right crisp vector swap icon ⇄
        var iconCx = w - 9.5f;
        var cy = h * 0.5f;
        DrawSwapArrowsGlyph(ds, iconCx, cy, 4.2f, p.Accent);

        var textMaxW = Math.Max(18f, w - 20f);
        var fontSize = FitFontSize(ds, label, textMaxW, 9.5f, 7.8f, FontWeights.SemiBold);
        DrawTextCentered(
            ds,
            label,
            4.5f + textMaxW * 0.5f,
            cy,
            textMaxW,
            fontSize,
            FontWeights.SemiBold,
            highlighted ? p.Accent : p.TextPrimary);
    }

    private static void DrawDaemonStatusPill(
        CanvasDrawingSession ds,
        float w,
        float h,
        WidgetSummaryDto s,
        bool compact,
        Palette p)
    {
        var daemon = s.Daemon;
        var labels = s.Labels;
        const float rx = 6.5f;
        var cy = h * 0.5f;

        if (!daemon.Running)
        {
            var rect = new Rect(0.4, 0.4, Math.Max(1.0, w - 0.8), Math.Max(1.0, h - 0.8));
            ds.FillRoundedRectangle(rect, rx, rx, p.BentoFill);
            ds.FillRoundedRectangle(rect, rx, rx, p.AccentSoftFill);
            ds.DrawRoundedRectangle(rect, rx, rx, p.AccentSoftStroke, 0.85f);

            var txt = compact
                ? NonEmpty(labels.StartDaemonAction, NonEmpty(labels.StatusOfflineShort, "Start"))
                : $"{NonEmpty(labels.StatusOfflineShort, "Offline")} · {NonEmpty(labels.StartDaemonAction, "Start")}";
            DrawPlayTriangleGlyph(ds, 10.5f, cy, 3.6f, p.Accent);
            DrawTextTrimmed(ds, txt, 17.5f, (h - 14f) * 0.5f - 0.5f, Math.Max(20f, w - 22f), 9.4f, FontWeights.SemiBold, p.TextPrimary);
            return;
        }

        if (daemon.Paused)
        {
            var rect = new Rect(0.4, 0.4, Math.Max(1.0, w - 0.8), Math.Max(1.0, h - 0.8));
            var amberFill = Color.FromArgb(p.IsDark ? (byte)34 : (byte)24, p.PauseAmber.R, p.PauseAmber.G, p.PauseAmber.B);
            var amberStroke = Color.FromArgb(p.IsDark ? (byte)96 : (byte)78, p.PauseAmber.R, p.PauseAmber.G, p.PauseAmber.B);
            ds.FillRoundedRectangle(rect, rx, rx, p.BentoFill);
            ds.FillRoundedRectangle(rect, rx, rx, amberFill);
            ds.DrawRoundedRectangle(rect, rx, rx, amberStroke, 0.85f);

            var txt = compact
                ? NonEmpty(labels.ResumeAction, NonEmpty(labels.StatusPausedShort, "Resume"))
                : $"{NonEmpty(labels.StatusPausedShort, "Paused")} · {NonEmpty(labels.ResumeAction, "Resume")}";
            DrawPlayTriangleGlyph(ds, 10.5f, cy, 3.6f, p.PauseAmber);
            DrawTextTrimmed(ds, txt, 17.5f, (h - 14f) * 0.5f - 0.5f, Math.Max(20f, w - 22f), 9.4f, FontWeights.SemiBold, p.TextPrimary);
            return;
        }

        // Running & recording
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, rx, p);
        var liveShort = NonEmpty(labels.StatusRecordingShort, "Live");
        var liveText = (!compact && !string.IsNullOrWhiteSpace(s.UpdatedAtLabel))
            ? $"{liveShort} · {s.UpdatedAtLabel}"
            : liveShort;

        var dotX = compact ? 9f : 10.5f;
        ds.FillCircle(dotX, cy, 4.4f, p.AccentSoftFill);
        ds.FillCircle(dotX, cy, 2.5f, p.Accent);

        if (!compact && w >= 120f)
        {
            // Right subtle pause bars hint
            DrawPauseBarsGlyph(ds, w - 10.5f, cy, 3.4f, p.TextTertiary);
            DrawTextTrimmed(ds, liveText, dotX + 7.5f, (h - 14f) * 0.5f - 0.5f, Math.Max(30f, w - dotX - 24f), 9.5f, FontWeights.Medium, p.TextSecondary);
        }
        else
        {
            var maxW = Math.Max(18f, w - dotX - 9f);
            var fit = FitFontSize(ds, liveText, maxW, 9.2f, 7.6f, FontWeights.Medium);
            DrawTextTrimmed(ds, liveText, dotX + 6f, (h - fit * 1.45f) * 0.5f, maxW, fit, FontWeights.Medium, p.TextSecondary);
        }
    }

    private static void DrawDaemonIconPill(
        CanvasDrawingSession ds,
        float w,
        float h,
        DaemonStatusDto daemon,
        Palette p)
    {
        const float rx = 6f;
        var cx = w * 0.5f;
        var cy = h * 0.5f;

        if (!daemon.Running)
        {
            var rect = new Rect(0.4, 0.4, Math.Max(1.0, w - 0.8), Math.Max(1.0, h - 0.8));
            ds.FillRoundedRectangle(rect, rx, rx, p.BentoFill);
            ds.FillRoundedRectangle(rect, rx, rx, p.AccentSoftFill);
            ds.DrawRoundedRectangle(rect, rx, rx, p.AccentSoftStroke, 0.85f);
            DrawPlayTriangleGlyph(ds, cx + 0.5f, cy, 4.0f, p.Accent);
            return;
        }

        if (daemon.Paused)
        {
            var rect = new Rect(0.4, 0.4, Math.Max(1.0, w - 0.8), Math.Max(1.0, h - 0.8));
            var amberFill = Color.FromArgb(p.IsDark ? (byte)36 : (byte)26, p.PauseAmber.R, p.PauseAmber.G, p.PauseAmber.B);
            var amberStroke = Color.FromArgb(p.IsDark ? (byte)96 : (byte)78, p.PauseAmber.R, p.PauseAmber.G, p.PauseAmber.B);
            ds.FillRoundedRectangle(rect, rx, rx, p.BentoFill);
            ds.FillRoundedRectangle(rect, rx, rx, amberFill);
            ds.DrawRoundedRectangle(rect, rx, rx, amberStroke, 0.85f);
            DrawPlayTriangleGlyph(ds, cx + 0.5f, cy, 4.0f, p.PauseAmber);
            return;
        }

        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, rx, p);
        DrawPauseBarsGlyph(ds, cx - 1.5f, cy, 3.8f, p.TextSecondary);
        ds.FillCircle(w - 5.2f, 5.2f, 2.0f, p.Accent);
    }

    private static void DrawRefreshIconPill(
        CanvasDrawingSession ds,
        float w,
        float h,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, 6f, p);
        var cx = w * 0.5f;
        var cy = h * 0.5f;
        const float r = 4.6f;

        // Crisp 290-degree circular arc + arrowhead
        const float startA = -MathF.PI * 0.30f;
        const float endA = startA + MathF.PI * 1.58f;
        using var pb = new CanvasPathBuilder(ds);
        var p0 = new Vector2(cx + MathF.Cos(startA) * r, cy + MathF.Sin(startA) * r);
        var p1 = new Vector2(cx + MathF.Cos(endA) * r, cy + MathF.Sin(endA) * r);
        pb.BeginFigure(p0);
        pb.AddArc(p1, r, r, 0f, CanvasSweepDirection.Clockwise, CanvasArcSize.Large);
        pb.EndFigure(CanvasFigureLoop.Open);
        using var arcGeom = CanvasGeometry.CreatePath(pb);
        using var roundStroke = new CanvasStrokeStyle
        {
            StartCap = CanvasCapStyle.Round,
            EndCap = CanvasCapStyle.Round,
            LineJoin = CanvasLineJoin.Round,
        };
        ds.DrawGeometry(arcGeom, p.TextSecondary, 1.35f, roundStroke);

        // Arrowhead at startA pointing clockwise (tangent = (-sin, cos) -> reversed or at p1 pointing tangent (-sin(endA), cos(endA)))
        var tangent = new Vector2(-MathF.Sin(endA), MathF.Cos(endA));
        var normal = new Vector2(-tangent.Y, tangent.X);
        var tip = p1 + tangent * 1.7f;
        var baseCenter = p1 - tangent * 1.7f;
        using var headPb = new CanvasPathBuilder(ds);
        headPb.BeginFigure(tip);
        headPb.AddLine(baseCenter + normal * 2.3f);
        headPb.AddLine(baseCenter - normal * 2.3f);
        headPb.EndFigure(CanvasFigureLoop.Closed);
        using var headGeom = CanvasGeometry.CreatePath(headPb);
        ds.FillGeometry(headGeom, p.TextSecondary);
    }

    private static void DrawPlayTriangleGlyph(CanvasDrawingSession ds, float cx, float cy, float size, Color color)
    {
        using var pb = new CanvasPathBuilder(ds);
        pb.BeginFigure(cx - size * 0.65f, cy - size * 0.88f);
        pb.AddLine(cx + size * 0.90f, cy);
        pb.AddLine(cx - size * 0.65f, cy + size * 0.88f);
        pb.EndFigure(CanvasFigureLoop.Closed);
        using var geom = CanvasGeometry.CreatePath(pb);
        ds.FillGeometry(geom, color);
    }

    private static void DrawPauseBarsGlyph(CanvasDrawingSession ds, float cx, float cy, float halfH, Color color)
    {
        var barH = halfH * 2f;
        ds.FillRoundedRectangle(new Rect(cx - 2.9, cy - halfH, 1.9, barH), 0.8f, 0.8f, color);
        ds.FillRoundedRectangle(new Rect(cx + 1.0, cy - halfH, 1.9, barH), 0.8f, 0.8f, color);
    }

    private static void DrawSwapArrowsGlyph(CanvasDrawingSession ds, float cx, float cy, float halfW, Color color)
    {
        using var roundStroke = new CanvasStrokeStyle
        {
            StartCap = CanvasCapStyle.Round,
            EndCap = CanvasCapStyle.Round,
            LineJoin = CanvasLineJoin.Round,
        };

        // Top arrow ->
        var yTop = cy - 2.1f;
        ds.DrawLine(cx - halfW, yTop, cx + halfW, yTop, color, 1.15f, roundStroke);
        ds.DrawLine(cx + halfW - 1.9f, yTop - 1.6f, cx + halfW, yTop, color, 1.15f, roundStroke);
        ds.DrawLine(cx + halfW - 1.9f, yTop + 1.6f, cx + halfW, yTop, color, 1.15f, roundStroke);

        // Bottom arrow <-
        var yBot = cy + 2.1f;
        ds.DrawLine(cx + halfW, yBot, cx - halfW, yBot, color, 1.15f, roundStroke);
        ds.DrawLine(cx - halfW + 1.9f, yBot - 1.6f, cx - halfW, yBot, color, 1.15f, roundStroke);
        ds.DrawLine(cx - halfW + 1.9f, yBot + 1.6f, cx - halfW, yBot, color, 1.15f, roundStroke);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 悬浮 Bento 卡片子块具体绘制器
    // ═══════════════════════════════════════════════════════════════════════════

    private static void DrawElevatedBentoSurface(
        CanvasDrawingSession ds,
        float x,
        float y,
        float w,
        float h,
        float rx,
        Palette p)
    {
        if (w <= 1f || h <= 1f) return;
        var rect = new Rect(x + 0.4, y + 0.4, Math.Max(0.8, w - 0.8), Math.Max(0.8, h - 0.8));
        ds.FillRoundedRectangle(rect, rx, rx, p.BentoFill);
        ds.DrawRoundedRectangle(rect, rx, rx, p.BentoStroke, 0.8f);
    }

    private static void DrawEmptyPlaceholderBento(
        CanvasDrawingSession ds,
        float w,
        float h,
        float rx,
        string placeholderText,
        Palette p)
    {
        var rect = new Rect(0.4, 0.4, Math.Max(0.8, w - 0.8), Math.Max(0.8, h - 0.8));
        ds.FillRoundedRectangle(rect, rx, rx, p.MutedBentoFill);
        ds.DrawRoundedRectangle(rect, rx, rx, p.MutedBentoStroke, 0.7f);

        if (!string.IsNullOrWhiteSpace(placeholderText))
        {
            var fs = h <= 24f ? 9.0f : 10.0f;
            DrawTextCentered(ds, placeholderText, w * 0.5f, h * 0.5f, Math.Max(12f, w - 14f), fs, FontWeights.Normal, p.TextTertiary);
        }
    }

    private static void DrawSectionStripBento(
        CanvasDrawingSession ds,
        float w,
        float h,
        string leftTitle,
        string rightAction,
        bool accentRight,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, 5.5f, p);
        var rightW = Math.Min(w * 0.50f, MeasureTextWidth(ds, rightAction, 9.2f, FontWeights.SemiBold) + 4f);
        DrawTextRight(ds, rightAction, w - 8.5f, (h - 13.5f) * 0.5f - 0.4f, rightW, 9.2f, accentRight ? FontWeights.SemiBold : FontWeights.Normal, accentRight ? p.Accent : p.TextTertiary);
        DrawTextTrimmed(ds, leftTitle, 8.5f, (h - 13.8f) * 0.5f - 0.4f, Math.Max(40f, w - 17f - rightW - 6f), 9.5f, FontWeights.SemiBold, p.TextSecondary);
    }

    private static void DrawDonutBentoBlock(
        CanvasDrawingSession ds,
        CanvasDevice device,
        IReadOnlyList<WidgetCategoryRowDto> categories,
        float w,
        float h,
        float donutDiameter,
        float thickness,
        string centerPrimary,
        string centerSecondary,
        float rx,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, rx, p);
        var dx = (w - donutDiameter) * 0.5f;
        var dy = (h - donutDiameter) * 0.5f;
        DrawConcentricDonut(ds, device, categories, dx, dy, donutDiameter, thickness, centerPrimary, centerSecondary, p);
    }

    private static void DrawRingCategoriesBentoBlock(
        CanvasDrawingSession ds,
        WidgetSummaryDto s,
        float w,
        float h,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, 10f, p);

        // 顶部中性环比或分类标题（严格遵守红线 #5：中性文本色，绝不用红绿评判好坏）
        var topLine = !string.IsNullOrWhiteSpace(s.DeltaText)
            ? s.DeltaText!
            : NonEmpty(s.Labels.CategoriesHeading, NonEmpty(s.DateLabel, "FluentTime"));
        DrawTextTrimmed(ds, topLine, 10f, 7f, w - 20f, 9.5f, FontWeights.Normal, p.TextTertiary);

        var rowPitch = h >= 102f ? 17.5f : 16.2f;
        DrawCategoryLegendRows(ds, s.Categories, s.Labels.EmptyTodayText, 10f, 24.5f, w - 20f, maxRows: 4, rowPitch, p);
    }

    private static void DrawRingSmallAppPill(
        CanvasDrawingSession ds,
        CanvasDevice device,
        WidgetAppRowDto app,
        float w,
        float h,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, 7.5f, p);
        DrawAppIcon(ds, device, app.IconPath, app.Name, app.ColorIndex, 7f, (h - 18f) * 0.5f, 18f, 4.5f);

        var dur = NonEmpty(app.ShortDurationText, NonEmpty(app.DurationText, "0m"));
        var durW = Math.Min(56f, MeasureTextWidth(ds, dur, 10f, FontWeights.SemiBold) + 3f);
        DrawTextRight(ds, dur, w - 8f, 4.5f, durW, 10f, FontWeights.SemiBold, p.TextSecondary);
        DrawTextTrimmed(ds, NonEmpty(app.Name, "—"), 31f, 4.2f, Math.Max(32f, w - 39f - durW - 4f), 10.6f, FontWeights.Medium, p.TextPrimary);

        DrawProgressBar(ds, 31f, h - 5.8f, w - 39f, 2.4f, (float)app.Share, SeriesColor(app.CategoryColorIndex, p.IsDark), p.RingTrack);
    }

    private static void DrawRingMediumAppRowBento(
        CanvasDrawingSession ds,
        CanvasDevice device,
        WidgetAppRowDto app,
        float w,
        float h,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, 8f, p);
        DrawAppIcon(ds, device, app.IconPath, app.Name, app.ColorIndex, 9f, (h - 20f) * 0.5f, 20f, 5f);

        var dur = NonEmpty(app.ShortDurationText, NonEmpty(app.DurationText, "0m"));
        var rightTxt = $"{app.SharePercent}% · {dur}";
        var rightW = Math.Min(98f, MeasureTextWidth(ds, rightTxt, 10f, FontWeights.Normal) + 4f);
        DrawTextRight(ds, rightTxt, w - 10f, 5.2f, rightW, 10f, FontWeights.Normal, p.TextSecondary);
        DrawTextTrimmed(ds, NonEmpty(app.Name, "—"), 36f, 4.8f, Math.Max(48f, w - 46f - rightW - 6f), 11f, FontWeights.Medium, p.TextPrimary);

        DrawProgressBar(ds, 36f, h - 8.5f, w - 46f, 3.2f, (float)app.Share, SeriesColor(app.CategoryColorIndex, p.IsDark), p.RingTrack);
    }

    private static void DrawBarsHeroChartBento(
        CanvasDrawingSession ds,
        WidgetSummaryDto s,
        float w,
        float h,
        bool small15hMode,
        bool largeMode,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, 10f, p);
        var heroText = NonEmpty(s.ScreenDurationText, NonEmpty(s.ScreenShortDurationText, "0m"));

        if (small15hMode)
        {
            var dayTag = ResolveDayShortLabel(s);
            var tagW = Math.Min(36f, MeasureTextWidth(ds, dayTag, 8.8f, FontWeights.Medium) + 2f);
            DrawTextRight(ds, dayTag, w - 8f, 6.5f, tagW, 8.8f, FontWeights.Medium, !s.IsToday ? p.Accent : p.TextTertiary);
            DrawHeroFitted(ds, heroText, 8.5f, 4f, Math.Max(70f, w - 17f - tagW - 4f), preferredSize: 15.5f, minSize: 11.5f, FontWeights.SemiBold, p.TextPrimary, out _, out _);

            var startHour = PickActive15HourStart(s.HourlyBars);
            DrawHourlyStackedChart(
                ds,
                s.HourlyBars,
                s.Labels.HourTicks,
                x: 8f,
                y: 23.5f,
                width: w - 14f,
                height: h - 27f,
                startHour: startHour,
                hourCount: 15,
                compactAxisUnits: true,
                p);
            return;
        }

        if (!largeMode)
        {
            // Medium 268x86
            var rightMeta = !string.IsNullOrWhiteSpace(s.DeltaText)
                ? s.DeltaText!
                : NonEmpty(s.DateLabel, ResolveDayShortLabel(s));
            var rightMaxW = 118f;
            var measuredRightW = Math.Min(rightMaxW, MeasureTextWidth(ds, rightMeta, 9.6f, FontWeights.Normal) + 2f);
            DrawTextRight(ds, rightMeta, w - 10f, 8.5f, measuredRightW, 9.6f, FontWeights.Normal, p.TextTertiary);

            var heroMaxW = Math.Max(110f, w - 20f - measuredRightW - 6f);
            DrawHeroFitted(ds, heroText, 10f, 4.5f, heroMaxW, preferredSize: 17.5f, minSize: 13.5f, FontWeights.SemiBold, p.TextPrimary, out _, out _);

            DrawHourlyStackedChart(
                ds,
                s.HourlyBars,
                s.Labels.HourTicks,
                x: 10f,
                y: 26f,
                width: w - 18f,
                height: h - 29.5f,
                startHour: 0,
                hourCount: 24,
                compactAxisUnits: false,
                p);
            return;
        }

        // Large 268x130
        {
            var rightDate = NonEmpty(s.DateLabel, ResolveDayShortLabel(s));
            var dateW = Math.Min(96f, MeasureTextWidth(ds, rightDate, 10.2f, FontWeights.Medium) + 2f);
            DrawTextRight(ds, rightDate, w - 10f, 9.5f, dateW, 10.2f, FontWeights.Medium, !s.IsToday ? p.Accent : p.TextSecondary);

            var heroMaxW = Math.Max(132f, w - 20f - dateW - 6f);
            DrawHeroFitted(ds, heroText, 10f, 5f, heroMaxW, preferredSize: 20.5f, minSize: 15f, FontWeights.SemiBold, p.TextPrimary, out _, out _);

            var subDelta = !string.IsNullOrWhiteSpace(s.DeltaText)
                ? s.DeltaText!
                : FormatUpdatedMeta(ResolveStatusShort(s.Daemon, s.Labels), s.UpdatedAtLabel);
            DrawTextTrimmed(ds, subDelta, 10f, 29f, w - 20f, 9.8f, FontWeights.Normal, p.TextTertiary);

            DrawHourlyStackedChart(
                ds,
                s.HourlyBars,
                s.Labels.HourTicks,
                x: 10f,
                y: 44.5f,
                width: w - 18f,
                height: h - 49f,
                startHour: 0,
                hourCount: 24,
                compactAxisUnits: false,
                p);
        }
    }

    private static void DrawBarsSmallMiniAppPill(
        CanvasDrawingSession ds,
        CanvasDevice device,
        WidgetAppRowDto app,
        float w,
        float h,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, 6f, p);
        DrawAppIcon(ds, device, app.IconPath, app.Name, app.ColorIndex, 5f, (h - 13.5f) * 0.5f, 13.5f, 3.5f);

        // Right subtle category color pill indicator
        ds.FillRoundedRectangle(new Rect(w - 5.5, 5.0, 2.2, h - 10.0), 1.1f, 1.1f, SeriesColor(app.CategoryColorIndex, p.IsDark));

        var dur = NonEmpty(app.ShortDurationText, NonEmpty(app.DurationText, "0m"));
        var fit = FitFontSize(ds, dur, w - 28f, 9.6f, 8.0f, FontWeights.Medium);
        DrawTextTrimmed(ds, dur, 22f, (h - fit * 1.45f) * 0.5f, w - 29f, fit, FontWeights.Medium, p.TextPrimary);
    }

    private static void DrawCategoryChipBento(
        CanvasDrawingSession ds,
        WidgetCategoryRowDto cat,
        float w,
        float h,
        bool withProgressBar,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, 8f, p);
        var catCol = SeriesColor(cat.ColorIndex, p.IsDark);

        ds.FillCircle(9.5f, 10.2f, 2.7f, catCol);
        var pctTxt = $"{cat.SharePercent}%";
        var pctW = Math.Min(26f, MeasureTextWidth(ds, pctTxt, 8.6f, FontWeights.Normal) + 2f);
        DrawTextRight(ds, pctTxt, w - 7f, 4.5f, pctW, 8.6f, FontWeights.Normal, p.TextTertiary);
        DrawTextTrimmed(ds, NonEmpty(cat.Label, "—"), 15f, 4.2f, Math.Max(22f, w - 22f - pctW - 2f), 9.4f, FontWeights.SemiBold, catCol);

        var dur = NonEmpty(cat.ShortDurationText, NonEmpty(cat.DurationText, "0m"));
        DrawHeroFitted(ds, dur, 7.5f, 17.5f, w - 15f, preferredSize: 11.4f, minSize: 9.2f, FontWeights.SemiBold, p.TextPrimary, out _, out _);

        if (withProgressBar)
        {
            DrawProgressBar(ds, 7.5f, h - 6.2f, w - 15f, 2.4f, (float)cat.Share, catCol, p.RingTrack);
        }
    }

    private static void DrawAppGridTileBento(
        CanvasDrawingSession ds,
        CanvasDevice device,
        WidgetAppRowDto app,
        float w,
        float h,
        bool tallProgressLayout,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, tallProgressLayout ? 8.5f : 8f, p);

        if (!tallProgressLayout)
        {
            // Medium 131x40 compact tile
            DrawAppIcon(ds, device, app.IconPath, app.Name, app.ColorIndex, 8f, (h - 22f) * 0.5f, 22f, 5.5f);
            var tx = 35f;
            var tw = Math.Max(32f, w - tx - 7f);
            DrawTextTrimmed(ds, NonEmpty(app.Name, "—"), tx, 6.2f, tw, 10.6f, FontWeights.Medium, p.TextPrimary);
            var dur = NonEmpty(app.ShortDurationText, NonEmpty(app.DurationText, "0m"));
            DrawTextTrimmed(ds, $"{dur} · {app.SharePercent}%", tx, 20.8f, tw, 9.5f, FontWeights.Normal, p.TextSecondary);
            return;
        }

        // Large 131x58 rich tile with category progress bar
        DrawAppIcon(ds, device, app.IconPath, app.Name, app.ColorIndex, 9f, 9f, 23f, 5.8f);
        var ltx = 37f;
        var ltw = Math.Max(32f, w - ltx - 8f);
        DrawTextTrimmed(ds, NonEmpty(app.Name, "—"), ltx, 7.5f, ltw, 10.8f, FontWeights.SemiBold, p.TextPrimary);
        var sub = $"{NonEmpty(app.ShortDurationText, NonEmpty(app.DurationText, "0m"))} · {app.SharePercent}%";
        DrawTextTrimmed(ds, sub, ltx, 22.2f, ltw, 9.6f, FontWeights.Normal, p.TextSecondary);

        DrawProgressBar(ds, 9f, h - 11.5f, w - 18f, 3.4f, (float)app.Share, SeriesColor(app.CategoryColorIndex, p.IsDark), p.RingTrack);
    }

    private static void DrawKpiBentoBlock(
        CanvasDrawingSession ds,
        float w,
        float h,
        string label,
        string value,
        bool useAccentValue,
        int? dotColorIndex,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, 8f, p);
        var topPad = h <= 39f ? 4.2f : h <= 43f ? 5.2f : 6.5f;
        var labelX = 8f;

        if (dotColorIndex.HasValue)
        {
            ds.FillCircle(10.2f, topPad + 6.2f, 2.5f, SeriesColor(dotColorIndex.Value, p.IsDark));
            labelX = 15.5f;
        }

        DrawTextTrimmed(ds, label, labelX, topPad, Math.Max(20f, w - labelX - 6f), 9.3f, FontWeights.Normal, p.TextTertiary);

        var valY = topPad + (h <= 39f ? 12.8f : 14.0f);
        var prefVal = h <= 39f ? 12.6f : h <= 43f ? 13.4f : 14.0f;
        var valCol = useAccentValue ? p.Accent : p.TextPrimary;
        DrawHeroFitted(ds, value, 8f, valY, w - 15f, preferredSize: prefVal, minSize: 9.8f, FontWeights.SemiBold, valCol, out _, out _);
    }

    private static void DrawTrends7dBentoBlock(
        CanvasDrawingSession ds,
        WidgetSummaryDto s,
        float w,
        float h,
        bool showHeader,
        string rightMeta,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, h <= 66f ? 9.5f : 9.5f, p);
        if (!showHeader)
        {
            DrawTrend7dChart(ds, s.Trend7d, s.Trends.AvgRatio, 8f, 4.5f, w - 16f, h - 8.5f, p);
            return;
        }

        DrawSectionHeaderRow(ds, NonEmpty(s.Labels.TrendHeading, "7-day trend"), rightMeta, 10f, 6.2f, w - 20f, p, rightMaxRatio: 0.56f);
        DrawTrend7dChart(ds, s.Trend7d, s.Trends.AvgRatio, 10f, 21.5f, w - 20f, h - 25.5f, p);
    }

    private static void DrawTrendsHeatmap28dBentoBlock(
        CanvasDrawingSession ds,
        WidgetSummaryDto s,
        float w,
        float h,
        bool showLegendFooter,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, 9.5f, p);
        var labels = s.Labels;
        var trends = s.Trends;
        var rightTxt = NonEmpty(trends.TotalDaysText, NonEmpty(trends.StreakText, string.Empty));
        DrawSectionHeaderRow(ds, NonEmpty(labels.Heatmap28dHeading, "28 days"), rightTxt, 10f, 5.8f, w - 20f, p);

        if (!showLegendFooter)
        {
            DrawHeatmap28dMatrix(ds, trends.Heatmap28d, s.Locale, s.Trend7d, 10f, 20.5f, w - 20f, h - 25f, p);
            return;
        }

        DrawHeatmap28dMatrix(ds, trends.Heatmap28d, s.Locale, s.Trend7d, 10f, 22.5f, w - 20f, h - 43f, p);
        var footY = h - 16.5f;
        DrawFiveLevelLegend(ds, 10f, footY, NonEmpty(labels.LessLabel, "Less"), NonEmpty(labels.MoreLabel, "More"), p);
        if (!string.IsNullOrWhiteSpace(trends.PeakHourLabel))
        {
            var peakMeta = $"{NonEmpty(labels.PeakHourLabel, "Peak")} {trends.PeakHourLabel}";
            DrawTextRight(ds, peakMeta, w - 10f, footY - 1.2f, 108f, 9.2f, FontWeights.Normal, p.TextTertiary);
        }
    }

    private static void DrawTrendsCategoriesBentoBlock(
        CanvasDrawingSession ds,
        WidgetSummaryDto s,
        float w,
        float h,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, 9.5f, p);
        var catRight = s.Categories.Count > 0
            ? $"{NonEmpty(s.Categories[0].Label, "—")} {s.Categories[0].SharePercent}%"
            : string.Empty;
        DrawSectionHeaderRow(ds, NonEmpty(s.Labels.WeekCategoriesHeading, NonEmpty(s.Labels.CategoriesHeading, "Categories")), catRight, 10f, 6f, w - 20f, p);
        DrawSegmentedProportionBar(ds, ds, s.Categories, 10f, 25f, w - 20f, 7.5f, p);
        DrawCategoryDotInlineRow(ds, s.Categories, s.Labels.EmptyTodayText, 10f, h - 20.5f, w - 20f, p);
    }

    private static void DrawInputSmallRhythmBento(
        CanvasDrawingSession ds,
        WidgetSummaryDto s,
        float w,
        float h,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, 8.5f, p);
        var kb = s.Keyboard;
        var rightMeta = !string.IsNullOrWhiteSpace(kb.KeysDeltaText)
            ? kb.KeysDeltaText!
            : NonEmpty(kb.PeakHourText, string.Empty);
        var rightW = string.IsNullOrWhiteSpace(rightMeta)
            ? 0f
            : Math.Min(w * 0.54f, MeasureTextWidth(ds, rightMeta, 8.8f, FontWeights.Normal) + 3f);
        if (rightW > 0f)
        {
            DrawTextRight(ds, rightMeta, w - 8f, 4.2f, rightW, 8.8f, FontWeights.Normal, p.TextTertiary);
        }
        DrawTextTrimmed(ds, NonEmpty(s.Labels.HourlyKeysHeading, "24h"), 8f, 4.2f, Math.Max(42f, w - 16f - rightW - 4f), 9f, FontWeights.SemiBold, p.TextSecondary);

        DrawKeystrokeHourlyChart(ds, kb.HourlyKeys, s.Labels.HourTicks, 7f, 18.5f, w - 14f, h - 22.5f, compactSparkline: true, p);
    }

    private static void DrawInputKeysHeroBento(
        CanvasDrawingSession ds,
        WidgetSummaryDto s,
        float w,
        float h,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, 9f, p);
        var labels = s.Labels;
        var keysLbl = NonEmpty(labels.KeysLabel, "Keys");
        var keysVal = NonEmpty(s.Input.KeysText, "0");
        var sub = !string.IsNullOrWhiteSpace(s.Keyboard.KeysDeltaText)
            ? s.Keyboard.KeysDeltaText!
            : ResolveDayShortLabel(s);

        DrawTextTrimmed(ds, keysLbl, 9f, 4.5f, w - 18f, 9.2f, FontWeights.Normal, p.TextTertiary);
        DrawHeroFitted(ds, keysVal, 9f, 16f, w - 18f, preferredSize: 16.5f, minSize: 11.5f, FontWeights.SemiBold, p.Accent, out _, out _);
        DrawTextTrimmed(ds, sub, 9f, 36.5f, w - 18f, 8.6f, FontWeights.Normal, p.TextSecondary);
    }

    private static void DrawInputMouseQuadBento(
        CanvasDrawingSession ds,
        WidgetSummaryDto s,
        float w,
        float h,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, 9f, p);
        var l = s.Labels;
        var kb = s.Keyboard;

        var midX = w * 0.5f;
        var midY = h * 0.5f;
        DrawHorizontalHairline(ds, 8f, w - 8f, midY, p.Hairline);
        DrawVerticalHairline(ds, midX, 6f, h - 6f, p.Hairline);

        DrawInlineTelemetryCell(ds, NonEmpty(l.LclickLabel, "L-Click"), NonEmpty(kb.LclickText, "0"), 7.5f, 4.5f, midX - 13f, p);
        DrawInlineTelemetryCell(ds, NonEmpty(l.RclickLabel, "R-Click"), NonEmpty(kb.RclickText, "0"), midX + 5.5f, 4.5f, midX - 13f, p);
        DrawInlineTelemetryCell(ds, NonEmpty(l.ScrollLabel, "Scroll"), NonEmpty(kb.ScrollText, "0"), 7.5f, midY + 4.5f, midX - 13f, p);
        DrawInlineTelemetryCell(ds, NonEmpty(l.MouseLabel, "Mouse"), NonEmpty(s.Input.MouseDistanceText, "0 m"), midX + 5.5f, midY + 4.5f, midX - 13f, p);
    }

    private static void DrawInlineTelemetryCell(
        CanvasDrawingSession ds,
        string label,
        string value,
        float x,
        float y,
        float w,
        Palette p)
    {
        var valW = Math.Min(w * 0.56f, MeasureTextWidth(ds, value, 9.8f, FontWeights.SemiBold) + 2f);
        DrawTextRight(ds, value, x + w, y, valW, 9.8f, FontWeights.SemiBold, p.TextPrimary);

        var lblMaxW = Math.Max(16f, w - valW - 2.5f);
        var lblFont = FitFontSize(ds, label, lblMaxW, 8.8f, 7.5f, FontWeights.Normal);
        DrawTextTrimmed(ds, label, x, y + 0.6f, lblMaxW, lblFont, FontWeights.Normal, p.TextTertiary);
    }

    private static void DrawInputSwitchableChartBento(
        CanvasDrawingSession ds,
        WidgetSummaryDto s,
        float w,
        float h,
        bool showHeatmap,
        bool tallFooter,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, tallFooter ? 10f : 9f, p);
        var labels = s.Labels;
        var kb = s.Keyboard;

        if (showHeatmap)
        {
            DrawTextTrimmed(ds, NonEmpty(labels.KeyHeatmapHeading, "Key heatmap"), 10f, 6f, 134f, 10f, FontWeights.SemiBold, p.TextSecondary);
            var legendW = MeasureFiveLevelLegendWidth(ds, NonEmpty(labels.LessLabel, "Less"), NonEmpty(labels.MoreLabel, "More"));
            DrawFiveLevelLegend(ds, w - 10f - legendW, 7.5f, NonEmpty(labels.LessLabel, "Less"), NonEmpty(labels.MoreLabel, "More"), p);

            var topY = tallFooter ? 25f : 21.5f;
            var plotH = tallFooter ? (h - 45f) : (h - 26.5f);
            DrawAnsi61KeyboardHeatmap(ds, kb.AnsiHeatLevels, 10f, topY, w - 20f, plotH, p);
        }
        else
        {
            var rightPeak = NonEmpty(kb.PeakHourText, string.Empty);
            DrawSectionHeaderRow(ds, NonEmpty(labels.HourlyKeysHeading, "24h keystrokes"), rightPeak == "—" ? string.Empty : rightPeak, 10f, 6f, w - 20f, p);

            var topY = tallFooter ? 24f : 21f;
            var plotH = tallFooter ? (h - 44f) : (h - 25.5f);
            DrawKeystrokeHourlyChart(ds, kb.HourlyKeys, labels.HourTicks, 10f, topY, w - 20f, plotH, compactSparkline: false, p);
        }

        if (tallFooter)
        {
            var footY = h - 16f;
            var rightMeta = showHeatmap
                ? NonEmpty(kb.PeakHourText, string.Empty)
                : NonEmpty(kb.KeysDeltaText, string.Empty);
            var rightW = (string.IsNullOrWhiteSpace(rightMeta) || rightMeta == "—")
                ? 0f
                : Math.Min(98f, MeasureTextWidth(ds, rightMeta, 9.2f, FontWeights.Normal) + 4f);
            if (rightW > 0f)
            {
                DrawTextRight(ds, rightMeta, w - 10f, footY, rightW, 9.2f, FontWeights.Normal, p.TextTertiary);
            }
            DrawTextTrimmed(ds, NonEmpty(labels.PrivacyKeysNote, string.Empty), 10f, footY, Math.Max(70f, w - 20f - rightW - 6f), 8.8f, FontWeights.Normal, p.TextTertiary);
        }
    }

    private static void DrawShortcutKeycapTileBento(
        CanvasDrawingSession ds,
        WidgetShortcutDto item,
        float w,
        float h,
        Palette p)
    {
        DrawElevatedBentoSurface(ds, 0f, 0f, w, h, 8f, p);

        var countStr = NonEmpty(item.CountText, item.Count.ToString(CultureInfo.InvariantCulture));
        var countW = Math.Min(34f, MeasureTextWidth(ds, countStr, 10.2f, FontWeights.SemiBold) + 2f);
        DrawTextRight(ds, countStr, w - 7.5f, (h - 14.5f) * 0.5f, countW, 10.2f, FontWeights.SemiBold, p.TextSecondary);

        var tokens = SplitShortcutTokens(item.Combo);
        var compact3 = tokens.Count >= 3;
        var capFont = compact3 ? 8.1f : 9.1f;
        var capPad = compact3 ? 5.6f : 7.8f;
        var minCapW = compact3 ? 15f : 18f;
        var plusAdvance = compact3 ? 5.5f : 7.2f;
        const float capH = 18.5f;
        var capY = (h - capH) * 0.5f - 0.3f;

        var maxCapsRight = w - 7.5f - countW - 3.5f;
        var curX = 7.5f;

        for (var t = 0; t < tokens.Count; t++)
        {
            if (t > 0)
            {
                if (curX + plusAdvance + 10f > maxCapsRight) break;
                DrawTextCentered(ds, "+", curX + plusAdvance * 0.5f - 0.5f, capY + capH * 0.5f - 0.5f, plusAdvance + 2f, 8.2f, FontWeights.Medium, p.TextTertiary);
                curX += plusAdvance;
            }

            var tok = tokens[t];
            var tokTextW = MeasureTextWidth(ds, tok, capFont, FontWeights.SemiBold);
            var availW = maxCapsRight - curX;
            if (availW < 12f) break;
            var capW = Math.Clamp(MathF.Ceiling(tokTextW + capPad), minCapW, availW);

            // 3D 触感立体键帽：底部阴影 + 抬升键面填充 + 精细描边 + 居中粗体键名
            ds.FillRoundedRectangle(new Rect(curX, capY + 1.1, capW, capH), 4f, 4f, p.KeycapShadow);
            var capRect = new Rect(curX, capY, capW, capH);
            ds.FillRoundedRectangle(capRect, 4f, 4f, p.KeycapFill);
            ds.DrawRoundedRectangle(capRect, 4f, 4f, p.KeycapBorder, 0.65f);
            DrawTextCentered(ds, tok, curX + capW * 0.5f, capY + capH * 0.5f, Math.Max(6f, capW - 2.5f), capFont, FontWeights.SemiBold, p.TextPrimary);

            curX += capW + 1.2f;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 核心图表绘制原语（同心环形图、24h/15h 堆叠柱、7d 趋势、28d 热力、61 键 ANSI、分时敲击）
    // ═══════════════════════════════════════════════════════════════════════════

    private static void DrawConcentricDonut(
        CanvasDrawingSession ds,
        ICanvasResourceCreator creator,
        IReadOnlyList<WidgetCategoryRowDto> categories,
        float x,
        float y,
        float size,
        float thickness,
        string centerPrimary,
        string centerSecondary,
        Palette p)
    {
        var center = new Vector2(x + size * 0.5f, y + size * 0.5f);
        var outerR = size * 0.5f - 1f;
        var innerR = Math.Max(8f, outerR - thickness);

        using var outerCircle = CanvasGeometry.CreateCircle(creator, center, outerR);
        using var innerCircle = CanvasGeometry.CreateCircle(creator, center, innerR);
        using var fullRing = outerCircle.CombineWith(innerCircle, Matrix3x2.Identity, CanvasGeometryCombine.Exclude);

        var active = new List<(Color Color, long Secs)>(categories.Count);
        long totalSecs = 0;
        for (var i = 0; i < categories.Count; i++)
        {
            if (categories[i].Secs > 0)
            {
                active.Add((SeriesColor(categories[i].ColorIndex, p.IsDark), categories[i].Secs));
                totalSecs += categories[i].Secs;
            }
        }

        if (active.Count == 0 || totalSecs <= 0)
        {
            ds.FillGeometry(fullRing, p.RingTrack);
        }
        else if (active.Count == 1)
        {
            ds.FillGeometry(fullRing, active[0].Color);
        }
        else
        {
            const float twoPi = MathF.PI * 2f;
            const float gapDip = 2.2f;
            const float halfGap = gapDip * 0.5f;

            var spans = new float[active.Count];
            for (var i = 0; i < active.Count; i++)
            {
                spans[i] = (float)(active[i].Secs / (double)totalSecs) * twoPi;
            }

            var minSpan = MathF.Min(twoPi / (active.Count * 1.5f), (gapDip + 2.4f) / innerR);
            var deficit = 0f;
            var surplus = 0f;
            for (var i = 0; i < spans.Length; i++)
            {
                if (spans[i] < minSpan)
                {
                    deficit += minSpan - spans[i];
                    spans[i] = minSpan;
                }
                else
                {
                    surplus += spans[i] - minSpan;
                }
            }
            if (deficit > 0f && surplus > 0f)
            {
                for (var i = 0; i < spans.Length; i++)
                {
                    var extra = spans[i] - minSpan;
                    if (extra > 0f)
                    {
                        spans[i] -= deficit * (extra / surplus);
                    }
                }
            }

            var bounds = new float[active.Count + 1];
            bounds[0] = -MathF.PI * 0.5f;
            for (var i = 0; i < active.Count; i++)
            {
                bounds[i + 1] = i == active.Count - 1 ? (-MathF.PI * 0.5f + twoPi) : (bounds[i] + spans[i]);
            }

            using var cutBuilder = new CanvasPathBuilder(creator);
            var r0 = Math.Max(0f, innerR - 3f);
            var r1 = outerR + 3f;
            for (var i = 0; i < active.Count; i++)
            {
                var theta = bounds[i];
                var u = new Vector2(MathF.Cos(theta), MathF.Sin(theta));
                var n = new Vector2(-u.Y, u.X) * halfGap;

                cutBuilder.BeginFigure(center + u * r0 - n);
                cutBuilder.AddLine(center + u * r1 - n);
                cutBuilder.AddLine(center + u * r1 + n);
                cutBuilder.AddLine(center + u * r0 + n);
                cutBuilder.EndFigure(CanvasFigureLoop.Closed);
            }
            using var cutMask = CanvasGeometry.CreatePath(cutBuilder);
            using var cutRing = fullRing.CombineWith(cutMask, Matrix3x2.Identity, CanvasGeometryCombine.Exclude);

            var wedgeR = outerR + 8f;
            for (var i = 0; i < active.Count; i++)
            {
                using var wedge = CreateSectorWedgeGeometry(creator, center, wedgeR, bounds[i], bounds[i + 1]);
                using var slice = cutRing.CombineWith(wedge, Matrix3x2.Identity, CanvasGeometryCombine.Intersect);
                ds.FillGeometry(slice, active[i].Color);
            }
        }

        var holeMaxW = Math.Max(32f, innerR * 1.74f);
        var prefHero = size <= 78f ? 12.6f : size <= 85f ? 13.8f : 15f;
        var subSize = size <= 78f ? 8.6f : 9.2f;

        var chosenSize = FitFontSize(ds, centerPrimary, holeMaxW, prefHero, minSize: 8.8f, FontWeights.SemiBold);
        var totalBlockH = chosenSize * 1.15f + subSize * 1.18f;
        var topStartY = center.Y - totalBlockH * 0.5f - 0.8f;

        DrawTextTrimmed(ds, centerPrimary, center.X - holeMaxW * 0.5f, topStartY, holeMaxW, chosenSize, FontWeights.SemiBold, p.TextPrimary, CanvasHorizontalAlignment.Center);
        DrawTextTrimmed(ds, centerSecondary, center.X - holeMaxW * 0.5f, topStartY + chosenSize * 1.16f, holeMaxW, subSize, FontWeights.Medium, p.TextSecondary, CanvasHorizontalAlignment.Center);
    }

    private static CanvasGeometry CreateSectorWedgeGeometry(
        ICanvasResourceCreator creator,
        Vector2 center,
        float radius,
        float a0,
        float a1)
    {
        var span = Math.Max(0.001f, a1 - a0);
        var steps = Math.Max(2, (int)MathF.Ceiling(span / (MathF.PI * 0.25f)));
        using var pb = new CanvasPathBuilder(creator);
        pb.BeginFigure(center);
        for (var s = 0; s <= steps; s++)
        {
            var a = a0 + span * (s / (float)steps);
            pb.AddLine(center + new Vector2(MathF.Cos(a), MathF.Sin(a)) * radius);
        }
        pb.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(pb);
    }

    private static void DrawHourlyStackedChart(
        CanvasDrawingSession ds,
        IReadOnlyList<WidgetHourlySlotDto> hourlyBars,
        IReadOnlyList<string> hourTicks,
        float x,
        float y,
        float width,
        float height,
        int startHour,
        int hourCount,
        bool compactAxisUnits,
        Palette p)
    {
        var count = Math.Clamp(hourCount, 1, 24);
        var firstHour = Math.Clamp(startHour, 0, 24 - count);

        var axisReserve = compactAxisUnits ? 18f : 26f;
        var rawSlotW = MathF.Floor((width - axisReserve) / count);
        var slotW = Math.Max(5.5f, rawSlotW);
        var plotW = slotW * count;
        var barW = Math.Clamp(MathF.Round(slotW * 0.60f), 3.6f, 6.8f);
        var barOffset = MathF.Floor((slotW - barW) * 0.5f);

        var topY = SnapHalf(y + 4f);
        var baseY = SnapHalf(y + height - 13f);
        var plotH = Math.Max(14f, baseY - topY);
        var midY = SnapHalf(topY + plotH * 0.5f);

        using var dashStyle = CreateDashStyle(2.5f, 2.5f);
        ds.DrawLine(x, topY, x + plotW, topY, p.GridLine, 0.5f);
        ds.DrawLine(x, midY, x + plotW, midY, p.GridLine, 0.5f, dashStyle);
        ds.DrawLine(x, baseY, x + plotW, baseY, p.GridStrong, 0.6f);

        var (lbl60, lbl30) = ResolveMinuteAxisLabels(hourTicks, compactAxisUnits);
        var axisX = x + plotW + 3f;
        var axisMaxW = Math.Max(14f, width - plotW - 3f);
        DrawTextTrimmed(ds, lbl60, axisX, topY - 5.2f, axisMaxW, 8.2f, FontWeights.Normal, p.TextTertiary);
        DrawTextTrimmed(ds, lbl30, axisX, midY - 5.2f, axisMaxW, 8.2f, FontWeights.Normal, p.TextTertiary);
        DrawTextTrimmed(ds, "0", axisX, baseY - 5.2f, axisMaxW, 8.2f, FontWeights.Normal, p.TextTertiary);

        var hourSuffix = ExtractHourSuffix(hourTicks);
        for (var i = 0; i < count; i += 6)
        {
            var gx = SnapHalf(x + i * slotW);
            ds.DrawLine(gx, topY, gx, y + height - 1.5f, p.GridLine, 0.5f, dashStyle);

            var clockHr = firstHour + i;
            var tickLbl = (firstHour == 0 && count == 24 && i / 6 < hourTicks.Count && !string.IsNullOrWhiteSpace(hourTicks[i / 6]))
                ? hourTicks[i / 6]
                : $"{clockHr}{hourSuffix}";
            DrawTextTrimmed(ds, tickLbl, gx + 2f, baseY + 1.2f, Math.Max(18f, slotW * 5.3f), 8.2f, FontWeights.Normal, p.TextTertiary);
        }

        Span<int> hourToIdx = stackalloc int[24];
        hourToIdx.Fill(-1);
        for (var i = 0; i < hourlyBars.Count; i++)
        {
            var hr = hourlyBars[i].Hour;
            if ((uint)hr < 24u) hourToIdx[hr] = i;
        }

        for (var i = 0; i < count; i++)
        {
            var dtoIdx = hourToIdx[firstHour + i];
            if (dtoIdx < 0) continue;

            var slot = hourlyBars[dtoIdx];
            long segTotal = 0;
            var activeSegs = 0;
            for (var s = 0; s < slot.Segments.Count; s++)
            {
                if (slot.Segments[s].Secs > 0)
                {
                    segTotal += slot.Segments[s].Secs;
                    activeSegs++;
                }
            }

            var effectiveSecs = Math.Clamp(slot.TotalSecs > 0 ? slot.TotalSecs : segTotal, 0L, 3600L);
            if (effectiveSecs <= 0) continue;

            var barH = MathF.Max(3.2f, MathF.Round(plotH * (float)(effectiveSecs / 3600.0) * 2f) * 0.5f);
            var barTopY = baseY - barH;
            var barX = x + i * slotW + barOffset;

            using var clipGeom = CreateTopRoundedRectGeometry(ds, barX, barTopY, barW, barH, 2.2f);
            if (activeSegs <= 1 || segTotal <= 0)
            {
                var col = SeriesColor(0, p.IsDark);
                for (var s = 0; s < slot.Segments.Count; s++)
                {
                    if (slot.Segments[s].Secs > 0)
                    {
                        col = SeriesColor(slot.Segments[s].ColorIndex, p.IsDark);
                        break;
                    }
                }
                ds.FillGeometry(clipGeom, col);
                continue;
            }

            using (ds.CreateLayer(1f, clipGeom))
            {
                var curY = baseY;
                var seen = 0;
                long cumSecs = 0;
                for (var s = 0; s < slot.Segments.Count; s++)
                {
                    var seg = slot.Segments[s];
                    if (seg.Secs <= 0) continue;

                    seen++;
                    cumSecs += seg.Secs;
                    var nextY = seen == activeSegs
                        ? barTopY
                        : Math.Clamp(MathF.Round((baseY - barH * (float)(cumSecs / (double)segTotal)) * 2f) * 0.5f, barTopY, curY);

                    var drawH = MathF.Max(0.5f, curY - nextY) + (seen > 1 ? 0.35f : 0f);
                    ds.FillRectangle(barX - 1f, nextY, barW + 2f, drawH, SeriesColor(seg.ColorIndex, p.IsDark));
                    curY = nextY;
                }
            }
        }
    }

    private static void DrawTrend7dChart(
        CanvasDrawingSession ds,
        IReadOnlyList<WidgetTrendDayDto> days,
        double avgRatio,
        float x,
        float y,
        float width,
        float height,
        Palette p)
    {
        const int count = 7;
        var slotW = width / count;
        var barW = Math.Clamp(MathF.Round(slotW * 0.48f), 13f, 19f);

        var topY = y + 3f;
        var baseY = SnapHalf(y + height - 14f);
        var plotH = Math.Max(12f, baseY - topY);

        ds.DrawLine(x + 2f, baseY, x + width - 2f, baseY, p.Hairline, 0.6f);

        for (var i = 0; i < count; i++)
        {
            var cx = x + (i + 0.5f) * slotW;
            var bx = MathF.Round((cx - barW * 0.5f) * 2f) * 0.5f;
            var day = i < days.Count ? days[i] : null;
            var isToday = day?.IsToday ?? (i == count - 1);
            var lbl = day is not null ? NonEmpty(day.Label, (i + 1).ToString(CultureInfo.InvariantCulture)) : (i + 1).ToString(CultureInfo.InvariantCulture);

            if (day is null || day.Secs <= 0)
            {
                using var stub = CreateTopRoundedRectGeometry(ds, bx, baseY - 2.8f, barW, 2.8f, 1.4f);
                ds.FillGeometry(stub, p.RingTrack);
            }
            else
            {
                var r = Math.Clamp((float)day.Ratio, 0f, 1f);
                var bh = MathF.Max(5.5f, MathF.Round(plotH * r * 2f) * 0.5f);
                using var barGeom = CreateTopRoundedRectGeometry(ds, bx, baseY - bh, barW, bh, 3.0f);
                ds.FillGeometry(barGeom, isToday ? p.Accent : p.AccentBar);
            }

            DrawTextTrimmed(
                ds,
                lbl,
                cx - slotW * 0.5f,
                baseY + 1.5f,
                slotW,
                9.2f,
                isToday ? FontWeights.SemiBold : FontWeights.Normal,
                isToday ? p.Accent : p.TextTertiary,
                CanvasHorizontalAlignment.Center);
        }

        var clampedAvg = Math.Clamp((float)avgRatio, 0f, 1f);
        if (clampedAvg > 0.02f)
        {
            var avgY = SnapHalf(Math.Clamp(baseY - plotH * clampedAvg, topY, baseY - 3f));
            using var dash = CreateDashStyle(3.5f, 2.5f);
            ds.DrawLine(x + 2f, avgY, x + width - 2f, avgY, p.IsDark ? Color.FromArgb(148, 0x99, 0xEB, 0xFF) : Color.FromArgb(138, 0x00, 0x4E, 0x98), 0.9f, dash);
        }
    }

    private static void DrawHeatmap28dMatrix(
        CanvasDrawingSession ds,
        IReadOnlyList<WidgetHeatRowDto> rows,
        string? locale,
        IReadOnlyList<WidgetTrendDayDto> trend7d,
        float x,
        float y,
        float width,
        float height,
        Palette p)
    {
        const int rowCount = 4;
        const int colCount = 7;
        const float labelW = 34f;
        const float headerH = 12.5f;
        const float gapX = 4.2f;
        var gapY = height <= 68f ? 2.6f : 3.4f;

        var gridW = Math.Max(80f, width - labelW);
        var cellW = (gridW - gapX * (colCount - 1)) / colCount;
        var gridH = Math.Max(28f, height - headerH);
        var cellH = Math.Clamp((gridH - gapY * (rowCount - 1)) / rowCount, 7.5f, 15.5f);

        var weekdays = ResolveMondayToSundayHeaders(locale, trend7d);
        for (var c = 0; c < colCount; c++)
        {
            var cellX = x + labelW + c * (cellW + gapX);
            DrawTextTrimmed(ds, weekdays[c], cellX - 2f, y - 1f, cellW + 4f, 8.6f, FontWeights.Normal, p.TextTertiary, CanvasHorizontalAlignment.Center);
        }

        using var futureDash = CreateDashStyle(2f, 2f);
        var todayStroke = p.IsDark ? Color.FromArgb(220, 0xFF, 0xFF, 0xFF) : Color.FromArgb(210, 0x00, 0x3E, 0x92);

        for (var r = 0; r < rowCount; r++)
        {
            var rowDto = r < rows.Count ? rows[r] : null;
            var cy = y + headerH + r * (cellH + gapY);

            if (rowDto is not null && !string.IsNullOrWhiteSpace(rowDto.Label))
            {
                DrawTextTrimmed(ds, rowDto.Label, x, cy + (cellH - 11.5f) * 0.5f, labelW - 3f, 8.8f, FontWeights.Normal, p.TextTertiary);
            }

            var todayCol = rowDto?.TodayCol ?? -1;
            for (var c = 0; c < colCount; c++)
            {
                var cx = x + labelW + c * (cellW + gapX);
                var lvl = (rowDto is not null && c < rowDto.Levels.Count) ? rowDto.Levels[c] : 0;
                var rect = new Rect(cx, cy, cellW, cellH);

                if (lvl < 0)
                {
                    var insetRect = new Rect(cx + 0.4, cy + 0.4, Math.Max(1.0, cellW - 0.8), Math.Max(1.0, cellH - 0.8));
                    ds.DrawRoundedRectangle(insetRect, 2.6f, 2.6f, p.Hairline, 0.7f, futureDash);
                    continue;
                }

                ds.FillRoundedRectangle(rect, 2.8f, 2.8f, HeatCellFill(lvl, p.IsDark));
                if (c == todayCol)
                {
                    var ringRect = new Rect(cx + 0.4, cy + 0.4, Math.Max(1.0, cellW - 0.8), Math.Max(1.0, cellH - 0.8));
                    ds.DrawRoundedRectangle(ringRect, 2.6f, 2.6f, todayStroke, 1.2f);
                }
            }
        }
    }

    private static void DrawKeystrokeHourlyChart(
        CanvasDrawingSession ds,
        IReadOnlyList<long> hourlyKeys,
        IReadOnlyList<string> hourTicks,
        float x,
        float y,
        float width,
        float height,
        bool compactSparkline,
        Palette p)
    {
        const int count = 24;
        var slotW = MathF.Max(6f, MathF.Floor(width / count));
        var plotW = slotW * count;
        var originX = x + MathF.Floor((width - plotW) * 0.5f);
        var barW = Math.Clamp(slotW - (slotW <= 8.5f ? 2.5f : 3.6f), 3.6f, 7.2f);
        var barOffset = MathF.Floor((slotW - barW) * 0.5f);

        var topY = y + (compactSparkline ? 1.5f : 3.5f);
        var baseY = SnapHalf(y + height - (compactSparkline ? 1.5f : 13.5f));
        var plotH = Math.Max(8f, baseY - topY);

        if (compactSparkline)
        {
            ds.DrawLine(originX, baseY, originX + plotW, baseY, p.Hairline, 0.5f);
        }
        else
        {
            var midY = SnapHalf(topY + plotH * 0.5f);
            using var dash = CreateDashStyle(2.5f, 2.5f);
            ds.DrawLine(originX, midY, originX + plotW, midY, p.GridLine, 0.5f, dash);
            ds.DrawLine(originX, baseY, originX + plotW, baseY, p.GridStrong, 0.6f);

            var (t0, t1, t2, t3) = Resolve24hTicks(hourTicks);
            string[] ticks = [t0, t1, t2, t3];
            for (var t = 0; t < 4; t++)
            {
                var hr = t * 6;
                var tx = SnapHalf(originX + hr * slotW);
                if (hr > 0)
                {
                    ds.DrawLine(tx, topY, tx, baseY, p.GridLine, 0.5f, dash);
                }
                DrawTextTrimmed(ds, ticks[t], tx + 1.5f, baseY + 1.2f, slotW * 5.4f, 8.5f, FontWeights.Normal, p.TextTertiary);
            }
        }

        long maxKeys = 0;
        var peakHour = -1;
        var limit = Math.Min(count, hourlyKeys.Count);
        for (var i = 0; i < limit; i++)
        {
            if (hourlyKeys[i] > maxKeys)
            {
                maxKeys = hourlyKeys[i];
                peakHour = i;
            }
        }

        var stubH = compactSparkline ? 1.8f : 2.3f;
        for (var hr = 0; hr < count; hr++)
        {
            var bx = originX + hr * slotW + barOffset;
            var val = hr < limit ? hourlyKeys[hr] : 0L;
            if (val <= 0 || maxKeys <= 0)
            {
                using var stub = CreateTopRoundedRectGeometry(ds, bx, baseY - stubH, barW, stubH, 1.1f);
                ds.FillGeometry(stub, p.RingTrack);
                continue;
            }

            var ratio = Math.Clamp((float)(val / (double)maxKeys), 0f, 1f);
            var bh = MathF.Max(compactSparkline ? 3.2f : 4.2f, MathF.Round(plotH * ratio * 2f) * 0.5f);
            using var barGeom = CreateTopRoundedRectGeometry(ds, bx, baseY - bh, barW, bh, 2.0f);
            ds.FillGeometry(barGeom, hr == peakHour ? p.Accent : p.AccentBar);
        }
    }

    private static void DrawAnsi61KeyboardHeatmap(
        CanvasDrawingSession ds,
        IReadOnlyList<int> levels61,
        float x,
        float y,
        float width,
        float height,
        Palette p)
    {
        const int rowCount = 5;
        var compact = height < 68f;
        var gapX = compact ? 1.5f : 1.8f;
        var gapY = compact ? 1.5f : 2.0f;
        var quarterW = width / 60f;
        var keyH = Math.Clamp((height - gapY * (rowCount - 1)) / rowCount, 8.2f, 17.2f);
        var totalH = keyH * rowCount + gapY * (rowCount - 1);
        var startY = y + Math.Max(0f, (height - totalH) * 0.5f);
        var rx = compact ? 2.0f : 2.6f;
        var legendFont = keyH < 11f ? 6.3f : 7.6f;

        var keyIdx = 0;
        for (var r = 0; r < Ansi61Rows.Length; r++)
        {
            var rowDefs = Ansi61Rows[r];
            var ky = startY + r * (keyH + gapY);
            var cumQuarters = 0;

            for (var k = 0; k < rowDefs.Length; k++)
            {
                var def = rowDefs[k];
                var x0 = x + cumQuarters * quarterW;
                cumQuarters += def.QuarterUnits;
                var x1 = x + cumQuarters * quarterW;

                var kx = x0 + gapX * 0.5f;
                var kw = Math.Max(3.5f, x1 - x0 - gapX);
                var lvl = keyIdx < levels61.Count ? Math.Clamp(levels61[keyIdx], 0, 4) : 0;
                keyIdx++;

                var keyRect = new Rect(kx, ky, kw, keyH);
                ds.FillRoundedRectangle(keyRect, rx, rx, HeatCellFill(lvl, p.IsDark));
                ds.DrawRoundedRectangle(keyRect, rx, rx, p.KeyStroke, 0.55f);

                if (!string.IsNullOrEmpty(def.Legend))
                {
                    var legendColor = HeatKeyLegendColor(lvl, p);
                    var weight = lvl >= 3 ? FontWeights.SemiBold : FontWeights.Medium;
                    DrawTextCentered(ds, def.Legend, kx + kw * 0.5f, ky + keyH * 0.5f, kw, legendFont, weight, legendColor);
                }
            }
        }
    }

    private static void DrawSegmentedProportionBar(
        CanvasDrawingSession ds,
        ICanvasResourceCreator creator,
        IReadOnlyList<WidgetCategoryRowDto> categories,
        float x,
        float y,
        float width,
        float height,
        Palette p)
    {
        var r = height * 0.5f;
        var pillRect = new Rect(x, y, width, height);

        var active = new List<WidgetCategoryRowDto>(categories.Count);
        long totalSecs = 0;
        for (var i = 0; i < categories.Count; i++)
        {
            if (categories[i].Secs > 0)
            {
                active.Add(categories[i]);
                totalSecs += categories[i].Secs;
            }
        }

        if (active.Count == 0 || totalSecs <= 0)
        {
            ds.FillRoundedRectangle(pillRect, r, r, p.RingTrack);
            return;
        }

        if (active.Count == 1)
        {
            ds.FillRoundedRectangle(pillRect, r, r, SeriesColor(active[0].ColorIndex, p.IsDark));
            return;
        }

        const float gap = 2f;
        var availW = Math.Max(active.Count * 6f, width - gap * (active.Count - 1));
        var widths = new float[active.Count];
        var sumW = 0f;
        var widestIdx = 0;

        for (var i = 0; i < active.Count; i++)
        {
            widths[i] = Math.Max(6f, availW * (float)(active[i].Secs / (double)totalSecs));
            sumW += widths[i];
            if (widths[i] > widths[widestIdx]) widestIdx = i;
        }
        widths[widestIdx] = Math.Max(6f, widths[widestIdx] + (availW - sumW));

        using var clip = CanvasGeometry.CreateRoundedRectangle(creator, pillRect, r, r);
        using (ds.CreateLayer(1f, clip))
        {
            var curX = x;
            for (var i = 0; i < active.Count; i++)
            {
                ds.FillRectangle(curX, y - 1f, widths[i], height + 2f, SeriesColor(active[i].ColorIndex, p.IsDark));
                curX += widths[i] + gap;
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 图标缓存、光栅化目标转换与排版原语
    // ═══════════════════════════════════════════════════════════════════════════

    private static (string Light, string Dark) RenderPair(
        CanvasDevice device,
        float widthDip,
        float heightDip,
        Action<CanvasDrawingSession, Palette> draw)
    {
        var light = RenderTargetToDataUri(device, widthDip, heightDip, RetinaDpi, ds => draw(ds, LightPalette));
        var dark = RenderTargetToDataUri(device, widthDip, heightDip, RetinaDpi, ds => draw(ds, DarkPalette));
        return (light, dark);
    }

    private static string RenderTargetToDataUri(
        CanvasDevice device,
        float widthDip,
        float heightDip,
        float dpi,
        Action<CanvasDrawingSession> draw)
    {
        var (rgba, w, h) = RenderTargetToRgba(device, widthDip, heightDip, dpi, draw);
        return WidgetPngCharts.EncodePngDataUri(rgba, w, h);
    }

    private static (byte[] Rgba, int WidthPx, int HeightPx) RenderTargetToRgba(
        CanvasDevice device,
        float widthDip,
        float heightDip,
        float dpi,
        Action<CanvasDrawingSession> draw)
    {
        using var target = new CanvasRenderTarget(device, widthDip, heightDip, dpi);
        using (var ds = target.CreateDrawingSession())
        {
            ds.Clear(Colors.Transparent);
            ds.Antialiasing = CanvasAntialiasing.Antialiased;
            draw(ds);
        }

        var bgra = target.GetPixelBytes();
        var rgba = WidgetPngCharts.UnpremultiplyBgraToRgba(bgra);
        return (rgba, (int)target.SizeInPixels.Width, (int)target.SizeInPixels.Height);
    }

    private static void DrawFluentTimeMiniLogo(CanvasDrawingSession ds, float x, float y, float size)
    {
        var stops = new CanvasGradientStop[]
        {
            new() { Position = 0f, Color = Color.FromArgb(255, 0x28, 0x99, 0xF5) },
            new() { Position = 1f, Color = Color.FromArgb(255, 0x00, 0x5F, 0xB8) },
        };
        using var grad = new CanvasLinearGradientBrush(ds, stops)
        {
            StartPoint = new Vector2(x, y),
            EndPoint = new Vector2(x + size, y + size),
        };
        var rx = size * 0.25f;
        ds.FillRoundedRectangle(new Rect(x, y, size, size), rx, rx, grad);

        var padX = size * 0.19f;
        var padBottom = size * 0.19f;
        var maxBarH = size * 0.62f;
        var barW = size * 0.15f;
        var gap = (size - padX * 2f - barW * 3f) * 0.5f;

        float[] ratios = [0.48f, 0.74f, 1.0f];
        byte[] alphas = [196, 232, 255];
        for (var i = 0; i < 3; i++)
        {
            var bh = maxBarH * ratios[i];
            var bx = x + padX + i * (barW + gap);
            var by = y + size - padBottom - bh;
            ds.FillRoundedRectangle(new Rect(bx, by, barW, bh), barW * 0.45f, barW * 0.45f, Color.FromArgb(alphas[i], 0xFF, 0xFF, 0xFF));
        }
    }

    private static void DrawAppIcon(
        CanvasDrawingSession ds,
        CanvasDevice device,
        string? iconPath,
        string? appName,
        int colorIndex,
        float x,
        float y,
        float size,
        float rx)
    {
        var destRect = new Rect(x, y, size, size);
        var cached = TryGetOrLoadIconPixels(device, iconPath);

        if (cached is not null)
        {
            try
            {
                using var bmp = CanvasBitmap.CreateFromBytes(
                    device,
                    cached.PremultipliedBgra,
                    cached.Width,
                    cached.Height,
                    DirectXPixelFormat.B8G8R8A8UIntNormalized,
                    96f,
                    CanvasAlphaMode.Premultiplied);

                using var clipGeom = CanvasGeometry.CreateRoundedRectangle(device, destRect, rx, rx);
                using (ds.CreateLayer(1f, clipGeom))
                {
                    ds.DrawImage(bmp, destRect, bmp.Bounds, 1f, CanvasImageInterpolation.HighQualityCubic);
                }
                return;
            }
            catch
            {
                // 回退至 Fluent 2 圆角渐变首字母徽标
            }
        }

        var baseCol = LightSeriesColors[((colorIndex % LightSeriesColors.Length) + LightSeriesColors.Length) % LightSeriesColors.Length];
        var lightTop = Color.FromArgb(
            255,
            (byte)Math.Min(255, baseCol.R + 28),
            (byte)Math.Min(255, baseCol.G + 28),
            (byte)Math.Min(255, baseCol.B + 28));

        var stops = new CanvasGradientStop[]
        {
            new() { Position = 0f, Color = lightTop },
            new() { Position = 1f, Color = baseCol },
        };
        using var brush = new CanvasLinearGradientBrush(ds, stops)
        {
            StartPoint = new Vector2(x, y),
            EndPoint = new Vector2(x + size, y + size),
        };
        ds.FillRoundedRectangle(destRect, rx, rx, brush);
        ds.DrawRoundedRectangle(
            new Rect(x + 0.25, y + 0.25, Math.Max(1.0, size - 0.5), Math.Max(1.0, size - 0.5)),
            Math.Max(0f, rx - 0.25f),
            Math.Max(0f, rx - 0.25f),
            Color.FromArgb(42, 0xFF, 0xFF, 0xFF),
            0.5f);

        var monogram = ExtractInitialMonogram(appName);
        DrawTextCentered(ds, monogram, x + size * 0.5f, y + size * 0.5f, size - 2f, Math.Max(7.5f, size * 0.48f), FontWeights.Bold, Colors.White);
    }

    private static CachedIconPixels? TryGetOrLoadIconPixels(CanvasDevice device, string? iconPath)
    {
        if (string.IsNullOrWhiteSpace(iconPath))
        {
            return null;
        }

        var normalized = iconPath.Trim();
        lock (IconCacheGate)
        {
            if (IconCache.TryGetValue(normalized, out var hit))
            {
                return hit;
            }
        }

        try
        {
            var info = new FileInfo(normalized);
            if (!info.Exists || info.Length is < 16 or > MaxIconFileBytes)
            {
                return null;
            }

            using var bmp = Task.Run(() => CanvasBitmap.LoadAsync(device, normalized).AsTask()).GetAwaiter().GetResult();
            var w = (int)bmp.SizeInPixels.Width;
            var h = (int)bmp.SizeInPixels.Height;
            if (w <= 0 || h <= 0 || w > 512 || h > 512)
            {
                return null;
            }

            var bgra = bmp.GetPixelBytes();
            var entry = new CachedIconPixels(w, h, bgra);

            lock (IconCacheGate)
            {
                if (!IconCache.ContainsKey(normalized))
                {
                    while (IconCache.Count >= MaxIconCacheEntries && IconCacheOrder.Count > 0)
                    {
                        var evicted = IconCacheOrder.Dequeue();
                        IconCache.Remove(evicted);
                    }
                    IconCache[normalized] = entry;
                    IconCacheOrder.Enqueue(normalized);
                }
            }

            return entry;
        }
        catch
        {
            return null;
        }
    }

    private static void DrawCategoryLegendRows(
        CanvasDrawingSession ds,
        IReadOnlyList<WidgetCategoryRowDto> categories,
        string emptyText,
        float x,
        float y,
        float width,
        int maxRows,
        float rowPitch,
        Palette p)
    {
        if (categories.Count == 0)
        {
            DrawTextTrimmed(ds, NonEmpty(emptyText, "—"), x, y + 10f, width, 10f, FontWeights.Normal, p.TextTertiary);
            return;
        }

        var count = Math.Min(maxRows, categories.Count);
        for (var i = 0; i < count; i++)
        {
            var cat = categories[i];
            var ry = y + i * rowPitch;
            ds.FillCircle(x + 3.2f, ry + 7.0f, 3.0f, SeriesColor(cat.ColorIndex, p.IsDark));

            var dur = NonEmpty(cat.ShortDurationText, NonEmpty(cat.DurationText, "0m"));
            var durW = Math.Min(64f, MeasureTextWidth(ds, dur, 10.6f, FontWeights.SemiBold) + 3f);
            DrawTextRight(ds, dur, x + width, ry - 0.5f, durW, 10.6f, FontWeights.SemiBold, p.TextPrimary);
            DrawTextTrimmed(ds, NonEmpty(cat.Label, "—"), x + 10.5f, ry - 0.5f, Math.Max(28f, width - 10.5f - durW - 4f), 10.6f, FontWeights.Normal, p.TextSecondary);
        }
    }

    private static void DrawSectionHeaderRow(
        CanvasDrawingSession ds,
        string leftTitle,
        string rightMeta,
        float x,
        float y,
        float width,
        Palette p,
        float rightMaxRatio = 0.48f)
    {
        var rightW = 0f;
        if (!string.IsNullOrWhiteSpace(rightMeta))
        {
            rightW = Math.Min(width * rightMaxRatio, MeasureTextWidth(ds, rightMeta, 9.4f, FontWeights.Normal) + 3f);
            DrawTextRight(ds, rightMeta, x + width, y + 0.5f, rightW, 9.4f, FontWeights.Normal, p.TextTertiary);
        }
        DrawTextTrimmed(ds, leftTitle, x, y, Math.Max(44f, width - rightW - 6f), 10f, FontWeights.SemiBold, p.TextSecondary);
    }

    private static float MeasureFiveLevelLegendWidth(ICanvasResourceCreator creator, string lessLabel, string moreLabel)
    {
        var lw = MeasureTextWidth(creator, lessLabel, 8.8f, FontWeights.Normal);
        var mw = MeasureTextWidth(creator, moreLabel, 8.8f, FontWeights.Normal);
        return lw + mw + 5f * 8.2f + 4f * 2.4f + 9f;
    }

    private static void DrawFiveLevelLegend(
        CanvasDrawingSession ds,
        float x,
        float y,
        string lessLabel,
        string moreLabel,
        Palette p)
    {
        var lw = MeasureTextWidth(ds, lessLabel, 8.8f, FontWeights.Normal);
        DrawTextTrimmed(ds, lessLabel, x, y - 1.5f, lw + 4f, 8.8f, FontWeights.Normal, p.TextTertiary);

        var curX = x + lw + 4.2f;
        for (var l = 0; l <= 4; l++)
        {
            var box = new Rect(curX, y + 0.5, 8.2, 8.2);
            ds.FillRoundedRectangle(box, 2f, 2f, HeatCellFill(l, p.IsDark));
            ds.DrawRoundedRectangle(box, 2f, 2f, p.KeyStroke, 0.5f);
            curX += 10.6f;
        }

        DrawTextTrimmed(ds, moreLabel, curX + 2f, y - 1.5f, 46f, 8.8f, FontWeights.Normal, p.TextTertiary);
    }

    private static void DrawCategoryDotInlineRow(
        CanvasDrawingSession ds,
        IReadOnlyList<WidgetCategoryRowDto> categories,
        string emptyText,
        float x,
        float y,
        float width,
        Palette p)
    {
        if (categories.Count == 0)
        {
            DrawTextTrimmed(ds, NonEmpty(emptyText, "—"), x, y, width, 9.2f, FontWeights.Normal, p.TextTertiary);
            return;
        }

        var count = Math.Min(4, categories.Count);
        var slotW = width / count;
        for (var i = 0; i < count; i++)
        {
            var cat = categories[i];
            var sx = x + i * slotW;
            ds.FillCircle(sx + 2.5f, y + 6.0f, 2.4f, SeriesColor(cat.ColorIndex, p.IsDark));
            var txt = $"{NonEmpty(cat.Label, "—")} {cat.SharePercent}%";
            var availW = Math.Max(18f, slotW - 7.8f);
            var fit = FitFontSize(ds, txt, availW, 8.9f, 7.4f, FontWeights.Normal);
            DrawTextTrimmed(ds, txt, sx + 6.8f, y + (8.9f - fit) * 0.45f, availW, fit, FontWeights.Normal, p.TextSecondary);
        }
    }

    private static void DrawProgressBar(
        CanvasDrawingSession ds,
        float x,
        float y,
        float w,
        float h,
        float ratio,
        Color fillColor,
        Color trackColor)
    {
        if (w <= 2f || h <= 0.5f) return;
        var r = h * 0.5f;
        ds.FillRoundedRectangle(new Rect(x, y, w, h), r, r, trackColor);
        if (ratio > 0.001f)
        {
            var fw = Math.Clamp(w * ratio, Math.Min(w, h * 1.4f), w);
            ds.FillRoundedRectangle(new Rect(x, y, fw, h), r, r, fillColor);
        }
    }

    private static void DrawHorizontalHairline(CanvasDrawingSession ds, float x0, float x1, float y, Color color)
    {
        var sy = SnapHalf(y);
        ds.DrawLine(x0, sy, x1, sy, color, 0.5f);
    }

    private static void DrawVerticalHairline(CanvasDrawingSession ds, float x, float y0, float y1, Color color)
    {
        var sx = SnapHalf(x);
        ds.DrawLine(sx, y0, sx, y1, color, 0.5f);
    }

    private static CanvasGeometry CreateTopRoundedRectGeometry(
        ICanvasResourceCreator creator,
        float x,
        float y,
        float w,
        float h,
        float radius)
    {
        var r = MathF.Max(0f, MathF.Min(radius, MathF.Min(w * 0.5f, h)));
        using var pb = new CanvasPathBuilder(creator);
        if (r <= 0.2f)
        {
            pb.BeginFigure(x, y + h);
            pb.AddLine(x, y);
            pb.AddLine(x + w, y);
            pb.AddLine(x + w, y + h);
            pb.EndFigure(CanvasFigureLoop.Closed);
            return CanvasGeometry.CreatePath(pb);
        }

        pb.BeginFigure(x, y + h);
        pb.AddLine(x, y + r);
        pb.AddArc(new Vector2(x + r, y), r, r, 0f, CanvasSweepDirection.Clockwise, CanvasArcSize.Small);
        pb.AddLine(x + w - r, y);
        pb.AddArc(new Vector2(x + w, y + r), r, r, 0f, CanvasSweepDirection.Clockwise, CanvasArcSize.Small);
        pb.AddLine(x + w, y + h);
        pb.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(pb);
    }

    private static CanvasStrokeStyle CreateDashStyle(float dashLen, float gapLen) =>
        new()
        {
            CustomDashStyle = [dashLen, gapLen],
            StartCap = CanvasCapStyle.Flat,
            EndCap = CanvasCapStyle.Flat,
            DashCap = CanvasCapStyle.Flat,
        };

    // ═══════════════════════════════════════════════════════════════════════════
    // DirectWrite 文本测量与自适应缩放
    // ═══════════════════════════════════════════════════════════════════════════

    private static void DrawTextTrimmed(
        CanvasDrawingSession ds,
        string? text,
        float x,
        float y,
        float maxW,
        float fontSize,
        FontWeight weight,
        Color color,
        CanvasHorizontalAlignment align = CanvasHorizontalAlignment.Left)
    {
        if (string.IsNullOrEmpty(text) || maxW <= 1f || fontSize <= 1f)
        {
            return;
        }

        using var format = new CanvasTextFormat
        {
            FontFamily = FontStack,
            FontSize = fontSize,
            FontWeight = weight,
            WordWrapping = CanvasWordWrapping.NoWrap,
            HorizontalAlignment = align,
            VerticalAlignment = CanvasVerticalAlignment.Top,
            TrimmingGranularity = CanvasTextTrimmingGranularity.Character,
            TrimmingSign = CanvasTrimmingSign.Ellipsis,
        };

        using var layout = new CanvasTextLayout(ds, text, format, maxW, fontSize * 1.65f);
        ds.DrawTextLayout(layout, x, y, color);
    }

    private static void DrawTextRight(
        CanvasDrawingSession ds,
        string? text,
        float rightX,
        float y,
        float maxW,
        float fontSize,
        FontWeight weight,
        Color color)
    {
        if (maxW <= 1f) return;
        DrawTextTrimmed(ds, text, rightX - maxW, y, maxW, fontSize, weight, color, CanvasHorizontalAlignment.Right);
    }

    private static void DrawTextCentered(
        CanvasDrawingSession ds,
        string? text,
        float centerX,
        float centerY,
        float maxW,
        float fontSize,
        FontWeight weight,
        Color color)
    {
        if (string.IsNullOrEmpty(text) || maxW <= 1f) return;
        using var format = new CanvasTextFormat
        {
            FontFamily = FontStack,
            FontSize = fontSize,
            FontWeight = weight,
            WordWrapping = CanvasWordWrapping.NoWrap,
            HorizontalAlignment = CanvasHorizontalAlignment.Center,
            VerticalAlignment = CanvasVerticalAlignment.Center,
            TrimmingGranularity = CanvasTextTrimmingGranularity.Character,
            TrimmingSign = CanvasTrimmingSign.Ellipsis,
        };
        var boxH = fontSize * 1.6f;
        using var layout = new CanvasTextLayout(ds, text, format, maxW, boxH);
        ds.DrawTextLayout(layout, centerX - maxW * 0.5f, centerY - boxH * 0.5f, color);
    }

    private static void DrawHeroFitted(
        CanvasDrawingSession ds,
        string? text,
        float x,
        float y,
        float maxW,
        float preferredSize,
        float minSize,
        FontWeight weight,
        Color color,
        out float actualWidth,
        out float actualSize)
    {
        actualWidth = 0f;
        actualSize = preferredSize;
        if (string.IsNullOrEmpty(text) || maxW <= 2f)
        {
            return;
        }

        actualSize = FitFontSize(ds, text, maxW, preferredSize, minSize, weight, out actualWidth);
        var yOffset = (preferredSize - actualSize) * 0.55f;
        DrawTextTrimmed(ds, text, x, y + yOffset, maxW, actualSize, weight, color);
    }

    private static float FitFontSize(
        ICanvasResourceCreator creator,
        string text,
        float maxW,
        float preferredSize,
        float minSize,
        FontWeight weight) =>
        FitFontSize(creator, text, maxW, preferredSize, minSize, weight, out _);

    private static float FitFontSize(
        ICanvasResourceCreator creator,
        string text,
        float maxW,
        float preferredSize,
        float minSize,
        FontWeight weight,
        out float measuredWidth)
    {
        var size = preferredSize;
        while (true)
        {
            measuredWidth = MeasureTextWidth(creator, text, size, weight);
            if (measuredWidth <= maxW || size <= minSize + 0.05f)
            {
                measuredWidth = Math.Min(measuredWidth, maxW);
                return size;
            }
            size = Math.Max(minSize, size - 0.8f);
        }
    }

    private static float MeasureTextWidth(
        ICanvasResourceCreator creator,
        string? text,
        float fontSize,
        FontWeight weight)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        using var format = new CanvasTextFormat
        {
            FontFamily = FontStack,
            FontSize = fontSize,
            FontWeight = weight,
            WordWrapping = CanvasWordWrapping.NoWrap,
        };
        using var layout = new CanvasTextLayout(creator, text, format, 2048f, fontSize * 2f);
        return (float)Math.Ceiling(layout.LayoutBoundsIncludingTrailingWhitespace.Width);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 色板、字符串解析与本地化纯函数
    // ═══════════════════════════════════════════════════════════════════════════

    private static Color SeriesColor(int index, bool isDark)
    {
        var palette = isDark ? DarkSeriesColors : LightSeriesColors;
        var idx = ((index % palette.Length) + palette.Length) % palette.Length;
        return palette[idx];
    }

    private static Color HeatCellFill(int level, bool isDark) =>
        isDark
            ? level switch
            {
                <= 0 => Color.FromArgb(26, 0xFF, 0xFF, 0xFF),
                1 => Color.FromArgb(255, 0x1A, 0x3B, 0x55),
                2 => Color.FromArgb(255, 0x1F, 0x5F, 0x91),
                3 => Color.FromArgb(255, 0x2A, 0x8B, 0xD4),
                _ => Color.FromArgb(255, 0x4C, 0xC2, 0xFF),
            }
            : level switch
            {
                <= 0 => Color.FromArgb(18, 0x00, 0x00, 0x00),
                1 => Color.FromArgb(255, 0xCC, 0xE4, 0xF7),
                2 => Color.FromArgb(255, 0x7D, 0xC0, 0xF0),
                3 => Color.FromArgb(255, 0x28, 0x8B, 0xE2),
                _ => Color.FromArgb(255, 0x00, 0x5F, 0xB8),
            };

    private static Color HeatKeyLegendColor(int level, Palette p)
    {
        if (level >= 4)
        {
            return p.IsDark
                ? Color.FromArgb(245, 0x0B, 0x19, 0x26)
                : Color.FromArgb(246, 0xFF, 0xFF, 0xFF);
        }
        if (level == 3)
        {
            return Color.FromArgb(240, 0xFF, 0xFF, 0xFF);
        }
        return p.IsDark
            ? Color.FromArgb(188, 0xBA, 0xC0, 0xCA)
            : Color.FromArgb(190, 0x62, 0x68, 0x72);
    }

    private static string ResolveDayShortLabel(WidgetSummaryDto s) =>
        s.IsToday
            ? NonEmpty(s.Labels.TodayShortHeading, "Today")
            : NonEmpty(s.Labels.YesterdayShortHeading, "Yday");

    private static List<string> SplitShortcutTokens(string? combo)
    {
        var result = new List<string>(4);
        if (string.IsNullOrWhiteSpace(combo))
        {
            result.Add("—");
            return result;
        }

        var raw = combo.Trim();
        var endsWithLiteralPlus = raw.EndsWith("++", StringComparison.Ordinal) || raw.EndsWith("+ +", StringComparison.Ordinal);
        var working = endsWithLiteralPlus ? raw[..^1].TrimEnd().TrimEnd('+') : raw;

        var parts = working.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            if (!string.IsNullOrEmpty(parts[i]))
            {
                result.Add(parts[i]);
            }
        }
        if (endsWithLiteralPlus)
        {
            result.Add("+");
        }
        if (result.Count == 0)
        {
            result.Add(raw);
        }
        return result;
    }

    private static string[] ResolveMondayToSundayHeaders(string? locale, IReadOnlyList<WidgetTrendDayDto> trend7d)
    {
        var loc = (locale ?? string.Empty).Trim().ToLowerInvariant();
        if (loc.StartsWith("zh", StringComparison.Ordinal))
        {
            return ["一", "二", "三", "四", "五", "六", "日"];
        }
        if (loc.StartsWith("ja", StringComparison.Ordinal))
        {
            return ["月", "火", "水", "木", "金", "土", "日"];
        }
        if (loc.StartsWith("ko", StringComparison.Ordinal))
        {
            return ["월", "화", "수", "목", "금", "토", "일"];
        }
        if (loc.StartsWith("ru", StringComparison.Ordinal))
        {
            return ["Пн", "Вт", "Ср", "Чт", "Пт", "Сб", "Вс"];
        }
        if (loc.StartsWith("en", StringComparison.Ordinal))
        {
            return ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
        }

        var headers = new string[7];
        string[] fallback = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
        for (var i = 0; i < trend7d.Count; i++)
        {
            var d = trend7d[i];
            if (!d.IsToday && DateTime.TryParseExact(d.Day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
            {
                var monIdx = ((int)dt.DayOfWeek + 6) % 7;
                if (string.IsNullOrEmpty(headers[monIdx]) && !string.IsNullOrWhiteSpace(d.Label))
                {
                    headers[monIdx] = d.Label.Trim();
                }
            }
        }
        for (var i = 0; i < 7; i++)
        {
            if (string.IsNullOrEmpty(headers[i]))
            {
                headers[i] = fallback[i];
            }
        }
        return headers;
    }

    private static (string Lbl60, string Lbl30) ResolveMinuteAxisLabels(IReadOnlyList<string> hourTicks, bool compact)
    {
        if (compact)
        {
            return ("60", "30");
        }
        var suffix = ExtractHourSuffix(hourTicks);
        return suffix switch
        {
            "时" or "時" => ("60分", "30分"),
            "시" => ("60분", "30분"),
            "ч" or " ч" => ("60м", "30м"),
            _ => ("60m", "30m"),
        };
    }

    private static string ExtractHourSuffix(IReadOnlyList<string> hourTicks)
    {
        if (hourTicks.Count > 0 && !string.IsNullOrWhiteSpace(hourTicks[0]))
        {
            var t0 = hourTicks[0].Trim();
            if (t0.Length > 1 && t0[0] == '0')
            {
                return t0[1..];
            }
        }
        return "h";
    }

    private static (string T0, string T1, string T2, string T3) Resolve24hTicks(IReadOnlyList<string> ticks)
    {
        var t0 = ticks.Count > 0 ? NonEmpty(ticks[0], "0h") : "0h";
        var t1 = ticks.Count > 1 ? NonEmpty(ticks[1], "6h") : "6h";
        var t2 = ticks.Count > 2 ? NonEmpty(ticks[2], "12h") : "12h";
        var t3 = ticks.Count > 3 ? NonEmpty(ticks[3], "18h") : "18h";
        return (t0, t1, t2, t3);
    }

    private static int PickActive15HourStart(IReadOnlyList<WidgetHourlySlotDto> hourlyBars)
    {
        var firstActive = -1;
        var lastActive = -1;
        for (var i = 0; i < hourlyBars.Count; i++)
        {
            var h = hourlyBars[i].Hour;
            if ((uint)h < 24u && hourlyBars[i].TotalSecs > 0)
            {
                if (firstActive < 0 || h < firstActive) firstActive = h;
                if (h > lastActive) lastActive = h;
            }
        }

        if (firstActive < 0 || (firstActive >= 8 && lastActive <= 22))
        {
            return 8;
        }
        return Math.Clamp(Math.Max(0, lastActive - 14), 0, 9);
    }

    private static string ExtractInitialMonogram(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "F";
        var trimmed = name.Trim();
        foreach (var ch in trimmed)
        {
            if (char.IsLetterOrDigit(ch))
            {
                return char.ToUpperInvariant(ch).ToString();
            }
        }
        return trimmed[0].ToString();
    }

    private static string ResolveStatusShort(DaemonStatusDto daemon, WidgetLabelsDto labels) =>
        !daemon.Running
            ? NonEmpty(labels.StatusOfflineShort, "Offline")
            : daemon.Paused
                ? NonEmpty(labels.StatusPausedShort, "Paused")
                : NonEmpty(labels.StatusRecordingShort, "Live");

    private static string FormatUpdatedMeta(string statusShort, string? updatedAtLabel) =>
        string.IsNullOrWhiteSpace(updatedAtLabel) ? statusShort : $"{statusShort} · {updatedAtLabel}";

    private static float SnapHalf(float v) => MathF.Floor(v) + 0.5f;

    private static string NonEmpty(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value;
}
