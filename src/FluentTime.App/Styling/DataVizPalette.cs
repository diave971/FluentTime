using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using FluentTime.App.State;

namespace FluentTime.App.Styling;

/// <summary>
/// FluentTime 数据可视化色板（严格遵循 DESIGN.md FluentTime Domain Addendum）：
/// 多应用图表按 app_id 稳定映射 8 种无障碍序列色；热力图按系统 Accent 色阶分级。
/// </summary>
internal static class DataVizPalette
{
    public static readonly Color[] SeriesColors =
    [
        ColorHelper.FromArgb(255, 0x00, 0x78, 0xD4), // Fluent Blue
        ColorHelper.FromArgb(255, 0x00, 0x99, 0xBC), // Teal
        ColorHelper.FromArgb(255, 0x10, 0x89, 0x3E), // Green
        ColorHelper.FromArgb(255, 0xCA, 0x50, 0x10), // Orange
        ColorHelper.FromArgb(255, 0x87, 0x64, 0xB8), // Purple
        ColorHelper.FromArgb(255, 0xC2, 0x39, 0xB3), // Magenta
        ColorHelper.FromArgb(255, 0x49, 0x82, 0x05), // Olive
        ColorHelper.FromArgb(255, 0x7A, 0x75, 0x74), // Warm Gray
    ];

    public static readonly string[] SeriesHex =
    [
        "#0078D4",
        "#0099BC",
        "#10893E",
        "#CA5010",
        "#8764B8",
        "#C239B3",
        "#498205",
        "#7A7574",
    ];

    public static readonly Color OtherColor = ColorHelper.FromArgb(140, 0x8A, 0x88, 0x86);

    public static Color ColorAt(int index)
    {
        var i = ((index % SeriesColors.Length) + SeriesColors.Length) % SeriesColors.Length;
        return SeriesColors[i];
    }

    public static string HexAt(int index)
    {
        var i = ((index % SeriesHex.Length) + SeriesHex.Length) % SeriesHex.Length;
        return SeriesHex[i];
    }

    public static Color ResolveSystemAccentColor() => ResolveSystemAccentColor(isDark: false);

    public static Color ResolveSystemAccentColor(bool isDark)
    {
        try
        {
            if (AppThemeStore.IsManualAccent)
            {
                return AppThemeStore.GetEffectiveAccentColor(isDark);
            }

            if (Application.Current?.Resources is { } res)
            {
                var preferredKey = isDark ? "SystemAccentColorLight2" : "SystemAccentColorDark1";
                if (res.TryGetValue(preferredKey, out var pc) && pc is Color preferredCol)
                {
                    return preferredCol;
                }
                if (res.TryGetValue("SystemAccentColor", out var c) && c is Color col)
                {
                    return col;
                }
                if (res.TryGetValue("AccentFillColorDefaultBrush", out var b) && b is SolidColorBrush sb)
                {
                    return sb.Color;
                }
            }
        }
        catch { }

        return AppThemeStore.GetEffectiveAccentColor(isDark);
    }

    public static Color HeatLevelColor(byte level, bool isDark)
    {
        if (level == 0)
        {
            return isDark
                ? ColorHelper.FromArgb(22, 255, 255, 255)
                : ColorHelper.FromArgb(14, 0, 0, 0);
        }

        var accent = ResolveSystemAccentColor(isDark);
        byte alpha = level switch
        {
            1 => 68,
            2 => 132,
            3 => 196,
            _ => 255,
        };
        return ColorHelper.FromArgb(alpha, accent.R, accent.G, accent.B);
    }

    /// <summary>
    /// 将半透明前景（如热力色阶）按标准 Source-Over 预合成到不透明基底色上，
    /// 避免背后 Mica/Acrylic 壁纸杂色透底，并确保后续 WCAG 对比度计算精确。
    /// </summary>
    public static Color CompositeOver(Color fg, Color opaqueBg)
    {
        if (fg.A == 255) return ColorHelper.FromArgb(255, fg.R, fg.G, fg.B);
        if (fg.A == 0) return ColorHelper.FromArgb(255, opaqueBg.R, opaqueBg.G, opaqueBg.B);
        var a = fg.A / 255.0;
        var inv = 1.0 - a;
        return ColorHelper.FromArgb(
            255,
            (byte)Math.Clamp((int)Math.Round(fg.R * a + opaqueBg.R * inv), 0, 255),
            (byte)Math.Clamp((int)Math.Round(fg.G * a + opaqueBg.G * inv), 0, 255),
            (byte)Math.Clamp((int)Math.Round(fg.B * a + opaqueBg.B * inv), 0, 255));
    }

    /// <summary>
    /// 卡片内热力图（如月度日历热力图）的不透明基底色，与 DESIGN.md bg-card / bg-card-dark 对齐。
    /// </summary>
    public static Color HeatCardBaseColor(bool isDark) =>
        isDark ? ColorHelper.FromArgb(0xFF, 0x2B, 0x2B, 0x2B) : Colors.White;

    /// <summary>
    /// 计算热力格子的不透明预合成填充色（Level 0 返回基底色，Level 1–4 合成到基底色）。
    /// </summary>
    public static Color HeatLevelCompositedColor(byte level, bool isDark, Color opaqueBase) =>
        level == 0
            ? ColorHelper.FromArgb(255, opaqueBase.R, opaqueBase.G, opaqueBase.B)
            : CompositeOver(HeatLevelColor(level, isDark), opaqueBase);
}
