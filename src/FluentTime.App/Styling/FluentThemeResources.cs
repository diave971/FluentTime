using System;
using Microsoft.UI;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace FluentTime.App.Styling;

/// <summary>
/// 应用级语义画刷注册表（通过独立 MergedDictionary 显式声明 Light / Dark / HighContrast 三套 ThemeDictionaries，
/// 严禁同时声明 Default 与 Dark）。解决系统处于浅色而应用切至深色时，WinUI 内置卡片与反白画刷回退浅色的问题。
/// </summary>
internal static class FluentThemeResources
{
    public const string CardBackgroundKey = "FluentCardBackgroundBrush";
    public const string CardStrokeKey = "FluentCardStrokeBrush";
    public const string CardHoverKey = "FluentCardHoverBrush";
    public const string CardPressedKey = "FluentCardPressedBrush";
    public const string TextOnAccentKey = "FluentTextOnAccentBrush";
    public const string SystemCriticalKey = "FluentSystemCriticalBrush";
    public const string KeyCapBackgroundKey = "FluentKeyCapBackgroundBrush";
    public const string KeyCapStrokeKey = "FluentKeyCapStrokeBrush";
    public const string NavContentBackgroundKey = "FluentNavContentBackgroundBrush";
    public const string NavContentBorderKey = "FluentNavContentBorderBrush";
    public const string SubtleTransparentKey = "FluentSubtleTransparentBrush";
    public const string SubtleHoverKey = "FluentSubtleHoverBrush";
    public const string SubtlePressedKey = "FluentSubtlePressedBrush";

    public static readonly ThemeRef CardBackground = Theme.Ref(CardBackgroundKey);
    public static readonly ThemeRef CardStroke = Theme.Ref(CardStrokeKey);
    public static readonly ThemeRef CardHover = Theme.Ref(CardHoverKey);
    public static readonly ThemeRef CardPressed = Theme.Ref(CardPressedKey);
    public static readonly ThemeRef TextOnAccent = Theme.Ref(TextOnAccentKey);
    public static readonly ThemeRef SystemCritical = Theme.Ref(SystemCriticalKey);
    public static readonly ThemeRef KeyCapBackground = Theme.Ref(KeyCapBackgroundKey);
    public static readonly ThemeRef KeyCapStroke = Theme.Ref(KeyCapStrokeKey);
    public static readonly ThemeRef NavContentBackground = Theme.Ref(NavContentBackgroundKey);
    public static readonly ThemeRef NavContentBorder = Theme.Ref(NavContentBorderKey);
    public static readonly ThemeRef SubtleTransparent = Theme.Ref(SubtleTransparentKey);
    public static readonly ThemeRef SubtleHover = Theme.Ref(SubtleHoverKey);
    public static readonly ThemeRef SubtlePressed = Theme.Ref(SubtlePressedKey);

    private static bool _registered;
    private static ResourceDictionary? _light;
    private static ResourceDictionary? _dark;
    private static ResourceDictionary? _hc;

    public static Brush? TryGetBrush(string key, bool isDark, bool isHighContrast)
    {
        var dict = isHighContrast ? _hc : (isDark ? _dark : _light);
        if (dict is not null && dict.TryGetValue(key, out var val) && val is Brush brush)
        {
            return brush;
        }
        if (Application.Current?.Resources.TryGetValue(key, out var appVal) == true && appVal is Brush appBrush)
        {
            return appBrush;
        }
        return null;
    }

    public static void Register()
    {
        if (_registered) return;
        try
        {
            var res = Application.Current?.Resources;
            if (res is null) return;

            var light = new ResourceDictionary
            {
                [CardBackgroundKey] = new SolidColorBrush(ColorHelper.FromArgb(0xB3, 0xFF, 0xFF, 0xFF)), // #B3FFFFFF
                [CardStrokeKey] = new SolidColorBrush(ColorHelper.FromArgb(0x0F, 0x00, 0x00, 0x00)),     // #0F000000
                [CardHoverKey] = new SolidColorBrush(ColorHelper.FromArgb(0x80, 0xF9, 0xF9, 0xF9)),      // #80F9F9F9
                [CardPressedKey] = new SolidColorBrush(ColorHelper.FromArgb(0x4D, 0xF9, 0xF9, 0xF9)),    // #4DF9F9F9
                [TextOnAccentKey] = new SolidColorBrush(Colors.White),                                   // #FFFFFF
                [SystemCriticalKey] = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0xC4, 0x2B, 0x1C)), // #C42B1C
                [KeyCapBackgroundKey] = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0xFF, 0xFF, 0xFF)), // #FFFFFF
                [KeyCapStrokeKey] = new SolidColorBrush(ColorHelper.FromArgb(0x24, 0x00, 0x00, 0x00)),   // #24000000
                [NavContentBackgroundKey] = new SolidColorBrush(Colors.Transparent),
                [NavContentBorderKey] = new SolidColorBrush(Colors.Transparent),
                [SubtleTransparentKey] = new SolidColorBrush(Colors.Transparent),
                [SubtleHoverKey] = new SolidColorBrush(ColorHelper.FromArgb(0x09, 0x00, 0x00, 0x00)),    // SubtleFillColorSecondary
                [SubtlePressedKey] = new SolidColorBrush(ColorHelper.FromArgb(0x06, 0x00, 0x00, 0x00)),  // SubtleFillColorTertiary
                ["NavigationViewContentBackground"] = new SolidColorBrush(Colors.Transparent),
                ["NavigationViewContentGridBorderBrush"] = new SolidColorBrush(Colors.Transparent),
            };

            var dark = new ResourceDictionary
            {
                [CardBackgroundKey] = new SolidColorBrush(ColorHelper.FromArgb(0x0D, 0xFF, 0xFF, 0xFF)), // #0DFFFFFF
                [CardStrokeKey] = new SolidColorBrush(ColorHelper.FromArgb(0x18, 0xFF, 0xFF, 0xFF)),     // #18FFFFFF
                [CardHoverKey] = new SolidColorBrush(ColorHelper.FromArgb(0x15, 0xFF, 0xFF, 0xFF)),      // #15FFFFFF
                [CardPressedKey] = new SolidColorBrush(ColorHelper.FromArgb(0x0A, 0xFF, 0xFF, 0xFF)),    // #0AFFFFFF
                [TextOnAccentKey] = new SolidColorBrush(Colors.Black),                                   // #000000
                [SystemCriticalKey] = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0xFF, 0x99, 0xA4)), // #FF99A4
                [KeyCapBackgroundKey] = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0x31, 0x31, 0x31)), // #313131
                [KeyCapStrokeKey] = new SolidColorBrush(ColorHelper.FromArgb(0x28, 0xFF, 0xFF, 0xFF)),   // #28FFFFFF
                [NavContentBackgroundKey] = new SolidColorBrush(Colors.Transparent),
                [NavContentBorderKey] = new SolidColorBrush(Colors.Transparent),
                [SubtleTransparentKey] = new SolidColorBrush(Colors.Transparent),
                [SubtleHoverKey] = new SolidColorBrush(ColorHelper.FromArgb(0x0F, 0xFF, 0xFF, 0xFF)),    // SubtleFillColorSecondary
                [SubtlePressedKey] = new SolidColorBrush(ColorHelper.FromArgb(0x0A, 0xFF, 0xFF, 0xFF)),  // SubtleFillColorTertiary
                ["NavigationViewContentBackground"] = new SolidColorBrush(Colors.Transparent),
                ["NavigationViewContentGridBorderBrush"] = new SolidColorBrush(Colors.Transparent),
            };

            // 高对比度字典使用全新 SolidColorBrush 实例（仅读取系统画刷颜色值，绝不跨字典共享同一 Brush 实例）
            var hcWindow = ResolveColor(res, "SystemColorWindowColor", "SystemColorWindowColorBrush", Colors.Black);
            var hcHighlight = ResolveColor(res, "SystemColorHighlightColor", "SystemColorHighlightColorBrush", Colors.Yellow);
            var hc = new ResourceDictionary
            {
                [CardBackgroundKey] = new SolidColorBrush(hcWindow),
                [CardStrokeKey] = new SolidColorBrush(ResolveColor(res, "SystemColorWindowTextColor", "SystemColorWindowTextColorBrush", Colors.White)),
                [CardHoverKey] = new SolidColorBrush(hcHighlight),
                [CardPressedKey] = new SolidColorBrush(hcHighlight),
                [TextOnAccentKey] = new SolidColorBrush(ResolveColor(res, "SystemColorHighlightTextColor", "SystemColorHighlightTextColorBrush", Colors.Black)),
                [SystemCriticalKey] = new SolidColorBrush(ResolveColor(res, "SystemColorHotlightColor", "SystemColorHotlightColorBrush", Colors.Yellow)),
                [KeyCapBackgroundKey] = new SolidColorBrush(ResolveColor(res, "SystemColorButtonFaceColor", "SystemColorButtonFaceColorBrush", Colors.Black)),
                [KeyCapStrokeKey] = new SolidColorBrush(ResolveColor(res, "SystemColorButtonTextColor", "SystemColorButtonTextColorBrush", Colors.White)),
                [NavContentBackgroundKey] = new SolidColorBrush(hcWindow),
                [NavContentBorderKey] = new SolidColorBrush(Colors.Transparent),
                [SubtleTransparentKey] = new SolidColorBrush(Colors.Transparent),
                [SubtleHoverKey] = new SolidColorBrush(hcHighlight),
                [SubtlePressedKey] = new SolidColorBrush(hcHighlight),
                ["NavigationViewContentBackground"] = new SolidColorBrush(hcWindow),
                ["NavigationViewContentGridBorderBrush"] = new SolidColorBrush(Colors.Transparent),
            };

            var container = new ResourceDictionary
            {
                ["NavigationViewContentGridBorderThickness"] = new Thickness(0)
            };
            container.ThemeDictionaries["Light"] = light;
            container.ThemeDictionaries["Dark"] = dark;
            container.ThemeDictionaries["HighContrast"] = hc;

            _light = light;
            _dark = dark;
            _hc = hc;
            res.MergedDictionaries.Add(container);
            _registered = true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[FluentThemeResources] Register failed: {ex}");
        }
    }

    private static Color ResolveColor(ResourceDictionary res, string colorKey, string brushKey, Color fallback)
    {
        try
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
        catch { }

        return fallback;
    }
}
