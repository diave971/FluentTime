using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FluentTime.App.Styling;

/// <summary>
/// Windows 11 侧边栏官方 Microsoft Fluent System Icons 双色分层（Duotone）字体图标 + 克制 GPU 微动效 + 动态 InfoBadge 装饰器。
/// - 完全基于打包的官方微软字体 Assets/Fonts/FluentSystemIcons-Regular.ttf 与 FluentSystemIcons-Filled.ttf（DirectWrite 原生矢量渲染，零手搓 SVG，零模糊）
/// - 选中态：底层 Filled 字形 24%（浅色）/ 28%（深色）系统强调色半透明铺底 + 顶层 Regular 字形 100% 强调色锐利勾边
/// - 未选态：底层 Filled 字形极淡中性层次铺底 + 顶层 Regular 字形清晰前景锐利勾边
/// - 高对比度 / 模板降级：优雅回落至标准 FontIcon（选中态 Accent Filled / 未选态 Regular，高对比度遵循系统前景）
/// - 设置项：保留 WinUI 3 原生旋转齿轮 AnimatedSettingsVisualSource 并本地化标题为“设置”
/// - 微动效：仅使用 GPU Compositor 整数像素偏移或克制轻摆（严禁非整数 Scale），动画结束经 ScopedBatch 严格归零，严格遵循系统减少动画设置
/// </summary>
internal static class NavIconDecorator
{
    private const double IconBoxSize = 20.0;
    private const double GlyphFontSize = 18.0;

    private sealed class ItemAttachState
    {
        public string Tag = string.Empty;
        public bool IsSelected;
        public bool IsDark;
        public bool IsHighContrast;
        public bool ReducedMotion;
        public Color AccentColor;
        public string VisualKey = string.Empty;
        public bool HandlersAttached;
        public bool SizeChangedAttached;
        public int AnimGeneration;

        public FontIcon? FallbackIcon;
        public Viewbox? AttachedIconBox;
        public UIElement? OriginalIconPresenter;
        public Grid? DuotoneHost;
        public TextBlock? FillGlyph;
        public TextBlock? StrokeGlyph;
    }

    private sealed class NavRootState
    {
        public bool LoadedHooked;
    }

    private static readonly ConditionalWeakTable<NavigationView, NavRootState> AttachedRoots = new();
    private static readonly ConditionalWeakTable<NavigationViewItem, ItemAttachState> Attached = new();

    internal static void Sync(
        NavigationView nv,
        string activeTag,
        bool isDark,
        bool isHighContrast,
        bool reducedMotion,
        int approachingLimitCount,
        int pendingMilestoneCount)
    {
        try
        {
            var rootState = AttachedRoots.GetOrCreateValue(nv);
            if (!rootState.LoadedHooked)
            {
                rootState.LoadedHooked = true;
                nv.Loaded += OnNavigationViewLoaded;
            }

            var accent = DataVizPalette.ResolveSystemAccentColor(isDark);
            var accentHex = ToHex(accent);

            // 1. 本地化原生设置项（保留 WinUI 3 内置旋转齿轮 AnimatedSettingsVisualSource）
            EnsureSettingsLocalized(nv);

            // 2. 遍历顶层菜单项，同步官方矢量双色分层图标、微动效与动态 InfoBadge
            foreach (var raw in nv.MenuItems)
            {
                if (raw is not NavigationViewItem nvi) continue;
                var tag = nvi.Tag as string;
                if (string.IsNullOrEmpty(tag)) continue;

                var isSelected = string.Equals(tag, activeTag, StringComparison.Ordinal);
                var state = Attached.GetOrCreateValue(nvi);
                state.Tag = tag;
                state.IsSelected = isSelected;
                state.IsDark = isDark;
                state.IsHighContrast = isHighContrast;
                state.ReducedMotion = reducedMotion;
                state.AccentColor = accent;

                if (!state.HandlersAttached)
                {
                    state.HandlersAttached = true;
                    nvi.Loaded += OnNavItemLoaded;
                    nvi.PointerEntered += OnNavItemPointerEntered;
                    nvi.Tapped += OnNavItemTapped;
                }

                if (state.DuotoneHost is null && !state.SizeChangedAttached)
                {
                    state.SizeChangedAttached = true;
                    nvi.SizeChanged += OnNavItemSizeChanged;
                }

                var visualKey = $"{tag}|{(isSelected ? 1 : 0)}|{(isDark ? 1 : 0)}|{(isHighContrast ? 1 : 0)}|{accentHex}";
                var visualChanged = !string.Equals(state.VisualKey, visualKey, StringComparison.Ordinal);
                state.VisualKey = visualKey;

                SyncFallbackFontIcon(nvi, state, force: visualChanged);
                SyncDuotoneVisual(nvi, state, force: visualChanged);

                if (reducedMotion)
                {
                    ResetVisualTransform(GetAnimatedTarget(state));
                }

                // 3. 动态 InfoBadge 同步（提醒限额警告 / 未读里程碑）
                if (string.Equals(tag, "notifications", StringComparison.Ordinal))
                {
                    SyncInfoBadge(nvi, approachingLimitCount, isCaution: true);
                }
                else if (string.Equals(tag, "achievements", StringComparison.Ordinal))
                {
                    SyncInfoBadge(nvi, pendingMilestoneCount, isCaution: false);
                }
                else if (nvi.InfoBadge is not null)
                {
                    nvi.InfoBadge = null;
                }
            }
        }
        catch
        {
            // 图标装饰永不阻塞主导航渲染
        }
    }

    private static void SyncFallbackFontIcon(NavigationViewItem nvi, ItemAttachState state, bool force)
    {
        var (regularGlyph, filledGlyph) = FluentSystemIcons.ResolveNavPair(state.Tag);
        var useBundled = FluentSystemIcons.HasBundledFonts;

        var needsCreate = state.FallbackIcon is null;
        if (needsCreate)
        {
            state.FallbackIcon = new FontIcon
            {
                FontSize = 16,
                IsTextScaleFactorEnabled = false
            };
        }

        if (!ReferenceEquals(nvi.Icon, state.FallbackIcon))
        {
            nvi.Icon = state.FallbackIcon;
        }

        if (!force && !needsCreate) return;

        var icon = state.FallbackIcon!;
        var useFilled = useBundled && state.IsSelected;
        icon.FontFamily = useFilled ? FluentSystemIcons.FilledFont : FluentSystemIcons.RegularFont;
        icon.Glyph = useFilled ? filledGlyph : regularGlyph;

        if (state.IsHighContrast || !state.IsSelected)
        {
            icon.ClearValue(IconElement.ForegroundProperty);
        }
        else
        {
            icon.Foreground = new SolidColorBrush(state.AccentColor);
        }
    }

    private static void SyncDuotoneVisual(NavigationViewItem nvi, ItemAttachState state, bool force)
    {
        if (!FluentSystemIcons.HasBundledFonts)
        {
            return;
        }

        var iconBox = FindVisualDescendant<Viewbox>(nvi, "IconBox");
        if (iconBox is null)
        {
            // 模板尚未展开时直接返回，由已注册的 Loaded / SizeChanged 事件在模板就绪后附着，严禁自递归 TryEnqueue
            return;
        }

        if (state.SizeChangedAttached)
        {
            state.SizeChangedAttached = false;
            nvi.SizeChanged -= OnNavItemSizeChanged;
        }

        var newlyAttached = false;
        if (!ReferenceEquals(state.AttachedIconBox, iconBox) || state.DuotoneHost is null)
        {
            var originalChild = iconBox.Child;
            if (ReferenceEquals(originalChild, state.DuotoneHost))
            {
                state.AttachedIconBox = iconBox;
            }
            else
            {
                var duotoneGrid = new Grid
                {
                    Width = IconBoxSize,
                    Height = IconBoxSize,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    UseLayoutRounding = true
                };

                // 底层：官方 FluentSystemIcons-Filled.ttf 矢量铺底
                // 顶层：官方 FluentSystemIcons-Regular.ttf 矢量锐利勾边
                // TTF 实测 UPM=500, aw=500, lsb=0, bbox≈(0,0)-(426..451,401..450)；
                // Tight 垂直紧贴 + 整数 Margin(1,0,0,0) 在 20×20 容器内实现 ±0.2px 光学居中，双层 0.000px 对齐。
                var fillGlyph = CreateDuotoneGlyphTextBlock(FluentSystemIcons.FilledFont);
                var strokeGlyph = CreateDuotoneGlyphTextBlock(FluentSystemIcons.RegularFont);

                // 先解除原 ContentPresenter 与 IconBox 的父子关系再并入 Grid，保持其留在可视化树内以兼容 VSM
                iconBox.Child = null;
                if (originalChild is not null)
                {
                    duotoneGrid.Children.Add(originalChild);
                }

                duotoneGrid.Children.Add(fillGlyph);
                duotoneGrid.Children.Add(strokeGlyph);

                iconBox.UseLayoutRounding = true;
                iconBox.HorizontalAlignment = HorizontalAlignment.Center;
                iconBox.VerticalAlignment = VerticalAlignment.Center;
                iconBox.Child = duotoneGrid;

                state.AttachedIconBox = iconBox;
                state.OriginalIconPresenter = originalChild;
                state.DuotoneHost = duotoneGrid;
                state.FillGlyph = fillGlyph;
                state.StrokeGlyph = strokeGlyph;
                newlyAttached = true;
            }
        }

        if (!force && !newlyAttached) return;
        if (state.FillGlyph is null || state.StrokeGlyph is null) return;

        if (state.IsHighContrast)
        {
            // 高对比度模式完全交还 WinUI 原生 FontIcon + SystemColor 前景，零自定义透明度
            if (state.OriginalIconPresenter is not null)
            {
                state.OriginalIconPresenter.Visibility = Visibility.Visible;
            }

            state.FillGlyph.Visibility = Visibility.Collapsed;
            state.StrokeGlyph.Visibility = Visibility.Collapsed;
            iconBox.Stretch = Stretch.Uniform;
            iconBox.Width = double.NaN;
            iconBox.Height = 16;
            return;
        }

        if (state.OriginalIconPresenter is not null)
        {
            state.OriginalIconPresenter.Visibility = Visibility.Collapsed;
        }

        // 禁用 Viewbox 非整数缩放，由 DirectWrite 按当前显示器物理 DPI 1:1 锐利光栅化
        iconBox.Stretch = Stretch.None;
        iconBox.Width = IconBoxSize;
        iconBox.Height = IconBoxSize;

        var (regularGlyph, filledGlyph) = FluentSystemIcons.ResolveNavPair(state.Tag);
        state.FillGlyph.Text = filledGlyph;
        state.StrokeGlyph.Text = regularGlyph;
        state.FillGlyph.Visibility = Visibility.Visible;
        state.StrokeGlyph.Visibility = Visibility.Visible;

        if (state.IsSelected)
        {
            // 选中态：底层 24%(浅色)/28%(深色) 强调色铺底 + 顶层 100% 强调色锐利勾边
            byte fillAlpha = state.IsDark ? (byte)0x47 : (byte)0x3D;
            var a = state.AccentColor;
            state.FillGlyph.Foreground = new SolidColorBrush(ColorHelper.FromArgb(fillAlpha, a.R, a.G, a.B));
            state.StrokeGlyph.Foreground = new SolidColorBrush(ColorHelper.FromArgb(0xFF, a.R, a.G, a.B));
        }
        else
        {
            // 未选态：底层极淡中性层次 + 顶层清晰前景色
            var fillColor = state.IsDark
                ? ColorHelper.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)
                : ColorHelper.FromArgb(0x12, 0x00, 0x00, 0x00);
            var strokeColor = state.IsDark
                ? ColorHelper.FromArgb(0xEB, 0xFF, 0xFF, 0xFF)
                : ColorHelper.FromArgb(0xDC, 0x1B, 0x1B, 0x1B);

            state.FillGlyph.Foreground = new SolidColorBrush(fillColor);
            state.StrokeGlyph.Foreground = new SolidColorBrush(strokeColor);
        }
    }

    private static TextBlock CreateDuotoneGlyphTextBlock(FontFamily fontFamily) => new()
    {
        FontFamily = fontFamily,
        FontSize = GlyphFontSize,
        IsTextScaleFactorEnabled = false,
        TextLineBounds = TextLineBounds.Tight,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(1, 0, 0, 0),
        UseLayoutRounding = true,
        IsHitTestVisible = false
    };

    private static void SyncInfoBadge(NavigationViewItem nvi, int count, bool isCaution)
    {
        if (count <= 0)
        {
            if (nvi.InfoBadge is not null) nvi.InfoBadge = null;
            return;
        }

        if (nvi.InfoBadge is not InfoBadge badge)
        {
            badge = new InfoBadge();
            nvi.InfoBadge = badge;
        }

        badge.Value = count;

        var styleKey = isCaution ? "CautionValueInfoBadgeStyle" : "AttentionValueInfoBadgeStyle";
        if (Application.Current?.Resources.TryGetValue(styleKey, out var rawStyle) == true
            && rawStyle is Style style
            && !ReferenceEquals(badge.Style, style))
        {
            badge.Style = style;
        }
    }

    private static void EnsureSettingsLocalized(NavigationView nv)
    {
        if (nv.SettingsItem is NavigationViewItem settingsItem
            && !string.Equals(settingsItem.Content as string, "设置", StringComparison.Ordinal))
        {
            settingsItem.Content = "设置";
        }
    }

    private static void OnNavigationViewLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not NavigationView nv) return;
        try
        {
            EnsureSettingsLocalized(nv);
            foreach (var raw in nv.MenuItems)
            {
                if (raw is NavigationViewItem nvi && Attached.TryGetValue(nvi, out var state))
                {
                    SyncDuotoneVisual(nvi, state, force: true);
                }
            }
        }
        catch { }
    }

    private static void OnNavItemLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is NavigationViewItem nvi && Attached.TryGetValue(nvi, out var state))
        {
            try { SyncDuotoneVisual(nvi, state, force: true); } catch { }
        }
    }

    private static void OnNavItemSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is NavigationViewItem nvi && Attached.TryGetValue(nvi, out var state))
        {
            try { SyncDuotoneVisual(nvi, state, force: true); } catch { }
        }
    }

    private static void OnNavItemPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is NavigationViewItem nvi && Attached.TryGetValue(nvi, out var state))
        {
            TriggerMicroAnimation(state, isClick: false);
        }
    }

    private static void OnNavItemTapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is NavigationViewItem nvi && Attached.TryGetValue(nvi, out var state))
        {
            TriggerMicroAnimation(state, isClick: true);
        }
    }

    private static UIElement? GetAnimatedTarget(ItemAttachState state) =>
        state.DuotoneHost is not null && !state.IsHighContrast
            ? state.DuotoneHost
            : state.FallbackIcon;

    private static void TriggerMicroAnimation(ItemAttachState state, bool isClick)
    {
        var target = GetAnimatedTarget(state);
        if (target is null) return;

        if (state.ReducedMotion)
        {
            ResetVisualTransform(target);
            return;
        }

        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(target);
            var compositor = visual.Compositor;
            var gen = ++state.AnimGeneration;

            // 严禁残留非整数 Scale；动画启动前确保 Scale 恒定为 1
            visual.Scale = Vector3.One;

            var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            switch (state.Tag)
            {
                case "notifications":
                    // 铃铛绕顶部悬挂点克制轻摆，结束后严格归零
                    visual.CenterPoint = new Vector3(10f, 3f, 0f);
                    PlayRotationKeyFrames(
                        visual,
                        compositor,
                        durationMs: isClick ? 360 : 280,
                        isClick
                            ? [(0f, 0f), (0.24f, 10f), (0.54f, -8f), (0.80f, 4f), (1f, 0f)]
                            : [(0f, 0f), (0.30f, 7f), (0.68f, -4f), (1f, 0f)]);
                    break;

                case "achievements":
                    // 星辉绕中心克制轻旋（零 Scale 缩放），结束后严格归零
                    visual.CenterPoint = new Vector3(10f, 10f, 0f);
                    PlayRotationKeyFrames(
                        visual,
                        compositor,
                        durationMs: isClick ? 320 : 240,
                        isClick
                            ? [(0f, 0f), (0.42f, 12f), (0.78f, -4f), (1f, 0f)]
                            : [(0f, 0f), (0.45f, 8f), (1f, 0f)]);
                    break;

                case "keyboard":
                    // 键盘整数像素轻按回弹（+2px / +1px -> 0px）
                    ElementCompositionPreview.SetIsTranslationEnabled(target, true);
                    PlayIntegerTranslateY(visual, compositor, isClick ? 2f : 1f, isClick ? 210 : 170);
                    break;

                default:
                    // 主页 / 屏幕使用 / 周期报告：整数像素轻抬回落（-2px / -1px -> 0px）
                    ElementCompositionPreview.SetIsTranslationEnabled(target, true);
                    PlayIntegerTranslateY(visual, compositor, isClick ? -2f : -1f, isClick ? 220 : 180);
                    break;
            }

            batch.End();
            batch.Completed += (_, _) =>
            {
                if (state.AnimGeneration == gen)
                {
                    ResetVisualTransform(target);
                }
            };
        }
        catch
        {
            // Composition 异常安全静默
        }
    }

    private static void ResetVisualTransform(UIElement? target)
    {
        if (target is null) return;
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(target);
            visual.StopAnimation("RotationAngleInDegrees");
            visual.StopAnimation("Translation.Y");
            visual.StopAnimation("Translation");
            visual.StopAnimation("Scale");
            visual.RotationAngleInDegrees = 0f;
            visual.Scale = Vector3.One;
            visual.Properties.InsertVector3("Translation", Vector3.Zero);
        }
        catch { }
    }

    private static void PlayRotationKeyFrames(
        Visual visual,
        Compositor compositor,
        int durationMs,
        (float progress, float degrees)[] frames)
    {
        var anim = compositor.CreateScalarKeyFrameAnimation();
        anim.Duration = TimeSpan.FromMilliseconds(durationMs);
        foreach (var (p, deg) in frames)
        {
            anim.InsertKeyFrame(p, deg);
        }
        visual.StartAnimation("RotationAngleInDegrees", anim);
    }

    private static void PlayIntegerTranslateY(Visual visual, Compositor compositor, float peakIntegerPx, int durationMs)
    {
        var anim = compositor.CreateScalarKeyFrameAnimation();
        anim.Duration = TimeSpan.FromMilliseconds(durationMs);
        anim.InsertKeyFrame(0f, 0f);
        anim.InsertKeyFrame(0.45f, peakIntegerPx);
        anim.InsertKeyFrame(1f, 0f);
        visual.StartAnimation("Translation.Y", anim);
    }

    private static T? FindVisualDescendant<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T typed && string.Equals(typed.Name, name, StringComparison.Ordinal))
            {
                return typed;
            }

            var nested = FindVisualDescendant<T>(child, name);
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }

    private static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}
