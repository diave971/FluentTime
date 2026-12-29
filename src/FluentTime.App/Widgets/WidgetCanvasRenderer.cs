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
/// 纯软件 Direct2D WARP + DirectWrite 2x Retina (192 DPI) 整卡画布渲染器：
/// - 强制使用 new CanvasDevice(forceSoftwareRenderer: true) 纯 CPU WARP 光栅化并即时释放，
///   0 MB 常驻物理显存占用、睡眠唤醒零 DXGI_ERROR_DEVICE_REMOVED；
/// - 全部绘制基于 Windows 11 小组件宿主精确测量的 268 DIP 内宽逻辑坐标系；
/// - 同步调用 target.GetPixelBytes() 反预乘编码 PNG Data URI，彻底根除 WinRT 异步流死锁。
/// </summary>
internal static class WidgetCanvasRenderer
{
    public const float CardWidthDip = 268f;
    public const float SmallHeightDip = 92f;
    public const float MediumHeightDip = 248f;
    public const float LargeHeightDip = 400f;
    public const float BannerHeightReductionDip = 34f;
    public const float ActionBannerHeightDip = 28f;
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
        Color AccentBar,
        Color BentoFill,
        Color BentoStroke,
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
        // Row 0 (14): ` 1 2 3 4 5 6 7 8 9 0 - = Backspace
        [
            new(4, ""), new(4, "1"), new(4, "2"), new(4, "3"), new(4, "4"), new(4, "5"), new(4, "6"),
            new(4, "7"), new(4, "8"), new(4, "9"), new(4, "0"), new(4, ""), new(4, ""), new(8, "←")
        ],
        // Row 1 (14): Tab Q W E R T Y U I O P [ ] \
        [
            new(6, ""), new(4, "Q"), new(4, "W"), new(4, "E"), new(4, "R"), new(4, "T"), new(4, "Y"),
            new(4, "U"), new(4, "I"), new(4, "O"), new(4, "P"), new(4, ""), new(4, ""), new(6, "")
        ],
        // Row 2 (13): Caps A S D F G H J K L ; ' Enter
        [
            new(7, ""), new(4, "A"), new(4, "S"), new(4, "D"), new(4, "F"), new(4, "G"), new(4, "H"),
            new(4, "J"), new(4, "K"), new(4, "L"), new(4, ""), new(4, ""), new(9, "↵")
        ],
        // Row 3 (12): LShift Z X C V B N M , . / RShift
        [
            new(9, ""), new(4, "Z"), new(4, "X"), new(4, "C"), new(4, "V"), new(4, "B"),
            new(4, "N"), new(4, "M"), new(4, ""), new(4, ""), new(4, ""), new(11, "")
        ],
        // Row 4 (8): LCtrl LWin LAlt Space RAlt Fn Menu RCtrl
        [
            new(5, ""), new(5, ""), new(5, ""), new(25, ""), new(5, ""), new(5, ""), new(5, ""), new(5, "")
        ],
    ];

    private static readonly Color[] LightSeriesColors =
    [
        Color.FromArgb(255, 0x00, 0x78, 0xD4), // 0: Fluent Blue (Dev)
        Color.FromArgb(255, 0x00, 0x99, 0xBC), // 1: Teal (Browser)
        Color.FromArgb(255, 0x10, 0x89, 0x3E), // 2: Green (Productivity)
        Color.FromArgb(255, 0xCA, 0x50, 0x10), // 3: Orange (Communication)
        Color.FromArgb(255, 0x87, 0x64, 0xB8), // 4: Purple (Media)
        Color.FromArgb(255, 0xC2, 0x39, 0xB3), // 5: Magenta
        Color.FromArgb(255, 0x49, 0x82, 0x05), // 6: Olive
        Color.FromArgb(255, 0x7A, 0x75, 0x74), // 7: Warm Gray (Other)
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
        TextSecondary: Color.FromArgb(255, 0x5C, 0x5C, 0x5C),
        TextTertiary: Color.FromArgb(255, 0x86, 0x86, 0x86),
        Accent: Color.FromArgb(255, 0x00, 0x67, 0xC0),
        OnAccent: Color.FromArgb(255, 0xFF, 0xFF, 0xFF),
        AccentBar: Color.FromArgb(90, 0x00, 0x67, 0xC0),
        BentoFill: Color.FromArgb(10, 0x00, 0x00, 0x00),
        BentoStroke: Color.FromArgb(18, 0x00, 0x00, 0x00),
        Hairline: Color.FromArgb(18, 0x00, 0x00, 0x00),
        GridLine: Color.FromArgb(20, 0x00, 0x00, 0x00),
        GridStrong: Color.FromArgb(38, 0x00, 0x00, 0x00),
        RingTrack: Color.FromArgb(18, 0x00, 0x00, 0x00),
        KeycapFill: Color.FromArgb(255, 0xFF, 0xFF, 0xFF),
        KeycapBorder: Color.FromArgb(38, 0x00, 0x00, 0x00),
        KeycapShadow: Color.FromArgb(26, 0x00, 0x00, 0x00),
        KeyStroke: Color.FromArgb(34, 0x00, 0x00, 0x00),
        PauseAmber: Color.FromArgb(255, 0x9D, 0x5D, 0x00));

    private static readonly Palette DarkPalette = new(
        IsDark: true,
        TextPrimary: Color.FromArgb(255, 0xFF, 0xFF, 0xFF),
        TextSecondary: Color.FromArgb(255, 0xC5, 0xC5, 0xC5),
        TextTertiary: Color.FromArgb(255, 0x96, 0x96, 0x96),
        Accent: Color.FromArgb(255, 0x4C, 0xC2, 0xFF),
        OnAccent: Color.FromArgb(255, 0x0B, 0x19, 0x26),
        AccentBar: Color.FromArgb(98, 0x4C, 0xC2, 0xFF),
        BentoFill: Color.FromArgb(14, 0xFF, 0xFF, 0xFF),
        BentoStroke: Color.FromArgb(22, 0xFF, 0xFF, 0xFF),
        Hairline: Color.FromArgb(20, 0xFF, 0xFF, 0xFF),
        GridLine: Color.FromArgb(22, 0xFF, 0xFF, 0xFF),
        GridStrong: Color.FromArgb(42, 0xFF, 0xFF, 0xFF),
        RingTrack: Color.FromArgb(22, 0xFF, 0xFF, 0xFF),
        KeycapFill: Color.FromArgb(255, 0x36, 0x36, 0x36),
        KeycapBorder: Color.FromArgb(44, 0xFF, 0xFF, 0xFF),
        KeycapShadow: Color.FromArgb(120, 0x00, 0x00, 0x00),
        KeyStroke: Color.FromArgb(38, 0xFF, 0xFF, 0xFF),
        PauseAmber: Color.FromArgb(255, 0xFC, 0xE1, 0x00));

    private static readonly Lock IconCacheGate = new();
    private static readonly Dictionary<string, CachedIconPixels> IconCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Queue<string> IconCacheOrder = new();

    public static WidgetCanvasCardData RenderCardData(
        WidgetSummaryDto summary,
        string definitionId,
        WidgetSize size)
    {
        var normDef = FluentTimeWidgetProvider.NormalizeDefinitionId(definitionId);
        var daemon = summary.Daemon;
        var needsBanner = size != WidgetSize.Small && (!daemon.Running || daemon.Paused);
        var hasStartBanner = size != WidgetSize.Small && !daemon.Running;
        var hasResumeBanner = size != WidgetSize.Small && daemon.Running && daemon.Paused;

        var altText = BuildCardAltText(summary, normDef);
        var bannerText = BuildActionBannerText(summary);

        var data = new WidgetCanvasCardData
        {
            AltText = altText,
            HasStartBanner = hasStartBanner,
            HasResumeBanner = hasResumeBanner,
            BannerAltText = NonEmpty(bannerText, "FluentTime"),
        };

        try
        {
            using var device = new CanvasDevice(forceSoftwareRenderer: true);

            data.CanvasLight = RenderMainCanvasDataUri(device, summary, normDef, size, needsBanner, isDark: false);
            data.CanvasDark = RenderMainCanvasDataUri(device, summary, normDef, size, needsBanner, isDark: true);

            if (needsBanner)
            {
                data.BannerLight = RenderBannerDataUri(device, bannerText, !daemon.Running, isDark: false);
                data.BannerDark = RenderBannerDataUri(device, bannerText, !daemon.Running, isDark: true);
            }
        }
        catch (Exception ex)
        {
            WidgetComServer.Log($"WidgetCanvasRenderer.RenderCardData failed (def={normDef}, size={size}): {ex}");
        }

        return data;
    }

    public static WidgetCanvasCardData RenderFallbackCardData(
        string definitionId,
        WidgetSize size,
        string? message)
    {
        var normDef = FluentTimeWidgetProvider.NormalizeDefinitionId(definitionId);
        var msg = NonEmpty(message, "FluentTime");
        var data = new WidgetCanvasCardData
        {
            AltText = msg,
            BannerAltText = msg,
        };

        try
        {
            using var device = new CanvasDevice(forceSoftwareRenderer: true);
            var hDip = GetCanvasHeightDip(size, hasActionBanner: false);
            data.CanvasLight = RenderTargetToDataUri(device, CardWidthDip, hDip, RetinaDpi, ds => DrawFallbackCanvas(ds, CardWidthDip, hDip, msg, isDark: false));
            data.CanvasDark = RenderTargetToDataUri(device, CardWidthDip, hDip, RetinaDpi, ds => DrawFallbackCanvas(ds, CardWidthDip, hDip, msg, isDark: true));
        }
        catch (Exception ex)
        {
            WidgetComServer.Log($"WidgetCanvasRenderer.RenderFallbackCardData failed (def={normDef}, size={size}): {ex}");
        }

        return data;
    }

    internal static (byte[] Rgba, int WidthPx, int HeightPx) RenderMainCanvasRgba(
        WidgetSummaryDto summary,
        string definitionId,
        WidgetSize size,
        bool isDark)
    {
        var normDef = FluentTimeWidgetProvider.NormalizeDefinitionId(definitionId);
        var needsBanner = size != WidgetSize.Small && (!summary.Daemon.Running || summary.Daemon.Paused);
        var hDip = GetCanvasHeightDip(size, needsBanner);

        using var device = new CanvasDevice(forceSoftwareRenderer: true);
        return RenderTargetToRgba(
            device,
            CardWidthDip,
            hDip,
            RetinaDpi,
            ds => DrawWidgetBody(ds, device, summary, normDef, size, CardWidthDip, hDip, needsBanner, isDark));
    }

    internal static (byte[] Rgba, int WidthPx, int HeightPx) RenderActionBannerRgba(
        WidgetSummaryDto summary,
        bool isDark)
    {
        var bannerText = BuildActionBannerText(summary);
        using var device = new CanvasDevice(forceSoftwareRenderer: true);
        return RenderTargetToRgba(
            device,
            CardWidthDip,
            ActionBannerHeightDip,
            RetinaDpi,
            ds => DrawActionBanner(ds, CardWidthDip, ActionBannerHeightDip, bannerText, !summary.Daemon.Running, isDark));
    }

    /// <summary>
    /// 渲染精确 300x304 物理像素的 Windows 11 小组件选择器预览图（#FBFBFB / #2B2B2B 圆角外卡 + FluentTime 迷你标题栏 + 1:1 Medium 画布）。
    /// </summary>
    internal static byte[] RenderPickerPreviewPngBytes(
        WidgetSummaryDto summary,
        string definitionId,
        bool isDark)
    {
        var normDef = FluentTimeWidgetProvider.NormalizeDefinitionId(definitionId);
        using var device = new CanvasDevice(forceSoftwareRenderer: true);

        // 先以 96 DPI 独立渲染 268x248 Medium 内画布（确保 1x 预览下 DirectWrite 字干像素级对齐）
        using var bodyTarget = new CanvasRenderTarget(device, CardWidthDip, MediumHeightDip, 96f);
        using (var bds = bodyTarget.CreateDrawingSession())
        {
            bds.Clear(Colors.Transparent);
            bds.Antialiasing = CanvasAntialiasing.Antialiased;
            DrawWidgetBody(bds, device, summary, normDef, WidgetSize.Medium, CardWidthDip, MediumHeightDip, compactBannerMode: false, isDark);
        }

        var (rgba, w, h) = RenderTargetToRgba(
            device,
            300f,
            304f,
            96f,
            ds =>
            {
                var p = isDark ? DarkPalette : LightPalette;
                var cardBg = isDark ? Color.FromArgb(255, 0x2B, 0x2B, 0x2B) : Color.FromArgb(255, 0xFB, 0xFB, 0xFB);
                var cardStroke = isDark ? Color.FromArgb(26, 0xFF, 0xFF, 0xFF) : Color.FromArgb(20, 0x00, 0x00, 0x00);

                var outerRect = new Rect(0.5, 0.5, 299.0, 303.0);
                ds.FillRoundedRectangle(outerRect, 12f, 12f, cardBg);
                ds.DrawRoundedRectangle(outerRect, 12f, 12f, cardStroke, 1f);

                // 顶部 FluentTime 迷你品牌栏（y = 0..38，x = 16..284）
                DrawFluentTimeMiniLogo(ds, 16f, 12f, 16f);
                DrawTextTrimmed(ds, NonEmpty(summary.Labels.AppTitle, "FluentTime"), 38f, 11.5f, 130f, 12f, FontWeights.SemiBold, p.TextPrimary);

                var statusShort = ResolveStatusShort(summary.Daemon, summary.Labels);
                var rightMeta = string.IsNullOrWhiteSpace(summary.UpdatedAtLabel)
                    ? statusShort
                    : $"{statusShort} · {summary.UpdatedAtLabel}";
                DrawStatusWithDotRight(ds, rightMeta, summary.Daemon, p, 284f, 12.5f, 115f, 10.5f);

                // 内嵌 268x248 Medium 画布（左/右各 16px 留白，底部 14px 留白：42 + 248 + 14 = 304）
                ds.DrawImage(bodyTarget, 16f, 42f);
            });

        return WidgetPngCharts.EncodePngBytes(rgba, w, h);
    }

    public static float GetCanvasHeightDip(WidgetSize size, bool hasActionBanner) =>
        size switch
        {
            WidgetSize.Small => SmallHeightDip,
            WidgetSize.Large => hasActionBanner ? (LargeHeightDip - BannerHeightReductionDip) : LargeHeightDip,
            _ => hasActionBanner ? (MediumHeightDip - BannerHeightReductionDip) : MediumHeightDip,
        };

    private static string RenderMainCanvasDataUri(
        CanvasDevice device,
        WidgetSummaryDto summary,
        string definitionId,
        WidgetSize size,
        bool hasActionBanner,
        bool isDark)
    {
        var hDip = GetCanvasHeightDip(size, hasActionBanner);
        return RenderTargetToDataUri(
            device,
            CardWidthDip,
            hDip,
            RetinaDpi,
            ds => DrawWidgetBody(ds, device, summary, definitionId, size, CardWidthDip, hDip, hasActionBanner, isDark));
    }

    private static string RenderBannerDataUri(
        CanvasDevice device,
        string bannerText,
        bool isOffline,
        bool isDark) =>
        RenderTargetToDataUri(
            device,
            CardWidthDip,
            ActionBannerHeightDip,
            RetinaDpi,
            ds => DrawActionBanner(ds, CardWidthDip, ActionBannerHeightDip, bannerText, isOffline, isDark));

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

    private static void DrawWidgetBody(
        CanvasDrawingSession ds,
        CanvasDevice device,
        WidgetSummaryDto summary,
        string definitionId,
        WidgetSize size,
        float w,
        float h,
        bool compactBannerMode,
        bool isDark)
    {
        var p = isDark ? DarkPalette : LightPalette;
        switch (definitionId)
        {
            case FluentTimeWidgetProvider.RingDefinitionId:
                DrawRingWidget(ds, device, summary, size, w, h, compactBannerMode, p);
                break;
            case FluentTimeWidgetProvider.TrendsDefinitionId:
                DrawTrendsWidget(ds, summary, size, w, h, compactBannerMode, p);
                break;
            case FluentTimeWidgetProvider.InputDefinitionId:
                DrawInputWidget(ds, summary, size, w, h, compactBannerMode, p);
                break;
            default:
                DrawBarsWidget(ds, device, summary, size, w, h, compactBannerMode, p);
                break;
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 1. FluentTimeRing — 屏幕概览 · 环形图
    // ═══════════════════════════════════════════════════════════════════════════

    private static void DrawRingWidget(
        CanvasDrawingSession ds,
        CanvasDevice device,
        WidgetSummaryDto summary,
        WidgetSize size,
        float w,
        float h,
        bool compact,
        Palette p)
    {
        var labels = summary.Labels;
        var shortHero = NonEmpty(summary.ScreenShortDurationText, NonEmpty(summary.ScreenDurationText, "0m"));
        var ringSub = NonEmpty(labels.TodayShortHeading, "Today");
        var statusShort = ResolveStatusShort(summary.Daemon, labels);

        if (size == WidgetSize.Small)
        {
            // Left 84x84 Donut + Right date/status, delta, Top 2 apps
            const float donutSize = 84f;
            DrawConcentricDonut(ds, device, summary.Categories, 0f, 4f, donutSize, thickness: 9.5f, shortHero, ringSub, p);

            const float rx = 95f;
            var rw = w - rx;

            // Top line: date + right status dot (or status pill when paused/offline)
            var pillW = (!summary.Daemon.Running || summary.Daemon.Paused)
                ? DrawSmallStatusPillRight(ds, statusShort, summary.Daemon, p, w, 1f) + 6f
                : DrawStatusWithDotRight(ds, statusShort, summary.Daemon, p, w, 3f, 64f, 10f) + 6f;

            var dateText = NonEmpty(summary.DateLabel, NonEmpty(labels.TodayHeading, "FluentTime"));
            DrawTextTrimmed(ds, dateText, rx, 2.5f, Math.Max(40f, rw - pillW), 10.5f, FontWeights.Medium, p.TextSecondary);

            // Line 2: full neutral delta (173 DIP wide -> zero truncation on Chinese delta!)
            var deltaLine = !string.IsNullOrWhiteSpace(summary.DeltaText)
                ? summary.DeltaText!
                : FormatUpdatedMeta(statusShort, summary.UpdatedAtLabel);
            DrawTextTrimmed(ds, deltaLine, rx, 19.5f, rw, 10.5f, FontWeights.Normal, p.TextTertiary);

            // Bottom: Top 2 apps
            if (summary.TopApps.Count == 0)
            {
                DrawTextTrimmed(ds, NonEmpty(labels.EmptyTodayText, "—"), rx, 52f, rw, 10.5f, FontWeights.Normal, p.TextTertiary);
            }
            else
            {
                var count = Math.Min(2, summary.TopApps.Count);
                for (var i = 0; i < count; i++)
                {
                    var app = summary.TopApps[i];
                    var rowY = 44f + i * 23f;
                    var dur = NonEmpty(app.ShortDurationText, NonEmpty(app.DurationText, "0m"));
                    DrawAppIcon(ds, device, app.IconPath, app.Name, app.ColorIndex, rx, rowY, 16f, 4f);
                    var durW = MeasureTextWidth(ds, dur, 10.5f, FontWeights.Medium) + 4f;
                    DrawTextRight(ds, dur, w, rowY + 0.5f, Math.Min(64f, durW), 10.5f, FontWeights.Medium, p.TextSecondary);
                    DrawTextTrimmed(ds, NonEmpty(app.Name, "—"), rx + 21f, rowY + 0.5f, Math.Max(36f, rw - 21f - durW - 4f), 11f, FontWeights.Medium, p.TextPrimary);
                }
            }
            return;
        }

        if (size == WidgetSize.Medium)
        {
            var donutSize = compact ? 90f : 100f;
            var thickness = compact ? 9.5f : 10.5f;
            DrawConcentricDonut(ds, device, summary.Categories, 0f, 2f, donutSize, thickness, shortHero, ringSub, p);

            var rx = donutSize + 12f;
            var rw = w - rx;

            var topMeta = !string.IsNullOrWhiteSpace(summary.DeltaText)
                ? summary.DeltaText!
                : FormatUpdatedMeta(statusShort, summary.UpdatedAtLabel);
            DrawTextTrimmed(ds, topMeta, rx, 2f, rw, 10f, FontWeights.Normal, p.TextTertiary);

            DrawCategoryLegendRows(ds, summary.Categories, labels.EmptyTodayText, rx, compact ? 20f : 22f, rw, maxRows: 4, rowPitch: compact ? 18f : 20f, p);

            var cardY = compact ? 98f : 112f;
            var cardH = h - cardY;
            DrawBentoCard(ds, 0f, cardY, w, cardH, 8f, p);

            if (summary.TopApps.Count == 0)
            {
                DrawTextCentered(ds, NonEmpty(labels.EmptyTodayText, "—"), w * 0.5f, cardY + cardH * 0.5f, w - 24f, 11f, FontWeights.Normal, p.TextTertiary);
                return;
            }

            var appCount = Math.Min(3, summary.TopApps.Count);
            var padY = compact ? 8f : 11f;
            var availH = cardH - padY * 2f;
            var rowStep = appCount > 1 ? (availH - 22f) / (appCount - 1) : 0f;

            for (var i = 0; i < appCount; i++)
            {
                var app = summary.TopApps[i];
                var ay = cardY + padY + i * rowStep;
                DrawAppIcon(ds, device, app.IconPath, app.Name, app.ColorIndex, 10f, ay + 1f, 20f, 5f);

                var dur = NonEmpty(app.ShortDurationText, NonEmpty(app.DurationText, "0m"));
                var rightTxt = $"{app.SharePercent}% · {dur}";
                var rightW = Math.Min(96f, MeasureTextWidth(ds, rightTxt, 10.5f, FontWeights.Normal) + 4f);
                DrawTextRight(ds, rightTxt, w - 10f, ay - 0.5f, rightW, 10.5f, FontWeights.Normal, p.TextSecondary);
                DrawTextTrimmed(ds, NonEmpty(app.Name, "—"), 38f, ay - 0.5f, Math.Max(48f, w - 48f - rightW - 6f), 11.5f, FontWeights.Medium, p.TextPrimary);

                var barX = 38f;
                var barY = ay + 17.5f;
                var barW = w - 10f - barX;
                DrawProgressBar(ds, barX, barY, barW, 3.5f, (float)app.Share, SeriesColor(app.CategoryColorIndex, p.IsDark), p.RingTrack);
            }
            return;
        }

        // Large (268 x 400 normal | 268 x 366 compact)
        {
            var donutSize = compact ? 96f : 106f;
            var thickness = compact ? 10f : 11f;
            DrawConcentricDonut(ds, device, summary.Categories, 0f, 1f, donutSize, thickness, shortHero, ringSub, p);

            var rx = donutSize + 12f;
            var rw = w - rx;
            var topMeta = !string.IsNullOrWhiteSpace(summary.DeltaText)
                ? summary.DeltaText!
                : FormatUpdatedMeta(statusShort, summary.UpdatedAtLabel);
            DrawTextTrimmed(ds, topMeta, rx, 2f, rw, 10f, FontWeights.Normal, p.TextTertiary);
            DrawCategoryLegendRows(ds, summary.Categories, labels.EmptyTodayText, rx, compact ? 19f : 22f, rw, maxRows: 4, rowPitch: compact ? 19f : 21f, p);

            // Middle 3-column Bento KPI card
            var kpiY = compact ? 103f : 115f;
            var kpiH = compact ? 43f : 47f;
            DrawBentoCard(ds, 0f, kpiY, w, kpiH, 8f, p);

            var activeCount = Math.Max(summary.ActiveAppCount, summary.TopApps.Count);
            var topCatVal = summary.Categories.Count > 0
                ? $"{NonEmpty(summary.Categories[0].Label, "—")} {summary.Categories[0].SharePercent}%"
                : "—";
            var longestAppVal = summary.TopApps.Count > 0
                ? NonEmpty(summary.TopApps[0].Name, "—")
                : "—";

            var colW = w / 3f;
            DrawVerticalHairline(ds, colW, kpiY + 8f, kpiY + kpiH - 8f, p.Hairline);
            DrawVerticalHairline(ds, colW * 2f, kpiY + 8f, kpiY + kpiH - 8f, p.Hairline);

            DrawCenteredKpiCell(ds, NonEmpty(labels.ActiveAppsLabel, "Apps"), activeCount.ToString(CultureInfo.InvariantCulture), 0f, kpiY, colW, kpiH, p.TextPrimary, p);
            DrawCenteredKpiCell(ds, NonEmpty(labels.TopCategoryLabel, "Category"), topCatVal, colW, kpiY, colW, kpiH, p.TextPrimary, p);
            DrawCenteredKpiCell(ds, NonEmpty(labels.LongestAppLabel, "Top"), longestAppVal, colW * 2f, kpiY, colW, kpiH, p.TextPrimary, p);

            // Bottom Bento card: 常用应用 header + 2x3 grid of Top 6 apps
            var footerH = 18f;
            var appsY = kpiY + kpiH + (compact ? 6f : 8f);
            var appsH = h - footerH - (compact ? 4f : 6f) - appsY;
            DrawBentoCard(ds, 0f, appsY, w, appsH, 8f, p);

            DrawTextTrimmed(ds, NonEmpty(labels.TopAppsHeading, "Top apps"), 10f, appsY + 8f, 160f, 10.5f, FontWeights.SemiBold, p.TextSecondary);
            if (summary.TopApps.Count > 0)
            {
                DrawTextRight(ds, $"Top {Math.Min(6, summary.TopApps.Count)}", w - 10f, appsY + 8.5f, 70f, 10f, FontWeights.Normal, p.TextTertiary);
            }

            if (summary.TopApps.Count == 0)
            {
                DrawTextCentered(ds, NonEmpty(labels.EmptyTodayText, "—"), w * 0.5f, appsY + appsH * 0.55f, w - 24f, 11f, FontWeights.Normal, p.TextTertiary);
            }
            else
            {
                var gridTop = appsY + 29f;
                var rowPitch = (appsH - 35f) / 3f;
                var cellW = (w - 30f) * 0.5f;
                var maxApps = Math.Min(6, summary.TopApps.Count);

                for (var i = 0; i < maxApps; i++)
                {
                    var col = i % 2;
                    var row = i / 2;
                    var cx = 10f + col * (cellW + 10f);
                    var cy = gridTop + row * rowPitch;
                    var app = summary.TopApps[i];

                    DrawAppIcon(ds, device, app.IconPath, app.Name, app.ColorIndex, cx, cy + 2f, 22f, 5.5f);
                    var tx = cx + 28f;
                    var tw = cellW - 28f;
                    DrawTextTrimmed(ds, NonEmpty(app.Name, "—"), tx, cy - 1f, tw, 11f, FontWeights.Medium, p.TextPrimary);
                    DrawTextTrimmed(ds, NonEmpty(app.ShortDurationText, NonEmpty(app.DurationText, "0m")), tx, cy + 13.5f, tw, 10f, FontWeights.Normal, p.TextSecondary);
                    DrawProgressBar(ds, tx, cy + 28.5f, tw, 3f, (float)app.Share, SeriesColor(app.CategoryColorIndex, p.IsDark), p.RingTrack);
                }
            }

            // Footer: date + status dot & updated time
            var footY = h - 14.5f;
            var rightStatus = FormatUpdatedMeta(statusShort, summary.UpdatedAtLabel);
            var statusW = DrawStatusWithDotRight(ds, rightStatus, summary.Daemon, p, w, footY, 128f, 10.5f);
            DrawTextTrimmed(ds, NonEmpty(summary.DateLabel, labels.AppTitle), 2f, footY, Math.Max(60f, w - statusW - 8f), 10.5f, FontWeights.Normal, p.TextTertiary);
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 2. FluentTimeBars — 屏幕概览 · 柱状图（iOS Screen Time 双色分栏风格）
    // ═══════════════════════════════════════════════════════════════════════════

    private static void DrawBarsWidget(
        CanvasDrawingSession ds,
        CanvasDevice device,
        WidgetSummaryDto summary,
        WidgetSize size,
        float w,
        float h,
        bool compact,
        Palette p)
    {
        var labels = summary.Labels;
        var heroText = NonEmpty(summary.ScreenDurationText, NonEmpty(summary.ScreenShortDurationText, "0m"));
        var statusShort = ResolveStatusShort(summary.Daemon, labels);

        if (size == WidgetSize.Small)
        {
            // Left 160 DIP: auto-fitted bold hero duration + 15h seamless stacked bars
            const float leftW = 160f;
            DrawHeroFitted(ds, heroText, 0f, -1f, leftW - 4f, preferredSize: 18.5f, minSize: 13.5f, FontWeights.SemiBold, p.TextPrimary, out _, out _);

            var startHour = PickActive15HourStart(summary.HourlyBars);
            DrawHourlyStackedChart(
                ds,
                summary.HourlyBars,
                labels.HourTicks,
                x: 0f,
                y: 23f,
                width: leftW,
                height: h - 23f,
                startHour: startHour,
                hourCount: 15,
                compactAxisUnits: true,
                p);

            // Right 102 DIP Bento surface (rx = 8): Top 4 apps ([16x16 real icon] + duration)
            const float rightX = 166f;
            var rightW = w - rightX; // 102 DIP
            DrawBentoCard(ds, rightX, 0f, rightW, h, 8f, p);

            var pausedOrOffline = !summary.Daemon.Running || summary.Daemon.Paused;
            var listTopY = 7f;
            var maxApps = 4;

            if (pausedOrOffline)
            {
                DrawSmallStatusPillRight(ds, statusShort, summary.Daemon, p, w - 6f, 5f);
                listTopY = 23f;
                maxApps = 3;
            }

            if (summary.TopApps.Count == 0)
            {
                DrawTextCentered(ds, NonEmpty(labels.EmptyTodayText, "—"), rightX + rightW * 0.5f, h * 0.54f, rightW - 12f, 10f, FontWeights.Normal, p.TextTertiary);
            }
            else
            {
                var count = Math.Min(maxApps, summary.TopApps.Count);
                var availH = h - listTopY - 6f;
                var stepY = count > 1 ? (availH - 16f) / (count - 1) : 0f;
                for (var i = 0; i < count; i++)
                {
                    var app = summary.TopApps[i];
                    var ay = listTopY + i * stepY;
                    DrawAppIcon(ds, device, app.IconPath, app.Name, app.ColorIndex, rightX + 8f, ay, 16f, 4f);
                    var dur = NonEmpty(app.DurationText, NonEmpty(app.ShortDurationText, "0m"));
                    DrawTextTrimmed(ds, dur, rightX + 29f, ay + 0.5f, rightW - 35f, 10.5f, FontWeights.Medium, p.TextSecondary);
                }
            }
            return;
        }

        if (size == WidgetSize.Medium)
        {
            // Top clean section: bold hero duration + right concise delta/status
            var rightMeta = !string.IsNullOrWhiteSpace(summary.DeltaText)
                ? summary.DeltaText!
                : FormatUpdatedMeta(statusShort, summary.UpdatedAtLabel);
            var rightMaxW = 122f;
            var measuredRightW = Math.Min(rightMaxW, MeasureTextWidth(ds, rightMeta, 10.5f, FontWeights.Normal) + 2f);
            DrawTextRight(ds, rightMeta, w, 6.5f, measuredRightW, 10.5f, FontWeights.Normal, p.TextTertiary);

            var heroMaxW = Math.Max(132f, w - measuredRightW - 8f);
            DrawHeroFitted(ds, heroText, 0f, 0f, heroMaxW, preferredSize: 21.5f, minSize: 15.5f, FontWeights.SemiBold, p.TextPrimary, out _, out _);

            // Full 24h seamless stacked bar chart
            var chartY = compact ? 25f : 28f;
            var chartH = compact ? 55f : 68f;
            DrawHourlyStackedChart(
                ds,
                summary.HourlyBars,
                labels.HourTicks,
                x: 0f,
                y: chartY,
                width: w,
                height: chartH,
                startHour: 0,
                hourCount: 24,
                compactAxisUnits: false,
                p);

            // 3 colored category columns
            var catY = chartY + chartH + (compact ? 3f : 5f);
            DrawThreeColoredCategoryColumns(ds, summary.Categories, labels.EmptyTodayText, 0f, catY, w, titleSize: 10.5f, valSize: 12f, p);

            // Bottom full-width Bento tonal card (rx = 10): 2x2 grid of Top 4 apps
            var cardY = compact ? 119f : 142f;
            var cardH = h - cardY;
            DrawBentoCard(ds, 0f, cardY, w, cardH, 10f, p);
            DrawBentoAppGrid(ds, device, summary.TopApps, labels.EmptyTodayText, 0f, cardY, w, cardH, maxApps: 4, rows: 2, iconSize: 22f, bottomReserve: 0f, p);
            return;
        }

        // Large (268 x 400 normal | 268 x 366 compact)
        {
            var rightDate = NonEmpty(summary.DateLabel, statusShort);
            var dateW = Math.Min(108f, MeasureTextWidth(ds, rightDate, 11f, FontWeights.Normal) + 2f);
            DrawTextRight(ds, rightDate, w, 7.5f, dateW, 11f, FontWeights.Normal, p.TextSecondary);

            var heroMaxW = Math.Max(148f, w - dateW - 8f);
            DrawHeroFitted(ds, heroText, 0f, 0f, heroMaxW, preferredSize: 23.5f, minSize: 16.5f, FontWeights.SemiBold, p.TextPrimary, out _, out _);

            var subDelta = !string.IsNullOrWhiteSpace(summary.DeltaText)
                ? summary.DeltaText!
                : FormatUpdatedMeta(statusShort, summary.UpdatedAtLabel);
            DrawTextTrimmed(ds, subDelta, 0f, 27.5f, w, 11f, FontWeights.Normal, p.TextTertiary);

            var chartY = compact ? 45f : 48f;
            var chartH = compact ? 86f : 102f;
            DrawHourlyStackedChart(
                ds,
                summary.HourlyBars,
                labels.HourTicks,
                x: 0f,
                y: chartY,
                width: w,
                height: chartH,
                startHour: 0,
                hourCount: 24,
                compactAxisUnits: false,
                p);

            var catY = chartY + chartH + (compact ? 4f : 6f);
            DrawThreeColoredCategoryColumns(ds, summary.Categories, labels.EmptyTodayText, 0f, catY, w, titleSize: 11f, valSize: 13f, p);

            var cardY = compact ? 176f : 200f;
            var cardH = h - cardY;
            DrawBentoCard(ds, 0f, cardY, w, cardH, 10f, p);

            const float footerReserve = 26f;
            DrawBentoAppGrid(ds, device, summary.TopApps, labels.EmptyTodayText, 0f, cardY, w, cardH, maxApps: 6, rows: 3, iconSize: 26f, bottomReserve: footerReserve, p);

            // Subtle bottom hairline inside Bento card + active app count & status · HH:mm
            var lineY = cardY + cardH - footerReserve;
            DrawHorizontalHairline(ds, 11f, w - 11f, lineY, p.Hairline);

            var activeCount = Math.Max(summary.ActiveAppCount, summary.TopApps.Count);
            var leftActive = $"{NonEmpty(labels.ActiveAppsLabel, "Apps")} {activeCount}";
            var rightStatus = FormatUpdatedMeta(statusShort, summary.UpdatedAtLabel);
            var statusW = DrawStatusWithDotRight(ds, rightStatus, summary.Daemon, p, w - 11f, lineY + 6.5f, 130f, 10.5f);
            DrawTextTrimmed(ds, leftActive, 11f, lineY + 6.5f, Math.Max(60f, w - 22f - statusW - 8f), 10.5f, FontWeights.Normal, p.TextTertiary);
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 3. FluentTimeTrends — 周期与趋势
    // ═══════════════════════════════════════════════════════════════════════════

    private static void DrawTrendsWidget(
        CanvasDrawingSession ds,
        WidgetSummaryDto summary,
        WidgetSize size,
        float w,
        float h,
        bool compact,
        Palette p)
    {
        var labels = summary.Labels;
        var trends = summary.Trends;
        var avgShort = NonEmpty(trends.DailyAvgShortText, NonEmpty(trends.DailyAvgText, "0m"));
        var avgFull = NonEmpty(trends.DailyAvgText, avgShort);
        var weekDelta = !string.IsNullOrWhiteSpace(trends.WeekDeltaText) ? trends.WeekDeltaText! : "—";
        var streakText = NonEmpty(trends.StreakText, "0d");
        var statusShort = ResolveStatusShort(summary.Daemon, labels);

        if (size == WidgetSize.Small)
        {
            var avgLabel = NonEmpty(labels.DailyAvgLabel, "7d avg");
            var lblW = MeasureTextWidth(ds, avgLabel, 10.5f, FontWeights.Normal);
            DrawTextTrimmed(ds, avgLabel, 0f, 6.5f, 70f, 10.5f, FontWeights.Normal, p.TextTertiary);

            float rightReserved;
            if (!summary.Daemon.Running || summary.Daemon.Paused)
            {
                rightReserved = DrawSmallStatusPillRight(ds, statusShort, summary.Daemon, p, w, 2f) + 6f;
            }
            else
            {
                var vsLine = !string.IsNullOrWhiteSpace(trends.WeekDeltaText)
                    ? $"{NonEmpty(labels.VsLastWeekLabel, "vs")} {trends.WeekDeltaText}"
                    : $"{NonEmpty(labels.StreakLabel, "Streak")} {streakText}";
                rightReserved = Math.Min(108f, MeasureTextWidth(ds, vsLine, 10.5f, FontWeights.Medium) + 2f);
                DrawTextRight(ds, vsLine, w, 6.5f, rightReserved, 10.5f, FontWeights.Medium, p.TextSecondary);
            }

            var valX = Math.Min(72f, lblW + 6f);
            var valMaxW = Math.Max(64f, w - valX - rightReserved - 6f);
            DrawHeroFitted(ds, avgShort, valX, -1f, valMaxW, preferredSize: 18.5f, minSize: 13.5f, FontWeights.SemiBold, p.TextPrimary, out _, out _);

            DrawTrend7dChart(ds, summary.Trend7d, trends.AvgRatio, 0f, 27f, w, h - 27f, p);
            return;
        }

        if (size == WidgetSize.Medium)
        {
            var kpiH = compact ? 40f : 44f;
            DrawThreeKpiBentoRow(
                ds,
                0f,
                kpiH,
                w,
                NonEmpty(labels.DailyAvgLabel, "7d avg"), avgShort, p.TextPrimary,
                NonEmpty(labels.VsLastWeekLabel, "vs last week"), weekDelta, p.TextPrimary,
                NonEmpty(labels.StreakLabel, "Streak"), streakText, p.Accent,
                p);

            var midY = kpiH + (compact ? 6f : 8f);
            var peakRight = $"{NonEmpty(labels.PeakHourLabel, "Peak")} {NonEmpty(trends.PeakHourLabel, "—")}";
            DrawSectionHeaderRow(ds, NonEmpty(labels.TrendHeading, "7-day trend"), peakRight, 0f, midY, w, p);

            var chartY = midY + 16f;
            var chartH = compact ? 50f : 62f;
            DrawTrend7dChart(ds, summary.Trend7d, trends.AvgRatio, 0f, chartY, w, chartH, p);

            var heatCardY = chartY + chartH + (compact ? 6f : 8f);
            var heatCardH = h - heatCardY;
            DrawBentoCard(ds, 0f, heatCardY, w, heatCardH, 8f, p);
            DrawSectionHeaderRow(
                ds,
                NonEmpty(labels.Heatmap28dHeading, "28 days"),
                NonEmpty(trends.TotalDaysText, streakText),
                10f,
                heatCardY + (compact ? 6f : 8f),
                w - 20f,
                p);

            var matrixY = heatCardY + (compact ? 22f : 25f);
            var matrixH = heatCardH - (compact ? 28f : 33f);
            DrawHeatmap28dMatrix(ds, trends.Heatmap28d, summary.Locale, summary.Trend7d, 10f, matrixY, w - 20f, matrixH, p);
            return;
        }

        // Large (268 x 400 normal | 268 x 366 compact)
        {
            var rightStatus = FormatUpdatedMeta(statusShort, summary.UpdatedAtLabel);
            var statusW = DrawStatusWithDotRight(ds, rightStatus, summary.Daemon, p, w, 6.5f, 118f, 10.5f);

            var avgLabel = NonEmpty(labels.DailyAvgLabel, "7d avg");
            var avgLabelW = Math.Min(68f, MeasureTextWidth(ds, avgLabel, 11f, FontWeights.Normal) + 4f);
            var heroMaxW = Math.Max(84f, w - statusW - avgLabelW - 10f);
            DrawHeroFitted(ds, avgFull, 0f, 0f, heroMaxW, preferredSize: 21.5f, minSize: 15.5f, FontWeights.SemiBold, p.TextPrimary, out var heroActualW, out _);
            DrawTextTrimmed(ds, avgLabel, heroActualW + 6f, 7f, avgLabelW, 11f, FontWeights.Normal, p.TextSecondary);

            var subLine = !string.IsNullOrWhiteSpace(trends.WeekDeltaText)
                ? $"{NonEmpty(trends.WeekTotalText, avgFull)} · {NonEmpty(labels.VsLastWeekLabel, "vs")} {trends.WeekDeltaText}"
                : NonEmpty(trends.WeekTotalText, avgFull);
            DrawTextTrimmed(ds, subLine, 0f, 26f, w, 10.5f, FontWeights.Normal, p.TextTertiary);

            // Bento Card 1: 7-day trend
            var c1Y = compact ? 44f : 48f;
            var c1H = compact ? 90f : 104f;
            DrawBentoCard(ds, 0f, c1Y, w, c1H, 8f, p);
            var peakRight = $"{NonEmpty(labels.PeakHourLabel, "Peak")} {NonEmpty(trends.PeakHourLabel, "—")}";
            DrawSectionHeaderRow(ds, NonEmpty(labels.TrendHeading, "7-day trend"), peakRight, 10f, c1Y + 7.5f, w - 20f, p);
            DrawTrend7dChart(ds, summary.Trend7d, trends.AvgRatio, 10f, c1Y + 24f, w - 20f, c1H - 30f, p);

            // Bento Card 2: 28-day heatmap + streak + 少 □□□□□ 多 legend & total_days_text
            var c2Y = c1Y + c1H + (compact ? 6f : 8f);
            var c2H = compact ? 136f : 148f;
            DrawBentoCard(ds, 0f, c2Y, w, c2H, 8f, p);
            DrawTextTrimmed(ds, NonEmpty(labels.Heatmap28dHeading, "28 days"), 10f, c2Y + 7.5f, 150f, 10.5f, FontWeights.SemiBold, p.TextSecondary);
            var streakBadge = $"{NonEmpty(labels.StreakLabel, "Streak")} {streakText}";
            DrawTextRight(ds, streakBadge, w - 10f, c2Y + 7.5f, 106f, 10f, FontWeights.SemiBold, p.Accent);

            var heatTop = c2Y + 25f;
            var heatH = c2H - 46f;
            DrawHeatmap28dMatrix(ds, trends.Heatmap28d, summary.Locale, summary.Trend7d, 10f, heatTop, w - 20f, heatH, p);

            var footY = c2Y + c2H - 17f;
            DrawFiveLevelLegend(ds, 10f, footY, NonEmpty(labels.LessLabel, "Less"), NonEmpty(labels.MoreLabel, "More"), p);
            DrawTextRight(ds, NonEmpty(trends.TotalDaysText, streakText), w - 10f, footY - 1f, 110f, 9.5f, FontWeights.Normal, p.TextTertiary);

            // Bento Card 3: week_categories_heading + segmented multi-color proportion bar + colored dot legends
            var c3Y = c2Y + c2H + (compact ? 6f : 8f);
            var c3H = h - c3Y;
            DrawBentoCard(ds, 0f, c3Y, w, c3H, 8f, p);

            var catRight = summary.Categories.Count > 0
                ? $"{NonEmpty(summary.Categories[0].Label, "—")} {summary.Categories[0].SharePercent}%"
                : string.Empty;
            DrawSectionHeaderRow(ds, NonEmpty(labels.WeekCategoriesHeading, NonEmpty(labels.CategoriesHeading, "Categories")), catRight, 10f, c3Y + 7.5f, w - 20f, p);

            DrawSegmentedProportionBar(ds, ds, summary.Categories, 10f, c3Y + 29f, w - 20f, 8f, p);
            DrawCategoryDotInlineRow(ds, summary.Categories, labels.EmptyTodayText, 10f, c3Y + c3H - 22f, w - 20f, p);
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 4. FluentTimeInput — 键鼠活跃
    // ═══════════════════════════════════════════════════════════════════════════

    private static void DrawInputWidget(
        CanvasDrawingSession ds,
        WidgetSummaryDto summary,
        WidgetSize size,
        float w,
        float h,
        bool compact,
        Palette p)
    {
        var labels = summary.Labels;
        var input = summary.Input;
        var kb = summary.Keyboard;
        var statusShort = ResolveStatusShort(summary.Daemon, labels);

        var keysVal = NonEmpty(input.KeysText, "0");
        var clicksVal = NonEmpty(input.ClicksText, "0");
        var mouseVal = NonEmpty(input.MouseDistanceText, "0 m");

        if (size == WidgetSize.Small)
        {
            DrawThreeKpiBentoRow(
                ds,
                0f,
                44f,
                w,
                NonEmpty(labels.KeysLabel, "Keys"), keysVal, p.Accent,
                NonEmpty(labels.ClicksLabel, "Clicks"), clicksVal, p.TextPrimary,
                NonEmpty(labels.MouseLabel, "Mouse"), mouseVal, p.TextPrimary,
                p);

            float rightReserved;
            if (!summary.Daemon.Running || summary.Daemon.Paused)
            {
                rightReserved = DrawSmallStatusPillRight(ds, statusShort, summary.Daemon, p, w, 49f) + 6f;
            }
            else
            {
                var rightDelta = !string.IsNullOrWhiteSpace(kb.KeysDeltaText)
                    ? kb.KeysDeltaText!
                    : NonEmpty(kb.PeakHourText, statusShort);
                rightReserved = Math.Min(128f, MeasureTextWidth(ds, rightDelta, 10f, FontWeights.Normal) + 2f);
                DrawTextRight(ds, rightDelta, w, 50f, rightReserved, 10f, FontWeights.Normal, p.TextSecondary);
            }

            DrawTextTrimmed(ds, NonEmpty(labels.HourlyKeysHeading, "24h"), 0f, 50f, Math.Max(60f, w - rightReserved - 6f), 10f, FontWeights.Normal, p.TextTertiary);
            DrawKeystrokeHourlyChart(ds, kb.HourlyKeys, labels.HourTicks, 0f, 66f, w, h - 66f, compactSparkline: true, p);
            return;
        }

        if (size == WidgetSize.Medium)
        {
            var kpiH = compact ? 40f : 44f;
            DrawThreeKpiBentoRow(
                ds,
                0f,
                kpiH,
                w,
                NonEmpty(labels.KeysLabel, "Keys"), keysVal, p.Accent,
                NonEmpty(labels.ClicksLabel, "Clicks"), clicksVal, p.TextPrimary,
                NonEmpty(labels.MouseLabel, "Mouse"), mouseVal, p.TextPrimary,
                p);

            var midY = kpiH + (compact ? 6f : 8f);
            DrawSectionHeaderRow(ds, NonEmpty(labels.HourlyKeysHeading, "24h keystrokes"), NonEmpty(kb.PeakHourText, "—"), 0f, midY, w, p);

            var chartY = midY + 16f;
            var chartH = compact ? 50f : 63f;
            DrawKeystrokeHourlyChart(ds, kb.HourlyKeys, labels.HourTicks, 0f, chartY, w, chartH, compactSparkline: false, p);

            var scCardY = chartY + chartH + (compact ? 6f : 9f);
            var scCardH = h - scCardY;
            DrawBentoCard(ds, 0f, scCardY, w, scCardH, 8f, p);
            var medScRight = kb.TopShortcuts.Count > 0 ? $"Top {Math.Min(4, kb.TopShortcuts.Count)}" : string.Empty;
            DrawSectionHeaderRow(
                ds,
                NonEmpty(labels.ShortcutsHeading, "Top shortcuts"),
                medScRight,
                10f,
                scCardY + (compact ? 6f : 8f),
                w - 20f,
                p);

            DrawShortcutsKeycapGrid(
                ds,
                kb.TopShortcuts,
                labels.EmptyTodayText,
                10f,
                scCardY + (compact ? 25f : 28f),
                w - 20f,
                scCardH - (compact ? 31f : 35f),
                maxShortcuts: 4,
                rows: 2,
                p);
            return;
        }

        // Large (268 x 400 normal | 268 x 366 compact)
        {
            var rightStatus = FormatUpdatedMeta(statusShort, summary.UpdatedAtLabel);
            var statusW = DrawStatusWithDotRight(ds, rightStatus, summary.Daemon, p, w, 6.5f, 118f, 10.5f);

            var keysLabel = NonEmpty(labels.KeysLabel, "Keys");
            var keysLblW = Math.Min(64f, MeasureTextWidth(ds, keysLabel, 11.5f, FontWeights.Normal) + 4f);
            var heroMaxW = Math.Max(84f, w - statusW - keysLblW - 10f);
            DrawHeroFitted(ds, keysVal, 0f, -0.5f, heroMaxW, preferredSize: 23f, minSize: 16.5f, FontWeights.SemiBold, p.Accent, out var heroActualW, out _);
            DrawTextTrimmed(ds, keysLabel, heroActualW + 6f, 7f, keysLblW, 11.5f, FontWeights.Normal, p.TextSecondary);

            var subDelta = !string.IsNullOrWhiteSpace(kb.KeysDeltaText)
                ? kb.KeysDeltaText!
                : NonEmpty(labels.PrivacyKeysNote, "—");
            DrawTextTrimmed(ds, subDelta, 0f, 26f, w, 10.5f, FontWeights.Normal, p.TextTertiary);

            // 4-col Bento card (LClick / RClick / Scroll / Mouse)
            var mCardY = compact ? 44f : 48f;
            var mCardH = compact ? 41f : 45f;
            DrawBentoCard(ds, 0f, mCardY, w, mCardH, 8f, p);
            var colW = w * 0.25f;
            for (var c = 1; c < 4; c++)
            {
                DrawVerticalHairline(ds, colW * c, mCardY + 8f, mCardY + mCardH - 8f, p.Hairline);
            }
            DrawCenteredKpiCell(ds, NonEmpty(labels.LclickLabel, "L-Click"), NonEmpty(kb.LclickText, "0"), 0f, mCardY, colW, mCardH, p.TextPrimary, p, valSize: 12f);
            DrawCenteredKpiCell(ds, NonEmpty(labels.RclickLabel, "R-Click"), NonEmpty(kb.RclickText, "0"), colW, mCardY, colW, mCardH, p.TextPrimary, p, valSize: 12f);
            DrawCenteredKpiCell(ds, NonEmpty(labels.ScrollLabel, "Scroll"), NonEmpty(kb.ScrollText, "0"), colW * 2f, mCardY, colW, mCardH, p.TextPrimary, p, valSize: 12f);
            DrawCenteredKpiCell(ds, NonEmpty(labels.MouseLabel, "Mouse"), mouseVal, colW * 3f, mCardY, colW, mCardH, p.TextPrimary, p, valSize: 12f);

            // Bento 61-key ANSI Keyboard Heatmap card
            var kbdCardY = mCardY + mCardH + (compact ? 6f : 8f);
            var kbdCardH = compact ? 138f : 151f;
            DrawBentoCard(ds, 0f, kbdCardY, w, kbdCardH, 8f, p);

            DrawTextTrimmed(ds, NonEmpty(labels.KeyHeatmapHeading, "Key heatmap"), 10f, kbdCardY + 7.5f, 142f, 10.5f, FontWeights.SemiBold, p.TextSecondary);
            var legendW = MeasureFiveLevelLegendWidth(ds, NonEmpty(labels.LessLabel, "Less"), NonEmpty(labels.MoreLabel, "More"));
            DrawFiveLevelLegend(ds, w - 10f - legendW, kbdCardY + 9f, NonEmpty(labels.LessLabel, "Less"), NonEmpty(labels.MoreLabel, "More"), p);

            var ansiTop = kbdCardY + (compact ? 25f : 27f);
            var ansiH = kbdCardH - (compact ? 45f : 49f);
            DrawAnsi61KeyboardHeatmap(ds, kb.AnsiHeatLevels, 11f, ansiTop, w - 22f, ansiH, p);

            var kbdFootY = kbdCardY + kbdCardH - 16.5f;
            var peakTxt = NonEmpty(kb.PeakHourText, string.Empty);
            var peakW = string.IsNullOrEmpty(peakTxt) || peakTxt == "—"
                ? 0f
                : Math.Min(92f, MeasureTextWidth(ds, peakTxt, 9.5f, FontWeights.Normal) + 4f);
            if (peakW > 0f)
            {
                DrawTextRight(ds, peakTxt, w - 10f, kbdFootY, peakW, 9.5f, FontWeights.Normal, p.TextTertiary);
            }
            DrawTextTrimmed(ds, NonEmpty(labels.PrivacyKeysNote, string.Empty), 10f, kbdFootY, Math.Max(80f, w - 20f - peakW - 6f), 9f, FontWeights.Normal, p.TextTertiary);

            // Bottom Bento Shortcuts card (2x3 tactile 3D Keycap Pills)
            var scCardY = kbdCardY + kbdCardH + (compact ? 6f : 8f);
            var scCardH = h - scCardY;
            DrawBentoCard(ds, 0f, scCardY, w, scCardH, 8f, p);
            var topScRight = kb.TopShortcuts.Count > 0 ? $"Top {Math.Min(6, kb.TopShortcuts.Count)}" : string.Empty;
            DrawSectionHeaderRow(ds, NonEmpty(labels.ShortcutsHeading, "Top shortcuts"), topScRight, 10f, scCardY + 7.5f, w - 20f, p);

            DrawShortcutsKeycapGrid(
                ds,
                kb.TopShortcuts,
                labels.EmptyTodayText,
                10f,
                scCardY + (compact ? 25f : 27f),
                w - 20f,
                scCardH - (compact ? 31f : 34f),
                maxShortcuts: 6,
                rows: 3,
                p);
        }
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 图表与核心视觉组件绘制辅助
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

            // 确保极小分类在 innerR 处仍保留清晰可见实心弧宽，不被 2.2 DIP 径向切口吞没
            var minSpan = MathF.Min(twoPi / (active.Count * 1.5f), (gapDip + 2.6f) / innerR);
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

            // 构建所有分界角处的平行 2.2 DIP 透明径向切口遮罩几何体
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
                var a0 = bounds[i];
                var a1 = bounds[i + 1];
                using var wedge = CreateSectorWedgeGeometry(creator, center, wedgeR, a0, a1);
                using var slice = cutRing.CombineWith(wedge, Matrix3x2.Identity, CanvasGeometryCombine.Intersect);
                ds.FillGeometry(slice, active[i].Color);
            }
        }

        // 圆环几何正中心双行读数（自动字号阶梯拟合，永不溢出内孔、永不出现省略号）
        var holeMaxW = Math.Max(36f, innerR * 1.76f);
        var prefHero = size <= 88f ? 14f : size <= 102f ? 16f : 17f;
        var subSize = size <= 88f ? 9.2f : 9.8f;

        var chosenSize = FitFontSize(ds, centerPrimary, holeMaxW, prefHero, minSize: 9.5f, FontWeights.SemiBold);
        var totalBlockH = chosenSize * 1.15f + subSize * 1.18f;
        var topStartY = center.Y - totalBlockH * 0.5f - 1f;

        DrawTextTrimmed(ds, centerPrimary, center.X - holeMaxW * 0.5f, topStartY, holeMaxW, chosenSize, FontWeights.SemiBold, p.TextPrimary, CanvasHorizontalAlignment.Center);
        DrawTextTrimmed(ds, centerSecondary, center.X - holeMaxW * 0.5f, topStartY + chosenSize * 1.18f, holeMaxW, subSize, FontWeights.Normal, p.TextSecondary, CanvasHorizontalAlignment.Center);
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

        var axisReserve = compactAxisUnits ? 22f : 27f;
        var rawSlotW = MathF.Floor((width - axisReserve) / count);
        var slotW = Math.Max(6f, rawSlotW);
        var plotW = slotW * count;
        var barW = Math.Clamp(MathF.Round(slotW * 0.60f), 4f, 7f);
        var barOffset = MathF.Floor((slotW - barW) * 0.5f);

        var topY = SnapHalf(y + 5f);
        var baseY = SnapHalf(y + height - 14f);
        var plotH = Math.Max(16f, baseY - topY);
        var midY = SnapHalf(topY + plotH * 0.5f);

        using var dashStyle = CreateDashStyle(2.5f, 2.5f);
        ds.DrawLine(x, topY, x + plotW, topY, p.GridLine, 0.5f);
        ds.DrawLine(x, midY, x + plotW, midY, p.GridLine, 0.5f, dashStyle);
        ds.DrawLine(x, baseY, x + plotW, baseY, p.GridStrong, 0.6f);

        // 右侧 60分 / 30分 / 0 刻度标签
        var (lbl60, lbl30) = ResolveMinuteAxisLabels(hourTicks, compactAxisUnits);
        var axisX = x + plotW + 3.5f;
        var axisMaxW = Math.Max(16f, width - plotW - 3.5f);
        DrawTextTrimmed(ds, lbl60, axisX, topY - 5.5f, axisMaxW, 8.5f, FontWeights.Normal, p.TextTertiary);
        DrawTextTrimmed(ds, lbl30, axisX, midY - 5.5f, axisMaxW, 8.5f, FontWeights.Normal, p.TextTertiary);
        DrawTextTrimmed(ds, "0", axisX, baseY - 5.5f, axisMaxW, 8.5f, FontWeights.Normal, p.TextTertiary);

        // 每 6 小时垂直虚线引导线（iOS 标志性向下延伸至时间文本左侧）
        var hourSuffix = ExtractHourSuffix(hourTicks);
        for (var i = 0; i < count; i += 6)
        {
            var gx = SnapHalf(x + i * slotW);
            ds.DrawLine(gx, topY, gx, y + height - 1.5f, p.GridLine, 0.5f, dashStyle);

            var clockHr = firstHour + i;
            var tickLbl = (firstHour == 0 && count == 24 && i / 6 < hourTicks.Count && !string.IsNullOrWhiteSpace(hourTicks[i / 6]))
                ? hourTicks[i / 6]
                : $"{clockHr}{hourSuffix}";
            DrawTextTrimmed(ds, tickLbl, gx + 2.5f, baseY + 1.5f, Math.Max(20f, slotW * 5.5f), 8.5f, FontWeights.Normal, p.TextTertiary);
        }

        // 快速映射 hour -> slot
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

            var barH = MathF.Max(3.5f, MathF.Round(plotH * (float)(effectiveSecs / 3600.0) * 2f) * 0.5f);
            var barTopY = baseY - barH;
            var barX = x + i * slotW + barOffset;

            using var clipGeom = CreateTopRoundedRectGeometry(ds, barX, barTopY, barW, barH, 2.4f);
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
        var barW = Math.Clamp(MathF.Round(slotW * 0.48f), 14f, 20f);

        var topY = y + 4f;
        var baseY = SnapHalf(y + height - 15f);
        var plotH = Math.Max(14f, baseY - topY);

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
                using var stub = CreateTopRoundedRectGeometry(ds, bx, baseY - 3f, barW, 3f, 1.5f);
                ds.FillGeometry(stub, p.RingTrack);
            }
            else
            {
                var r = Math.Clamp((float)day.Ratio, 0f, 1f);
                var bh = MathF.Max(6f, MathF.Round(plotH * r * 2f) * 0.5f);
                using var barGeom = CreateTopRoundedRectGeometry(ds, bx, baseY - bh, barW, bh, 3.2f);
                ds.FillGeometry(barGeom, isToday ? p.Accent : p.AccentBar);
            }

            DrawTextTrimmed(
                ds,
                lbl,
                cx - slotW * 0.5f,
                baseY + 2f,
                slotW,
                9.5f,
                isToday ? FontWeights.SemiBold : FontWeights.Normal,
                isToday ? p.Accent : p.TextTertiary,
                CanvasHorizontalAlignment.Center);
        }

        var clampedAvg = Math.Clamp((float)avgRatio, 0f, 1f);
        if (clampedAvg > 0.02f)
        {
            var avgY = SnapHalf(Math.Clamp(baseY - plotH * clampedAvg, topY, baseY - 3f));
            using var dash = CreateDashStyle(3.5f, 2.5f);
            ds.DrawLine(x + 2f, avgY, x + width - 2f, avgY, p.IsDark ? Color.FromArgb(145, 0x99, 0xEB, 0xFF) : Color.FromArgb(135, 0x00, 0x4E, 0x98), 0.9f, dash);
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
        const float headerH = 13f;
        const float gapX = 4.5f;
        const float gapY = 3.5f;

        var gridW = Math.Max(80f, width - labelW);
        var cellW = (gridW - gapX * (colCount - 1)) / colCount;
        var gridH = Math.Max(32f, height - headerH);
        var cellH = Math.Clamp((gridH - gapY * (rowCount - 1)) / rowCount, 8f, 15f);

        var weekdays = ResolveMondayToSundayHeaders(locale, trend7d);
        for (var c = 0; c < colCount; c++)
        {
            var cellX = x + labelW + c * (cellW + gapX);
            DrawTextTrimmed(ds, weekdays[c], cellX - 2f, y - 1f, cellW + 4f, 8.8f, FontWeights.Normal, p.TextTertiary, CanvasHorizontalAlignment.Center);
        }

        using var futureDash = CreateDashStyle(2f, 2f);
        var todayStroke = p.IsDark ? Color.FromArgb(220, 0xFF, 0xFF, 0xFF) : Color.FromArgb(210, 0x00, 0x3E, 0x92);

        for (var r = 0; r < rowCount; r++)
        {
            var rowDto = r < rows.Count ? rows[r] : null;
            var cy = y + headerH + r * (cellH + gapY);

            if (rowDto is not null && !string.IsNullOrWhiteSpace(rowDto.Label))
            {
                DrawTextTrimmed(ds, rowDto.Label, x, cy + (cellH - 12f) * 0.5f, labelW - 3f, 9f, FontWeights.Normal, p.TextTertiary);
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
                    ds.DrawRoundedRectangle(insetRect, 2.8f, 2.8f, p.Hairline, 0.7f, futureDash);
                    continue;
                }

                ds.FillRoundedRectangle(rect, 3f, 3f, HeatCellFill(lvl, p.IsDark));
                if (c == todayCol)
                {
                    var ringRect = new Rect(cx + 0.4, cy + 0.4, Math.Max(1.0, cellW - 0.8), Math.Max(1.0, cellH - 0.8));
                    ds.DrawRoundedRectangle(ringRect, 2.8f, 2.8f, todayStroke, 1.2f);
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
        var slotW = MathF.Floor(width / count); // 268 / 24 = 11 DIP -> 264 DIP
        var plotW = slotW * count;
        var originX = x + MathF.Floor((width - plotW) * 0.5f);
        var barW = Math.Clamp(slotW - 4f, 5f, 7.5f);
        var barOffset = MathF.Floor((slotW - barW) * 0.5f);

        var topY = y + (compactSparkline ? 2f : 4f);
        var baseY = SnapHalf(y + height - (compactSparkline ? 2f : 14f));
        var plotH = Math.Max(10f, baseY - topY);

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
                DrawTextTrimmed(ds, ticks[t], tx + 1.5f, baseY + 1.5f, slotW * 5.5f, 8.8f, FontWeights.Normal, p.TextTertiary);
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

        var stubH = compactSparkline ? 2f : 2.5f;
        for (var h = 0; h < count; h++)
        {
            var bx = originX + h * slotW + barOffset;
            var val = h < limit ? hourlyKeys[h] : 0L;
            if (val <= 0 || maxKeys <= 0)
            {
                using var stub = CreateTopRoundedRectGeometry(ds, bx, baseY - stubH, barW, stubH, 1.2f);
                ds.FillGeometry(stub, p.RingTrack);
                continue;
            }

            var ratio = Math.Clamp((float)(val / (double)maxKeys), 0f, 1f);
            var bh = MathF.Max(compactSparkline ? 3.5f : 4.5f, MathF.Round(plotH * ratio * 2f) * 0.5f);
            using var barGeom = CreateTopRoundedRectGeometry(ds, bx, baseY - bh, barW, bh, 2.3f);
            ds.FillGeometry(barGeom, h == peakHour ? p.Accent : p.AccentBar);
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
        // 每行严格 60 个四分之一单位 (15.00u)
        const int rowCount = 5;
        const float gapX = 1.8f;
        const float gapY = 2.0f;
        var quarterW = width / 60f;
        var keyH = Math.Clamp((height - gapY * (rowCount - 1)) / rowCount, 12f, 17f);
        var totalH = keyH * rowCount + gapY * (rowCount - 1);
        var startY = y + Math.Max(0f, (height - totalH) * 0.5f);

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
                var kw = Math.Max(4f, x1 - x0 - gapX);
                var lvl = keyIdx < levels61.Count ? Math.Clamp(levels61[keyIdx], 0, 4) : 0;
                keyIdx++;

                var keyRect = new Rect(kx, ky, kw, keyH);
                ds.FillRoundedRectangle(keyRect, 2.6f, 2.6f, HeatCellFill(lvl, p.IsDark));
                ds.DrawRoundedRectangle(keyRect, 2.6f, 2.6f, p.KeyStroke, 0.55f);

                if (!string.IsNullOrEmpty(def.Legend))
                {
                    var legendColor = HeatKeyLegendColor(lvl, p);
                    var weight = lvl >= 3 ? FontWeights.SemiBold : FontWeights.Medium;
                    DrawTextCentered(ds, def.Legend, kx + kw * 0.5f, ky + keyH * 0.5f, kw, 7.6f, weight, legendColor);
                }
            }
        }
    }

    private static void DrawShortcutsKeycapGrid(
        CanvasDrawingSession ds,
        IReadOnlyList<WidgetShortcutDto> shortcuts,
        string emptyText,
        float x,
        float y,
        float width,
        float height,
        int maxShortcuts,
        int rows,
        Palette p)
    {
        if (shortcuts.Count == 0)
        {
            DrawTextCentered(ds, NonEmpty(emptyText, "—"), x + width * 0.5f, y + height * 0.48f, width, 10.5f, FontWeights.Normal, p.TextTertiary);
            return;
        }

        var count = Math.Min(maxShortcuts, shortcuts.Count);
        var actualRows = Math.Max(1, Math.Min(rows, (count + 1) / 2));
        const float colGap = 12f;
        var colW = (width - colGap) * 0.5f;
        const float capH = 18.5f;
        var maxNaturalGap = rows == 2 ? 12f : 11f;
        var availGap = actualRows > 1 ? (height - actualRows * capH) / (actualRows - 1) : 0f;
        var rowGap = Math.Clamp(availGap, 5f, maxNaturalGap);
        var totalUsedH = actualRows * capH + Math.Max(0, actualRows - 1) * rowGap;
        var startY = y + Math.Max(0f, (height - totalUsedH) * 0.45f);
        var rowStep = capH + rowGap;

        for (var i = 0; i < count; i++)
        {
            var col = i % 2;
            var row = i / 2;
            var cx = x + col * (colW + colGap);
            var cy = startY + row * rowStep;

            var item = shortcuts[i];
            var countStr = NonEmpty(item.CountText, item.Count.ToString(CultureInfo.InvariantCulture));
            var countW = Math.Min(36f, MeasureTextWidth(ds, countStr, 11f, FontWeights.SemiBold) + 2f);
            DrawTextRight(ds, countStr, cx + colW, cy + 1.5f, countW, 11f, FontWeights.SemiBold, p.TextSecondary);

            var tokens = SplitShortcutTokens(item.Combo);
            var maxCapsRight = cx + colW - countW - 4f;
            var curX = cx;

            for (var t = 0; t < tokens.Count; t++)
            {
                if (t > 0)
                {
                    if (curX + 9f > maxCapsRight) break;
                    DrawTextCentered(ds, "+", curX + 3.5f, cy + capH * 0.5f - 0.5f, 8f, 9f, FontWeights.Medium, p.TextTertiary);
                    curX += 8f;
                }

                var tok = tokens[t];
                var tokTextW = MeasureTextWidth(ds, tok, 9.5f, FontWeights.SemiBold);
                var capW = Math.Clamp(MathF.Ceiling(tokTextW + 9f), 19f, Math.Max(19f, maxCapsRight - curX));
                if (curX + 14f > maxCapsRight) break;

                // 3D 触感立体键帽：1px 底部阴影 + 抬升键面填充 + 1px 精细描边 + 居中粗体键名
                ds.FillRoundedRectangle(new Rect(curX, cy + 1.0, capW, capH), 4f, 4f, p.KeycapShadow);
                var capRect = new Rect(curX, cy, capW, capH);
                ds.FillRoundedRectangle(capRect, 4f, 4f, p.KeycapFill);
                ds.DrawRoundedRectangle(capRect, 4f, 4f, p.KeycapBorder, 0.6f);
                DrawTextCentered(ds, tok, curX + capW * 0.5f, cy + capH * 0.5f, capW - 3f, 9.5f, FontWeights.SemiBold, p.TextPrimary);

                curX += capW + 1.5f;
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
    // Bento 卡片、真实图标缓存与排版原语
    // ═══════════════════════════════════════════════════════════════════════════

    private static void DrawBentoCard(
        CanvasDrawingSession ds,
        float x,
        float y,
        float w,
        float h,
        float rx,
        Palette p)
    {
        if (w <= 1f || h <= 1f) return;
        var fillRect = new Rect(x, y, w, h);
        ds.FillRoundedRectangle(fillRect, rx, rx, p.BentoFill);

        var strokeRect = new Rect(x + 0.25, y + 0.25, Math.Max(0.5, w - 0.5), Math.Max(0.5, h - 0.5));
        ds.DrawRoundedRectangle(strokeRect, Math.Max(0f, rx - 0.25f), Math.Max(0f, rx - 0.25f), p.BentoStroke, 0.5f);
    }

    private static void DrawActionBanner(
        CanvasDrawingSession ds,
        float w,
        float h,
        string text,
        bool isOffline,
        bool isDark)
    {
        var p = isDark ? DarkPalette : LightPalette;
        var tintFill = isDark
            ? Color.FromArgb(28, p.Accent.R, p.Accent.G, p.Accent.B)
            : Color.FromArgb(20, p.Accent.R, p.Accent.G, p.Accent.B);
        var tintStroke = isDark
            ? Color.FromArgb(84, p.Accent.R, p.Accent.G, p.Accent.B)
            : Color.FromArgb(68, p.Accent.R, p.Accent.G, p.Accent.B);

        var rect = new Rect(0.35, 0.35, w - 0.7, h - 0.7);
        ds.FillRoundedRectangle(rect, 8f, 8f, tintFill);
        ds.DrawRoundedRectangle(rect, 8f, 8f, tintStroke, 0.7f);

        // Left circular play action badge
        var cy = h * 0.5f;
        const float badgeX = 16f;
        ds.FillCircle(badgeX, cy, 7.5f, isOffline ? p.Accent : p.Accent);

        using (var pb = new CanvasPathBuilder(ds))
        {
            pb.BeginFigure(badgeX - 2.2f, cy - 3.3f);
            pb.AddLine(badgeX + 3.4f, cy);
            pb.AddLine(badgeX - 2.2f, cy + 3.3f);
            pb.EndFigure(CanvasFigureLoop.Closed);
            using var tri = CanvasGeometry.CreatePath(pb);
            ds.FillGeometry(tri, p.OnAccent);
        }

        // Right chevron ›
        var chevX = w - 13f;
        using (var pb = new CanvasPathBuilder(ds))
        {
            pb.BeginFigure(chevX - 2f, cy - 3.5f);
            pb.AddLine(chevX + 1.5f, cy);
            pb.AddLine(chevX - 2f, cy + 3.5f);
            pb.EndFigure(CanvasFigureLoop.Open);
            using var chev = CanvasGeometry.CreatePath(pb);
            using var roundStroke = new CanvasStrokeStyle
            {
                StartCap = CanvasCapStyle.Round,
                EndCap = CanvasCapStyle.Round,
                LineJoin = CanvasLineJoin.Round,
            };
            ds.DrawGeometry(chev, p.Accent, 1.3f, roundStroke);
        }

        DrawTextTrimmed(ds, text, 30f, (h - 15f) * 0.5f - 0.5f, w - 50f, 11f, FontWeights.SemiBold, p.TextPrimary);
    }

    private static void DrawFallbackCanvas(
        CanvasDrawingSession ds,
        float w,
        float h,
        string message,
        bool isDark)
    {
        var p = isDark ? DarkPalette : LightPalette;
        DrawBentoCard(ds, 0f, 0f, w, h, 8f, p);
        var cy = h * 0.5f;
        DrawFluentTimeMiniLogo(ds, w * 0.5f - 9f, cy - 19f, 18f);
        DrawTextCentered(ds, message, w * 0.5f, cy + 8f, w - 24f, 11.5f, FontWeights.Medium, p.TextSecondary);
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
                // 若像素重建失败，平滑回退至 Fluent 2 首字母色块
            }
        }

        // Fluent 2 圆角渐变色块 + 粗体首字母徽标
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
        DrawTextCentered(ds, monogram, x + size * 0.5f, y + size * 0.5f, size - 2f, Math.Max(8.5f, size * 0.48f), FontWeights.Bold, Colors.White);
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

            // 在线程池中执行 WinRT LoadAsync，避免任何潜在 STA 调用方同步上下文死锁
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
            DrawTextTrimmed(ds, NonEmpty(emptyText, "—"), x, y + 12f, width, 10.5f, FontWeights.Normal, p.TextTertiary);
            return;
        }

        var count = Math.Min(maxRows, categories.Count);
        for (var i = 0; i < count; i++)
        {
            var cat = categories[i];
            var ry = y + i * rowPitch;
            ds.FillCircle(x + 3.5f, ry + 7.5f, 3.3f, SeriesColor(cat.ColorIndex, p.IsDark));

            var dur = NonEmpty(cat.ShortDurationText, NonEmpty(cat.DurationText, "0m"));
            var durW = Math.Min(68f, MeasureTextWidth(ds, dur, 11.5f, FontWeights.SemiBold) + 3f);
            DrawTextRight(ds, dur, x + width, ry - 0.5f, durW, 11.5f, FontWeights.SemiBold, p.TextPrimary);
            DrawTextTrimmed(ds, NonEmpty(cat.Label, "—"), x + 11.5f, ry - 0.5f, Math.Max(32f, width - 11.5f - durW - 4f), 11.5f, FontWeights.Normal, p.TextSecondary);
        }
    }

    private static void DrawThreeColoredCategoryColumns(
        CanvasDrawingSession ds,
        IReadOnlyList<WidgetCategoryRowDto> categories,
        string emptyText,
        float x,
        float y,
        float width,
        float titleSize,
        float valSize,
        Palette p)
    {
        if (categories.Count == 0)
        {
            DrawTextTrimmed(ds, NonEmpty(emptyText, "—"), x, y + 6f, width, 10.5f, FontWeights.Normal, p.TextTertiary);
            return;
        }

        var count = Math.Min(3, categories.Count);
        const float gap = 8f;
        var colW = (width - gap * 2f) / 3f;

        for (var i = 0; i < count; i++)
        {
            var cat = categories[i];
            var cx = x + i * (colW + gap);
            DrawTextTrimmed(ds, NonEmpty(cat.Label, "—"), cx, y, colW, titleSize, FontWeights.SemiBold, SeriesColor(cat.ColorIndex, p.IsDark));
            var dur = NonEmpty(cat.DurationText, NonEmpty(cat.ShortDurationText, "0m"));
            DrawHeroFitted(ds, dur, cx, y + titleSize + 3.5f, colW, valSize, minSize: 10f, FontWeights.SemiBold, p.TextPrimary, out _, out _);
        }
    }

    private static void DrawBentoAppGrid(
        CanvasDrawingSession ds,
        CanvasDevice device,
        IReadOnlyList<WidgetAppRowDto> apps,
        string emptyText,
        float cardX,
        float cardY,
        float cardW,
        float cardH,
        int maxApps,
        int rows,
        float iconSize,
        float bottomReserve,
        Palette p)
    {
        var usableH = cardH - bottomReserve;
        if (apps.Count == 0)
        {
            DrawTextCentered(ds, NonEmpty(emptyText, "—"), cardX + cardW * 0.5f, cardY + usableH * 0.5f, cardW - 24f, 11f, FontWeights.Normal, p.TextTertiary);
            return;
        }

        const float padX = 10f;
        const float colGap = 8f;
        var padY = rows == 2 ? 11f : 12f;
        var cellW = (cardW - padX * 2f - colGap) * 0.5f;
        var rowH = Math.Max(iconSize, 28f);
        var rowStep = rows > 1 ? Math.Max(rowH + 4f, (usableH - padY * 2f - rowH) / (rows - 1)) : 0f;

        var count = Math.Min(maxApps, apps.Count);
        var iconRx = Math.Round(iconSize * 0.25f * 2f) * 0.5f;

        for (var i = 0; i < count; i++)
        {
            var col = i % 2;
            var row = i / 2;
            var cx = cardX + padX + col * (cellW + colGap);
            var cy = cardY + padY + row * rowStep;
            var app = apps[i];

            DrawAppIcon(ds, device, app.IconPath, app.Name, app.ColorIndex, cx, cy + (rowH - iconSize) * 0.5f, iconSize, (float)iconRx);

            var tx = cx + iconSize + 6.5f;
            var tw = Math.Max(32f, cellW - iconSize - 6.5f);
            DrawTextTrimmed(ds, NonEmpty(app.Name, "—"), tx, cy - 0.5f, tw, 11f, FontWeights.Medium, p.TextPrimary);
            var dur = NonEmpty(app.DurationText, NonEmpty(app.ShortDurationText, "0m"));
            DrawTextTrimmed(ds, dur, tx, cy + 14.5f, tw, 10.5f, FontWeights.Normal, p.TextSecondary);
        }
    }

    private static void DrawThreeKpiBentoRow(
        CanvasDrawingSession ds,
        float y,
        float h,
        float totalW,
        string lbl0, string val0, Color col0,
        string lbl1, string val1, Color col1,
        string lbl2, string val2, Color col2,
        Palette p)
    {
        const float gap = 6f;
        var cardW = (totalW - gap * 2f) / 3f;

        DrawSingleKpiBentoCard(ds, 0f, y, cardW, h, lbl0, val0, col0, p);
        DrawSingleKpiBentoCard(ds, cardW + gap, y, cardW, h, lbl1, val1, col1, p);
        DrawSingleKpiBentoCard(ds, (cardW + gap) * 2f, y, cardW, h, lbl2, val2, col2, p);
    }

    private static void DrawSingleKpiBentoCard(
        CanvasDrawingSession ds,
        float x,
        float y,
        float w,
        float h,
        string label,
        string value,
        Color valueColor,
        Palette p)
    {
        DrawBentoCard(ds, x, y, w, h, 8f, p);
        var padY = h <= 41f ? 5f : 6.5f;
        DrawTextTrimmed(ds, label, x + 8.5f, y + padY, w - 15f, 9.8f, FontWeights.Normal, p.TextTertiary);
        DrawHeroFitted(ds, value, x + 8.5f, y + padY + 13.5f, w - 15f, preferredSize: h <= 41f ? 13.5f : 14.2f, minSize: 10.5f, FontWeights.SemiBold, valueColor, out _, out _);
    }

    private static void DrawCenteredKpiCell(
        CanvasDrawingSession ds,
        string label,
        string value,
        float x,
        float y,
        float w,
        float h,
        Color valueColor,
        Palette p,
        float valSize = 12.5f)
    {
        var padY = h <= 42f ? 5.5f : 7f;
        DrawTextTrimmed(ds, label, x + 4f, y + padY, w - 8f, 9.8f, FontWeights.Normal, p.TextTertiary, CanvasHorizontalAlignment.Center);
        var fitted = FitFontSize(ds, value, w - 8f, valSize, minSize: 10f, FontWeights.SemiBold);
        DrawTextTrimmed(ds, value, x + 4f, y + padY + 14.5f, w - 8f, fitted, FontWeights.SemiBold, valueColor, CanvasHorizontalAlignment.Center);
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
            rightW = Math.Min(width * rightMaxRatio, MeasureTextWidth(ds, rightMeta, 9.8f, FontWeights.Normal) + 3f);
            DrawTextRight(ds, rightMeta, x + width, y + 0.5f, rightW, 9.8f, FontWeights.Normal, p.TextTertiary);
        }
        DrawTextTrimmed(ds, leftTitle, x, y, Math.Max(48f, width - rightW - 6f), 10.5f, FontWeights.SemiBold, p.TextSecondary);
    }

    private static float MeasureFiveLevelLegendWidth(ICanvasResourceCreator creator, string lessLabel, string moreLabel)
    {
        var lw = MeasureTextWidth(creator, lessLabel, 9f, FontWeights.Normal);
        var mw = MeasureTextWidth(creator, moreLabel, 9f, FontWeights.Normal);
        return lw + mw + 5f * 8.5f + 4f * 2.5f + 9f;
    }

    private static void DrawFiveLevelLegend(
        CanvasDrawingSession ds,
        float x,
        float y,
        string lessLabel,
        string moreLabel,
        Palette p)
    {
        var lw = MeasureTextWidth(ds, lessLabel, 9f, FontWeights.Normal);
        DrawTextTrimmed(ds, lessLabel, x, y - 1.5f, lw + 4f, 9f, FontWeights.Normal, p.TextTertiary);

        var curX = x + lw + 4.5f;
        for (var l = 0; l <= 4; l++)
        {
            var box = new Rect(curX, y + 0.5, 8.5, 8.5);
            ds.FillRoundedRectangle(box, 2f, 2f, HeatCellFill(l, p.IsDark));
            ds.DrawRoundedRectangle(box, 2f, 2f, p.KeyStroke, 0.5f);
            curX += 11f;
        }

        DrawTextTrimmed(ds, moreLabel, curX + 2f, y - 1.5f, 48f, 9f, FontWeights.Normal, p.TextTertiary);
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
            DrawTextTrimmed(ds, NonEmpty(emptyText, "—"), x, y, width, 9.5f, FontWeights.Normal, p.TextTertiary);
            return;
        }

        var count = Math.Min(4, categories.Count);
        var slotW = width / count;
        for (var i = 0; i < count; i++)
        {
            var cat = categories[i];
            var sx = x + i * slotW;
            ds.FillCircle(sx + 2.8f, y + 6.5f, 2.7f, SeriesColor(cat.ColorIndex, p.IsDark));
            var txt = $"{NonEmpty(cat.Label, "—")} {cat.SharePercent}%";
            DrawTextTrimmed(ds, txt, sx + 8f, y, Math.Max(20f, slotW - 9.5f), 9.3f, FontWeights.Normal, p.TextSecondary);
        }
    }

    private static float DrawStatusWithDotRight(
        CanvasDrawingSession ds,
        string statusText,
        DaemonStatusDto daemon,
        Palette p,
        float rightX,
        float y,
        float maxW,
        float fontSize)
    {
        var txtW = Math.Min(maxW - 10f, MeasureTextWidth(ds, statusText, fontSize, FontWeights.Normal) + 2f);
        DrawTextRight(ds, statusText, rightX, y, txtW, fontSize, FontWeights.Normal, p.TextTertiary);

        var dotColor = !daemon.Running
            ? p.TextTertiary
            : daemon.Paused
                ? p.PauseAmber
                : p.Accent;
        var dotX = rightX - txtW - 5.5f;
        ds.FillCircle(dotX, y + fontSize * 0.65f, 2.6f, dotColor);
        return txtW + 10f;
    }

    private static float DrawSmallStatusPillRight(
        CanvasDrawingSession ds,
        string statusText,
        DaemonStatusDto daemon,
        Palette p,
        float rightX,
        float y)
    {
        var txtW = Math.Min(64f, MeasureTextWidth(ds, statusText, 9.2f, FontWeights.SemiBold) + 2f);
        var pillW = txtW + 16f;
        const float pillH = 15.5f;
        var px = rightX - pillW;

        var tone = !daemon.Running ? p.Accent : p.PauseAmber;
        var fill = Color.FromArgb(p.IsDark ? (byte)32 : (byte)22, tone.R, tone.G, tone.B);
        var stroke = Color.FromArgb(p.IsDark ? (byte)88 : (byte)70, tone.R, tone.G, tone.B);

        var rect = new Rect(px, y, pillW, pillH);
        ds.FillRoundedRectangle(rect, 7.5f, 7.5f, fill);
        ds.DrawRoundedRectangle(rect, 7.5f, 7.5f, stroke, 0.6f);
        ds.FillCircle(px + 6.5f, y + pillH * 0.5f, 2.3f, tone);
        DrawTextTrimmed(ds, statusText, px + 11.5f, y + 1.2f, txtW + 2f, 9.2f, FontWeights.SemiBold, p.TextPrimary);
        return pillW;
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
    // DirectWrite 文本测量、裁剪与英雄大数字自适应缩放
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
        // 缩小时保持视觉基线平滑下沉对齐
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
            size = Math.Max(minSize, size - 1.5f);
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
    // 色板、字符串解析与本地化格式化纯函数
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
                <= 0 => Color.FromArgb(24, 0xFF, 0xFF, 0xFF),
                1 => Color.FromArgb(255, 0x1A, 0x3B, 0x55),
                2 => Color.FromArgb(255, 0x1F, 0x5F, 0x91),
                3 => Color.FromArgb(255, 0x2A, 0x8B, 0xD4),
                _ => Color.FromArgb(255, 0x4C, 0xC2, 0xFF),
            }
            : level switch
            {
                <= 0 => Color.FromArgb(17, 0x00, 0x00, 0x00),
                1 => Color.FromArgb(255, 0xCC, 0xE4, 0xF7),
                2 => Color.FromArgb(255, 0x7D, 0xC0, 0xF0),
                3 => Color.FromArgb(255, 0x28, 0x8B, 0xE2),
                _ => Color.FromArgb(255, 0x00, 0x5F, 0xB8),
            };

    private static Color HeatKeyLegendColor(int level, Palette p)
    {
        if (level >= 4)
        {
            // 深色模式 Level 4 亮青键面配深海军蓝字，浅色模式深蓝键面配纯白字
            return p.IsDark
                ? Color.FromArgb(245, 0x0B, 0x19, 0x26)
                : Color.FromArgb(246, 0xFF, 0xFF, 0xFF);
        }
        if (level == 3)
        {
            return Color.FromArgb(240, 0xFF, 0xFF, 0xFF);
        }
        return p.IsDark
            ? Color.FromArgb(182, 0xAF, 0xAF, 0xAF)
            : Color.FromArgb(186, 0x6E, 0x6E, 0x6E);
    }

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

    private static string BuildActionBannerText(WidgetSummaryDto summary)
    {
        var labels = summary.Labels;
        var daemon = summary.Daemon;
        if (!daemon.Running)
        {
            var status = !string.IsNullOrWhiteSpace(daemon.PauseStatusText)
                ? daemon.PauseStatusText.Trim()
                : NonEmpty(labels.StatusOfflineShort, "Offline");
            var action = NonEmpty(labels.StartDaemonAction, "Start");
            return $"{status} · {action}";
        }

        if (daemon.Paused)
        {
            var status = !string.IsNullOrWhiteSpace(daemon.PauseStatusText)
                ? daemon.PauseStatusText.Trim()
                : NonEmpty(labels.StatusPausedShort, "Paused");
            var action = NonEmpty(labels.ResumeAction, "Resume");
            return $"{status} · {action}";
        }

        return string.Empty;
    }

    private static string BuildCardAltText(WidgetSummaryDto summary, string definitionId) =>
        definitionId switch
        {
            FluentTimeWidgetProvider.TrendsDefinitionId =>
                $"{NonEmpty(summary.Labels.DailyAvgLabel, "7d avg")}: {NonEmpty(summary.Trends.DailyAvgText, "0m")}",
            FluentTimeWidgetProvider.InputDefinitionId =>
                $"{NonEmpty(summary.Labels.KeysLabel, "Keys")}: {NonEmpty(summary.Input.KeysText, "0")}",
            _ =>
                $"{NonEmpty(summary.Labels.TodayHeading, "FluentTime")}: {NonEmpty(summary.ScreenDurationText, "0m")}",
        };

    private static float SnapHalf(float v) => MathF.Floor(v) + 0.5f;

    private static string NonEmpty(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value;
}
