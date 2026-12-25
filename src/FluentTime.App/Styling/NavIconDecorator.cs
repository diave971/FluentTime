using System;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FluentTime.App.Styling;

/// <summary>
/// 侧边栏单色 Fluent System Icons（未选 Regular / 选中 Filled + 系统强调色 / 高对比度遵循系统前景）、
/// 动态 InfoBadge 与原生设置项本地化同步。
/// </summary>
internal static class NavIconDecorator
{
    private sealed class ItemState
    {
        public string VisualKey = string.Empty;
        public FontIcon? Icon;
    }

    private sealed class RootState
    {
        public bool LoadedHooked;
    }

    private static readonly ConditionalWeakTable<NavigationView, RootState> AttachedRoots = new();
    private static readonly ConditionalWeakTable<NavigationViewItem, ItemState> AttachedItems = new();

    internal static void Sync(
        NavigationView nv,
        string activeTag,
        bool isDark,
        bool isHighContrast,
        int approachingLimitCount,
        int pendingMilestoneCount)
    {
        try
        {
            var root = AttachedRoots.GetOrCreateValue(nv);
            if (!root.LoadedHooked)
            {
                root.LoadedHooked = true;
                nv.Loaded += OnNavigationViewLoaded;
            }

            EnsureSettingsLocalized(nv);

            var accent = DataVizPalette.ResolveSystemAccentColor(isDark);
            var accentHex = $"#{accent.R:X2}{accent.G:X2}{accent.B:X2}";

            foreach (var raw in nv.MenuItems)
            {
                if (raw is not NavigationViewItem nvi) continue;
                var tag = nvi.Tag as string;
                if (string.IsNullOrEmpty(tag)) continue;

                var isSelected = string.Equals(tag, activeTag, StringComparison.Ordinal);
                var state = AttachedItems.GetOrCreateValue(nvi);
                var visualKey = $"{tag}|{(isSelected ? 1 : 0)}|{(isDark ? 1 : 0)}|{(isHighContrast ? 1 : 0)}|{accentHex}";
                var changed = !string.Equals(state.VisualKey, visualKey, StringComparison.Ordinal);
                state.VisualKey = visualKey;

                SyncMonochromeIcon(nvi, state, tag, isSelected, isHighContrast, accent, changed);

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
            // 图标与角标同步永不阻塞主导航渲染
        }
    }

    private static void SyncMonochromeIcon(
        NavigationViewItem nvi,
        ItemState state,
        string tag,
        bool isSelected,
        bool isHighContrast,
        Color accent,
        bool changed)
    {
        var created = state.Icon is null;
        state.Icon ??= new FontIcon
        {
            FontSize = 16,
            IsTextScaleFactorEnabled = false
        };

        if (!ReferenceEquals(nvi.Icon, state.Icon))
        {
            nvi.Icon = state.Icon;
        }

        if (!changed && !created) return;

        var (regularGlyph, filledGlyph) = FluentSystemIcons.ResolveNavPair(tag);
        var useFilled = FluentSystemIcons.HasBundledFonts && isSelected;
        state.Icon.FontFamily = useFilled ? FluentSystemIcons.FilledFont : FluentSystemIcons.RegularFont;
        state.Icon.Glyph = useFilled ? filledGlyph : regularGlyph;

        if (isHighContrast || !isSelected)
        {
            state.Icon.ClearValue(IconElement.ForegroundProperty);
        }
        else
        {
            state.Icon.Foreground = new SolidColorBrush(accent);
        }
    }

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
        if (sender is NavigationView nv)
        {
            try { EnsureSettingsLocalized(nv); } catch { }
        }
    }
}
