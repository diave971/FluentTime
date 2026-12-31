using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Advanced;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using Windows.UI.ViewManagement;
using FluentTime.App.Interop;
using FluentTime.App.Localization;
using FluentTime.App.Styling;
using static Microsoft.UI.Reactor.Advanced.Factories;
using static Microsoft.UI.Reactor.Factories;

namespace FluentTime.App.Components.Charts;

internal static class UsageCharts
{
    /// <summary>
    /// 深浅色 + 高对比度安全语义画刷（显式注册在 Light / Dark / HighContrast 字典，
    /// 解决系统浅色时应用切深色出现的 Theme.CardBackground 与 TextOnAccent 反色问题）。
    /// </summary>
    public static ThemeRef CardBackground => FluentThemeResources.CardBackground;
    public static ThemeRef CardStroke => FluentThemeResources.CardStroke;
    public static ThemeRef CardHover => FluentThemeResources.CardHover;
    public static ThemeRef CardPressed => FluentThemeResources.CardPressed;
    public static ThemeRef TextOnAccent => FluentThemeResources.TextOnAccent;
    public static ThemeRef SystemCritical => FluentThemeResources.SystemCritical;
    public static ThemeRef TextOnCritical => FluentThemeResources.TextOnCritical;
    public static ThemeRef KeyCapBackground => FluentThemeResources.KeyCapBackground;
    public static ThemeRef KeyCapStroke => FluentThemeResources.KeyCapStroke;

    /// <summary>
    /// 渲染 Fluent System Icons 字形（支持 ThemeRef / Brush / hex string 前景色）。
    /// </summary>
    public static Element Glyph(string glyph, double size = 16, object? foreground = null) =>
        FluentSystemIcons.Glyph(glyph, filled: false, size: size, foreground: foreground);

    public static Element Glyph(string glyph, bool filled, double size = 16, object? foreground = null) =>
        FluentSystemIcons.Glyph(glyph, filled: filled, size: size, foreground: foreground);

    // ── 瑞士网格（Swiss Grid）全站共享核心控件库 ──

    /// <summary>
    /// 原生 WinUI 3 SelectorBar 分段切换器（T3 验证通过：快速切换、路由 Replace 及深浅色下零闪烁、零残色）。
    /// </summary>
    public static Element SegmentedSwitch(
        string[] labels,
        int selectedIndex,
        Action<int> onChanged,
        string keyPrefix = "seg")
    {
        if (labels is null || labels.Length == 0)
        {
            return Empty();
        }

        var safeIndex = Math.Clamp(selectedIndex, 0, labels.Length - 1);
        var items = labels.Select(l => SelectorBarItem(l)).ToArray();

        return SelectorBar(
                items,
                safeIndex,
                idx =>
                {
                    if (idx >= 0 && idx < labels.Length && idx != safeIndex)
                    {
                        onChanged?.Invoke(idx);
                    }
                })
            .VAlign(VerticalAlignment.Center)
            .WithKey(keyPrefix);
    }

    /// <summary>
    /// 瑞士网格统一高质感卡片容器：直接浮于透明 Mica 画布之上，
    /// 采用 CardBackground + 1px CardStroke + 8px 圆角与默认 20px 内边距，保证全站卡片左缘文字垂直对齐。
    /// </summary>
    public static Element SwissCard(Element content, double padding = 20) =>
        SwissCard(content, new Thickness(padding));

    /// <summary>
    /// 瑞士网格统一高质感卡片容器（支持四边独立内边距，避免卡片内行按钮借助负边距外扩导致滚动容器测量越界）。
    /// </summary>
    public static Element SwissCard(Element content, Thickness padding) =>
        Border(content)
            .Padding(padding)
            .CornerRadius(8)
            .Background(CardBackground)
            .WithBorder(CardStroke, 1)
            .HAlign(HorizontalAlignment.Stretch)
            .Set(b =>
            {
                if (b.BackgroundSizing != BackgroundSizing.InnerBorderEdge)
                {
                    b.BackgroundSizing = BackgroundSizing.InnerBorderEdge;
                }
            });

    /// <summary>
    /// 瑞士网格统一卡片标题行：标题恒定 16px SemiBold，副标题 12px SecondaryText 紧随其下，
    /// 右侧操作区垂直居中且右边缘精确对齐。
    /// </summary>
    public static Element SwissSectionHeader(
        string title,
        string? subtitle = null,
        Element? trailing = null)
    {
        var heading = BodyStrong(title)
            .FontSize(16)
            .Foreground(Theme.PrimaryText)
            .TextTrimming(TextTrimming.CharacterEllipsis)
            .HeadingLevel(AutomationHeadingLevel.Level2);

        Element left = string.IsNullOrWhiteSpace(subtitle)
            ? heading.VAlign(VerticalAlignment.Center).Grid(column: 0)
            : VStack(2,
                heading,
                Caption(subtitle)
                    .FontSize(12)
                    .Foreground(Theme.SecondaryText)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
            )
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 0);

        if (trailing is null)
        {
            return left;
        }

        return (Grid(
            columns: [GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            left,
            trailing
                .HAlign(HorizontalAlignment.Right)
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 1)
        ) with
        {
            ColumnSpacing = 12
        })
        .HAlign(HorizontalAlignment.Stretch);
    }

    // ── WinUI Gallery 风格通用基础件 ──

    private static readonly AccessibilitySettings? CachedAccessibilitySettings = CreateAccessibilitySettings();

    private static AccessibilitySettings? CreateAccessibilitySettings()
    {
        try { return new AccessibilitySettings(); }
        catch { return null; }
    }

    internal static bool IsSystemHighContrast()
    {
        try { return CachedAccessibilitySettings?.HighContrast ?? false; }
        catch { return false; }
    }

    /// <summary>
    /// WinUI Gallery 风格顶部 Hero 几何渐变横幅背景（深浅色自适应，底部平滑渐隐融入 LayerFill 页面底色；
    /// 高对比度模式下自动隐藏渐变与几何装饰层，让位系统高对比度前景/背景）。
    /// 使用原生 WinUI Composition 渐变与柔和几何光晕，首帧即呈现、零闪烁、零额外纹理显存开销。
    /// </summary>
    public static Element HeroBannerBackdrop(bool isDark, Element content, double minHeight = 240, bool isHighContrast = false)
    {
        if (isHighContrast || IsSystemHighContrast())
        {
            return Border(content)
                .MinHeight(minHeight)
                .HAlign(HorizontalAlignment.Stretch);
        }

        var accent = DataVizPalette.ResolveSystemAccentColor(isDark);

        // 1. 顶部主氛围纵向渐变（底部 alpha=0 无缝过渡到页面 LayerFill 底色）
        var topWash = new LinearGradientBrush
        {
            StartPoint = new Point(0.15, 0),
            EndPoint = new Point(0.55, 1)
        };
        if (isDark)
        {
            topWash.GradientStops.Add(new GradientStop { Offset = 0.0, Color = ColorHelper.FromArgb(150, 0x1A, 0x26, 0x3B) });
            topWash.GradientStops.Add(new GradientStop { Offset = 0.52, Color = ColorHelper.FromArgb(88, 0x1E, 0x2A, 0x3F) });
            topWash.GradientStops.Add(new GradientStop { Offset = 1.0, Color = ColorHelper.FromArgb(0, 0x1E, 0x2A, 0x3F) });
        }
        else
        {
            topWash.GradientStops.Add(new GradientStop { Offset = 0.0, Color = ColorHelper.FromArgb(165, 0xD8, 0xE7, 0xF7) });
            topWash.GradientStops.Add(new GradientStop { Offset = 0.54, Color = ColorHelper.FromArgb(95, 0xE7, 0xF0, 0xFA) });
            topWash.GradientStops.Add(new GradientStop { Offset = 1.0, Color = ColorHelper.FromArgb(0, 0xE7, 0xF0, 0xFA) });
        }

        // 2. 右上角系统强调色斜向光晕（对标 WinUI Gallery Hero 右侧冷蓝/强调色流动质感）
        var accentGlow = new LinearGradientBrush
        {
            StartPoint = new Point(1.0, 0.0),
            EndPoint = new Point(0.28, 0.92)
        };
        accentGlow.GradientStops.Add(new GradientStop
        {
            Offset = 0.0,
            Color = ColorHelper.FromArgb(isDark ? (byte)96 : (byte)76, accent.R, accent.G, accent.B)
        });
        accentGlow.GradientStops.Add(new GradientStop
        {
            Offset = 0.45,
            Color = ColorHelper.FromArgb(isDark ? (byte)42 : (byte)34, accent.R, accent.G, accent.B)
        });
        accentGlow.GradientStops.Add(new GradientStop
        {
            Offset = 1.0,
            Color = ColorHelper.FromArgb(0, accent.R, accent.G, accent.B)
        });

        // 3. 右侧柔和玻璃折光椭圆装饰（极低饱和度，克制有层次）
        var orbFillPrimary = new LinearGradientBrush
        {
            StartPoint = new Point(0.2, 0.0),
            EndPoint = new Point(0.8, 1.0)
        };
        orbFillPrimary.GradientStops.Add(new GradientStop
        {
            Offset = 0.0,
            Color = ColorHelper.FromArgb(isDark ? (byte)24 : (byte)102, 255, 255, 255)
        });
        orbFillPrimary.GradientStops.Add(new GradientStop
        {
            Offset = 1.0,
            Color = ColorHelper.FromArgb(0, 255, 255, 255)
        });

        var orbFillAccent = new LinearGradientBrush
        {
            StartPoint = new Point(0.0, 0.0),
            EndPoint = new Point(1.0, 1.0)
        };
        orbFillAccent.GradientStops.Add(new GradientStop
        {
            Offset = 0.0,
            Color = ColorHelper.FromArgb(isDark ? (byte)42 : (byte)44, accent.R, accent.G, accent.B)
        });
        orbFillAccent.GradientStops.Add(new GradientStop
        {
            Offset = 1.0,
            Color = ColorHelper.FromArgb(0, accent.R, accent.G, accent.B)
        });

        var decorativeLayer = Grid(
            columns: [GridSize.Star()],
            rows: [GridSize.Star()],
            Border(Empty())
                .Background(topWash)
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Stretch),
            Border(Empty())
                .Background(accentGlow)
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Stretch),
            Ellipse()
                .Fill(orbFillPrimary)
                .Size(340, 340)
                .HAlign(HorizontalAlignment.Right)
                .VAlign(VerticalAlignment.Top)
                .Margin(0, -110, 48, 0),
            Ellipse()
                .Fill(orbFillAccent)
                .Size(260, 260)
                .HAlign(HorizontalAlignment.Right)
                .VAlign(VerticalAlignment.Top)
                .Margin(0, -40, -56, 0)
        )
        .IsHitTestVisible(false)
        .HAlign(HorizontalAlignment.Stretch)
        .VAlign(VerticalAlignment.Stretch);

        var clippedBackdrop = Border(decorativeLayer)
            .CornerRadius(8, 0, 0, 0)
            .IsHitTestVisible(false)
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch);

        return Grid(
            columns: [GridSize.Star()],
            rows: [GridSize.Auto],
            clippedBackdrop,
            content
        )
        .MinHeight(minHeight)
        .HAlign(HorizontalAlignment.Stretch);
    }

    /// <summary>
    /// 对齐 WinUI Gallery 设置页（截图 3）的原生 Fluent 2 SettingsCard 行：
    /// MinHeight=68, CornerRadius=8, 1px CardStroke, 左侧 20px Fluent System Icon + 标题 + 副标题 + 右侧控件区。
    /// </summary>
    public static Element SettingsCardRow(
        string iconGlyph,
        string title,
        string? description = null,
        Element? trailing = null,
        bool filledIcon = false,
        Action? onClick = null)
    {
        var iconView = Border(
            FluentSystemIcons.Glyph(iconGlyph, filled: filledIcon, size: 20, foreground: Theme.PrimaryText)
        )
        .Size(28, 28)
        .HAlign(HorizontalAlignment.Center)
        .VAlign(VerticalAlignment.Center)
        .Grid(column: 0);

        Element textStack = string.IsNullOrWhiteSpace(description)
            ? Body(title)
                .Foreground(Theme.PrimaryText)
                .TextWrapping(TextWrapping.WrapWholeWords)
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 1)
            : VStack(2,
                Body(title)
                    .Foreground(Theme.PrimaryText)
                    .TextWrapping(TextWrapping.WrapWholeWords),
                Caption(description)
                    .Foreground(Theme.SecondaryText)
                    .TextWrapping(TextWrapping.WrapWholeWords)
            )
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 1);

        var trailingContent = trailing
            ?? (onClick is not null
                ? FluentSystemIcons.Glyph(FluentSystemIcons.ChevronRight, size: 14, foreground: Theme.SecondaryText)
                : null);

        var rowChildren = trailingContent is not null
            ? new[]
            {
                iconView,
                textStack,
                trailingContent
                    .HAlign(HorizontalAlignment.Right)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 2)
            }
            : new[] { iconView, textStack };

        var cols = trailingContent is not null
            ? new[] { GridSize.Px(28), GridSize.Star(), GridSize.Auto }
            : new[] { GridSize.Px(28), GridSize.Star() };

        var grid = (Grid(
            columns: cols,
            rows: [GridSize.Auto],
            rowChildren) with
        {
            ColumnSpacing = 16
        })
        .HAlign(HorizontalAlignment.Stretch)
        .VAlign(VerticalAlignment.Center);

        if (onClick is not null)
        {
            return Button(grid, onClick)
                .MinHeight(68)
                .Padding(16, 12, 16, 12)
                .CornerRadius(8)
                .BorderThickness(1)
                .HAlign(HorizontalAlignment.Stretch)
                .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                .AutomationName(title)
                .Resources(r => r
                    .Set("ButtonBackground", CardBackground)
                    .Set("ButtonBackgroundPointerOver", CardHover)
                    .Set("ButtonBackgroundPressed", CardPressed)
                    .Set("ButtonBorderBrush", CardStroke)
                    .Set("ButtonBorderBrushPointerOver", CardStroke)
                    .Set("ButtonBorderBrushPressed", CardStroke));
        }

        return Border(grid)
            .MinHeight(68)
            .Padding(16, 12, 16, 12)
            .CornerRadius(8)
            .Background(CardBackground)
            .WithBorder(CardStroke, 1)
            .HAlign(HorizontalAlignment.Stretch);
    }

    /// <summary>
    /// 通用分组标题（默认 14px BodyStrong 对齐设置页分组；large=true 使用 20px Subtitle 对齐主页大分区）。
    /// </summary>
    public static Element SectionHeader(
        string title,
        string? subtitle = null,
        Element? trailing = null,
        bool large = false)
    {
        var heading = large
            ? Subtitle(title).Foreground(Theme.PrimaryText)
            : BodyStrong(title).Foreground(Theme.PrimaryText);

        Element left = string.IsNullOrWhiteSpace(subtitle)
            ? heading.Grid(column: 0)
            : VStack(2,
                heading,
                Caption(subtitle).Foreground(Theme.SecondaryText)
            ).Grid(column: 0);

        if (trailing is null)
        {
            return left;
        }

        return (Grid(
            columns: [GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            left,
            trailing.HAlign(HorizontalAlignment.Right).VAlign(VerticalAlignment.Center).Grid(column: 1)
        ) with
        {
            ColumnSpacing = 12
        })
        .HAlign(HorizontalAlignment.Stretch);
    }

    /// <summary>
    /// WinUI Gallery 风格 KPI 磁贴卡片（适配主页 Hero 区 4 列指标卡与统计汇总卡）。
    /// </summary>
    public static Element KpiTileCard(
        string iconGlyph,
        string label,
        string value,
        string? subtext = null,
        object? iconForeground = null,
        bool filledIcon = false,
        Element? badge = null,
        Action? onClick = null)
    {
        var iconBadge = Border(
            FluentSystemIcons.Glyph(
                iconGlyph,
                filled: filledIcon,
                size: 18,
                foreground: iconForeground ?? Theme.AccentText)
        )
        .Size(34, 34)
        .CornerRadius(6)
        .Background(Theme.SubtleFill)
        .HAlign(HorizontalAlignment.Left);

        Element topRow = badge is not null
            ? (Grid(
                columns: [GridSize.Auto, GridSize.Star()],
                rows: [GridSize.Auto],
                iconBadge.Grid(column: 0),
                badge.HAlign(HorizontalAlignment.Right).VAlign(VerticalAlignment.Center).Grid(column: 1)
            ) with
            {
                ColumnSpacing = 8
            })
            : iconBadge;

        var items = new List<Element>(4)
        {
            topRow,
            Subtitle(value)
                .Foreground(Theme.PrimaryText)
                .TextTrimming(TextTrimming.CharacterEllipsis)
                .ToolTip(value)
                .Margin(0, 6, 0, 0),
            BodyStrong(label)
                .Foreground(Theme.PrimaryText)
                .TextTrimming(TextTrimming.CharacterEllipsis)
        };

        if (!string.IsNullOrWhiteSpace(subtext) || onClick is not null)
        {
            var subBlock = !string.IsNullOrWhiteSpace(subtext)
                ? Caption(subtext)
                    .Foreground(Theme.SecondaryText)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .ToolTip(subtext)
                    .Grid(column: 0)
                : Empty().Grid(column: 0);

            if (onClick is not null)
            {
                items.Add((Grid(
                    columns: [GridSize.Star(), GridSize.Auto],
                    rows: [GridSize.Auto],
                    subBlock,
                    FluentSystemIcons.Glyph(FluentSystemIcons.Open, size: 13, foreground: Theme.TertiaryText)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(column: 1)
                ) with
                {
                    ColumnSpacing = 8
                }));
            }
            else
            {
                items.Add(subBlock);
            }
        }

        var contentStack = VStack(6, items.ToArray()).HAlign(HorizontalAlignment.Stretch);

        if (onClick is not null)
        {
            return Button(contentStack, onClick)
                .MinHeight(124)
                .Padding(16)
                .CornerRadius(8)
                .BorderThickness(1)
                .HAlign(HorizontalAlignment.Stretch)
                .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                .VerticalContentAlignment(VerticalAlignment.Top)
                .AutomationName($"{label} {value}")
                .Resources(r => r
                    .Set("ButtonBackground", CardBackground)
                    .Set("ButtonBackgroundPointerOver", CardHover)
                    .Set("ButtonBackgroundPressed", CardPressed)
                    .Set("ButtonBorderBrush", CardStroke)
                    .Set("ButtonBorderBrushPointerOver", CardStroke)
                    .Set("ButtonBorderBrushPressed", CardStroke));
        }

        return Border(contentStack)
            .MinHeight(124)
            .Padding(16)
            .CornerRadius(8)
            .Background(CardBackground)
            .WithBorder(CardStroke, 1)
            .HAlign(HorizontalAlignment.Stretch);
    }

    // ── 应用图标与中性环比标签 ──

    /// <summary>
    /// 应用图标（优先从 Rust 写入的本地 PNG 缓存经 WIC 逻辑降采样解码，无图标时回退语义色彩占位）。
    /// </summary>
    public static Element AppIcon(string? iconPath, int colorIndex, double size = 24)
    {
        var accent = DataVizPalette.ColorAt(colorIndex);
        if (!string.IsNullOrWhiteSpace(iconPath) && File.Exists(iconPath))
        {
            string? iconUri = null;
            try
            {
                iconUri = new Uri(Path.GetFullPath(iconPath)).AbsoluteUri;
            }
            catch
            {
                iconUri = null;
            }

            if (!string.IsNullOrEmpty(iconUri))
            {
                return Border(
                    Image(iconUri)
                        .Size(size, size)
                        .AccessibilityHidden()
                )
                .Size(size, size)
                .CornerRadius(4);
            }
        }

        var tint = Color.FromArgb(32, accent.R, accent.G, accent.B);
        return Border(
            FluentSystemIcons.Glyph(
                FluentSystemIcons.Apps,
                filled: false,
                size: Math.Max(12, size * 0.58),
                foreground: new SolidColorBrush(accent))
        )
        .Size(size, size)
        .CornerRadius(4)
        .Background(new SolidColorBrush(tint));
    }

    /// <summary>
    /// 中性环比标签（DESIGN.md 铁律：严禁使用红绿评判使用时长增减好坏）。
    /// </summary>
    public static Element? NeutralDeltaBadge(string? deltaText)
    {
        if (string.IsNullOrWhiteSpace(deltaText)) return null;
        return Border(
            Caption(deltaText).Foreground(Theme.SecondaryText)
        )
        .Background(Theme.SubtleFill)
        .WithBorder(CardStroke, 1)
        .CornerRadius(4)
        .Padding(8, 3, 8, 3)
        .VAlign(VerticalAlignment.Center);
    }

    /// <summary>
    /// 应用分类柔和标签。
    /// </summary>
    public static Element CategoryPill(string? category)
    {
        var text = string.IsNullOrWhiteSpace(category) ? L10n.T("其他") : L10n.Category(category);
        return Border(
            Caption(text)
                .Foreground(Theme.SecondaryText)
        )
        .Background(Theme.SubtleFill)
        .CornerRadius(4)
        .Padding(8, 2, 8, 2)
        .VAlign(VerticalAlignment.Center);
    }

    /// <summary>
    /// Fluent 2 扁平 1px 键帽徽章（用于快捷键组合与键盘统计展示）。
    /// </summary>
    public static Element SculptedKeyCap(string keyLabel)
    {
        return Border(
            Caption(keyLabel)
                .Foreground(Theme.PrimaryText)
                .SemiBold()
                .FontSize(11.5)
                .HAlign(HorizontalAlignment.Center)
                .VAlign(VerticalAlignment.Center)
        )
        .MinWidth(26)
        .MinHeight(24)
        .Padding(6, 2, 6, 2)
        .CornerRadius(4)
        .Background(KeyCapBackground)
        .BorderBrush(KeyCapStroke)
        .BorderThickness(1)
        .VAlign(VerticalAlignment.Center);
    }

    /// <summary>
    /// 将 "Ctrl+Shift+P" 渲染为一组 PowerToys 风格立体键帽组合。
    /// </summary>
    public static Element ShortcutKeyCapCombo(string combo)
    {
        var parts = SplitShortcutParts(combo);
        var nodes = new List<Element>(parts.Count * 2);
        for (var i = 0; i < parts.Count; i++)
        {
            if (i > 0)
            {
                nodes.Add(Caption("+")
                    .Foreground(Theme.TertiaryText)
                    .FontSize(11)
                    .VAlign(VerticalAlignment.Center)
                    .WithKey($"sep-{i}"));
            }
            nodes.Add(SculptedKeyCap(parts[i]).WithKey($"cap-{i}-{parts[i]}"));
        }

        return HStack(4, nodes.ToArray()).VAlign(VerticalAlignment.Center);
    }

    private static List<string> SplitShortcutParts(string combo)
    {
        var result = new List<string>(4);
        if (string.IsNullOrWhiteSpace(combo)) return result;

        var start = 0;
        for (var i = 0; i < combo.Length; i++)
        {
            if (combo[i] == '+' && i > start)
            {
                result.Add(combo[start..i].Trim());
                start = i + 1;
            }
        }
        if (start < combo.Length)
        {
            result.Add(combo[start..].Trim());
        }
        if (result.Count == 0) result.Add(combo.Trim());
        return result;
    }

    // ── Win2D 与原生图表组件 ──

    /// <summary>
    /// 可交互 Win2D 24 小时时间色带 + 精准悬停时段读数 + 点击直达应用详情 + 4 小时刻度轴。
    /// </summary>
    public static Element TimelineRibbon(
        IReadOnlyList<TimelineSegmentDto> segments,
        byte dayStartHour,
        byte dayStartMinute,
        bool isDark,
        double barHeight = 40,
        Action<long>? onSelectApp = null)
    {
        return Component<InteractiveTimelineRibbon, TimelineRibbonProps>(
            new TimelineRibbonProps(segments, dayStartHour, dayStartMinute, isDark, barHeight, onSelectApp));
    }

    private static readonly SolidColorBrush?[] CachedSeriesBrushes = new SolidColorBrush?[DataVizPalette.SeriesColors.Length];
    private static SolidColorBrush? _whiteInkBrush;
    private static SolidColorBrush? _blackInkBrush;
    private static SolidColorBrush WhiteInkBrush => _whiteInkBrush ??= new SolidColorBrush(Colors.White);
    private static SolidColorBrush BlackInkBrush => _blackInkBrush ??= new SolidColorBrush(Colors.Black);

    private static SolidColorBrush GetSeriesBrush(int colorIndex)
    {
        var len = DataVizPalette.SeriesColors.Length;
        var idx = ((colorIndex % len) + len) % len;
        return CachedSeriesBrushes[idx] ??= new SolidColorBrush(DataVizPalette.SeriesColors[idx]);
    }

    /// <summary>
    /// 迷你趋势折线图（原生 XAML Path2D 矢量折线，零额外 Win2D D2D 离屏表面，用于屏幕使用页周/月视图应用排行）。
    /// </summary>
    public static Element MiniSparkline(
        IReadOnlyList<long> values,
        int colorIndex,
        bool isDark,
        double width = 68,
        double height = 22)
    {
        if (values.Count < 2 || values.All(v => v <= 0))
        {
            return Border(Empty()).Size(width, height);
        }

        var max = Math.Max(1L, values.Max());
        const double padY = 3.0;
        var usableH = Math.Max(2.0, height - padY * 2.0);
        var stepX = width / (values.Count - 1);
        var points = new Point[values.Count];
        for (var i = 0; i < values.Count; i++)
        {
            var x = i * stepX;
            var y = padY + usableH * (1.0 - (double)values[i] / max);
            points[i] = new Point(x, y);
        }

        var strokeBrush = GetSeriesBrush(colorIndex);

        return Path2D()
            .StrokeThickness(1.8)
            .StrokeStartLineCap(PenLineCap.Round)
            .StrokeEndLineCap(PenLineCap.Round)
            .StrokeLineJoin(PenLineJoin.Round)
            .Set(p =>
            {
                if (!ReferenceEquals(p.Stroke, strokeBrush))
                {
                    p.Stroke = strokeBrush;
                }

                var poly = new PolyLineSegment();
                for (var i = 1; i < points.Length; i++)
                {
                    poly.Points.Add(points[i]);
                }

                var figure = new PathFigure
                {
                    StartPoint = points[0],
                    IsClosed = false
                };
                figure.Segments.Add(poly);

                var geom = new PathGeometry();
                geom.Figures.Add(figure);
                p.Data = geom;
            })
            .Size(width, height)
            .AccessibilityHidden();
    }

    /// <summary>
    /// 7 天柱状图（零基线，支持点击跳转某天；当天用系统 Accent，其余用中性填充）。
    /// </summary>
    public static Element WeekBarChart(
        IReadOnlyList<DayBarDto> days,
        double maxBarHeight = 110,
        Action<string>? onSelectDay = null)
    {
        if (days.Count == 0)
        {
            return Caption(L10n.T("暂无本周数据")).Foreground(Theme.SecondaryText);
        }

        var maxSecs = Math.Max(1L, days.Max(d => d.Secs));
        var cols = Enumerable.Range(0, days.Count).Select(_ => GridSize.Star()).ToArray();
        var children = new Element[days.Count];

        for (var i = 0; i < days.Count; i++)
        {
            var d = days[i];
            var barH = d.Secs > 0 ? Math.Max(6.0, (double)d.Secs / maxSecs * maxBarHeight) : 3.0;
            var barColor = d.IsToday
                ? Theme.Accent
                : (d.Secs > 0 ? Theme.ControlStrokeSecondary : Theme.SubtleFill);

            var barVisual = Border(Empty())
                .Height(barH)
                .MaxWidth(28)
                .CornerRadius(4, 4, 2, 2)
                .Background(barColor)
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Bottom);

            var barSlot = Border(barVisual)
                .Height(maxBarHeight)
                .Padding(4, 0, 4, 0)
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Bottom);

            var label = Caption(d.Label)
                .FontWeight(d.IsToday ? FontWeights.SemiBold : FontWeights.Normal)
                .Foreground(d.IsToday ? Theme.AccentText : Theme.SecondaryText)
                .HAlign(HorizontalAlignment.Center)
                .Margin(0, 6, 0, 0);

            var cellBody = VStack(0, barSlot, label).HAlign(HorizontalAlignment.Stretch);
            var tip = $"{d.Day}（{d.Label}）\n{d.DurationText}";

            Element cell = onSelectDay is not null
                ? Button(cellBody, () => onSelectDay(d.Day))
                    .SubtleButton()
                    .Padding(2, 4, 2, 4)
                    .HAlign(HorizontalAlignment.Stretch)
                    .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                    .ToolTip(tip)
                    .AutomationName($"{d.Label} {d.DurationText}")
                : Border(cellBody)
                    .HAlign(HorizontalAlignment.Stretch)
                    .ToolTip(tip)
                    .AutomationName($"{d.Label} {d.DurationText}");

            children[i] = cell.Grid(column: i).WithKey(d.Day);
        }

        return Grid(columns: cols, rows: [GridSize.Auto], children)
            .AutomationName(L10n.F("每日使用时长柱状图，共 {0} 天", days.Count));
    }

    /// <summary>
    /// 周视图多应用堆叠柱状图（Top 5 应用固定色 + 其他，零基线，悬停显示完整构成）。
    /// </summary>
    public static Element StackedWeekChart(
        IReadOnlyList<StackedDayDto> days,
        double maxBarHeight = 160,
        Action<string>? onSelectDay = null)
    {
        if (days.Count == 0)
        {
            return Caption(L10n.T("暂无本周记录")).Foreground(Theme.SecondaryText);
        }

        var maxSecs = Math.Max(1L, days.Max(d => d.TotalSecs));
        var cols = Enumerable.Range(0, days.Count).Select(_ => GridSize.Star()).ToArray();
        var children = new Element[days.Count];

        for (var i = 0; i < days.Count; i++)
        {
            var d = days[i];
            var stackItems = new List<Element>();

            if (d.TotalSecs <= 0)
            {
                stackItems.Add(Border(Empty())
                    .Height(3)
                    .CornerRadius(2)
                    .Background(Theme.SubtleFill)
                    .WithKey("empty"));
            }
            else
            {
                var totalH = Math.Max(8.0, (double)d.TotalSecs / maxSecs * maxBarHeight);
                if (d.OtherSecs > 0)
                {
                    var h = Math.Max(2.0, totalH * ((double)d.OtherSecs / d.TotalSecs));
                    stackItems.Add(Border(Empty())
                        .Height(h)
                        .Background(new SolidColorBrush(DataVizPalette.OtherColor))
                        .WithKey("other"));
                }

                // 顶部为最常用应用，底部为次常用
                for (var sIdx = d.Segments.Count - 1; sIdx >= 0; sIdx--)
                {
                    var seg = d.Segments[sIdx];
                    var h = Math.Max(2.0, totalH * ((double)seg.Secs / d.TotalSecs));
                    stackItems.Add(Border(Empty())
                        .Height(h)
                        .Background(new SolidColorBrush(DataVizPalette.ColorAt(seg.ColorIndex)))
                        .WithKey($"seg-{seg.AppId}"));
                }
            }

            var barColumn = Border(VStack(1, stackItems.ToArray()))
                .CornerRadius(4, 4, 2, 2)
                .VAlign(VerticalAlignment.Bottom)
                .HAlign(HorizontalAlignment.Stretch);

            var barSlot = Border(barColumn)
                .Height(maxBarHeight)
                .Padding(12, 0, 12, 0)
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Bottom);

            var label = Caption(d.Label)
                .Foreground(d.IsToday ? Theme.AccentText : Theme.SecondaryText)
                .HAlign(HorizontalAlignment.Center)
                .Margin(0, 8, 0, 0);

            var tipLines = new List<string> { L10n.F("{0} · 总计 {1}", d.Day, d.DurationText) };
            foreach (var seg in d.Segments.Take(5))
            {
                var mins = Math.Max(1, seg.Secs / 60);
                tipLines.Add($"• {seg.AppName}: {FormatMinsShort(mins)}");
            }
            if (d.OtherSecs > 0)
            {
                tipLines.Add(L10n.F("• 其他：{0}", FormatMinsShort(Math.Max(1, d.OtherSecs / 60))));
            }
            var tip = string.Join("\n", tipLines);

            var body = VStack(0, barSlot, label).HAlign(HorizontalAlignment.Stretch);
            Element cell = onSelectDay is not null
                ? Button(body, () => onSelectDay(d.Day))
                    .SubtleButton()
                    .Padding(2, 4, 2, 4)
                    .HAlign(HorizontalAlignment.Stretch)
                    .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                    .ToolTip(tip)
                    .AutomationName($"{d.Label} {d.DurationText}")
                : Border(body)
                    .HAlign(HorizontalAlignment.Stretch)
                    .ToolTip(tip)
                    .AutomationName($"{d.Label} {d.DurationText}");

            children[i] = cell.Grid(column: i).WithKey(d.Day);
        }

        return Grid(columns: cols, rows: [GridSize.Auto], children)
            .AutomationName(L10n.F("周应用构成堆叠柱状图，共 {0} 天", days.Count));
    }

    /// <summary>
    /// 月视图日历热力图（周一至周日 7 列网格，使用 Windows 11 系统 Accent 5 级色阶，点击任意一天跳转日视图）。
    /// </summary>
    public static Element MonthHeatmapChart(
        IReadOnlyList<HeatDayDto> days,
        bool isDark,
        Action<string>? onSelectDay = null)
    {
        if (days.Count == 0)
        {
            return Caption(L10n.T("暂无本月记录")).Foreground(Theme.SecondaryText);
        }

        string[] weekHeaders =
        [
            L10n.T("周一"), L10n.T("周二"), L10n.T("周三"),
            L10n.T("周四"), L10n.T("周五"), L10n.T("周六"), L10n.T("周日")
        ];
        var headerRow = Grid(
            columns: [GridSize.Star(), GridSize.Star(), GridSize.Star(), GridSize.Star(), GridSize.Star(), GridSize.Star(), GridSize.Star()],
            rows: [GridSize.Auto],
            weekHeaders.Select((w, idx) =>
                Caption(w)
                    .Foreground(Theme.SecondaryText)
                    .HAlign(HorizontalAlignment.Center)
                    .Grid(column: idx)
                    .WithKey($"hdr-{idx}")
            ).ToArray()
        ).Margin(0, 0, 0, 8);

        var leadingBlanks = days[0].Weekday; // 0 = Mon
        var totalSlots = leadingBlanks + days.Count;
        var rowCount = (totalSlots + 6) / 7;
        var rows = new List<Element>(rowCount + 1) { headerRow };

        for (var r = 0; r < rowCount; r++)
        {
            var cells = new Element[7];
            for (var c = 0; c < 7; c++)
            {
                var idx = r * 7 + c - leadingBlanks;
                if (idx < 0 || idx >= days.Count)
                {
                    cells[c] = Border(Empty()).MinHeight(44).Grid(column: c).WithKey($"blank-{r}-{c}");
                    continue;
                }

                var d = days[idx];
                var baseTileBg = DataVizPalette.HeatCardBaseColor(isDark);
                var fillColor = d.Level == 0
                    ? DataVizPalette.HeatLevelColor(0, isDark)
                    : DataVizPalette.HeatLevelCompositedColor(d.Level, isDark, baseTileBg);

                Element BuildTileCaption(string text, bool semiBold = false)
                {
                    var cap = Caption(text).HAlign(HorizontalAlignment.Center);
                    if (semiBold) cap = cap.SemiBold();
                    if (d.Level == 0)
                    {
                        return cap.Foreground(Theme.PrimaryText);
                    }
                    var ink = AccentPalette.GetWcagContrastTextColor(fillColor);
                    return cap.Foreground(ink == Colors.White ? WhiteInkBrush : BlackInkBrush);
                }

                var tileLines = new List<Element>(2)
                {
                    BuildTileCaption(d.DayOfMonth.ToString(), semiBold: true)
                };
                if (d.Secs > 0)
                {
                    tileLines.Add(BuildTileCaption(FormatCompactHours(d.Secs)));
                }

                var tileContent = VStack(2, tileLines.ToArray())
                    .HAlign(HorizontalAlignment.Center)
                    .VAlign(VerticalAlignment.Center);

                var tile = Border(tileContent)
                    .MinHeight(48)
                    .CornerRadius(6)
                    .Background(new SolidColorBrush(fillColor))
                    .HAlign(HorizontalAlignment.Stretch)
                    .VAlign(VerticalAlignment.Stretch)
                    .Padding(8, 6, 8, 6);

                if (d.IsToday)
                {
                    tile = tile.WithBorder(Theme.Accent, 2);
                }
                else if (d.Level == 0)
                {
                    tile = tile.WithBorder(CardStroke, 1);
                }

                var tip = $"{d.Day}\n{d.DurationText}";
                Element cell = onSelectDay is not null
                    ? Button(tile, () => onSelectDay(d.Day))
                        .SubtleButton()
                        .Padding(0)
                        .Margin(3)
                        .MinHeight(48)
                        .CornerRadius(6)
                        .HAlign(HorizontalAlignment.Stretch)
                        .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                        .VerticalContentAlignment(VerticalAlignment.Stretch)
                        .ToolTip(tip)
                        .AutomationName($"{d.Day} {d.DurationText}")
                    : tile.Margin(3).ToolTip(tip).AutomationName($"{d.Day} {d.DurationText}");

                cells[c] = cell.Grid(column: c).WithKey(d.Day);
            }

            rows.Add(Grid(
                columns: [GridSize.Star(), GridSize.Star(), GridSize.Star(), GridSize.Star(), GridSize.Star(), GridSize.Star(), GridSize.Star()],
                rows: [GridSize.Auto],
                cells
            ).WithKey($"row-{r}"));
        }

        return VStack(2, rows.ToArray())
            .AutomationName(L10n.F("月度活跃热力图，共 {0} 天", days.Count));
    }

    /// <summary>
    /// 24 小时活跃分布柱状图（用于单应用详情，支持逻辑日起点对齐）。
    /// </summary>
    public static Element HourlyBarChart(
        IReadOnlyList<long> hourlySecs,
        int colorIndex,
        double maxHeight = 84,
        byte dayStartHour = 0)
    {
        var max = Math.Max(1L, hourlySecs.Count > 0 ? hourlySecs.Max() : 1L);
        var color = DataVizPalette.ColorAt(colorIndex);
        var cols = Enumerable.Range(0, 24).Select(_ => GridSize.Star()).ToArray();
        var bars = new Element[24];

        for (var slot = 0; slot < 24; slot++)
        {
            var h = (dayStartHour + slot) % 24;
            var secs = h < hourlySecs.Count ? hourlySecs[h] : 0L;
            var barH = secs > 0 ? Math.Max(4.0, (double)secs / max * maxHeight) : 2.0;
            var tip = $"{h:D2}:00 – {(h + 1) % 24:D2}:00\n{FormatMinsShort(Math.Max(0, secs / 60))}";

            var barFill = Border(Empty())
                .Height(barH)
                .CornerRadius(3, 3, 1, 1)
                .VAlign(VerticalAlignment.Bottom)
                .HAlign(HorizontalAlignment.Stretch);
            barFill = secs > 0
                ? barFill.Background(new SolidColorBrush(color))
                : barFill.Background(Theme.SubtleFill);

            bars[slot] = Border(barFill)
                .Height(maxHeight)
                .Padding(1.5, 0, 1.5, 0)
                .ToolTip(tip)
                .Grid(column: slot)
                .WithKey($"hr-{slot}");
        }

        var l0 = $"{dayStartHour:D2}:00";
        var l1 = $"{(dayStartHour + 6) % 24:D2}:00";
        var l2 = $"{(dayStartHour + 12) % 24:D2}:00";
        var l3 = $"{(dayStartHour + 18) % 24:D2}:00";
        var l4 = dayStartHour == 0 ? "23:00" : $"{dayStartHour:D2}:00";

        var labels = Grid(
            columns: [GridSize.Star(), GridSize.Star(), GridSize.Star(), GridSize.Star(), GridSize.Star()],
            rows: [GridSize.Auto],
            Caption(l0).Foreground(Theme.TertiaryText).HAlign(HorizontalAlignment.Left).Grid(column: 0),
            Caption(l1).Foreground(Theme.TertiaryText).HAlign(HorizontalAlignment.Center).Grid(column: 1),
            Caption(l2).Foreground(Theme.TertiaryText).HAlign(HorizontalAlignment.Center).Grid(column: 2),
            Caption(l3).Foreground(Theme.TertiaryText).HAlign(HorizontalAlignment.Center).Grid(column: 3),
            Caption(l4).Foreground(Theme.TertiaryText).HAlign(HorizontalAlignment.Right).Grid(column: 4)
        ).Margin(0, 6, 0, 0);

        var totalMins = Math.Max(0, hourlySecs.Sum() / 60);
        return VStack(0, Grid(columns: cols, rows: [GridSize.Auto], bars), labels)
            .AutomationName(L10n.F("24 小时分布图，合计 {0}", FormatMinsShort(totalMins)));
    }

    /// <summary>
    /// 24 小时按次数分布柱状图（零基线，峰值高亮系统 Accent，用于键盘敲击分布等单系列场景）。
    /// </summary>
    public static Element HourlyCountBarChart(
        IReadOnlyList<long> hourlyCounts,
        bool isDark,
        string? unitLabel = null,
        double maxHeight = 148)
    {
        unitLabel ??= L10n.T("次");
        var max = Math.Max(1L, hourlyCounts.Count > 0 ? hourlyCounts.Max() : 1L);
        var hasData = hourlyCounts.Any(v => v > 0);
        var cols = Enumerable.Range(0, 24).Select(_ => GridSize.Star()).ToArray();
        var bars = new Element[24];
        var normalBrush = new SolidColorBrush(DataVizPalette.HeatLevelColor(2, isDark));

        for (var h = 0; h < 24; h++)
        {
            var count = h < hourlyCounts.Count ? hourlyCounts[h] : 0L;
            var barH = count > 0 ? Math.Max(4.0, (double)count / max * maxHeight) : 2.0;
            var isPeak = hasData && count == max;
            var tip = $"{h:D2}:00 – {(h + 1) % 24:D2}:00\n{count:N0} {unitLabel}";

            var barFill = Border(Empty())
                .Height(barH)
                .CornerRadius(3, 3, 1, 1)
                .VAlign(VerticalAlignment.Bottom)
                .HAlign(HorizontalAlignment.Stretch);

            barFill = count <= 0
                ? barFill.Background(Theme.SubtleFill)
                : isPeak
                    ? barFill.Background(Theme.Accent)
                    : barFill.Background(normalBrush);

            bars[h] = Border(barFill)
                .Height(maxHeight)
                .Padding(1.5, 0, 1.5, 0)
                .ToolTip(tip)
                .Grid(column: h)
                .WithKey($"hr-cnt-{h}");
        }

        var labels = Grid(
            columns: [GridSize.Star(), GridSize.Star(), GridSize.Star(), GridSize.Star(), GridSize.Star()],
            rows: [GridSize.Auto],
            Caption("00:00").Foreground(Theme.TertiaryText).HAlign(HorizontalAlignment.Left).Grid(column: 0),
            Caption("06:00").Foreground(Theme.TertiaryText).HAlign(HorizontalAlignment.Center).Grid(column: 1),
            Caption("12:00").Foreground(Theme.TertiaryText).HAlign(HorizontalAlignment.Center).Grid(column: 2),
            Caption("18:00").Foreground(Theme.TertiaryText).HAlign(HorizontalAlignment.Center).Grid(column: 3),
            Caption("23:00").Foreground(Theme.TertiaryText).HAlign(HorizontalAlignment.Right).Grid(column: 4)
        ).Margin(0, 6, 0, 0);

        var totalCnt = hourlyCounts.Sum();
        return VStack(0, Grid(columns: cols, rows: [GridSize.Auto], bars), labels)
            .AutomationName(L10n.F("24 小时敲击分布图，合计 {0:N0} {1}", totalCnt, unitLabel));
    }

    private static string FormatCompactHours(long secs)
    {
        var mins = secs / 60;
        if (mins < 60) return $"{mins}m";
        var h = secs / 3600.0;
        return $"{h:0.#}h";
    }

    internal static string FormatMinsShort(long mins)
    {
        if (mins <= 0) return L10n.T("不到 1 分钟");
        if (mins < 60) return L10n.F("{0} 分钟", mins);
        var h = mins / 60;
        var m = mins % 60;
        return m == 0 ? L10n.F("{0} 小时", h) : L10n.F("{0} 小时 {1} 分", h, m);
    }
}

internal sealed record TimelineRibbonProps(
    IReadOnlyList<TimelineSegmentDto> Segments,
    byte DayStartHour,
    byte DayStartMinute,
    bool IsDark,
    double BarHeight,
    Action<long>? OnSelectApp);

/// <summary>
/// 独立隔离的可缩放/可平移/可悬停/可点击 24h 时间轴组件：
/// 缩放视口、游标、高亮、动态 7 刻度与底部 22px 固定高度读数条全部在原生层就地更新
/// （Win2D <c>CanvasControl.Invalidate()</c> + 持久原生控件文本/显隐切换），
/// 指针移动、滚轮缩放与拖拽平移全程 0 次 Reactor 重渲染、0 次样式重置、0 次触发布局高度波动。
/// 内部所有垂直刻度线与色块边界均按实时 DPI 对齐物理像素网格，保证 100%~250% 缩放下锐利无虚边。
/// </summary>
internal sealed class InteractiveTimelineRibbon : Component<TimelineRibbonProps>
{
    private const double DaySeconds = 86400.0;
    private const double MinViewSpan = 1.0 / 1440.0; // 1 分钟
    private const double MaxViewSpan = 1.0;          // 完整 24 小时
    private const double ZoomEpsilon = 0.9999;
    private const double RealGapMinSeconds = 60.0;
    private const double DatasetShiftTolerance = 60.0 / DaySeconds;
    private const double DragThresholdPx = 4.0;
    private const double BarClickVerticalMarginPx = 6.0;
    private const long WheelHoverGuardMs = 150;
    private const long ZoomOutDampingInitialMs = 600;
    private const long ZoomOutDampingSlideMs = 350;
    private const long DoubleClickWindowMs = 400;

    private readonly record struct HitTestResult(
        int Index,
        bool IsBoundedBlank = false,
        double BlankStartRatio = 0.0,
        double BlankEndRatio = 0.0);

    private sealed class ReadoutHost
    {
        public StackPanel? SegmentRow;
        public Border? SegmentDot;
        public TextBlock? SegmentAppText;
        public TextBlock? SegmentRangeText;
        public TextBlock? SegmentDurationText;
        public TextBlock? PlainText;
        public SolidColorBrush? DotBrush;
        public readonly TextBlock?[] TickTexts = new TextBlock?[7];

        public void AttachSegmentRow(StackPanel sp)
        {
            var firstMount = SegmentRow is null;
            SegmentRow = sp;
            if (firstMount)
            {
                sp.Visibility = Visibility.Collapsed;
            }
        }
    }

    private sealed class RibbonState
    {
        public TimelineRibbonProps Props = null!;
        public readonly ReadoutHost Readout = new();
        public CanvasControl? Canvas;
        public Border? HitZone;

        // 视口状态（0..1 归一化日坐标）
        public double ViewStart = 0.0;
        public double ViewSpan = MaxViewSpan;
        public bool IsZoomed => ViewSpan < ZoomEpsilon;

        // 悬停与命中状态
        public int HoveredIdx = -1;
        public int FocusedIdx = -1;
        public bool HasKeyboardFocus;
        public bool IsHighContrast;
        public Action<string>? Announce;
        public double HoverRatio = -1.0;
        public bool HasBoundedBlank;
        public double BlankStartRatio;
        public double BlankEndRatio;
        public int LastCursorBucket = -1;

        // 指针交互、防劫持与到头滑动惯性阻尼锁状态
        public long PointerEnteredMs;
        public long ZoomOutDampingUntilMs;
        public bool IsLeftPressed;
        public bool HasDragged;
        public bool HasPointerCapture;
        public double DragStartX;
        public double DragStartViewStart;
        public long LastBlankClickMs;

        // 日期/数据集切换指纹（用于切换日期时自动复位，同时在同日 60s 尾部增量刷新时保留用户缩放视口）
        public bool HasDatasetSnapshot;
        public byte LastDayStartHour;
        public byte LastDayStartMinute;
        public int LastSegmentCount;
        public long LastFirstAppId;
        public double LastFirstStartRatio;
        public double LastFirstEndRatio;
        public long LastSecondAppId;
        public double LastSecondStartRatio;
        public double LastEndRatio;

        // 刻度就地更新缓存
        public double LastTicksViewStart = double.NaN;
        public double LastTicksViewSpan = double.NaN;
        public byte LastTicksDayStartHour = byte.MaxValue;
        public byte LastTicksDayStartMinute = byte.MaxValue;

        // 读数条就地更新缓存
        public int LastReadoutIdx = int.MinValue;
        public long LastReadoutCursorSlot = long.MinValue;
        public bool LastReadoutBounded;
        public double LastReadoutBlankStart = double.NaN;
        public double LastReadoutBlankEnd = double.NaN;
        public bool LastReadoutShowSec;
        public bool LastReadoutSegShowSec;
        public bool LastReadoutIsZoomed;
        public long LastReadoutZoomMins = -1;
    }

    private static readonly ConditionalWeakTable<Border, RibbonState> BoundHitZones = new();
    private static readonly ConditionalWeakTable<CanvasControl, RibbonState> BoundCanvases = new();

    private static void SetTabularNumerals(TextBlock tb) =>
        Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);

    private static float SnapEdge(float dip, float dpiScale) =>
        MathF.Round(dip * dpiScale) / dpiScale;

    private static float SnapStrokeCenter(float dip, float dpiScale) =>
        (MathF.Floor(dip * dpiScale) + 0.5f) / dpiScale;

    private static Color ResolveHighContrastColor(string colorKey, string brushKey, Color fallback)
    {
        try
        {
            var res = Application.Current?.Resources;
            if (res is not null)
            {
                if (res.TryGetValue(colorKey, out var colObj) && colObj is Color col)
                {
                    return col;
                }
                if (res.TryGetValue(brushKey, out var brushObj) && brushObj is SolidColorBrush sb)
                {
                    return sb.Color;
                }
            }
        }
        catch { }
        return fallback;
    }

    private static int ResolveActiveSegmentIndex(RibbonState? state)
    {
        if (state is null) return -1;
        var count = state.Props.Segments.Count;
        if (count == 0) return -1;
        if (state.HoveredIdx >= 0 && state.HoveredIdx < count) return state.HoveredIdx;
        if (state.FocusedIdx >= 0 && state.FocusedIdx < count) return state.FocusedIdx;
        if (state.HoveredIdx == -2) return -2;
        return -1;
    }

    private static string BuildIdleTimelineA11y(TimelineRibbonProps props) =>
        props.Segments.Count > 0
            ? L10n.F("24 小时活跃时间轴，共 {0} 段活跃记录", props.Segments.Count)
            : L10n.T("24 小时活跃时间轴，当日暂无记录");

    private static string FormatSegmentSpokenText(TimelineSegmentDto seg)
    {
        var durText = FormatDurationForReadout(seg.Secs);
        return L10n.F("{0}，{1}，{2}", seg.AppName, $"{seg.StartLabel} – {seg.EndLabel}", durText);
    }

    private static string ResolveIdleHint(TimelineRibbonProps props) =>
        props.Segments.Count > 0
            ? (props.OnSelectApp is not null
                ? L10n.T("悬停时间轴查看任意时段，点击色块直达应用详情")
                : L10n.T("悬停时间轴查看任意时段分布"))
            : L10n.T("当日暂无时间轴记录");

    private static string FormatDurationForReadout(long secs)
    {
        if (secs < 60)
        {
            return L10n.F("{0} 秒", Math.Max(1L, secs));
        }

        var mins = (secs + 30) / 60;
        return UsageCharts.FormatMinsShort(mins);
    }

    private static string FormatClockFromRatio(TimelineRibbonProps props, double ratio, bool includeSeconds)
    {
        var dayStartSecs = props.DayStartHour * 3600L + props.DayStartMinute * 60L;
        var offsetSecs = (long)Math.Round(ratio * DaySeconds);
        var clockSecs = ((dayStartSecs + offsetSecs) % 86400L + 86400L) % 86400L;
        var hh = (int)(clockSecs / 3600L);
        var mm = (int)((clockSecs % 3600L) / 60L);
        if (includeSeconds)
        {
            var ss = (int)(clockSecs % 60L);
            return $"{hh:D2}:{mm:D2}:{ss:D2}";
        }

        return $"{hh:D2}:{mm:D2}";
    }

    private static string FormatTickFromRatio(TimelineRibbonProps props, double ratio, bool includeSeconds)
    {
        if (includeSeconds)
        {
            return FormatClockFromRatio(props, ratio, includeSeconds: true);
        }

        var offsetMins = (long)Math.Round(ratio * 1440.0);
        var totalMins = props.DayStartHour * 60L + props.DayStartMinute + offsetMins;
        var clockMins = ((totalMins % 1440L) + 1440L) % 1440L;
        var hh = (int)(clockMins / 60L);
        var mm = (int)(clockMins % 60L);
        return $"{hh:D2}:{mm:D2}";
    }

    private static bool DetectDatasetSwitch(RibbonState state, TimelineRibbonProps nextProps)
    {
        var segments = nextProps.Segments;
        if (segments.Count == 0)
        {
            return true;
        }

        if (!state.HasDatasetSnapshot)
        {
            return false;
        }

        if (state.LastDayStartHour != nextProps.DayStartHour ||
            state.LastDayStartMinute != nextProps.DayStartMinute)
        {
            return true;
        }

        if (state.LastSegmentCount == 0)
        {
            return true;
        }

        var first = segments[0];
        var last = segments[^1];

        // 切换日期或起点偏移超过容差（同日 60s 实时刷新仅延长尾部，不会改变首段起点）
        if (Math.Abs(first.StartRatio - state.LastFirstStartRatio) > DatasetShiftTolerance ||
            first.AppId != state.LastFirstAppId)
        {
            return true;
        }

        // 尾部明显倒退说明切到了其他日期（同日实时刷新尾部单调递增）
        if (last.EndRatio + DatasetShiftTolerance < state.LastEndRatio)
        {
            return true;
        }

        // 若此前已存在多段，首段已收口不应再变动
        if (state.LastSegmentCount > 1 && segments.Count > 1 &&
            Math.Abs(first.EndRatio - state.LastFirstEndRatio) > DatasetShiftTolerance)
        {
            return true;
        }

        // 若此前已存在 3 段以上，第 2 段同样已收口不应变动
        if (state.LastSegmentCount > 2 && segments.Count > 2 &&
            (segments[1].AppId != state.LastSecondAppId ||
             Math.Abs(segments[1].StartRatio - state.LastSecondStartRatio) > DatasetShiftTolerance))
        {
            return true;
        }

        return false;
    }

    private static void UpdateDatasetSnapshot(RibbonState state, TimelineRibbonProps props)
    {
        var segments = props.Segments;
        state.HasDatasetSnapshot = true;
        state.LastDayStartHour = props.DayStartHour;
        state.LastDayStartMinute = props.DayStartMinute;
        state.LastSegmentCount = segments.Count;
        if (segments.Count > 0)
        {
            state.LastFirstAppId = segments[0].AppId;
            state.LastFirstStartRatio = segments[0].StartRatio;
            state.LastFirstEndRatio = segments[0].EndRatio;
            state.LastEndRatio = segments[^1].EndRatio;
        }
        else
        {
            state.LastFirstAppId = 0;
            state.LastFirstStartRatio = 0.0;
            state.LastFirstEndRatio = 0.0;
            state.LastEndRatio = 0.0;
        }

        if (segments.Count > 1)
        {
            state.LastSecondAppId = segments[1].AppId;
            state.LastSecondStartRatio = segments[1].StartRatio;
        }
        else
        {
            state.LastSecondAppId = 0;
            state.LastSecondStartRatio = 0.0;
        }
    }

    private static void ClearHoverState(RibbonState state)
    {
        state.HoveredIdx = -1;
        state.HoverRatio = -1.0;
        state.HasBoundedBlank = false;
        state.BlankStartRatio = 0.0;
        state.BlankEndRatio = 0.0;
        state.LastCursorBucket = -1;
    }

    private static void ResetViewport(CanvasControl ctrl, RibbonState state, double? cursorX = null)
    {
        state.ViewStart = 0.0;
        state.ViewSpan = MaxViewSpan;
        state.LastBlankClickMs = 0;
        state.ZoomOutDampingUntilMs = 0;

        var w = ctrl.ActualWidth;
        if (cursorX.HasValue && w > 1 && state.Props.Segments.Count > 0)
        {
            var clampedX = Math.Clamp(cursorX.Value, 0.0, w);
            var ratio = clampedX / w;
            var hit = HitTestSegment(state.Props.Segments, ratio, state.ViewStart, state.ViewSpan, w);
            state.HoveredIdx = hit.Index;
            state.HoverRatio = ratio;
            state.HasBoundedBlank = hit.IsBoundedBlank;
            state.BlankStartRatio = hit.BlankStartRatio;
            state.BlankEndRatio = hit.BlankEndRatio;
            state.LastCursorBucket = (int)Math.Round(clampedX);
        }
        else if (!cursorX.HasValue)
        {
            ClearHoverState(state);
        }

        SyncTicks(state, force: false);
        SyncReadoutVisual(state, force: true);
        ctrl.Invalidate();
    }

    public override Element Render()
    {
        var stateRef = UseRef(new RibbonState());
        var state = stateRef.Current;
        var readoutHost = state.Readout;
        var isHighContrast = UseHighContrast();
        var announce = UseAnnounce();

        var segments = Props.Segments;
        var isDark = Props.IsDark;
        var barHeight = Props.BarHeight;

        var hcWindow = isHighContrast ? ResolveHighContrastColor("SystemColorWindowColor", "SystemColorWindowColorBrush", Colors.Black) : Colors.Black;
        var hcWindowText = isHighContrast ? ResolveHighContrastColor("SystemColorWindowTextColor", "SystemColorWindowTextColorBrush", Colors.White) : Colors.White;
        var hcHighlight = isHighContrast ? ResolveHighContrastColor("SystemColorHighlightColor", "SystemColorHighlightColorBrush", Colors.Yellow) : Colors.Yellow;
        var hcButtonFace = isHighContrast ? ResolveHighContrastColor("SystemColorButtonFaceColor", "SystemColorButtonFaceColorBrush", Colors.Black) : Colors.Black;
        var hcButtonText = isHighContrast ? ResolveHighContrastColor("SystemColorButtonTextColor", "SystemColorButtonTextColorBrush", Colors.White) : Colors.White;

        var trackColor = isHighContrast
            ? hcWindow
            : (isDark
                ? ColorHelper.FromArgb(26, 255, 255, 255)
                : ColorHelper.FromArgb(16, 0, 0, 0));
        var trackBorderColor = isHighContrast
            ? hcWindowText
            : (isDark
                ? ColorHelper.FromArgb(28, 255, 255, 255)
                : ColorHelper.FromArgb(20, 0, 0, 0));
        var tickColor = isHighContrast
            ? hcWindowText
            : (isDark
                ? ColorHelper.FromArgb(38, 255, 255, 255)
                : ColorHelper.FromArgb(24, 0, 0, 0));
        var cursorColor = isHighContrast
            ? hcWindowText
            : (isDark
                ? ColorHelper.FromArgb(185, 255, 255, 255)
                : ColorHelper.FromArgb(145, 0, 0, 0));

        var redrawKey = (
            segments.Count,
            Props.DayStartHour,
            Props.DayStartMinute,
            isDark,
            isHighContrast,
            segments.Count > 0 ? segments[0].AppId : 0L,
            segments.Count > 0 ? segments[0].StartLabel : "",
            segments.Count > 0 ? segments[^1].EndLabel : "",
            segments.Count > 0 ? segments[^1].Secs : 0L);

        var ribbon = (Win2DCanvas(
            (session, _) =>
            {
                var host = state.Canvas;
                var w = (float)(host?.ActualWidth ?? 0);
                var h = (float)(host?.ActualHeight > 0 ? host.ActualHeight : barHeight);
                if (w <= 2f || h <= 2f) return;

                var liveSegments = state.Props?.Segments ?? segments;
                var viewStart = state.ViewStart;
                var viewSpan = state.ViewSpan > 0.0 ? state.ViewSpan : MaxViewSpan;
                var viewEnd = viewStart + viewSpan;

                var liveRawIdx = ResolveActiveSegmentIndex(state);
                var liveSafeActive = liveRawIdx >= 0 && liveRawIdx < liveSegments.Count ? liveRawIdx : -1;
                var liveRatio = state.HoverRatio;
                if (liveSafeActive >= 0 && liveRatio < 0)
                {
                    var focusedSeg = liveSegments[liveSafeActive];
                    liveRatio = (focusedSeg.StartRatio + focusedSeg.EndRatio) * 0.5;
                }

                var dpiScale = Math.Max(1f, session.Dpi / 96f);
                var px = 1f / dpiScale;
                var radius = Math.Min(6f, h * 0.22f);
                var trackRect = new Rect(0, 0, w, h);

                session.Antialiasing = CanvasAntialiasing.Antialiased;
                session.FillRoundedRectangle(trackRect, radius, radius, trackColor);

                // 裁剪到圆角轨道内绘制像素对齐的刻度线、真实空白柔和背板、视口内色块与游标
                using (var clipGeom = CanvasGeometry.CreateRoundedRectangle(session, trackRect, radius, radius))
                using (session.CreateLayer(1f, clipGeom))
                {
                    session.Antialiasing = CanvasAntialiasing.Aliased;

                    // 6 等分垂直参考线（与下方 12 列动态刻度轴精确对齐）
                    for (var i = 1; i < 6; i++)
                    {
                        var tickX = SnapStrokeCenter(w * (i / 6f), dpiScale);
                        session.DrawLine(new Vector2(tickX, 2f), new Vector2(tickX, h - 2f), tickColor, px);
                    }

                    // 悬停真实有界空白段（>= 60s 且视口宽 >= 2px）时，绘制纯 Fluent 2 克制中性背板与淡边界
                    if (liveRawIdx == -2 && state.HasBoundedBlank && state.BlankEndRatio > state.BlankStartRatio)
                    {
                        var blankRawX0 = (float)((state.BlankStartRatio - viewStart) / viewSpan * w);
                        var blankRawX1 = (float)((state.BlankEndRatio - viewStart) / viewSpan * w);
                        if (blankRawX1 > 0f && blankRawX0 < w)
                        {
                            var bx0 = SnapEdge(MathF.Max(0f, blankRawX0), dpiScale);
                            var bx1 = SnapEdge(MathF.Min(w, blankRawX1), dpiScale);
                            var bw = bx1 - bx0;
                            if (bw >= px)
                            {
                                var blankFill = isDark
                                    ? ColorHelper.FromArgb(28, 255, 255, 255)
                                    : ColorHelper.FromArgb(22, 0, 0, 0);
                                var blankEdge = isDark
                                    ? ColorHelper.FromArgb(62, 255, 255, 255)
                                    : ColorHelper.FromArgb(44, 0, 0, 0);
                                session.FillRectangle(new Rect(bx0, 0, bw, h), blankFill);
                                if (bw >= 3f * px)
                                {
                                    var leftEdgeX = SnapStrokeCenter(bx0, dpiScale);
                                    var rightEdgeX = SnapStrokeCenter(bx1 - px, dpiScale);
                                    session.DrawLine(new Vector2(leftEdgeX, 0f), new Vector2(leftEdgeX, h), blankEdge, px);
                                    session.DrawLine(new Vector2(rightEdgeX, 0f), new Vector2(rightEdgeX, h), blankEdge, px);
                                }
                            }
                        }
                    }

                    var minSegW = MathF.Max(2f * px, 1.5f);
                    var hiBarH = MathF.Max(2f * px, SnapEdge(2.5f, dpiScale));
                    var hcSegStroke = MathF.Max(1.5f, 2f * px);

                    for (var i = 0; i < liveSegments.Count; i++)
                    {
                        var seg = liveSegments[i];
                        if (seg.EndRatio <= viewStart || seg.StartRatio >= viewEnd)
                        {
                            continue;
                        }

                        var rawX0 = (float)((seg.StartRatio - viewStart) / viewSpan * w);
                        var rawX1 = (float)((seg.EndRatio - viewStart) / viewSpan * w);
                        if (rawX1 <= 0f || rawX0 >= w)
                        {
                            continue;
                        }

                        var clampedRawX0 = MathF.Max(0f, rawX0);
                        var clampedRawX1 = MathF.Min(w, rawX1);
                        var x0 = SnapEdge(clampedRawX0, dpiScale);
                        if (x0 >= w)
                        {
                            x0 = MathF.Max(0f, w - px);
                        }

                        var x1 = SnapEdge(clampedRawX1, dpiScale);
                        var maxRight = w;

                        if (i + 1 < liveSegments.Count)
                        {
                            var nextSeg = liveSegments[i + 1];
                            var gapRatio = nextSeg.StartRatio - seg.EndRatio;
                            var gapSecs = gapRatio * DaySeconds;
                            var nextRawX0 = (float)((nextSeg.StartRatio - viewStart) / viewSpan * w);

                            if (nextRawX0 < w)
                            {
                                var nextX0 = SnapEdge(MathF.Max(0f, nextRawX0), dpiScale);
                                var gapScreenW = (float)(gapRatio / viewSpan * w);

                                if (gapSecs >= RealGapMinSeconds && gapScreenW >= px)
                                {
                                    // 真实空白（>= 60s 且视口宽度 >= 1px）：绝不让 minSegW 盖死真实空隙
                                    maxRight = MathF.Min(maxRight, MathF.Max(x0 + px, nextX0 - px));
                                }
                                else
                                {
                                    // minSegW 右边界不得越过下一段起点 x0
                                    maxRight = MathF.Min(maxRight, MathF.Max(x0 + px, nextX0));
                                }
                            }
                            else if (gapSecs >= RealGapMinSeconds && (w - clampedRawX1) >= px)
                            {
                                // 下一段在视口外但与本段之间的真实空白已进入视口右缘
                                maxRight = MathF.Min(maxRight, MathF.Max(x0 + px, w - px));
                            }
                        }

                        var expandedRight = MathF.Min(x0 + minSegW, maxRight);
                        var right = MathF.Min(MathF.Max(x1, expandedRight), maxRight);
                        var sw = MathF.Max(px, right - x0);
                        if (x0 + sw > w) sw = MathF.Max(px, w - x0);

                        if (isHighContrast)
                        {
                            var isSelected = i == liveSafeActive;
                            var segFill = isSelected ? hcHighlight : hcButtonFace;
                            var segBorder = isSelected ? hcWindowText : hcButtonText;
                            var segRect = new Rect(x0, 0, sw, h);
                            session.FillRectangle(segRect, segFill);
                            if (sw >= hcSegStroke * 2f)
                            {
                                var half = hcSegStroke * 0.5f;
                                session.DrawRectangle(
                                    new Rect(x0 + half, half, MathF.Max(px, sw - hcSegStroke), MathF.Max(px, h - hcSegStroke)),
                                    segBorder,
                                    hcSegStroke);
                            }
                            else
                            {
                                session.FillRectangle(segRect, segBorder);
                            }
                        }
                        else
                        {
                            var baseColor = DataVizPalette.ColorAt(seg.ColorIndex);

                            // 悬停或键盘聚焦某一段时，轻微柔化非焦点段并高亮目标段顶边
                            var drawColor = liveSafeActive >= 0 && i != liveSafeActive
                                ? Color.FromArgb(115, baseColor.R, baseColor.G, baseColor.B)
                                : baseColor;

                            session.FillRectangle(new Rect(x0, 0, sw, h), drawColor);

                            if (i == liveSafeActive)
                            {
                                var highlight = isDark
                                    ? ColorHelper.FromArgb(225, 255, 255, 255)
                                    : ColorHelper.FromArgb(200, 255, 255, 255);
                                session.FillRectangle(new Rect(x0, 0, sw, hiBarH), highlight);
                            }
                        }
                    }

                    // 指针或键盘焦点纵向定位游标（1 物理像素锐利细线，仅当日有记录且在当前视口内时显示）
                    if (liveSegments.Count > 0 &&
                        liveRatio >= viewStart &&
                        liveRatio <= viewEnd &&
                        (liveSafeActive >= 0 || liveRawIdx == -2))
                    {
                        var cursorScreenX = (float)((liveRatio - viewStart) / viewSpan * w);
                        var cx = SnapStrokeCenter(Math.Clamp(cursorScreenX, 0f, MathF.Max(0f, w - px)), dpiScale);
                        session.DrawLine(new Vector2(cx, 0f), new Vector2(cx, h), cursorColor, isHighContrast ? MathF.Max(1.5f, 2f * px) : px);
                    }
                }

                // 轨道外沿圆角描边（高对比度模式下采用系统高对比度前景实线边框）
                session.Antialiasing = CanvasAntialiasing.Antialiased;
                var borderStroke = isHighContrast ? MathF.Max(1.5f, 2f * px) : px;
                var inset = 0.5f * borderStroke;
                var borderRect = new Rect(inset, inset, Math.Max(0, w - borderStroke), Math.Max(0, h - borderStroke));
                session.DrawRoundedRectangle(
                    borderRect,
                    Math.Max(0f, radius - inset),
                    Math.Max(0f, radius - inset),
                    trackBorderColor,
                    borderStroke);
            },
            redrawKey) with
        {
            ClearColor = Colors.Transparent,
            UseSharedDevice = true,
            Setters =
            [
                ctrl =>
                {
                    var firstAttach = !ReferenceEquals(state.Canvas, ctrl);
                    state.Canvas = ctrl;
                    ctrl.UseLayoutRounding = true;
                    ctrl.IsTabStop = true;
                    ctrl.UseSystemFocusVisuals = true;

                    var datasetSwitched = DetectDatasetSwitch(state, Props);
                    state.Props = Props;
                    state.IsHighContrast = isHighContrast;
                    state.Announce = msg =>
                    {
                        try { announce.Announce(msg); } catch { }
                    };
                    UpdateDatasetSnapshot(state, Props);

                    if (datasetSwitched)
                    {
                        if (state.HasPointerCapture)
                        {
                            state.HasPointerCapture = false;
                            state.HitZone?.ReleasePointerCaptures();
                        }
                        state.IsLeftPressed = false;
                        state.HasDragged = false;
                        state.ViewStart = 0.0;
                        state.ViewSpan = MaxViewSpan;
                        state.LastBlankClickMs = 0;
                        state.ZoomOutDampingUntilMs = 0;
                        state.FocusedIdx = -1;
                        ClearHoverState(state);
                    }
                    else if (Props.Segments.Count == 0 && (state.HoveredIdx != -1 || state.FocusedIdx != -1 || state.LastCursorBucket != -1))
                    {
                        state.FocusedIdx = -1;
                        ClearHoverState(state);
                    }
                    else if (Props.Segments.Count > 0 &&
                             state.HoverRatio >= state.ViewStart &&
                             state.HoverRatio <= state.ViewStart + state.ViewSpan &&
                             ctrl.ActualWidth > 1)
                    {
                        var hit = HitTestSegment(Props.Segments, state.HoverRatio, state.ViewStart, state.ViewSpan, ctrl.ActualWidth);
                        state.HoveredIdx = hit.Index;
                        state.HasBoundedBlank = hit.IsBoundedBlank;
                        state.BlankStartRatio = hit.BlankStartRatio;
                        state.BlankEndRatio = hit.BlankEndRatio;
                    }
                    else if (state.FocusedIdx >= Props.Segments.Count)
                    {
                        state.FocusedIdx = Props.Segments.Count - 1;
                    }

                    if (!BoundCanvases.TryGetValue(ctrl, out _))
                    {
                        ctrl.KeyDown += OnCanvasKeyDown;
                        ctrl.GotFocus += OnCanvasGotFocus;
                        ctrl.LostFocus += OnCanvasLostFocus;
                    }
                    BoundCanvases.AddOrUpdate(ctrl, state);

                    var activeIdx = ResolveActiveSegmentIndex(state);
                    AutomationProperties.SetName(
                        ctrl,
                        activeIdx >= 0 && activeIdx < Props.Segments.Count
                            ? FormatSegmentSpokenText(Props.Segments[activeIdx])
                            : BuildIdleTimelineA11y(Props));

                    if (firstAttach || datasetSwitched)
                    {
                        ctrl.Invalidate();
                    }

                    SyncTicks(state, force: true);
                    SyncReadoutVisual(state, force: true);
                }
            ]
        })
        .Height(barHeight)
        .HAlign(HorizontalAlignment.Stretch)
        .IsHitTestVisible(false);

        // 12 列精确动态刻度网格：首尾紧贴色带左右边缘（0/6 与 6/6），中间 5 个刻度精准居中在 1/6..5/6 竖线正下方
        var ticks = new Element[7];
        for (var i = 0; i < 7; i++)
        {
            var tickIndex = i;
            var hour = (Props.DayStartHour + i * 4) % 24;
            var label = $"{hour:D2}:{Props.DayStartMinute:D2}";
            var align = i == 0
                ? HorizontalAlignment.Left
                : i == 6
                    ? HorizontalAlignment.Right
                    : HorizontalAlignment.Center;
            var col = i == 0 ? 0 : i == 6 ? 10 : (i * 2 - 1);
            ticks[i] = Caption(label)
                .FontSize(12)
                .Foreground(Theme.TertiaryText)
                .MaxLines(1)
                .Set(tb =>
                {
                    SetTabularNumerals(tb);
                    readoutHost.TickTexts[tickIndex] = tb;
                    if (state.Props is not null)
                    {
                        SyncTicks(state, force: true);
                    }
                })
                .HAlign(align)
                .Grid(column: col, columnSpan: 2)
                .WithKey($"tick-{i}");
        }

        var axisGrid = Grid(
            columns:
            [
                GridSize.Star(), GridSize.Star(), GridSize.Star(), GridSize.Star(),
                GridSize.Star(), GridSize.Star(), GridSize.Star(), GridSize.Star(),
                GridSize.Star(), GridSize.Star(), GridSize.Star(), GridSize.Star()
            ],
            rows: [GridSize.Auto],
            ticks
        )
        .Margin(0, 6, 0, 0)
        .IsHitTestVisible(false);

        // 严格定高 22px 持久读数槽：常态与悬停态共用同一组原生元素，仅就地更新 Text / Visibility，绝不触发子树重建或高度抖动
        var segmentRow = HStack(6,
                Border(Empty())
                    .Size(8, 8)
                    .CornerRadius(4)
                    .VAlign(VerticalAlignment.Center)
                    .Set(b =>
                    {
                        readoutHost.SegmentDot = b;
                        readoutHost.DotBrush ??= new SolidColorBrush(Colors.Transparent);
                        if (!ReferenceEquals(b.Background, readoutHost.DotBrush))
                        {
                            b.Background = readoutHost.DotBrush;
                        }
                    }),
                Caption(string.Empty)
                    .FontSize(12)
                    .Foreground(Theme.PrimaryText)
                    .SemiBold()
                    .MaxLines(1)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .MaxWidth(200)
                    .VAlign(VerticalAlignment.Center)
                    .Set(tb => readoutHost.SegmentAppText = tb),
                Caption(string.Empty)
                    .FontSize(12)
                    .Foreground(Theme.SecondaryText)
                    .MaxLines(1)
                    .VAlign(VerticalAlignment.Center)
                    .Set(tb =>
                    {
                        SetTabularNumerals(tb);
                        readoutHost.SegmentRangeText = tb;
                    }),
                Caption(string.Empty)
                    .FontSize(12)
                    .Foreground(Theme.SecondaryText)
                    .MaxLines(1)
                    .VAlign(VerticalAlignment.Center)
                    .Set(tb =>
                    {
                        SetTabularNumerals(tb);
                        readoutHost.SegmentDurationText = tb;
                    }),
                Caption(L10n.T("· 点击查看详情"))
                    .FontSize(12)
                    .Foreground(Theme.AccentText)
                    .MaxLines(1)
                    .VAlign(VerticalAlignment.Center)
                    .IsVisible(Props.OnSelectApp is not null))
            .VAlign(VerticalAlignment.Center)
            .Set(readoutHost.AttachSegmentRow);

        var idleHint = ResolveIdleHint(Props);
        var plainText = Caption(idleHint)
            .FontSize(12)
            .Foreground(Theme.TertiaryText)
            .MaxLines(1)
            .TextTrimming(TextTrimming.CharacterEllipsis)
            .VAlign(VerticalAlignment.Center)
            .Set(tb =>
            {
                SetTabularNumerals(tb);
                readoutHost.PlainText = tb;
                if (state.Props is not null)
                {
                    SyncReadoutVisual(state, force: true);
                }
            });

        var readoutSlot = Border(
                Grid(
                    columns: [GridSize.Star()],
                    rows: [GridSize.Star()],
                    segmentRow,
                    plainText))
            .Height(22)
            .Margin(0, 6, 0, 0)
            .HAlign(HorizontalAlignment.Stretch)
            .IsHitTestVisible(false);

        var timelineA11y = BuildIdleTimelineA11y(Props);

        // 覆盖色带 + 刻度 + 读数槽整块图区（~100px+）的透明交互热区，零死角、零子元素进出抖动
        return Border(VStack(0,
                ribbon,
                axisGrid,
                readoutSlot,
                Border(announce.Region).Height(0).IsHitTestVisible(false)))
            .Background(FluentThemeResources.SubtleTransparent)
            .Padding(0, 4, 0, 4)
            .HAlign(HorizontalAlignment.Stretch)
            .Set(border =>
            {
                state.HitZone = border;
                if (!BoundHitZones.TryGetValue(border, out _))
                {
                    border.PointerEntered += OnHitZonePointerEntered;
                    border.PointerMoved += OnHitZonePointerMoved;
                    border.PointerExited += OnHitZonePointerExited;
                    border.PointerPressed += OnHitZonePointerPressed;
                    border.PointerReleased += OnHitZonePointerReleased;
                    border.PointerCanceled += OnHitZonePointerCanceled;
                    border.PointerCaptureLost += OnHitZonePointerCaptureLost;
                    border.PointerWheelChanged += OnHitZonePointerWheelChanged;
                    border.Unloaded += OnHitZoneUnloaded;
                }
                BoundHitZones.AddOrUpdate(border, state);
            })
            .AutomationName(timelineA11y);
    }

    private static void SyncTicks(RibbonState state, bool force)
    {
        var host = state.Readout;
        var props = state.Props;
        if (host is null || props is null) return;

        if (!force &&
            state.LastTicksDayStartHour == props.DayStartHour &&
            state.LastTicksDayStartMinute == props.DayStartMinute &&
            Math.Abs(state.LastTicksViewStart - state.ViewStart) < 1e-9 &&
            Math.Abs(state.LastTicksViewSpan - state.ViewSpan) < 1e-9)
        {
            return;
        }

        state.LastTicksDayStartHour = props.DayStartHour;
        state.LastTicksDayStartMinute = props.DayStartMinute;
        state.LastTicksViewStart = state.ViewStart;
        state.LastTicksViewSpan = state.ViewSpan;

        var showSeconds = state.ViewSpan * DaySeconds < 15.0 * 60.0;
        for (var i = 0; i < 7; i++)
        {
            var tb = host.TickTexts[i];
            if (tb is null) continue;

            var ratio = state.ViewStart + state.ViewSpan * (i / 6.0);
            var text = FormatTickFromRatio(props, ratio, showSeconds);
            if (tb.Text != text)
            {
                tb.Text = text;
            }
        }
    }

    private static void SyncReadoutVisual(RibbonState state, bool force)
    {
        var host = state.Readout;
        var props = state.Props;
        if (host is null || props is null || host.PlainText is null || host.SegmentRow is null) return;

        var segments = props.Segments;
        var safeIdx = ResolveActiveSegmentIndex(state);

        var visibleSecs = state.ViewSpan * DaySeconds;
        var blankShowSeconds = visibleSecs < 15.0 * 60.0;
        var segShowSeconds = visibleSecs < 60.0 * 60.0;
        var isZoomed = state.IsZoomed;
        var zoomMins = isZoomed ? Math.Max(1L, ((long)Math.Round(visibleSecs) + 30) / 60) : 0L;

        var isBoundedBlank = safeIdx == -2 && state.HasBoundedBlank;
        long cursorSlot = -1;
        if (safeIdx == -2 && !isBoundedBlank && state.HoverRatio >= 0)
        {
            cursorSlot = blankShowSeconds
                ? (long)Math.Round(state.HoverRatio * DaySeconds)
                : (long)Math.Round(state.HoverRatio * 1440.0);
        }

        if (!force &&
            state.LastReadoutIdx == safeIdx &&
            state.LastReadoutCursorSlot == cursorSlot &&
            state.LastReadoutBounded == isBoundedBlank &&
            (!isBoundedBlank || (state.LastReadoutBlankStart == state.BlankStartRatio && state.LastReadoutBlankEnd == state.BlankEndRatio)) &&
            state.LastReadoutShowSec == blankShowSeconds &&
            state.LastReadoutSegShowSec == segShowSeconds &&
            state.LastReadoutIsZoomed == isZoomed &&
            state.LastReadoutZoomMins == zoomMins)
        {
            return;
        }

        state.LastReadoutIdx = safeIdx;
        state.LastReadoutCursorSlot = cursorSlot;
        state.LastReadoutBounded = isBoundedBlank;
        state.LastReadoutBlankStart = state.BlankStartRatio;
        state.LastReadoutBlankEnd = state.BlankEndRatio;
        state.LastReadoutShowSec = blankShowSeconds;
        state.LastReadoutSegShowSec = segShowSeconds;
        state.LastReadoutIsZoomed = isZoomed;
        state.LastReadoutZoomMins = zoomMins;

        if (safeIdx >= 0)
        {
            var seg = segments[safeIdx];
            var dotColor = state.IsHighContrast
                ? ResolveHighContrastColor("SystemColorHighlightColor", "SystemColorHighlightColorBrush", Colors.Yellow)
                : DataVizPalette.ColorAt(seg.ColorIndex);
            var durText = FormatDurationForReadout(seg.Secs);
            var exactRange = segShowSeconds || seg.Secs < 60;
            var rangeStr = exactRange
                ? $"{FormatClockFromRatio(props, seg.StartRatio, includeSeconds: true)} – {FormatClockFromRatio(props, seg.EndRatio, includeSeconds: true)}"
                : $"{seg.StartLabel} – {seg.EndLabel}";

            if (host.DotBrush is not null && host.DotBrush.Color != dotColor)
            {
                host.DotBrush.Color = dotColor;
            }
            if (host.SegmentAppText is not null && host.SegmentAppText.Text != seg.AppName)
            {
                host.SegmentAppText.Text = seg.AppName;
            }
            if (host.SegmentRangeText is not null && host.SegmentRangeText.Text != rangeStr)
            {
                host.SegmentRangeText.Text = rangeStr;
            }
            var durStr = $"· {durText}";
            if (host.SegmentDurationText is not null && host.SegmentDurationText.Text != durStr)
            {
                host.SegmentDurationText.Text = durStr;
            }
            if (host.SegmentRow.Visibility != Visibility.Visible)
            {
                host.SegmentRow.Visibility = Visibility.Visible;
            }
            if (host.PlainText.Visibility != Visibility.Collapsed)
            {
                host.PlainText.Visibility = Visibility.Collapsed;
            }
        }
        else if (safeIdx == -2 && isBoundedBlank)
        {
            var gapSecs = Math.Max(60L, (long)Math.Round((state.BlankEndRatio - state.BlankStartRatio) * DaySeconds));
            var startStr = FormatClockFromRatio(props, state.BlankStartRatio, includeSeconds: segShowSeconds);
            var endStr = FormatClockFromRatio(props, state.BlankEndRatio, includeSeconds: segShowSeconds);
            var durText = FormatDurationForReadout(gapSecs);
            var text = L10n.F("{0} – {1} · 无前台活跃记录 · {2}", startStr, endStr, durText);

            if (host.PlainText.Text != text)
            {
                host.PlainText.Text = text;
            }
            if (host.SegmentRow.Visibility != Visibility.Collapsed)
            {
                host.SegmentRow.Visibility = Visibility.Collapsed;
            }
            if (host.PlainText.Visibility != Visibility.Visible)
            {
                host.PlainText.Visibility = Visibility.Visible;
            }
        }
        else if (safeIdx == -2 && cursorSlot >= 0)
        {
            string text;
            if (blankShowSeconds)
            {
                var dayStartSecs = props.DayStartHour * 3600L + props.DayStartMinute * 60L;
                var clockSecs = ((dayStartSecs + cursorSlot) % 86400L + 86400L) % 86400L;
                var hh = (int)(clockSecs / 3600L);
                var mm = (int)((clockSecs % 3600L) / 60L);
                var ss = (int)(clockSecs % 60L);
                text = L10n.F("{0:D2}:{1:D2}:{2:D2} · 该时段无前台活跃记录", hh, mm, ss);
            }
            else
            {
                var startTotal = props.DayStartHour * 60L + props.DayStartMinute + cursorSlot;
                var clockMins = ((startTotal % 1440L) + 1440L) % 1440L;
                var hh = (int)(clockMins / 60L);
                var mm = (int)(clockMins % 60L);
                text = L10n.F("{0:D2}:{1:D2} · 该时段无前台活跃记录", hh, mm);
            }

            if (host.PlainText.Text != text)
            {
                host.PlainText.Text = text;
            }
            if (host.SegmentRow.Visibility != Visibility.Collapsed)
            {
                host.SegmentRow.Visibility = Visibility.Collapsed;
            }
            if (host.PlainText.Visibility != Visibility.Visible)
            {
                host.PlainText.Visibility = Visibility.Visible;
            }
        }
        else
        {
            var hint = segments.Count > 0 && isZoomed
                ? L10n.F("已放大至 {0} · 滚轮缩放，拖拽平移，右键复位", UsageCharts.FormatMinsShort(zoomMins))
                : ResolveIdleHint(props);
            if (host.PlainText.Text != hint)
            {
                host.PlainText.Text = hint;
            }
            if (host.SegmentRow.Visibility != Visibility.Collapsed)
            {
                host.SegmentRow.Visibility = Visibility.Collapsed;
            }
            if (host.PlainText.Visibility != Visibility.Visible)
            {
                host.PlainText.Visibility = Visibility.Visible;
            }
        }
    }

    private static HitTestResult HitTestSegment(
        IReadOnlyList<TimelineSegmentDto> segments,
        double ratio,
        double viewStart,
        double viewSpan,
        double width)
    {
        if (segments.Count == 0 || width <= 1 || viewSpan <= 0)
        {
            return new HitTestResult(-1);
        }

        var prevIdx = -1;
        var nextIdx = -1;

        // 1. 精确落入色块优先命中
        for (var i = 0; i < segments.Count; i++)
        {
            var s = segments[i];
            if (ratio >= s.StartRatio && ratio <= s.EndRatio)
            {
                return new HitTestResult(i);
            }

            if (s.EndRatio < ratio)
            {
                prevIdx = i;
            }
            else if (nextIdx == -1 && s.StartRatio > ratio)
            {
                nextIdx = i;
                break;
            }
        }

        var cursorPx = (ratio - viewStart) / viewSpan * width;

        // 2. 极窄子像素色块（真实宽度 < 1px）仅保留其实际绘制所在的 1px 命中列，避免落入整数像素缝隙而无法选中
        if (prevIdx >= 0)
        {
            var prev = segments[prevIdx];
            var prevWidthPx = (prev.EndRatio - prev.StartRatio) / viewSpan * width;
            if (prevWidthPx < 1.0)
            {
                var drawnX0 = Math.Round((prev.StartRatio - viewStart) / viewSpan * width);
                if (cursorPx >= drawnX0 && cursorPx < drawnX0 + 1.0)
                {
                    return new HitTestResult(prevIdx);
                }
            }
        }

        if (nextIdx >= 0)
        {
            var next = segments[nextIdx];
            var nextWidthPx = (next.EndRatio - next.StartRatio) / viewSpan * width;
            if (nextWidthPx < 1.0)
            {
                var drawnX0 = Math.Round((next.StartRatio - viewStart) / viewSpan * width);
                if (cursorPx >= drawnX0 && cursorPx < drawnX0 + 1.0)
                {
                    return new HitTestResult(nextIdx);
                }
            }
        }

        // 3. 首段前 / 末段后开放空白：绝不被左右色块强行吸附
        if (prevIdx < 0 && nextIdx >= 0)
        {
            return new HitTestResult(-2, IsBoundedBlank: false, BlankStartRatio: 0.0, BlankEndRatio: segments[nextIdx].StartRatio);
        }

        if (prevIdx >= 0 && nextIdx < 0)
        {
            return new HitTestResult(-2, IsBoundedBlank: false, BlankStartRatio: segments[prevIdx].EndRatio, BlankEndRatio: 1.0);
        }

        // 4. 相邻两段之间的间隔：真实空白（>= 60s 且当前视口宽 >= 2px）直接返回有界空白并记录精确起止 ratio
        if (prevIdx >= 0 && nextIdx >= 0)
        {
            var prev = segments[prevIdx];
            var next = segments[nextIdx];
            var gapRatio = next.StartRatio - prev.EndRatio;
            var gapSecs = gapRatio * DaySeconds;
            var gapPx = (gapRatio / viewSpan) * width;

            if (gapSecs >= RealGapMinSeconds && gapPx >= 2.0)
            {
                return new HitTestResult(
                    -2,
                    IsBoundedBlank: true,
                    BlankStartRatio: prev.EndRatio,
                    BlankEndRatio: next.StartRatio);
            }

            // 非真实空白（< 60s 或在当前视口窄于 2px）：在视口 3px 容差内就近吸附
            var minHitHalfRatio = (3.0 / width) * viewSpan;
            var distPrev = ratio - prev.EndRatio;
            var distNext = next.StartRatio - ratio;
            if (distPrev <= distNext && distPrev <= minHitHalfRatio)
            {
                return new HitTestResult(prevIdx);
            }
            if (distNext < distPrev && distNext <= minHitHalfRatio)
            {
                return new HitTestResult(nextIdx);
            }

            return new HitTestResult(-2, IsBoundedBlank: false, BlankStartRatio: prev.EndRatio, BlankEndRatio: next.StartRatio);
        }

        return new HitTestResult(-2);
    }

    private static void OnHitZonePointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Border hitZone || !BoundHitZones.TryGetValue(hitZone, out var state)) return;
        state.PointerEnteredMs = Environment.TickCount64;
    }

    private static void OnHitZonePointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Border hitZone || !BoundHitZones.TryGetValue(hitZone, out var state)) return;
        var canvas = state.Canvas;
        if (canvas is null || state.Props is null || state.Props.Segments.Count == 0) return;

        var w = canvas.ActualWidth;
        if (w <= 1) return;

        var point = e.GetCurrentPoint(canvas);
        var delta = point.Properties.MouseWheelDelta;
        if (delta == 0) return;

        var now = Environment.TickCount64;
        var isCtrl = (e.KeyModifiers & VirtualKeyModifiers.Control) != 0;
        var wasZoomed = state.IsZoomed;

        if (!isCtrl && !wasZoomed)
        {
            if (delta < 0)
            {
                // 滑动惯性阻尼锁：刚缩回 24h 后的残余惯性下滚全部吞掉并滑动续期 350ms，冷却后自动交还外层 ScrollViewer
                if (now < state.ZoomOutDampingUntilMs)
                {
                    state.ZoomOutDampingUntilMs = Math.Max(state.ZoomOutDampingUntilMs, now + ZoomOutDampingSlideMs);
                    e.Handled = true;
                }
                return;
            }

            // 快速滚页路过热区 < 150ms：透传外层 ScrollViewer，绝不劫持
            if ((now - state.PointerEnteredMs) < WheelHoverGuardMs) return;
        }

        e.Handled = true;

        if (delta > 0)
        {
            state.ZoomOutDampingUntilMs = 0;
        }

        var clampedNotches = Math.Clamp(delta / 120.0, -20.0, 20.0);
        var zoomFactor = Math.Pow(1.22, clampedNotches);
        var normX = Math.Clamp(point.Position.X / w, 0.0, 1.0);
        var anchorTime = state.ViewStart + normX * state.ViewSpan;

        var newSpan = Math.Clamp(state.ViewSpan / zoomFactor, MinViewSpan, MaxViewSpan);
        double newStart;
        if (newSpan >= ZoomEpsilon)
        {
            newSpan = MaxViewSpan;
            newStart = 0.0;
            if (wasZoomed && delta < 0)
            {
                state.ZoomOutDampingUntilMs = now + ZoomOutDampingInitialMs;
            }
        }
        else
        {
            newStart = Math.Clamp(anchorTime - normX * newSpan, 0.0, 1.0 - newSpan);
        }

        if (Math.Abs(newStart - state.ViewStart) < 1e-9 && Math.Abs(newSpan - state.ViewSpan) < 1e-9)
        {
            return;
        }

        state.ViewStart = newStart;
        state.ViewSpan = newSpan;
        state.LastBlankClickMs = 0;

        if (state.IsLeftPressed)
        {
            state.DragStartX = point.Position.X;
            state.DragStartViewStart = newStart;
        }

        var clampedX = Math.Clamp(point.Position.X, 0.0, w);
        var ratio = state.ViewStart + (clampedX / w) * state.ViewSpan;
        var hit = HitTestSegment(state.Props.Segments, ratio, state.ViewStart, state.ViewSpan, w);
        state.HoveredIdx = hit.Index;
        state.HoverRatio = ratio;
        state.HasBoundedBlank = hit.IsBoundedBlank;
        state.BlankStartRatio = hit.BlankStartRatio;
        state.BlankEndRatio = hit.BlankEndRatio;
        state.LastCursorBucket = (int)Math.Round(clampedX);

        SyncTicks(state, force: false);
        SyncReadoutVisual(state, force: true);
        canvas.Invalidate();
    }

    private static void OnHitZonePointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Border hitZone || !BoundHitZones.TryGetValue(hitZone, out var state)) return;
        var canvas = state.Canvas;
        if (canvas is null || state.Props is null || state.Props.Segments.Count == 0) return;

        var w = canvas.ActualWidth;
        if (w <= 1) return;

        var x = e.GetCurrentPoint(canvas).Position.X;

        if (state.IsLeftPressed && state.IsZoomed)
        {
            var dx = x - state.DragStartX;
            if (!state.HasDragged && Math.Abs(dx) >= DragThresholdPx)
            {
                state.HasDragged = true;
                state.LastBlankClickMs = 0;
            }

            if (state.HasDragged)
            {
                var newStart = Math.Clamp(
                    state.DragStartViewStart - (dx / w) * state.ViewSpan,
                    0.0,
                    1.0 - state.ViewSpan);
                var viewChanged = Math.Abs(newStart - state.ViewStart) > 1e-9;
                state.ViewStart = newStart;

                var dragClampedX = Math.Clamp(x, 0.0, w);
                var dragRatio = state.ViewStart + (dragClampedX / w) * state.ViewSpan;
                var dragHit = HitTestSegment(state.Props.Segments, dragRatio, state.ViewStart, state.ViewSpan, w);
                var dragBucket = (int)Math.Round(dragClampedX);
                var dragHoverChanged = state.HoveredIdx != dragHit.Index ||
                                       state.LastCursorBucket != dragBucket ||
                                       state.HasBoundedBlank != dragHit.IsBoundedBlank ||
                                       state.BlankStartRatio != dragHit.BlankStartRatio ||
                                       state.BlankEndRatio != dragHit.BlankEndRatio;

                state.HoveredIdx = dragHit.Index;
                state.HoverRatio = dragRatio;
                state.HasBoundedBlank = dragHit.IsBoundedBlank;
                state.BlankStartRatio = dragHit.BlankStartRatio;
                state.BlankEndRatio = dragHit.BlankEndRatio;
                state.LastCursorBucket = dragBucket;

                if (viewChanged)
                {
                    SyncTicks(state, force: false);
                }

                if (viewChanged || dragHoverChanged)
                {
                    canvas.Invalidate();
                }

                SyncReadoutVisual(state, force: viewChanged);
                e.Handled = true;
                return;
            }
        }

        var clampedX = Math.Clamp(x, 0.0, w);
        var ratio = state.ViewStart + (clampedX / w) * state.ViewSpan;
        var hit = HitTestSegment(state.Props.Segments, ratio, state.ViewStart, state.ViewSpan, w);
        var bucket = (int)Math.Round(clampedX);

        var needsRedraw = state.HoveredIdx != hit.Index ||
                          state.LastCursorBucket != bucket ||
                          state.HasBoundedBlank != hit.IsBoundedBlank ||
                          state.BlankStartRatio != hit.BlankStartRatio ||
                          state.BlankEndRatio != hit.BlankEndRatio;
        state.HoveredIdx = hit.Index;
        state.HoverRatio = ratio;
        state.HasBoundedBlank = hit.IsBoundedBlank;
        state.BlankStartRatio = hit.BlankStartRatio;
        state.BlankEndRatio = hit.BlankEndRatio;
        state.LastCursorBucket = bucket;

        if (needsRedraw)
        {
            canvas.Invalidate();
        }

        SyncReadoutVisual(state, force: false);
    }

    private static void OnHitZonePointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Border hitZone || !BoundHitZones.TryGetValue(hitZone, out var state)) return;
        if (state.IsLeftPressed && state.HasPointerCapture) return;

        state.ZoomOutDampingUntilMs = 0;

        if (state.HoveredIdx != -1 || state.LastCursorBucket != -1)
        {
            ClearHoverState(state);
            state.Canvas?.Invalidate();
        }

        SyncReadoutVisual(state, force: false);
    }

    private static void OnHitZonePointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Border hitZone || !BoundHitZones.TryGetValue(hitZone, out var state)) return;
        var canvas = state.Canvas;
        if (canvas is null || state.Props is null || state.Props.Segments.Count == 0) return;

        var w = canvas.ActualWidth;
        if (w <= 1) return;

        var point = e.GetCurrentPoint(canvas);
        var props = point.Properties;

        // 放大态下右键或中键按下：立即秒复位至 24h 全貌
        if (state.IsZoomed && (props.IsRightButtonPressed || props.IsMiddleButtonPressed))
        {
            if (state.HasPointerCapture)
            {
                state.HasPointerCapture = false;
                hitZone.ReleasePointerCaptures();
            }
            state.IsLeftPressed = false;
            state.HasDragged = false;
            ResetViewport(canvas, state, point.Position.X);
            e.Handled = true;
            return;
        }

        if (!state.IsLeftPressed && props.IsLeftButtonPressed)
        {
            state.DragStartX = point.Position.X;
            state.DragStartViewStart = state.ViewStart;
            state.IsLeftPressed = true;
            state.HasDragged = false;
            state.HasPointerCapture = hitZone.CapturePointer(e.Pointer);
            e.Handled = true;
        }
    }

    private static void OnHitZonePointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Border hitZone || !BoundHitZones.TryGetValue(hitZone, out var state)) return;

        var hitZonePoint = e.GetCurrentPoint(hitZone);
        var props = hitZonePoint.Properties;
        if (!state.IsLeftPressed || props.IsLeftButtonPressed) return;

        var wasDragged = state.HasDragged;
        var dragStartX = state.DragStartX;
        state.IsLeftPressed = false;
        state.HasDragged = false;

        if (state.HasPointerCapture)
        {
            state.HasPointerCapture = false;
            hitZone.ReleasePointerCapture(e.Pointer);
        }

        var canvas = state.Canvas;
        var hitPos = hitZonePoint.Position;
        var isOutsideHitZone = hitPos.X < 0 || hitPos.X > hitZone.ActualWidth ||
                               hitPos.Y < 0 || hitPos.Y > hitZone.ActualHeight;

        if (isOutsideHitZone)
        {
            state.ZoomOutDampingUntilMs = 0;
            if (state.HoveredIdx != -1 || state.LastCursorBucket != -1)
            {
                ClearHoverState(state);
                canvas?.Invalidate();
                SyncReadoutVisual(state, force: false);
            }
        }

        if (canvas is null || wasDragged || state.Props is null || state.Props.Segments.Count == 0) return;

        var w = canvas.ActualWidth;
        if (w <= 1) return;

        var pos = e.GetCurrentPoint(canvas).Position;
        if (isOutsideHitZone || Math.Abs(pos.X - dragStartX) >= DragThresholdPx) return;

        var ratio = state.ViewStart + Math.Clamp(pos.X / w, 0.0, 1.0) * state.ViewSpan;
        var hit = HitTestSegment(state.Props.Segments, ratio, state.ViewStart, state.ViewSpan, w);
        var nearBar = pos.Y >= -BarClickVerticalMarginPx && pos.Y <= canvas.ActualHeight + BarClickVerticalMarginPx;

        if (hit.Index >= 0 && hit.Index < state.Props.Segments.Count)
        {
            state.LastBlankClickMs = 0;
            if (nearBar)
            {
                var appId = state.Props.Segments[hit.Index].AppId;
                state.Props.OnSelectApp?.Invoke(appId);
            }
        }
        else if (hit.Index == -2)
        {
            var now = Environment.TickCount64;
            if (state.IsZoomed &&
                state.LastBlankClickMs > 0 &&
                (now - state.LastBlankClickMs) <= DoubleClickWindowMs)
            {
                ResetViewport(canvas, state, pos.X);
            }
            else
            {
                state.LastBlankClickMs = state.IsZoomed ? now : 0;
            }
        }
    }

    private static void OnHitZonePointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Border hitZone || !BoundHitZones.TryGetValue(hitZone, out var state)) return;
        state.IsLeftPressed = false;
        state.HasDragged = false;
        if (state.HasPointerCapture)
        {
            state.HasPointerCapture = false;
            hitZone.ReleasePointerCapture(e.Pointer);
        }
    }

    private static void OnHitZonePointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not Border hitZone || !BoundHitZones.TryGetValue(hitZone, out var state)) return;
        state.IsLeftPressed = false;
        state.HasDragged = false;
        state.HasPointerCapture = false;
    }

    private static void OnHitZoneUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Border hitZone || !BoundHitZones.TryGetValue(hitZone, out var state)) return;
        state.IsLeftPressed = false;
        state.HasDragged = false;
        state.ZoomOutDampingUntilMs = 0;
        if (state.HasPointerCapture)
        {
            state.HasPointerCapture = false;
            hitZone.ReleasePointerCaptures();
        }
    }

    private static void SyncKeyboardFocusVisual(CanvasControl ctrl, RibbonState state, bool announceNow)
    {
        var segments = state.Props.Segments;
        if (state.FocusedIdx >= 0 && state.FocusedIdx < segments.Count)
        {
            var seg = segments[state.FocusedIdx];
            if (state.IsZoomed)
            {
                var mid = (seg.StartRatio + seg.EndRatio) * 0.5;
                if (mid < state.ViewStart || mid > state.ViewStart + state.ViewSpan)
                {
                    state.ViewStart = Math.Clamp(mid - state.ViewSpan * 0.5, 0.0, 1.0 - state.ViewSpan);
                    SyncTicks(state, force: false);
                }
            }

            var spoken = FormatSegmentSpokenText(seg);
            AutomationProperties.SetName(ctrl, spoken);
            if (announceNow)
            {
                state.Announce?.Invoke(spoken);
            }
        }
        else
        {
            AutomationProperties.SetName(ctrl, BuildIdleTimelineA11y(state.Props));
        }

        ctrl.Invalidate();
        SyncReadoutVisual(state, force: true);
    }

    private static void OnCanvasGotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not CanvasControl ctrl || !BoundCanvases.TryGetValue(ctrl, out var state)) return;
        state.HasKeyboardFocus = true;
        var count = state.Props.Segments.Count;
        if (count > 0)
        {
            if (state.FocusedIdx < 0 || state.FocusedIdx >= count)
            {
                state.FocusedIdx = state.HoveredIdx >= 0 && state.HoveredIdx < count ? state.HoveredIdx : 0;
            }
            SyncKeyboardFocusVisual(ctrl, state, announceNow: true);
        }
    }

    private static void OnCanvasLostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is not CanvasControl ctrl || !BoundCanvases.TryGetValue(ctrl, out var state)) return;
        state.HasKeyboardFocus = false;
        if (state.FocusedIdx != -1)
        {
            state.FocusedIdx = -1;
            ctrl.Invalidate();
        }
        AutomationProperties.SetName(ctrl, BuildIdleTimelineA11y(state.Props));
        SyncReadoutVisual(state, force: false);
    }

    private static void OnCanvasKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (sender is not CanvasControl ctrl || !BoundCanvases.TryGetValue(ctrl, out var state)) return;
        var segments = state.Props.Segments;
        var count = segments.Count;
        if (count == 0) return;

        switch (e.Key)
        {
            case VirtualKey.Left:
                state.FocusedIdx = state.FocusedIdx < 0 ? count - 1 : Math.Max(0, state.FocusedIdx - 1);
                ClearHoverState(state);
                e.Handled = true;
                SyncKeyboardFocusVisual(ctrl, state, announceNow: true);
                break;

            case VirtualKey.Right:
                state.FocusedIdx = state.FocusedIdx < 0 ? 0 : Math.Min(count - 1, state.FocusedIdx + 1);
                ClearHoverState(state);
                e.Handled = true;
                SyncKeyboardFocusVisual(ctrl, state, announceNow: true);
                break;

            case VirtualKey.Home:
                state.FocusedIdx = 0;
                ClearHoverState(state);
                e.Handled = true;
                SyncKeyboardFocusVisual(ctrl, state, announceNow: true);
                break;

            case VirtualKey.End:
                state.FocusedIdx = count - 1;
                ClearHoverState(state);
                e.Handled = true;
                SyncKeyboardFocusVisual(ctrl, state, announceNow: true);
                break;

            case VirtualKey.Enter:
            case VirtualKey.Space:
            {
                var activeIdx = ResolveActiveSegmentIndex(state);
                if (activeIdx >= 0 && activeIdx < count && state.Props.OnSelectApp is not null)
                {
                    state.Props.OnSelectApp(segments[activeIdx].AppId);
                    e.Handled = true;
                }
                break;
            }
        }
    }
}
