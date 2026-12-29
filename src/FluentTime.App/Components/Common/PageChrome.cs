using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI.ViewManagement;
using FluentTime.App.Components.Charts;
using FluentTime.App.Localization;
using FluentTime.App.State;
using FluentTime.App.Styling;
using static Microsoft.UI.Reactor.Factories;

namespace FluentTime.App.Components.Common;

/// <summary>
/// 全站 8 个页面共享的 Fluent 2 页面骨架、页头、周期工具栏与加载态原语。
/// <para>
/// 遵循两项核心视觉原则：
/// 1. <b>格式塔邻近性</b>：日期范围紧贴 &lt; / &gt; 步进箭头，定宽 [日|周|月] 与刷新按钮锚定在最右，翻页或切换粒度时零抖动。
/// 2. <b>全站基线锁死</b>：所有页面标题行统一 28px SemiBold（MinHeight 40px），右侧操作栏始终与标题行垂直居中对齐，副标题独占第二行整宽，确保 8 页切页时主标题与右侧控件 Y 坐标完全一致。
/// </para>
/// </summary>
internal static class PageChrome
{
    public const double WideBreakpoint = 880.0;
    public const double MediumBreakpoint = 640.0;
    public const double PageTopPadding = 24.0;
    public const double PageBottomPadding = 36.0;
    public const double PageRowGap = 16.0;
    public const double TitleRowMinHeight = 40.0;

    private static string[] GetPeriodModeLabels() => [L10n.T("日"), L10n.T("周"), L10n.T("月")];
    private static readonly UISettings? CachedUiSettings = CreateUiSettings();

    /// <summary>
    /// 统一 8px 瑞士网格水平页边距：宽窗 32px / 中窗 24px / 窄窗 16px。
    /// </summary>
    public static double PageInset(bool isWide, bool isMedium) =>
        isWide ? 32.0 : (isMedium ? 24.0 : 16.0);

    /// <summary>
    /// 统一配置经典原生 ScrollViewer 的纵向滚动策略与布局取整，防止水平滚动、内容收缩与高 DPI 亚像素震荡。
    /// </summary>
    public static void ConfigureVerticalScroll(ScrollViewer sv)
    {
        if (sv.HorizontalContentAlignment != HorizontalAlignment.Stretch)
        {
            sv.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        }
        if (!sv.UseLayoutRounding)
        {
            sv.UseLayoutRounding = true;
        }
    }

    /// <summary>
    /// 构造全站统一纵向原生 <c>ScrollViewer</c>：首帧直接声明禁用水平滚动与自动纵向滚动，
    /// 避免挂载期先写默认 Auto 再由 Setter 翻回 Disabled，并统一开启布局取整。
    /// </summary>
    public static ScrollViewerElement VerticalScroll(Element child) =>
        (ScrollViewer(child) with
        {
            HorizontalScrollMode = ScrollMode.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollMode = ScrollMode.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        })
        .Landmark(AutomationLandmarkType.Main)
        .Set(ConfigureVerticalScroll);

    /// <summary>
    /// 纯净主内容列容器（已移除 StackPanel.ChildrenTransitions，杜绝异步增删与横幅显隐引发二次弹跳）。
    /// </summary>
    public static Element PageContentColumn(double pageInset, params Element[] children)
    {
        return VStack(PageRowGap, children)
            .Padding(pageInset, PageTopPadding, pageInset, PageBottomPadding)
            .HAlign(HorizontalAlignment.Stretch);
    }

    /// <summary>
    /// 全站统一页面布局骨架：页头锁死在 Y = 24px 基线，主体内容随首帧直接不透明呈现，
    /// 消除 Opacity=0 淡入与额外包装组件带来的切页相位滞后。
    /// </summary>
    public static Element PageLayout(
        double pageInset,
        Element header,
        bool isReady,
        IReadOnlyList<Element> bodyChildren,
        bool skipEntrance = false)
    {
        var items = new Element[bodyChildren.Count + 1];
        items[0] = header.WithKey("page-chrome-header");
        for (var i = 0; i < bodyChildren.Count; i++)
        {
            items[i + 1] = bodyChildren[i];
        }

        return VStack(PageRowGap, items)
            .Padding(pageInset, PageTopPadding, pageInset, PageBottomPadding)
            .HAlign(HorizontalAlignment.Stretch);
    }

    private static UISettings? CreateUiSettings()
    {
        try
        {
            return new UISettings();
        }
        catch
        {
            return null;
        }
    }

    internal static bool AreSystemAnimationsEnabled()
    {
        try
        {
            return CachedUiSettings?.AnimationsEnabled ?? true;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>
    /// 统一减弱动画判定：同时遵循 Reactor UseReducedMotion() 与系统 UISettings.AnimationsEnabled。
    /// </summary>
    public static bool ShouldReduceMotion(bool reducedMotionHook) =>
        reducedMotionHook || !AreSystemAnimationsEnabled();

    /// <summary>
    /// 为数字文案启用等宽数字（Tabular Numerals），防止日期或指标切换时宽度抖动。
    /// </summary>
    public static void SetTabularNumerals(TextBlock tb) =>
        Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);

    /// <summary>
    /// 统一主标题页头：Row 0 为 28px SemiBold 标题 + 右侧垂直居中操作区（MinHeight 40px）；
    /// Row 1 为可选 12px 副标题（跨整宽，不拉偏右侧操作栏的垂直中心）。
    /// </summary>
    public static Element PageHeader(
        string title,
        string? subtitle = null,
        Element? trailing = null,
        bool isWide = true,
        double narrowSpacing = 12,
        string? subtitleToolTip = null)
    {
        var titleEl = BuildPageTitle(title);
        return BuildTwoRowHeader(titleEl, subtitle, subtitleToolTip, trailing, isWide, narrowSpacing);
    }

    /// <summary>
    /// 实体详情页头（用于 2 层钻取页，如应用详情页，配合 TitleBar 原生 ← 返回键）：
    /// Row 0 左侧展示 [可选 32px 实体图标] + 28px SemiBold 实体名称 + [分类/状态胶囊]，右侧为垂直居中操作栏；
    /// Row 1 展示跨整宽的进程与路径元信息副行，图标与名称浑然一体且与全站页头基线像素级对齐。
    /// </summary>
    public static Element EntityPageHeader(
        string title,
        Element? leadingIcon = null,
        IReadOnlyList<Element>? badges = null,
        string? subtitle = null,
        string? subtitleToolTip = null,
        Element? trailing = null,
        bool isWide = true,
        double narrowSpacing = 12)
    {
        var titleEl = BuildPageTitle(title)
            .MaxWidth(isWide ? 360 : 260)
            .ToolTip(title);

        var rowItems = new List<Element>();
        if (leadingIcon is not null)
        {
            rowItems.Add(leadingIcon.VAlign(VerticalAlignment.Center));
        }

        rowItems.Add(titleEl.VAlign(VerticalAlignment.Center));

        if (badges is not null)
        {
            foreach (var badge in badges)
            {
                rowItems.Add(badge.VAlign(VerticalAlignment.Center));
            }
        }

        Element titleCluster = HStack(10, rowItems.ToArray())
            .VAlign(VerticalAlignment.Center);

        return BuildTwoRowHeader(titleCluster, subtitle, subtitleToolTip, trailing, isWide, narrowSpacing);
    }

    /// <summary>
    /// 统一 32×32 SubtleButton 刷新按钮（复刻 SpinWhenBusy：720ms/圈 DirectComposition 独立合成线程匀速巡航 + C1 速度连续整圈减速收刹归零）。
    /// </summary>
    public static Element RefreshButton(
        Action onClick,
        string? tooltip = null,
        string? automationName = null,
        bool isEnabled = true,
        bool isRefreshing = false)
    {
        var resolvedTip = string.IsNullOrWhiteSpace(tooltip) ? L10n.T("刷新当前视图") : tooltip;
        var safeAutomation = string.IsNullOrWhiteSpace(automationName) ? resolvedTip : automationName;
        return Component<AnimatedRefreshButton, RefreshButtonProps>(
            new RefreshButtonProps(
                OnClick: onClick,
                Label: null,
                Tooltip: resolvedTip,
                AutomationName: safeAutomation,
                IsEnabled: isEnabled,
                IsAccent: false,
                IsRefreshing: isRefreshing));
    }

    /// <summary>
    /// 带文字标签的刷新动作按钮（如空数据引导卡的“刷新数据”主按钮），点击时仅对左侧 14px ArrowSync 图标执行 SpinWhenBusy 自旋与 C1 收刹。
    /// </summary>
    public static Element RefreshActionButton(
        string label,
        Action onClick,
        string? automationName = null,
        string? tooltip = null,
        bool isEnabled = true,
        bool isAccent = false,
        bool isRefreshing = false)
    {
        var safeAutomation = string.IsNullOrWhiteSpace(automationName) ? label : automationName;
        return Component<AnimatedRefreshButton, RefreshButtonProps>(
            new RefreshButtonProps(
                OnClick: onClick,
                Label: label,
                Tooltip: tooltip,
                AutomationName: safeAutomation,
                IsEnabled: isEnabled,
                IsAccent: isAccent,
                IsRefreshing: isRefreshing));
    }

    private sealed record RefreshButtonProps(
        Action OnClick,
        string? Label,
        string? Tooltip,
        string AutomationName,
        bool IsEnabled,
        bool IsAccent,
        bool IsRefreshing);

    private sealed class RefreshButtonContentHolder
    {
        public FrameworkElement? IconElement;
        public TextBlock? LabelBlock;
        public UIElement? HostContent;
        public bool HasLabel;
    }

    private sealed class AnimatedRefreshButton : Component<RefreshButtonProps>
    {
        public override Element Render()
        {
            var reducedMotion = UseReducedMotion();
            var holderRef = UseRef(new RefreshButtonContentHolder());

            void HandleClick()
            {
                var holder = holderRef.Current;
                if (!ShouldReduceMotion(reducedMotion) && !Props.IsRefreshing)
                {
                    SpinWhenBusy.StartImmediateSpin(holder.IconElement);
                }
                Props.OnClick();
            }

            var hasLabel = !string.IsNullOrEmpty(Props.Label);
            var labelText = Props.Label ?? string.Empty;
            var shouldSpin = !ShouldReduceMotion(reducedMotion) && Props.IsRefreshing;

            // 通过 .Set 托管持久的 14×14 原生矢量 PathIcon，彻底消除字体 OS/2 winAscent(545)/winDescent(7)
            // 不对称行高、TextBlock.BaselineOffset 偏差与 ClearType 栅格对齐导致的 ~1.3px 偏心公转摆动。
            var btn = Button((string)null!, HandleClick)
                .Set(nativeBtn =>
                {
                    var holder = holderRef.Current;
                    EnsureRefreshButtonContent(holder, hasLabel, labelText);
                    if (!ReferenceEquals(nativeBtn.Content, holder.HostContent))
                    {
                        nativeBtn.Content = holder.HostContent;
                    }
                    if (holder.IconElement is { } iconEl)
                    {
                        SpinWhenBusy.SetSpinning(iconEl, shouldSpin);
                    }
                })
                .OnUnmount(fe =>
                {
                    var holder = holderRef.Current;
                    SpinWhenBusy.ForceStop(holder.IconElement);
                    if (fe is Button nativeBtn && ReferenceEquals(nativeBtn.Content, holder.HostContent))
                    {
                        nativeBtn.Content = null;
                    }
                })
                .VAlign(VerticalAlignment.Center)
                .IsEnabled(Props.IsEnabled)
                .AutomationName(Props.AutomationName);

            if (!hasLabel)
            {
                btn = btn
                    .SubtleButton()
                    .Size(32, 32)
                    .Padding(0)
                    .HorizontalContentAlignment(HorizontalAlignment.Center)
                    .VerticalContentAlignment(VerticalAlignment.Center);
            }

            if (Props.IsAccent)
            {
                btn = btn.AccentButton();
            }

            if (!string.IsNullOrWhiteSpace(Props.Tooltip))
            {
                btn = btn.ToolTip(Props.Tooltip);
            }

            return btn;
        }
    }

    private static void EnsureRefreshButtonContent(RefreshButtonContentHolder holder, bool hasLabel, string labelText)
    {
        if (holder.IconElement is null || holder.HostContent is null || holder.HasLabel != hasLabel)
        {
            SpinWhenBusy.ForceStop(holder.IconElement);

            var iconEl = CreateArrowSync14Icon();
            holder.IconElement = iconEl;
            holder.HasLabel = hasLabel;

            if (!hasLabel)
            {
                holder.LabelBlock = null;
                holder.HostContent = iconEl;
            }
            else
            {
                var labelTb = new TextBlock
                {
                    Text = labelText,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var row = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    VerticalAlignment = VerticalAlignment.Center
                };
                row.Children.Add(iconEl);
                row.Children.Add(labelTb);
                holder.LabelBlock = labelTb;
                holder.HostContent = row;
            }
        }
        else if (hasLabel && holder.LabelBlock is { } existingLabel && !string.Equals(existingLabel.Text, labelText, StringComparison.Ordinal))
        {
            existingLabel.Text = labelText;
        }
    }

    /// <summary>
    /// 从 FluentSystemIcons-Regular (ic_fluent_arrow_sync_16_regular, U+E110) 精确提取并归一化至 14×14 正方形的纯矢量 PathIcon：
    /// 双弧箭头关于 (7.0000, 7.0000) 严格 180° 中心对称，脱离字体行高与 ClearType 横向对齐干扰，同时保留 IconElement 自动继承主题/高对比度前景色。
    /// </summary>
    private static PathIcon CreateArrowSync14Icon()
    {
        var geometry = new PathGeometry { FillRule = FillRule.Nonzero };

        var fig0 = new PathFigure
        {
            StartPoint = new Point(9.9820, 2.8280),
            IsClosed = true,
            IsFilled = true
        };
        AddPolyBezier(fig0, [
            10.1033, 2.8093, 10.2107, 2.8373, 10.3040, 2.9120,
            11.1627, 3.6027, 11.7413, 4.4753, 12.0400, 5.5300,
            12.3387, 6.5847, 12.3153, 7.6300, 11.9700, 8.6660,
            11.6247, 9.7020, 11.0133, 10.5467, 10.1360, 11.2000,
            9.2587, 11.8533, 8.2693, 12.1987, 7.1680, 12.2360
        ]);
        fig0.Segments.Add(new LineSegment { Point = new Point(7.7560, 12.8240) });
        AddPolyBezier(fig0, [
            7.8307, 12.8987, 7.8680, 12.9967, 7.8680, 13.1180,
            7.8680, 13.2393, 7.8260, 13.3420, 7.7420, 13.4260,
            7.6580, 13.5100, 7.5553, 13.5520, 7.4340, 13.5520,
            7.3127, 13.5520, 7.2147, 13.5147, 7.1400, 13.4400
        ]);
        fig0.Segments.Add(new LineSegment { Point = new Point(5.8240, 12.1240) });
        AddPolyBezier(fig0, [
            5.7307, 12.0307, 5.6840, 11.9233, 5.6840, 11.8020,
            5.6840, 11.6807, 5.7307, 11.5827, 5.8240, 11.5080
        ]);
        fig0.Segments.Add(new LineSegment { Point = new Point(7.1400, 10.1920) });
        AddPolyBezier(fig0, [
            7.2520, 10.0800, 7.3873, 10.0427, 7.5460, 10.0800,
            7.7047, 10.1173, 7.8073, 10.2200, 7.8540, 10.3880,
            7.9007, 10.5560, 7.8680, 10.6960, 7.7560, 10.8080
        ]);
        fig0.Segments.Add(new LineSegment { Point = new Point(7.1960, 11.3680) });
        AddPolyBezier(fig0, [
            8.0920, 11.3307, 8.9040, 11.0367, 9.6320, 10.4860,
            10.3600, 9.9353, 10.8687, 9.2307, 11.1580, 8.3720,
            11.4473, 7.5133, 11.4613, 6.6453, 11.2000, 5.7680,
            10.9387, 4.8907, 10.4533, 4.1720, 9.7440, 3.6120,
            9.6507, 3.5373, 9.5993, 3.4393, 9.5900, 3.3180,
            9.5807, 3.1967, 9.6133, 3.0893, 9.6880, 2.9960,
            9.7627, 2.9027, 9.8607, 2.8467, 9.9820, 2.8280
        ]);
        geometry.Figures.Add(fig0);

        var fig1 = new PathFigure
        {
            StartPoint = new Point(6.5660, 0.4480),
            IsClosed = true,
            IsFilled = true
        };
        fig1.Segments.Add(new BezierSegment
        {
            Point1 = new Point(6.6873, 0.4480),
            Point2 = new Point(6.7853, 0.4853),
            Point3 = new Point(6.8600, 0.5600)
        });
        fig1.Segments.Add(new LineSegment { Point = new Point(8.1760, 1.8760) });
        AddPolyBezier(fig1, [
            8.2693, 1.9693, 8.3160, 2.0767, 8.3160, 2.1980,
            8.3160, 2.3193, 8.2693, 2.4173, 8.1760, 2.4920
        ]);
        fig1.Segments.Add(new LineSegment { Point = new Point(6.8600, 3.8080) });
        AddPolyBezier(fig1, [
            6.7480, 3.9200, 6.6127, 3.9573, 6.4540, 3.9200,
            6.2953, 3.8827, 6.1927, 3.7800, 6.1460, 3.6120,
            6.0993, 3.4440, 6.1320, 3.3040, 6.2440, 3.1920
        ]);
        fig1.Segments.Add(new LineSegment { Point = new Point(6.8040, 2.6320) });
        AddPolyBezier(fig1, [
            5.9080, 2.6693, 5.0960, 2.9633, 4.3680, 3.5140,
            3.6400, 4.0647, 3.1313, 4.7693, 2.8420, 5.6280,
            2.5527, 6.4867, 2.5387, 7.3547, 2.8000, 8.2320,
            3.0613, 9.1093, 3.5467, 9.8280, 4.2560, 10.3880,
            4.3493, 10.4627, 4.4007, 10.5607, 4.4100, 10.6820,
            4.4193, 10.8033, 4.3867, 10.9107, 4.3120, 11.0040,
            4.2373, 11.0973, 4.1393, 11.1533, 4.0180, 11.1720,
            3.8967, 11.1907, 3.7893, 11.1627, 3.6960, 11.0880,
            2.8373, 10.3973, 2.2587, 9.5247, 1.9600, 8.4700,
            1.6613, 7.4153, 1.6847, 6.3700, 2.0300, 5.3340,
            2.3753, 4.2980, 2.9867, 3.4533, 3.8640, 2.8000,
            4.7413, 2.1467, 5.7307, 1.8013, 6.8320, 1.7640
        ]);
        fig1.Segments.Add(new LineSegment { Point = new Point(6.2440, 1.1760) });
        AddPolyBezier(fig1, [
            6.1693, 1.1013, 6.1320, 1.0033, 6.1320, 0.8820,
            6.1320, 0.7607, 6.1693, 0.6533, 6.2440, 0.5600,
            6.3373, 0.4853, 6.4447, 0.4480, 6.5660, 0.4480
        ]);
        geometry.Figures.Add(fig1);

        return new PathIcon
        {
            Data = geometry,
            Width = 14,
            Height = 14,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
    }

    private static void AddPolyBezier(PathFigure figure, ReadOnlySpan<double> coords)
    {
        var seg = new PolyBezierSegment();
        for (var i = 0; i + 1 < coords.Length; i += 2)
        {
            seg.Points.Add(new Point(coords[i], coords[i + 1]));
        }
        figure.Segments.Add(seg);
    }

    private sealed class PersistentGlyphButtonContent
    {
        public TextBlock? IconBlock;
        public TextBlock? LabelBlock;
        public StackPanel? RowPanel;
        public UIElement? Root;
    }

    private static readonly ConditionalWeakTable<Button, PersistentGlyphButtonContent> GlyphButtonContents = new();

    /// <summary>
    /// 持久原生子树单图标按钮：规避 Reactor 0.1.0-preview.18 ContentControlContent 在原地 setState 重渲染时拆卸重建内部字形节点。
    /// </summary>
    public static ButtonElement IconButton(
        string glyph,
        Action onClick,
        double iconSize = 14,
        bool filled = false)
    {
        return Button((string)null!, onClick)
            .Set(nativeBtn =>
            {
                var holder = GlyphButtonContents.GetOrCreateValue(nativeBtn);
                holder.IconBlock = FluentSystemIcons.SyncNativeGlyph(holder.IconBlock, glyph, filled, iconSize);
                holder.Root = holder.IconBlock;
                if (!ReferenceEquals(nativeBtn.Content, holder.IconBlock))
                {
                    nativeBtn.Content = holder.IconBlock;
                }
            })
            .OnUnmount(fe =>
            {
                if (fe is Button nativeBtn
                    && GlyphButtonContents.TryGetValue(nativeBtn, out var holder)
                    && ReferenceEquals(nativeBtn.Content, holder.Root))
                {
                    nativeBtn.Content = null;
                }
            })
            .HorizontalContentAlignment(HorizontalAlignment.Center)
            .VerticalContentAlignment(VerticalAlignment.Center);
    }

    /// <summary>
    /// 持久原生子树「图标 + 文本」组合按钮（可选图标在左或在右）：原地切换文案/字形时仅就地更新 TextBlock.Text，零子树拆卸。
    /// </summary>
    public static ButtonElement GlyphTextButton(
        string glyph,
        string label,
        Action onClick,
        double iconSize = 14,
        double fontSize = 14,
        double spacing = 6,
        bool trailingGlyph = false,
        bool filled = false)
    {
        return Button((string)null!, onClick)
            .Set(nativeBtn =>
            {
                var holder = GlyphButtonContents.GetOrCreateValue(nativeBtn);
                holder.IconBlock = FluentSystemIcons.SyncNativeGlyph(holder.IconBlock, glyph, filled, iconSize);
                var labelTb = holder.LabelBlock ??= new TextBlock
                {
                    VerticalAlignment = VerticalAlignment.Center
                };
                if (Math.Abs(labelTb.FontSize - fontSize) > 0.01)
                {
                    labelTb.FontSize = fontSize;
                }
                if (!string.Equals(labelTb.Text, label, StringComparison.Ordinal))
                {
                    labelTb.Text = label;
                }

                var row = holder.RowPanel ??= new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center
                };
                if (Math.Abs(row.Spacing - spacing) > 0.01)
                {
                    row.Spacing = spacing;
                }

                var expectedFirst = trailingGlyph ? (UIElement)labelTb : holder.IconBlock;
                var expectedSecond = trailingGlyph ? (UIElement)holder.IconBlock : labelTb;
                if (row.Children.Count != 2
                    || !ReferenceEquals(row.Children[0], expectedFirst)
                    || !ReferenceEquals(row.Children[1], expectedSecond))
                {
                    row.Children.Clear();
                    row.Children.Add(expectedFirst);
                    row.Children.Add(expectedSecond);
                }

                holder.Root = row;
                if (!ReferenceEquals(nativeBtn.Content, row))
                {
                    nativeBtn.Content = row;
                }
            })
            .OnUnmount(fe =>
            {
                if (fe is Button nativeBtn
                    && GlyphButtonContents.TryGetValue(nativeBtn, out var holder)
                    && ReferenceEquals(nativeBtn.Content, holder.Root))
                {
                    nativeBtn.Content = null;
                }
            });
    }

    /// <summary>
    /// 全站日/周/月页面统一的周期控制栏（Echo 黄金顺序 + 格式塔邻近性）：
    /// <c>[回到今天*]  [&lt;  12 月 26 日 · 周六  &gt;]  [日 | 周 | 月]  [↻]</c>
    /// <list type="bullet">
    /// <item><description>日期范围紧夹在 &lt; / &gt; 之间，操作与反馈零距离。</description></item>
    /// <item><description>定宽的 [日 | 周 | 月] 与 [↻] 锚定在最右端，切换粒度或翻页时日期只向左自然伸缩，鼠标下的分段器纹丝不动。</description></item>
    /// <item><description>[回到今天/本周/本月] 仅在翻看历史周期（canGoNext == true）时按需出现，当前周期隐藏，彻底杜绝“双今天”与常驻废按钮。</description></item>
    /// </list>
    /// </summary>
    public static Element PeriodToolbar(
        string mode,
        int modeIndex,
        string rangeLabel,
        bool canGoNext,
        Action<int> onModeChanged,
        Action<int> onStep,
        Action onToday,
        Action onRefresh,
        string keyPrefix,
        string? refreshTooltip = null,
        string? refreshAutomationName = null,
        string[]? modeLabels = null,
        string? backTodayLabelOverride = null,
        DateOnly? selectedDate = null,
        DateOnly? maxDate = null,
        Action<DateOnly>? onSelectDate = null)
    {
        refreshTooltip ??= L10n.T("刷新当前视图");
        refreshAutomationName ??= L10n.T("刷新当前视图");
        var isYear = string.Equals(mode?.Trim(), "year", StringComparison.OrdinalIgnoreCase);
        var (defaultBackLabel, defaultTodayAutomation, prevTip, nextTip) = isYear
            ? (L10n.T("回今年"), L10n.T("回到今年"), L10n.T("上一年"), L10n.T("下一年"))
            : NormalizeMode(mode) switch
            {
                "week" => (L10n.T("回本周"), L10n.T("回到本周"), L10n.T("上一周"), L10n.T("下一周")),
                "month" => (L10n.T("回本月"), L10n.T("回到本月"), L10n.T("上一月"), L10n.T("下一月")),
                _ => (L10n.T("回今天"), L10n.T("回到今天"), L10n.T("上一天"), L10n.T("下一天"))
            };

        var backTodayLabel = string.IsNullOrWhiteSpace(backTodayLabelOverride)
            ? defaultBackLabel
            : backTodayLabelOverride;
        var todayAutomation = string.IsNullOrWhiteSpace(backTodayLabelOverride)
            ? defaultTodayAutomation
            : L10n.F("回到{0}", backTodayLabelOverride);

        var stepperChildren = new List<Element>();
        if (canGoNext)
        {
            stepperChildren.Add(
                Button(backTodayLabel, onToday)
                    .SubtleButton()
                    .MinHeight(32)
                    .Padding(10, 4, 10, 4)
                    .Margin(0, 0, 2, 0)
                    .VAlign(VerticalAlignment.Center)
                    .ToolTip(todayAutomation)
                    .AutomationName(todayAutomation)
                    .WithKey($"{keyPrefix}-back-today"));
        }

        stepperChildren.Add(
            IconButton(FluentSystemIcons.ChevronLeft, () => onStep(-1), iconSize: 14)
                .SubtleButton()
                .Size(32, 32)
                .Padding(0)
                .VAlign(VerticalAlignment.Center)
                .ToolTip(prevTip)
                .AutomationName(prevTip)
                .WithKey($"{keyPrefix}-prev"));

        if (onSelectDate is not null)
        {
            var effectiveMax = maxDate ?? DateOnly.FromDateTime(DateTime.Today);
            var effectiveSelected = selectedDate ?? effectiveMax;
            stepperChildren.Add(
                Component<PeriodDatePickerButton, PeriodDatePickerButtonProps>(
                    new PeriodDatePickerButtonProps(
                        RangeLabel: rangeLabel,
                        Mode: NormalizeMode(mode),
                        SelectedDate: effectiveSelected,
                        MaxDate: effectiveMax,
                        OnSelectDate: onSelectDate))
                .WithKey($"{keyPrefix}-range-picker"));
        }
        else
        {
            stepperChildren.Add(
                BodyStrong(rangeLabel)
                    .FontSize(14)
                    .SemiBold()
                    .TextWrapping(TextWrapping.NoWrap)
                    .Set(SetTabularNumerals)
                    .Margin(6, 0, 6, 0)
                    .VAlign(VerticalAlignment.Center)
                    .WithKey($"{keyPrefix}-range"));
        }

        stepperChildren.Add(
            IconButton(FluentSystemIcons.ChevronRight, () => onStep(1), iconSize: 14)
                .SubtleButton()
                .Size(32, 32)
                .Padding(0)
                .VAlign(VerticalAlignment.Center)
                .IsEnabled(canGoNext)
                .ToolTip(nextTip)
                .AutomationName(nextTip)
                .WithKey($"{keyPrefix}-next"));

        var dateStepper = HStack(2, stepperChildren.ToArray())
            .VAlign(VerticalAlignment.Center);

        var modeSwitch = UsageCharts.SegmentedSwitch(
            modeLabels ?? GetPeriodModeLabels(),
            modeIndex,
            onModeChanged,
            keyPrefix: keyPrefix);

        var refreshBtn = RefreshButton(
            onRefresh,
            tooltip: refreshTooltip,
            automationName: refreshAutomationName);

        var rightFixedGroup = HStack(8, modeSwitch, refreshBtn)
            .VAlign(VerticalAlignment.Center);

        return (FlexRow(
            dateStepper.Flex(shrink: 0, minWidth: 0),
            rightFixedGroup.Flex(shrink: 0, minWidth: 0)) with
        {
            Wrap = FlexWrap.Wrap,
            ColumnGap = 12,
            RowGap = 8,
            AlignItems = FlexAlign.Center
        })
        .VAlign(VerticalAlignment.Center);
    }

    /// <summary>
    /// 推导当前逻辑今天：当处于默认最新周期且后端 DTO 已返回精确 <c>anchor</c> 时直接采用，
    /// 否则结合逻辑日起点（<c>dayStartHour:dayStartMinute</c>）换算，最终回退系统自然日。
    /// </summary>
    public static DateOnly ResolveLogicalToday(
        string? requestAnchor,
        string? dtoAnchor,
        byte? dayStartHour = null,
        byte? dayStartMinute = null)
    {
        if (string.IsNullOrWhiteSpace(requestAnchor) && TryParseDayKey(dtoAnchor) is { } exactToday)
        {
            return exactToday;
        }

        if (dayStartHour is { } hour)
        {
            var adjusted = DateTime.Now.AddHours(-Math.Clamp((int)hour, 0, 23))
                .AddMinutes(-Math.Clamp((int)(dayStartMinute ?? 0), 0, 59));
            return DateOnly.FromDateTime(adjusted);
        }

        return DateOnly.FromDateTime(DateTime.Today);
    }

    /// <summary>
    /// 将选定日期按周期粒度归一化为后端 <c>anchor</c>：落入最新允许周期时返回 <c>null</c>，
    /// 避免“已在最新周期却亮起下一页按钮和回今天按钮”的状态错乱。
    /// </summary>
    public static string? NormalizePeriodAnchor(string mode, DateOnly date, DateOnly maxDate)
    {
        var clamped = date > maxDate ? maxDate : date;
        var isLatest = NormalizeMode(mode) switch
        {
            "week" => WeekMonday(clamped) >= WeekMonday(maxDate),
            "month" => clamped.Year > maxDate.Year
                || (clamped.Year == maxDate.Year && clamped.Month >= maxDate.Month),
            _ => clamped >= maxDate
        };

        return isLatest ? null : clamped.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private sealed record PeriodDatePickerButtonProps(
        string RangeLabel,
        string Mode,
        DateOnly SelectedDate,
        DateOnly MaxDate,
        Action<DateOnly> OnSelectDate);

    private sealed class DatePickerButtonContentHolder
    {
        public TextBlock? LabelBlock;
        public TextBlock? ChevronBlock;
        public StackPanel? RowPanel;
    }

    /// <summary>
    /// 无框 Subtle 日期触发按钮：常态 0 日历控件开销，点击时按需构造原生 WinUI <see cref="Flyout"/> + <see cref="CalendarView"/>。
    /// </summary>
    private sealed class PeriodDatePickerButton : Component<PeriodDatePickerButtonProps>
    {
        private static readonly DateOnly MinCalendarDate = new(2000, 1, 1);

        public override Element Render()
        {
            var buttonRef = UseRef<Button?>(null);
            var activeFlyoutRef = UseRef<Flyout?>(null);
            var holderRef = UseRef(new DatePickerButtonContentHolder());
            var propsRef = UseRef(Props);
            propsRef.Current = Props;

            void HandleClick()
            {
                var anchorBtn = buttonRef.Current;
                if (anchorBtn is null)
                {
                    return;
                }

                if (activeFlyoutRef.Current is { } existing)
                {
                    activeFlyoutRef.Current = null;
                    try { existing.Hide(); } catch { }
                    return;
                }

                var currentProps = propsRef.Current;
                var flyout = ShowCalendarFlyout(
                    anchorBtn,
                    currentProps.SelectedDate,
                    currentProps.MaxDate,
                    currentProps.OnSelectDate,
                    onClosed: closedFlyout =>
                    {
                        if (ReferenceEquals(activeFlyoutRef.Current, closedFlyout))
                        {
                            activeFlyoutRef.Current = null;
                        }
                    });
                activeFlyoutRef.Current = flyout;
            }

            var tooltip = Props.Mode switch
            {
                "week" => L10n.T("点击选择日期（跳转至所在周）"),
                "month" => L10n.T("点击选择日期（跳转至所在月）"),
                _ => L10n.T("点击选择日期")
            };

            return Button((string)null!, HandleClick)
                .SubtleButton()
                .Resources(r => r
                    .Set("ButtonBackground", FluentThemeResources.SubtleTransparent)
                    .Set("ButtonBackgroundPointerOver", FluentThemeResources.SubtleHover)
                    .Set("ButtonBackgroundPressed", FluentThemeResources.SubtlePressed)
                    .Set("ButtonBackgroundDisabled", FluentThemeResources.SubtleTransparent)
                    .Set("ButtonBorderBrush", FluentThemeResources.SubtleTransparent)
                    .Set("ButtonBorderBrushPointerOver", FluentThemeResources.SubtleTransparent)
                    .Set("ButtonBorderBrushPressed", FluentThemeResources.SubtleTransparent)
                    .Set("ButtonBorderBrushDisabled", FluentThemeResources.SubtleTransparent))
                .Set(nativeBtn =>
                {
                    buttonRef.Current = nativeBtn;
                    var holder = holderRef.Current;
                    var labelTb = holder.LabelBlock ??= new TextBlock
                    {
                        FontSize = 14,
                        FontWeight = FontWeights.SemiBold,
                        TextWrapping = TextWrapping.NoWrap,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    SetTabularNumerals(labelTb);
                    if (!string.Equals(labelTb.Text, Props.RangeLabel, StringComparison.Ordinal))
                    {
                        labelTb.Text = Props.RangeLabel;
                    }

                    holder.ChevronBlock = FluentSystemIcons.SyncNativeGlyph(
                        holder.ChevronBlock,
                        FluentSystemIcons.ChevronDown,
                        filled: false,
                        size: 12);

                    var row = holder.RowPanel ??= new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Spacing = 6,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    if (row.Children.Count != 2
                        || !ReferenceEquals(row.Children[0], labelTb)
                        || !ReferenceEquals(row.Children[1], holder.ChevronBlock))
                    {
                        row.Children.Clear();
                        row.Children.Add(labelTb);
                        row.Children.Add(holder.ChevronBlock);
                    }

                    if (!ReferenceEquals(nativeBtn.Content, row))
                    {
                        nativeBtn.Content = row;
                    }
                })
                .OnUnmount(fe =>
                {
                    var flyout = activeFlyoutRef.Current;
                    activeFlyoutRef.Current = null;
                    if (flyout is not null)
                    {
                        try { flyout.Hide(); } catch { }
                    }

                    var holder = holderRef.Current;
                    if (fe is Button nativeBtn && ReferenceEquals(nativeBtn.Content, holder.RowPanel))
                    {
                        nativeBtn.Content = null;
                    }

                    if (ReferenceEquals(buttonRef.Current, fe))
                    {
                        buttonRef.Current = null;
                    }
                })
                .MinHeight(32)
                .Padding(8, 4, 8, 4)
                .CornerRadius(4)
                .VAlign(VerticalAlignment.Center)
                .ToolTip(tooltip)
                .AutomationName($"{Props.RangeLabel}，{tooltip}");
        }

        private static Flyout? ShowCalendarFlyout(
            Button anchorButton,
            DateOnly selectedDate,
            DateOnly maxDate,
            Action<DateOnly> onSelectDate,
            Action<Flyout> onClosed)
        {
            var effectiveMax = maxDate < MinCalendarDate ? MinCalendarDate : maxDate;
            var clampedSelected = selectedDate < MinCalendarDate
                ? MinCalendarDate
                : (selectedDate > effectiveMax ? effectiveMax : selectedDate);

            var effectiveTheme = anchorButton.ActualTheme != ElementTheme.Default
                ? anchorButton.ActualTheme
                : AppThemeStore.RequestedTheme;

            var minDto = ToLocalDateTimeOffset(MinCalendarDate, 0, 0, 0);
            var maxDto = ToLocalDateTimeOffset(effectiveMax, 23, 59, 59);
            var selectedDto = ToLocalDateTimeOffset(clampedSelected, 12, 0, 0);

            var calendar = new CalendarView
            {
                Language = "zh-CN",
                FirstDayOfWeek = Windows.Globalization.DayOfWeek.Monday,
                SelectionMode = CalendarViewSelectionMode.Single,
                DisplayMode = CalendarViewDisplayMode.Month,
                MinDate = minDto,
                MaxDate = maxDto,
                IsTodayHighlighted = effectiveMax == DateOnly.FromDateTime(DateTime.Today),
                BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(8),
                RequestedTheme = effectiveTheme
            };

            var isInitializing = true;
            try
            {
                calendar.SelectedDates.Add(selectedDto);
                calendar.SetDisplayDate(selectedDto);
            }
            catch
            {
            }
            finally
            {
                isInitializing = false;
            }

            var presenterStyle = new Style(typeof(FlyoutPresenter));
            presenterStyle.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(0)));
            presenterStyle.Setters.Add(new Setter(FrameworkElement.RequestedThemeProperty, effectiveTheme));

            var flyout = new Flyout
            {
                Content = calendar,
                Placement = FlyoutPlacementMode.Bottom,
                FlyoutPresenterStyle = presenterStyle,
                ShouldConstrainToRootBounds = true
            };

            void OnLoaded(object sender, RoutedEventArgs e)
            {
                calendar.Loaded -= OnLoaded;
                try { calendar.SetDisplayDate(selectedDto); } catch { }
            }

            void OnSelectedDatesChanged(CalendarView sender, CalendarViewSelectedDatesChangedEventArgs args)
            {
                if (isInitializing)
                {
                    return;
                }

                if (args.AddedDates.Count > 0)
                {
                    var picked = DateOnly.FromDateTime(args.AddedDates[0].LocalDateTime);
                    if (picked < MinCalendarDate) picked = MinCalendarDate;
                    if (picked > effectiveMax) picked = effectiveMax;

                    try { flyout.Hide(); } catch { }
                    onSelectDate(picked);
                }
                else if (args.RemovedDates.Count > 0)
                {
                    // 再次点击当前已选日期视为确认并收起日历，不清空选中态
                    try { flyout.Hide(); } catch { }
                }
            }

            void OnFlyoutClosed(object? sender, object e)
            {
                flyout.Closed -= OnFlyoutClosed;
                calendar.Loaded -= OnLoaded;
                calendar.SelectedDatesChanged -= OnSelectedDatesChanged;
                onClosed(flyout);
            }

            calendar.Loaded += OnLoaded;
            calendar.SelectedDatesChanged += OnSelectedDatesChanged;
            flyout.Closed += OnFlyoutClosed;

            try
            {
                flyout.ShowAt(anchorButton, new FlyoutShowOptions
                {
                    Placement = FlyoutPlacementMode.Bottom
                });
                return flyout;
            }
            catch
            {
                flyout.Closed -= OnFlyoutClosed;
                calendar.Loaded -= OnLoaded;
                calendar.SelectedDatesChanged -= OnSelectedDatesChanged;
                onClosed(flyout);
                return null;
            }
        }

        private static DateTimeOffset ToLocalDateTimeOffset(DateOnly date, int hour, int minute, int second)
        {
            var dt = new DateTime(date.Year, date.Month, date.Day, hour, minute, second, DateTimeKind.Unspecified);
            var offset = TimeZoneInfo.Local.GetUtcOffset(dt);
            return new DateTimeOffset(dt, offset);
        }
    }

    /// <summary>
    /// 与 Rust 后端 <c>period_bounds</c> / <c>format_date_zh</c> 完全一致的周期日期格式化：
    /// <list type="bullet">
    /// <item><description>day：12 月 26 日 · 周六</description></item>
    /// <item><description>week（周一至周日）：12 月 21 日 – 12 月 27 日</description></item>
    /// <item><description>month：2026 年 12 月</description></item>
    /// </list>
    /// </summary>
    public static string FormatPeriodRangeLabel(string mode, string? anchor)
    {
        var date = TryParseDayKey(anchor) ?? DateOnly.FromDateTime(DateTime.Today);

        return NormalizeMode(mode) switch
        {
            "week" => FormatWeekRangeLocalized(date),
            "month" => L10n.F("{0} 年 {1} 月", date.Year, date.Month),
            _ => FormatDateLocalized(date)
        };
    }

    /// <summary>
    /// 统一页面内容加载态（保留页头，默认延迟 150ms 后才显露 32×32 ProgressRing 与说明文案，
    /// 避免本地毫秒级 SQLite 查询在切页过渡初期闪现转圈）。
    /// </summary>
    public static Element PageLoadingState(string message, int delayMs = 150) =>
        Component<DelayedLoadingState, DelayedLoadingProps>(
            new DelayedLoadingProps(message, delayMs));

    private sealed record DelayedLoadingProps(string Message, int DelayMs);

    private sealed class DelayedLoadingState : Component<DelayedLoadingProps>
    {
        public override Element Render()
        {
            var (visible, setVisible) = UseState(Props.DelayMs <= 0);

            UseEffect(() =>
            {
                if (Props.DelayMs <= 0)
                {
                    setVisible(true);
                    return () => { };
                }

                var dq = DispatcherQueue.GetForCurrentThread();
                if (dq is null)
                {
                    setVisible(true);
                    return () => { };
                }

                var timer = dq.CreateTimer();
                timer.Interval = TimeSpan.FromMilliseconds(Props.DelayMs);
                timer.IsRepeating = false;
                void OnTick(DispatcherQueueTimer sender, object args) => setVisible(true);
                timer.Tick += OnTick;
                timer.Start();

                return () =>
                {
                    timer.Stop();
                    timer.Tick -= OnTick;
                };
            }, Props.DelayMs);

            if (!visible)
            {
                return Empty();
            }

            return VStack(12,
                ProgressRing()
                    .IsActive(true)
                    .Size(32, 32)
                    .HAlign(HorizontalAlignment.Center)
                    .AutomationName(Props.Message),
                Body(Props.Message)
                    .Foreground(Theme.SecondaryText)
                    .HAlign(HorizontalAlignment.Center)
            )
            .HAlign(HorizontalAlignment.Center)
            .Margin(0, 72, 0, 0);
        }
    }

    /// <summary>
    /// 28px SemiBold 页面主标题。
    /// 注意：显式指定 FontSize(28) / SemiBold / LineHeight(36) 且不附加冗余 Foreground ThemeBinding，
    /// 避免 Reactor 0.1.0-preview.18 的 ApplyThemeBindings 覆盖 TitleTextBlockStyle 导致标题退化为 14px。
    /// </summary>
    private static TextBlockElement BuildPageTitle(string title) =>
        Title(title)
            .FontSize(28)
            .SemiBold()
            .LineHeight(36)
            .TextTrimming(TextTrimming.CharacterEllipsis)
            .HeadingLevel(AutomationHeadingLevel.Level1);

    private static Element BuildSubtitle(string subtitle, string? toolTip = null)
    {
        var el = Caption(subtitle)
            .LineHeight(16)
            .MinHeight(16)
            .TextWrapping(TextWrapping.NoWrap)
            .TextTrimming(TextTrimming.CharacterEllipsis)
            .Set(SetTabularNumerals)
            .Foreground(Theme.SecondaryText);

        return !string.IsNullOrWhiteSpace(toolTip) ? el.ToolTip(toolTip) : el;
    }

    private static Element BuildTwoRowHeader(
        Element titleCluster,
        string? subtitle,
        string? subtitleToolTip,
        Element? trailing,
        bool isWide,
        double narrowSpacing)
    {
        var hasSubtitle = !string.IsNullOrWhiteSpace(subtitle);

        Element primaryRow;
        if (trailing is null)
        {
            primaryRow = Border(titleCluster.VAlign(VerticalAlignment.Center))
                .MinHeight(TitleRowMinHeight)
                .HAlign(HorizontalAlignment.Stretch);
        }
        else if (isWide)
        {
            primaryRow = (Grid(
                columns: [GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto],
                titleCluster.Grid(column: 0).HAlign(HorizontalAlignment.Stretch).VAlign(VerticalAlignment.Center),
                trailing.Grid(column: 1).HAlign(HorizontalAlignment.Right).VAlign(VerticalAlignment.Center)
            ) with
            {
                ColumnSpacing = 16
            })
            .MinHeight(TitleRowMinHeight)
            .HAlign(HorizontalAlignment.Stretch);
        }
        else
        {
            var items = new List<Element>
            {
                titleCluster.HAlign(HorizontalAlignment.Stretch)
            };
            if (hasSubtitle)
            {
                items.Add(BuildSubtitle(subtitle!, subtitleToolTip).Margin(0, -narrowSpacing + 4, 0, 0));
            }
            items.Add(trailing.HAlign(HorizontalAlignment.Left));
            return VStack(narrowSpacing, items.ToArray()).HAlign(HorizontalAlignment.Stretch);
        }

        if (!hasSubtitle)
        {
            return primaryRow;
        }

        return VStack(4,
                primaryRow,
                BuildSubtitle(subtitle!, subtitleToolTip))
            .HAlign(HorizontalAlignment.Stretch);
    }

    private static string NormalizeMode(string? raw) => raw switch
    {
        "week" or "WEEK" => "week",
        "month" or "MONTH" => "month",
        _ when string.Equals(raw?.Trim(), "week", StringComparison.OrdinalIgnoreCase) => "week",
        _ when string.Equals(raw?.Trim(), "month", StringComparison.OrdinalIgnoreCase) => "month",
        _ => "day"
    };

    private static DateOnly? TryParseDayKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        return DateOnly.TryParseExact(
            key.Trim(),
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var parsed)
            ? parsed
            : null;
    }

    private static string FormatDateLocalized(DateOnly date)
    {
        var weekday = date.DayOfWeek switch
        {
            DayOfWeek.Monday => L10n.T("周一"),
            DayOfWeek.Tuesday => L10n.T("周二"),
            DayOfWeek.Wednesday => L10n.T("周三"),
            DayOfWeek.Thursday => L10n.T("周四"),
            DayOfWeek.Friday => L10n.T("周五"),
            DayOfWeek.Saturday => L10n.T("周六"),
            _ => L10n.T("周日")
        };

        return L10n.F("{0} 月 {1} 日 · {2}", date.Month, date.Day, weekday);
    }

    private static DateOnly WeekMonday(DateOnly date)
    {
        var daysFromMonday = ((int)date.DayOfWeek + 6) % 7;
        return date.AddDays(-daysFromMonday);
    }

    private static string FormatWeekRangeLocalized(DateOnly date)
    {
        var mon = WeekMonday(date);
        var sun = mon.AddDays(6);

        return L10n.F("{0} 月 {1} 日 – {2} 月 {3} 日", mon.Month, mon.Day, sun.Month, sun.Day);
    }
}

/// <summary>
/// 忙碌态图标自旋助手（1:1 复刻自 ITHome_For_WinUI_NEXT SpinWhenBusy）：
/// 基于 Windows Composition 独立合成线程驱动 RotationAngleInDegrees 线性无限旋转（720ms/圈，0.5°/ms），
/// 免疫 UI 线程布局/反序列化卡顿；支持点击零延迟当帧起转（含 250ms 防卡转守卫）与结束时
/// 按剩余角度执行「匀速巡航 + 末段恒减速度收刹（QuadOut CubicBezier(1/3, 2/3, 2/3, 1)）」严格 C1 速度连续回正归零。
/// </summary>
internal static class SpinWhenBusy
{
    private const string AnimationTarget = "RotationAngleInDegrees";
    private const double SpinPeriodMs = 720.0;
    private const double AngularSpeedDegPerMs = 360.0 / SpinPeriodMs;
    private static readonly TimeSpan SpinDuration = TimeSpan.FromMilliseconds(SpinPeriodMs);
    private const float MaxBrakeDeg = 90.0f;
    private const double MinBrakeDurationMs = 60.0;
    private const int ImmediateConfirmTimeoutMs = 250;
    private const int SettleWatchdogPaddingMs = 120;
    private static readonly Vector2 QuadOutP1 = new(1f / 3f, 2f / 3f);
    private static readonly Vector2 QuadOutP2 = new(2f / 3f, 1.0f);

    private sealed class SpinState
    {
        public bool IsSpinning;
        public bool IsBusy;
        public bool IsSettling;
        public bool AwaitingConfirm;
        public long StartedTick;
        public float SpinOriginDeg;
        public long SettleStartTick;
        public float SettleFromDeg;
        public float SettleBrakeFromDeg;
        public float SettleToDeg;
        public double SettleCruiseMs;
        public double SettleBrakeMs;
        public int Generation;
        public Visual? ActiveVisual;
        public DispatcherQueueTimer? ConfirmTimer;
        public Windows.Foundation.TypedEventHandler<DispatcherQueueTimer, object>? ConfirmTickHandler;
        public CompositionScopedBatch? ActiveSettleBatch;
        public Windows.Foundation.TypedEventHandler<object, CompositionBatchCompletedEventArgs>? ActiveSettleCompletedHandler;
        public DispatcherQueueTimer? SettleWatchdog;
        public Windows.Foundation.TypedEventHandler<DispatcherQueueTimer, object>? SettleWatchdogHandler;
    }

    private static readonly ConditionalWeakTable<FrameworkElement, SpinState> States = new();

    /// <summary>
    /// 供刷新按钮 onClick 零延迟当帧起转；
    /// 若 250ms 内外部未通过 <see cref="SetSpinning"/>(target, true) 确认接管（如毫秒级本地查询已完成），
    /// 自动切入整圈 C1 速度连续减速收尾归零，保证绝不卡转无限空转。
    /// </summary>
    public static void StartImmediateSpin(FrameworkElement? target)
    {
        if (target is null)
        {
            return;
        }

        if (!PageChrome.AreSystemAnimationsEnabled())
        {
            ForceStop(target);
            return;
        }

        if (!target.IsLoaded)
        {
            return;
        }

        var dispatcher = target.DispatcherQueue ?? DispatcherQueue.GetForCurrentThread();
        if (dispatcher is null)
        {
            return;
        }

        var state = States.GetOrCreateValue(target);
        if (state.IsSpinning && state.IsBusy && !state.IsSettling)
        {
            return;
        }

        var startDeg = state.IsSettling ? EvaluateCurrentSettleDeg(state) : 0.0f;
        var generation = StartContinuousSpinCore(target, state, startDeg, awaitingConfirm: true);
        if (generation < 0)
        {
            return;
        }

        ArmImmediateConfirmGuard(target, state, dispatcher, generation);
    }

    public static void SetSpinning(FrameworkElement? target, bool isSpinning)
    {
        if (target is null)
        {
            return;
        }

        if (!PageChrome.AreSystemAnimationsEnabled())
        {
            ForceStop(target);
            return;
        }

        if (isSpinning)
        {
            var state = States.GetOrCreateValue(target);
            if (state.IsSpinning && state.IsBusy && !state.IsSettling)
            {
                if (state.AwaitingConfirm)
                {
                    state.AwaitingConfirm = false;
                    CancelConfirmTimer(state);
                }

                try
                {
                    var visual = state.ActiveVisual ?? ElementCompositionPreview.GetElementVisual(target);
                    UpdateCenterPoint(target, visual);
                }
                catch
                {
                }
                return;
            }

            var startDeg = state.IsSettling ? EvaluateCurrentSettleDeg(state) : 0.0f;
            StartContinuousSpinCore(target, state, startDeg, awaitingConfirm: false);
            return;
        }

        if (!States.TryGetValue(target, out var existing))
        {
            return;
        }

        if (!target.IsLoaded)
        {
            ForceStop(target);
            return;
        }

        if (existing.AwaitingConfirm)
        {
            return;
        }

        existing.IsBusy = false;
        if (!existing.IsSpinning || existing.IsSettling)
        {
            return;
        }

        BeginSettleToRest(target, existing);
    }

    /// <summary>
    /// 离树/卸载专用硬停：立即递增代次、取消定时器与批次、停止合成动画归零并解绑事件。
    /// </summary>
    public static void ForceStop(FrameworkElement? target)
    {
        if (target is null)
        {
            return;
        }

        target.SizeChanged -= OnTargetSizeChanged;
        target.Unloaded -= OnTargetUnloaded;

        Visual? cachedVisual = null;
        if (States.TryGetValue(target, out var state))
        {
            state.Generation++;
            state.IsSpinning = false;
            state.IsBusy = false;
            state.IsSettling = false;
            state.AwaitingConfirm = false;
            CancelPendingTimersAndBatch(state);
            cachedVisual = state.ActiveVisual;
            state.ActiveVisual = null;
        }

        try
        {
            var visual = cachedVisual ?? ElementCompositionPreview.GetElementVisual(target);
            visual.StopAnimation(AnimationTarget);
            visual.RotationAngleInDegrees = 0.0f;
        }
        catch
        {
        }
    }

    private static int StartContinuousSpinCore(
        FrameworkElement target,
        SpinState state,
        float startDeg,
        bool awaitingConfirm)
    {
        CancelPendingTimersAndBatch(state);

        Visual visual;
        Compositor compositor;
        try
        {
            visual = ElementCompositionPreview.GetElementVisual(target);
            compositor = visual.Compositor;
        }
        catch
        {
            ForceStop(target);
            return -1;
        }

        var generation = ++state.Generation;
        state.IsSpinning = true;
        state.IsBusy = true;
        state.IsSettling = false;
        state.AwaitingConfirm = awaitingConfirm;
        state.StartedTick = Environment.TickCount64;
        state.SpinOriginDeg = startDeg;
        state.ActiveVisual = visual;

        UpdateCenterPoint(target, visual);

        target.SizeChanged -= OnTargetSizeChanged;
        target.SizeChanged += OnTargetSizeChanged;
        target.Unloaded -= OnTargetUnloaded;
        target.Unloaded += OnTargetUnloaded;

        var anim = compositor.CreateScalarKeyFrameAnimation();
        anim.Duration = SpinDuration;
        anim.IterationBehavior = AnimationIterationBehavior.Forever;
        var linear = compositor.CreateLinearEasingFunction();
        anim.InsertKeyFrame(0.0f, startDeg);
        anim.InsertKeyFrame(1.0f, startDeg + 360.0f, linear);
        anim.Target = AnimationTarget;

        try
        {
            visual.StartAnimation(AnimationTarget, anim);
            return generation;
        }
        catch
        {
            ForceStop(target);
            return -1;
        }
    }

    private static void ArmImmediateConfirmGuard(
        FrameworkElement target,
        SpinState state,
        DispatcherQueue dispatcher,
        int generation)
    {
        CancelConfirmTimer(state);

        var timer = dispatcher.CreateTimer();
        timer.IsRepeating = false;
        timer.Interval = TimeSpan.FromMilliseconds(ImmediateConfirmTimeoutMs);
        var targetRef = new WeakReference<FrameworkElement>(target);
        Windows.Foundation.TypedEventHandler<DispatcherQueueTimer, object>? tickHandler = null;
        tickHandler = (_, _) =>
        {
            CancelConfirmTimer(state);
            if (state.Generation != generation || !state.AwaitingConfirm)
            {
                return;
            }

            state.AwaitingConfirm = false;
            state.IsBusy = false;

            if (!targetRef.TryGetTarget(out var liveTarget))
            {
                state.Generation++;
                state.IsSpinning = false;
                state.IsSettling = false;
                var cachedVisual = state.ActiveVisual;
                state.ActiveVisual = null;
                if (cachedVisual is not null)
                {
                    try
                    {
                        cachedVisual.StopAnimation(AnimationTarget);
                        cachedVisual.RotationAngleInDegrees = 0.0f;
                    }
                    catch
                    {
                    }
                }
                return;
            }

            if (!liveTarget.IsLoaded)
            {
                ForceStop(liveTarget);
                return;
            }

            BeginSettleToRest(liveTarget, state);
        };

        state.ConfirmTimer = timer;
        state.ConfirmTickHandler = tickHandler;
        timer.Tick += tickHandler;
        timer.Start();
    }

    private static void BeginSettleToRest(FrameworkElement target, SpinState state)
    {
        CancelPendingTimersAndBatch(state);

        if (!target.IsLoaded || !PageChrome.AreSystemAnimationsEnabled())
        {
            ForceStop(target);
            return;
        }

        var elapsedMs = Math.Max(0L, Environment.TickCount64 - state.StartedTick);
        var sweptInCycleDeg = (float)((elapsedMs % SpinPeriodMs) / SpinPeriodMs * 360.0);
        var currentDeg = NormalizeDegrees(state.SpinOriginDeg + sweptInCycleDeg);

        var toDeg = 360.0f;
        var remainingDeg = toDeg - currentDeg;

        if (elapsedMs < 200L && remainingDeg < 120.0f)
        {
            toDeg = 720.0f;
            remainingDeg = toDeg - currentDeg;
        }

        float cruiseDeg;
        double cruiseMs;
        float brakeDeg;
        double brakeMs;

        if (remainingDeg > MaxBrakeDeg + 1.0f)
        {
            brakeDeg = MaxBrakeDeg;
            cruiseDeg = remainingDeg - brakeDeg;
            cruiseMs = cruiseDeg / AngularSpeedDegPerMs;
            brakeMs = (2.0 * brakeDeg) / AngularSpeedDegPerMs;
        }
        else
        {
            cruiseDeg = 0.0f;
            cruiseMs = 0.0;
            brakeDeg = remainingDeg;
            brakeMs = Math.Max(MinBrakeDurationMs, (2.0 * brakeDeg) / AngularSpeedDegPerMs);
        }

        var brakeFromDeg = currentDeg + cruiseDeg;
        var totalSettleMs = cruiseMs + brakeMs;
        var settleDuration = TimeSpan.FromMilliseconds(totalSettleMs);

        var generation = ++state.Generation;
        state.IsSpinning = true;
        state.IsBusy = false;
        state.IsSettling = true;
        state.AwaitingConfirm = false;
        state.SettleStartTick = Environment.TickCount64;
        state.SettleFromDeg = currentDeg;
        state.SettleBrakeFromDeg = brakeFromDeg;
        state.SettleToDeg = toDeg;
        state.SettleCruiseMs = cruiseMs;
        state.SettleBrakeMs = brakeMs;

        var dispatcher = target.DispatcherQueue ?? DispatcherQueue.GetForCurrentThread();
        Visual visual;
        Compositor compositor;
        try
        {
            visual = ElementCompositionPreview.GetElementVisual(target);
            compositor = visual.Compositor;
            state.ActiveVisual = visual;
            UpdateCenterPoint(target, visual);
        }
        catch
        {
            ForceStop(target);
            return;
        }

        target.SizeChanged -= OnTargetSizeChanged;
        target.SizeChanged += OnTargetSizeChanged;
        target.Unloaded -= OnTargetUnloaded;
        target.Unloaded += OnTargetUnloaded;

        var anim = compositor.CreateScalarKeyFrameAnimation();
        anim.Duration = settleDuration;
        anim.IterationBehavior = AnimationIterationBehavior.Count;
        anim.IterationCount = 1;
        var quadOut = compositor.CreateCubicBezierEasingFunction(QuadOutP1, QuadOutP2);
        anim.InsertKeyFrame(0.0f, currentDeg);
        if (cruiseMs > 0.0)
        {
            var linear = compositor.CreateLinearEasingFunction();
            anim.InsertKeyFrame((float)(cruiseMs / totalSettleMs), brakeFromDeg, linear);
        }
        anim.InsertKeyFrame(1.0f, toDeg, quadOut);
        anim.Target = AnimationTarget;

        var targetRef = new WeakReference<FrameworkElement>(target);

        void FinishOnUiThread()
        {
            if (state.Generation != generation)
            {
                return;
            }

            state.Generation++;
            CancelPendingTimersAndBatch(state);
            state.IsSpinning = false;
            state.IsBusy = false;
            state.IsSettling = false;
            state.AwaitingConfirm = false;

            var cachedVisual = state.ActiveVisual;
            state.ActiveVisual = null;

            if (targetRef.TryGetTarget(out var liveTarget))
            {
                liveTarget.SizeChanged -= OnTargetSizeChanged;
                liveTarget.Unloaded -= OnTargetUnloaded;
                try
                {
                    var v = cachedVisual ?? ElementCompositionPreview.GetElementVisual(liveTarget);
                    v.StopAnimation(AnimationTarget);
                    v.RotationAngleInDegrees = 0.0f;
                }
                catch
                {
                }
            }
            else if (cachedVisual is not null)
            {
                try
                {
                    cachedVisual.StopAnimation(AnimationTarget);
                    cachedVisual.RotationAngleInDegrees = 0.0f;
                }
                catch
                {
                }
            }
        }

        void DispatchFinish()
        {
            if (dispatcher is { HasThreadAccess: false })
            {
                if (!dispatcher.TryEnqueue(FinishOnUiThread))
                {
                    state.IsSpinning = false;
                    state.IsBusy = false;
                    state.IsSettling = false;
                    state.AwaitingConfirm = false;
                }
            }
            else
            {
                FinishOnUiThread();
            }
        }

        CompositionScopedBatch? batch = null;
        var batchEnded = false;
        try
        {
            batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            Windows.Foundation.TypedEventHandler<object, CompositionBatchCompletedEventArgs>? completedHandler = null;
            completedHandler = (_, _) => DispatchFinish();
            state.ActiveSettleBatch = batch;
            state.ActiveSettleCompletedHandler = completedHandler;
            batch.Completed += completedHandler;

            if (dispatcher is not null)
            {
                var watchdog = dispatcher.CreateTimer();
                watchdog.IsRepeating = false;
                watchdog.Interval = settleDuration + TimeSpan.FromMilliseconds(SettleWatchdogPaddingMs);
                Windows.Foundation.TypedEventHandler<DispatcherQueueTimer, object>? watchdogHandler = null;
                watchdogHandler = (_, _) => FinishOnUiThread();
                state.SettleWatchdog = watchdog;
                state.SettleWatchdogHandler = watchdogHandler;
                watchdog.Tick += watchdogHandler;
                watchdog.Start();
            }

            visual.StartAnimation(AnimationTarget, anim);
            batch.End();
            batchEnded = true;
        }
        catch
        {
            if (batch is not null && !batchEnded)
            {
                try { batch.End(); } catch { }
            }
            ForceStop(target);
        }
    }

    private static void CancelConfirmTimer(SpinState state)
    {
        var timer = state.ConfirmTimer;
        var handler = state.ConfirmTickHandler;
        state.ConfirmTimer = null;
        state.ConfirmTickHandler = null;
        if (timer is not null)
        {
            if (handler is not null)
            {
                timer.Tick -= handler;
            }
            timer.Stop();
        }
    }

    private static void CancelPendingTimersAndBatch(SpinState state)
    {
        CancelConfirmTimer(state);

        var watchdog = state.SettleWatchdog;
        var watchdogHandler = state.SettleWatchdogHandler;
        state.SettleWatchdog = null;
        state.SettleWatchdogHandler = null;
        if (watchdog is not null)
        {
            if (watchdogHandler is not null)
            {
                watchdog.Tick -= watchdogHandler;
            }
            watchdog.Stop();
        }

        var batch = state.ActiveSettleBatch;
        var batchHandler = state.ActiveSettleCompletedHandler;
        state.ActiveSettleBatch = null;
        state.ActiveSettleCompletedHandler = null;
        if (batch is not null)
        {
            if (batchHandler is not null)
            {
                batch.Completed -= batchHandler;
            }
            try { batch.Dispose(); } catch { }
        }
    }

    private static float EvaluateCurrentSettleDeg(SpinState state)
    {
        var elapsed = (double)Math.Max(0L, Environment.TickCount64 - state.SettleStartTick);
        if (state.SettleCruiseMs > 0.0 && elapsed <= state.SettleCruiseMs)
        {
            var ratio = Math.Clamp(elapsed / state.SettleCruiseMs, 0.0, 1.0);
            var cruiseDeg = state.SettleFromDeg + (state.SettleBrakeFromDeg - state.SettleFromDeg) * (float)ratio;
            return NormalizeDegrees(cruiseDeg);
        }

        var u = state.SettleBrakeMs > 0.0
            ? Math.Clamp((elapsed - state.SettleCruiseMs) / state.SettleBrakeMs, 0.0, 1.0)
            : 1.0;
        var eased = u * (2.0 - u);
        var deg = state.SettleBrakeFromDeg + (state.SettleToDeg - state.SettleBrakeFromDeg) * (float)eased;
        return NormalizeDegrees(deg);
    }

    private static float NormalizeDegrees(float deg)
    {
        var mod = deg % 360.0f;
        return mod < 0.0f ? mod + 360.0f : mod;
    }

    private static void UpdateCenterPoint(FrameworkElement target, Visual visual)
    {
        var width = (float)target.ActualWidth;
        var height = (float)target.ActualHeight;
        if (width > 0f && height > 0f)
        {
            visual.CenterPoint = new Vector3(width * 0.5f, height * 0.5f, 0f);
        }
    }

    private static void OnTargetSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is FrameworkElement target && e.NewSize.Width > 0 && e.NewSize.Height > 0)
        {
            try
            {
                var visual = ElementCompositionPreview.GetElementVisual(target);
                UpdateCenterPoint(target, visual);
            }
            catch
            {
            }
        }
    }

    private static void OnTargetUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement target)
        {
            ForceStop(target);
        }
    }
}
