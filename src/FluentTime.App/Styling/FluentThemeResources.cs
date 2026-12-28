using System;
using Microsoft.UI;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;
using FluentTime.App.State;

namespace FluentTime.App.Styling;

/// <summary>
/// 应用级语义画刷注册表（通过独立 MergedDictionary 显式声明 Light / Dark / HighContrast 三套 ThemeDictionaries，
/// 严禁同时声明 Default 与 Dark）。
/// 1. 解决系统处于浅色而应用切至深色时，WinUI 内置卡片、纯色窗口背景与反白画刷回退浅色的问题；
/// 2. 支持「主题色」自动跟随系统与手动热切换：仅在 Light / Dark 字典内原位更新强调画刷，HighContrast 严格让位系统高对比度色。
/// </summary>
internal static class FluentThemeResources
{
    public const string CardBackgroundKey = "FluentCardBackgroundBrush";
    public const string CardStrokeKey = "FluentCardStrokeBrush";
    public const string CardHoverKey = "FluentCardHoverBrush";
    public const string CardPressedKey = "FluentCardPressedBrush";
    public const string SolidBackgroundKey = "FluentSolidBackgroundBrush";
    public const string ElevatedSurfaceKey = "FluentElevatedSurfaceBrush";
    public const string FlyoutStrokeKey = "FluentFlyoutStrokeBrush";
    public const string TextPrimaryKey = "FluentTextPrimaryBrush";
    public const string TextSecondaryKey = "FluentTextSecondaryBrush";
    public const string TextOnAccentKey = "FluentTextOnAccentBrush";
    public const string SystemCriticalKey = "FluentSystemCriticalBrush";
    public const string TextOnCriticalKey = "FluentTextOnCriticalBrush";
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
    public static readonly ThemeRef SolidBackground = Theme.Ref(SolidBackgroundKey);
    public static readonly ThemeRef ElevatedSurface = Theme.Ref(ElevatedSurfaceKey);
    public static readonly ThemeRef FlyoutStroke = Theme.Ref(FlyoutStrokeKey);
    public static readonly ThemeRef TextPrimary = Theme.Ref(TextPrimaryKey);
    public static readonly ThemeRef TextSecondary = Theme.Ref(TextSecondaryKey);
    public static readonly ThemeRef TextOnAccent = Theme.Ref(TextOnAccentKey);
    public static readonly ThemeRef SystemCritical = Theme.Ref(SystemCriticalKey);
    public static readonly ThemeRef TextOnCritical = Theme.Ref(TextOnCriticalKey);
    public static readonly ThemeRef KeyCapBackground = Theme.Ref(KeyCapBackgroundKey);
    public static readonly ThemeRef KeyCapStroke = Theme.Ref(KeyCapStrokeKey);
    public static readonly ThemeRef NavContentBackground = Theme.Ref(NavContentBackgroundKey);
    public static readonly ThemeRef NavContentBorder = Theme.Ref(NavContentBorderKey);
    public static readonly ThemeRef SubtleTransparent = Theme.Ref(SubtleTransparentKey);
    public static readonly ThemeRef SubtleHover = Theme.Ref(SubtleHoverKey);
    public static readonly ThemeRef SubtlePressed = Theme.Ref(SubtlePressedKey);

    private sealed class AccentBrushSet
    {
        public readonly SolidColorBrush AccentDefault = new();
        public readonly SolidColorBrush AccentSecondary = new();
        public readonly SolidColorBrush AccentTertiary = new();
        public readonly SolidColorBrush AccentSelectedTextBg = new();
        public readonly SolidColorBrush AccentTextPrimary = new();
        public readonly SolidColorBrush AccentTextSecondary = new();
        public readonly SolidColorBrush AccentTextTertiary = new();
        public readonly SolidColorBrush TextOnAccentPrimary = new();
        public readonly SolidColorBrush TextOnAccentSecondary = new();
        public readonly SolidColorBrush TextOnAccentSelectedText = new();
        public readonly SolidColorBrush FluentTextOnAccent = new();
        public readonly SolidColorBrush NavSelectionIndicator = new();
        public readonly SolidColorBrush SystemHighlightAccent = new();
        public readonly SolidColorBrush SystemForegroundAccent = new();
        public readonly SolidColorBrush SystemBackgroundAccent = new();
        public readonly SolidColorBrush SystemHighlightListLow = new();
        public readonly SolidColorBrush SystemHighlightListMedium = new();
        public readonly SolidColorBrush SystemHighlightListHigh = new();

        public void AttachTo(ResourceDictionary dict)
        {
            dict["AccentFillColorDefaultBrush"] = AccentDefault;
            dict["AccentFillColorSecondaryBrush"] = AccentSecondary;
            dict["AccentFillColorTertiaryBrush"] = AccentTertiary;
            dict["AccentFillColorSelectedTextBackgroundBrush"] = AccentSelectedTextBg;
            dict["AccentTextFillColorPrimaryBrush"] = AccentTextPrimary;
            dict["AccentTextFillColorSecondaryBrush"] = AccentTextSecondary;
            dict["AccentTextFillColorTertiaryBrush"] = AccentTextTertiary;
            dict["TextOnAccentFillColorPrimaryBrush"] = TextOnAccentPrimary;
            dict["TextOnAccentFillColorSecondaryBrush"] = TextOnAccentSecondary;
            dict["TextOnAccentFillColorSelectedTextBrush"] = TextOnAccentSelectedText;
            dict[TextOnAccentKey] = FluentTextOnAccent;
            dict["NavigationViewSelectionIndicatorForeground"] = NavSelectionIndicator;
            dict["SystemControlHighlightAccentBrush"] = SystemHighlightAccent;
            dict["SystemControlForegroundAccentBrush"] = SystemForegroundAccent;
            dict["SystemControlBackgroundAccentBrush"] = SystemBackgroundAccent;
            dict["SystemControlHighlightListAccentLowBrush"] = SystemHighlightListLow;
            dict["SystemControlHighlightListAccentMediumBrush"] = SystemHighlightListMedium;
            dict["SystemControlHighlightListAccentHighBrush"] = SystemHighlightListHigh;

            // WinUI 3 内置控件模板通过 StaticResource 别名引用的关键强调画刷（仅覆写 Light/Dark，不触碰 HighContrast）
            dict["AccentButtonBackground"] = AccentDefault;
            dict["AccentButtonBackgroundPointerOver"] = AccentSecondary;
            dict["AccentButtonBackgroundPressed"] = AccentTertiary;
            dict["AccentButtonForeground"] = TextOnAccentPrimary;
            dict["AccentButtonForegroundPointerOver"] = TextOnAccentPrimary;
            dict["AccentButtonForegroundPressed"] = TextOnAccentSecondary;
            dict["ToggleSwitchFillOn"] = AccentDefault;
            dict["ToggleSwitchFillOnPointerOver"] = AccentSecondary;
            dict["ToggleSwitchFillOnPressed"] = AccentTertiary;
            dict["ToggleSwitchKnobFillOn"] = TextOnAccentPrimary;
            dict["ToggleSwitchKnobFillOnPointerOver"] = TextOnAccentPrimary;
            dict["ToggleSwitchKnobFillOnPressed"] = TextOnAccentPrimary;
            dict["ComboBoxItemPillFillBrush"] = AccentDefault;
            dict["ListViewItemSelectionIndicatorBrush"] = AccentDefault;
            dict["ListViewItemSelectionIndicatorPointerOverBrush"] = AccentDefault;
            dict["ListViewItemSelectionIndicatorPressedBrush"] = AccentSecondary;
            dict["TextControlBorderBrushFocused"] = AccentDefault;
            dict["HyperlinkButtonForeground"] = AccentTextPrimary;
            dict["HyperlinkButtonForegroundPointerOver"] = AccentTextSecondary;
            dict["HyperlinkButtonForegroundPressed"] = AccentTextTertiary;
            dict["CheckBoxCheckBackgroundFillChecked"] = AccentDefault;
            dict["CheckBoxCheckBackgroundFillCheckedPointerOver"] = AccentSecondary;
            dict["CheckBoxCheckBackgroundFillCheckedPressed"] = AccentTertiary;
            dict["CheckBoxCheckGlyphForegroundChecked"] = TextOnAccentPrimary;
            dict["CheckBoxCheckGlyphForegroundCheckedPointerOver"] = TextOnAccentPrimary;
            dict["CheckBoxCheckGlyphForegroundCheckedPressed"] = TextOnAccentSecondary;
            dict["SliderTrackValueFill"] = AccentDefault;
            dict["SliderTrackValueFillPointerOver"] = AccentSecondary;
            dict["SliderTrackValueFillPressed"] = AccentTertiary;
            dict["SliderThumbBackground"] = AccentDefault;
            dict["SliderThumbBackgroundPointerOver"] = AccentSecondary;
            dict["SliderThumbBackgroundPressed"] = AccentTertiary;
            dict["ProgressBarForeground"] = AccentDefault;
            dict["ProgressRingForegroundThemeBrush"] = AccentDefault;
            dict["SelectorBarItemSelectedIndicatorBrush"] = AccentDefault;
        }

        public void Update(ResourceDictionary dict, AccentColorRamp ramp, bool isDark)
        {
            var primary = isDark ? ramp.Light2 : ramp.Dark1;
            var secondary = AccentPalette.WithAlpha(primary, 0xE6);
            var tertiary = AccentPalette.WithAlpha(primary, 0xCC);
            var textPrimary = isDark ? ramp.Light3 : ramp.Dark2;
            var textSecondary = isDark ? ramp.Light3 : ramp.Dark3;
            var onPrimary = AccentPalette.GetContrastTextColor(primary);
            var onSecondary = AccentPalette.WithAlpha(onPrimary, isDark ? (byte)0x80 : (byte)0xB3);
            var onBase = AccentPalette.GetContrastTextColor(ramp.Base);

            AccentDefault.Color = primary;
            AccentSecondary.Color = secondary;
            AccentTertiary.Color = tertiary;
            AccentSelectedTextBg.Color = ramp.Base;
            AccentTextPrimary.Color = textPrimary;
            AccentTextSecondary.Color = textSecondary;
            AccentTextTertiary.Color = primary;
            TextOnAccentPrimary.Color = onPrimary;
            TextOnAccentSecondary.Color = onSecondary;
            TextOnAccentSelectedText.Color = onBase;
            FluentTextOnAccent.Color = onPrimary;
            NavSelectionIndicator.Color = primary;
            SystemHighlightAccent.Color = ramp.Base;
            SystemForegroundAccent.Color = primary;
            SystemBackgroundAccent.Color = ramp.Base;
            SystemHighlightListLow.Color = AccentPalette.WithAlpha(ramp.Base, 0x66);
            SystemHighlightListMedium.Color = AccentPalette.WithAlpha(ramp.Base, 0x99);
            SystemHighlightListHigh.Color = AccentPalette.WithAlpha(ramp.Base, 0xCC);

            // 同步更新 WinUI 控件模板引用的 Color 资源
            dict["SystemAccentColor"] = ramp.Base;
            dict["SystemAccentColorLight1"] = ramp.Light1;
            dict["SystemAccentColorLight2"] = ramp.Light2;
            dict["SystemAccentColorLight3"] = ramp.Light3;
            dict["SystemAccentColorDark1"] = ramp.Dark1;
            dict["SystemAccentColorDark2"] = ramp.Dark2;
            dict["SystemAccentColorDark3"] = ramp.Dark3;
            dict["AccentFillColorDefault"] = primary;
            dict["AccentFillColorSecondary"] = secondary;
            dict["AccentFillColorTertiary"] = tertiary;
            dict["AccentTextFillColorPrimary"] = textPrimary;
            dict["AccentTextFillColorSecondary"] = textSecondary;
            dict["AccentTextFillColorTertiary"] = primary;
            dict["TextOnAccentFillColorPrimary"] = onPrimary;
            dict["TextOnAccentFillColorSecondary"] = onSecondary;
        }
    }

    private static bool _registered;
    private static ResourceDictionary? _rootContainer;
    private static ResourceDictionary? _lightDict;
    private static ResourceDictionary? _darkDict;
    private static ResourceDictionary? _hcDict;
    private static AccentBrushSet? _lightAccent;
    private static AccentBrushSet? _darkAccent;
    private static UISettings? _uiSettings;

    public static Brush? TryGetBrush(string key, bool isDark, bool isHighContrast)
    {
        var dict = isHighContrast ? _hcDict : (isDark ? _darkDict : _lightDict);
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

            EnsureSystemAccentListener();

            var light = new ResourceDictionary
            {
                [CardBackgroundKey] = new SolidColorBrush(ColorHelper.FromArgb(0xB3, 0xFF, 0xFF, 0xFF)), // #B3FFFFFF
                [CardStrokeKey] = new SolidColorBrush(ColorHelper.FromArgb(0x0F, 0x00, 0x00, 0x00)),     // #0F000000
                [CardHoverKey] = new SolidColorBrush(ColorHelper.FromArgb(0x80, 0xF9, 0xF9, 0xF9)),      // #80F9F9F9
                [CardPressedKey] = new SolidColorBrush(ColorHelper.FromArgb(0x4D, 0xF9, 0xF9, 0xF9)),    // #4DF9F9F9
                [SolidBackgroundKey] = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0xF3, 0xF3, 0xF3)),// #F3F3F3
                [ElevatedSurfaceKey] = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0xFF, 0xFF, 0xFF)),// #FFFFFF
                [FlyoutStrokeKey] = new SolidColorBrush(ColorHelper.FromArgb(0x0F, 0x00, 0x00, 0x00)),   // #0F000000
                [TextPrimaryKey] = new SolidColorBrush(ColorHelper.FromArgb(0xE4, 0x00, 0x00, 0x00)),    // #E4000000
                [TextSecondaryKey] = new SolidColorBrush(ColorHelper.FromArgb(0x9E, 0x00, 0x00, 0x00)),  // #9E000000
                [SystemCriticalKey] = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0xC4, 0x2B, 0x1C)), // #C42B1C
                [TextOnCriticalKey] = new SolidColorBrush(Colors.White),                                 // #FFFFFF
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
                [SolidBackgroundKey] = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0x20, 0x20, 0x20)),// #202020
                [ElevatedSurfaceKey] = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0x2C, 0x2C, 0x2C)),// #2C2C2C
                [FlyoutStrokeKey] = new SolidColorBrush(ColorHelper.FromArgb(0x33, 0x00, 0x00, 0x00)),   // #33000000
                [TextPrimaryKey] = new SolidColorBrush(Colors.White),                                    // #FFFFFFFF
                [TextSecondaryKey] = new SolidColorBrush(ColorHelper.FromArgb(0xC5, 0xFF, 0xFF, 0xFF)),  // #C5FFFFFF
                [SystemCriticalKey] = new SolidColorBrush(ColorHelper.FromArgb(0xFF, 0xFF, 0x99, 0xA4)), // #FF99A4
                [TextOnCriticalKey] = new SolidColorBrush(Colors.Black),                                 // #FF000000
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

            _lightAccent = new AccentBrushSet();
            _darkAccent = new AccentBrushSet();
            _lightAccent.AttachTo(light);
            _darkAccent.AttachTo(dark);

            // 高对比度字典使用全新 SolidColorBrush 实例（严格遵循系统高对比度色，不覆盖强调色语义画刷）
            var hcWindow = ResolveColor(res, "SystemColorWindowColor", "SystemColorWindowColorBrush", Colors.Black);
            var hcWindowText = ResolveColor(res, "SystemColorWindowTextColor", "SystemColorWindowTextColorBrush", Colors.White);
            var hcHighlight = ResolveColor(res, "SystemColorHighlightColor", "SystemColorHighlightColorBrush", Colors.Yellow);
            var hcHighlightText = ResolveColor(res, "SystemColorHighlightTextColor", "SystemColorHighlightTextColorBrush", Colors.Black);
            var hc = new ResourceDictionary
            {
                [CardBackgroundKey] = new SolidColorBrush(hcWindow),
                [CardStrokeKey] = new SolidColorBrush(hcWindowText),
                [CardHoverKey] = new SolidColorBrush(hcHighlight),
                [CardPressedKey] = new SolidColorBrush(hcHighlight),
                [SolidBackgroundKey] = new SolidColorBrush(hcWindow),
                [ElevatedSurfaceKey] = new SolidColorBrush(hcWindow),
                [FlyoutStrokeKey] = new SolidColorBrush(hcWindowText),
                [TextPrimaryKey] = new SolidColorBrush(hcWindowText),
                [TextSecondaryKey] = new SolidColorBrush(hcWindowText),
                [TextOnAccentKey] = new SolidColorBrush(hcHighlightText),
                [SystemCriticalKey] = new SolidColorBrush(ResolveColor(res, "SystemColorHotlightColor", "SystemColorHotlightColorBrush", Colors.Yellow)),
                [TextOnCriticalKey] = new SolidColorBrush(hcHighlightText),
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

            _rootContainer = container;
            _lightDict = light;
            _darkDict = dark;
            _hcDict = hc;

            ApplyAccentRampInternal(AppThemeStore.EffectiveAccentRamp, notifyReactor: false);
            res.MergedDictionaries.Add(container);
            _registered = true;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[FluentThemeResources] Register failed: {ex}");
        }
    }

    public static void ApplyCurrentAccent(bool notifyReactor = true)
    {
        try
        {
            if (!_registered)
            {
                Register();
            }

            if (_rootContainer is null) return;
            ApplyAccentRampInternal(AppThemeStore.EffectiveAccentRamp, notifyReactor);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[FluentThemeResources] ApplyCurrentAccent failed: {ex}");
        }
    }

    private static void ApplyAccentRampInternal(AccentColorRamp ramp, bool notifyReactor)
    {
        // 注意：Reactor 生成的 Application.Current.Resources 设置了 Source，WinUI 禁止直接向其写入本地键值，
        // 因此统一写入我们挂载到 MergedDictionaries 的独立 _rootContainer 及其 Light/Dark ThemeDictionaries。
        if (_rootContainer is not null)
        {
            _rootContainer["SystemAccentColor"] = ramp.Base;
            _rootContainer["SystemAccentColorLight1"] = ramp.Light1;
            _rootContainer["SystemAccentColorLight2"] = ramp.Light2;
            _rootContainer["SystemAccentColorLight3"] = ramp.Light3;
            _rootContainer["SystemAccentColorDark1"] = ramp.Dark1;
            _rootContainer["SystemAccentColorDark2"] = ramp.Dark2;
            _rootContainer["SystemAccentColorDark3"] = ramp.Dark3;
        }

        if (_lightDict is not null && _lightAccent is not null)
        {
            _lightAccent.Update(_lightDict, ramp, isDark: false);
        }

        if (_darkDict is not null && _darkAccent is not null)
        {
            _darkAccent.Update(_darkDict, ramp, isDark: true);
        }

        if (notifyReactor)
        {
            try
            {
                Theme.NotifyResourcesChanged();
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[FluentThemeResources] NotifyResourcesChanged failed: {ex}");
            }
        }
    }

    private static void EnsureSystemAccentListener()
    {
        if (_uiSettings is not null) return;
        try
        {
            var ui = new UISettings();
            AppThemeStore.RefreshSystemAccent(AccentPalette.CaptureSystemRamp(ui));
            ui.ColorValuesChanged += (sender, _) =>
            {
                try
                {
                    AppThemeStore.RefreshSystemAccent(AccentPalette.CaptureSystemRamp(sender));
                }
                catch { }
            };
            _uiSettings = ui;
        }
        catch { }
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
