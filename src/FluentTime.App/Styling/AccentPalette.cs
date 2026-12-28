using System;
using System.Globalization;
using Microsoft.UI;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace FluentTime.App.Styling;

internal readonly record struct AccentSwatch(string Hex, string Name);

internal readonly record struct AccentColorRamp(
    Color Base,
    Color Light1,
    Color Light2,
    Color Light3,
    Color Dark1,
    Color Dark2,
    Color Dark3);

/// <summary>
/// Windows 11 官方 48 色主题色板与 Fluent 2 六档明暗强调色阶推导工具。
/// </summary>
internal static class AccentPalette
{
    public const string DefaultBlueHex = "#0078D4";

    /// <summary>
    /// 与 Windows 11「设置 → 个性化 → 颜色 → Windows 颜色」完全一致的 48 色网格（9 列 × 5 行 + 末行 3 色）。
    /// </summary>
    public static readonly AccentSwatch[] WindowsColors =
    [
        // 第 1 行：黄 / 橙 / 红橙
        new("#FFB900", "浅黄"),
        new("#FF8C00", "黄金"),
        new("#F7630C", "亮橙"),
        new("#CA5010", "深橙"),
        new("#DA3B01", "铁锈"),
        new("#EF6950", "淡铁锈"),
        new("#D13438", "砖红"),
        new("#FF4343", "适中红"),
        new("#E74856", "淡红"),

        // 第 2 行：红 / 玫瑰 / 紫红 / 蓝
        new("#E81123", "红色"),
        new("#EA005E", "亮玫瑰红"),
        new("#C30052", "玫瑰红"),
        new("#E3008C", "亮紫红"),
        new("#BF0077", "紫红"),
        new("#C239B3", "浅兰花紫"),
        new("#9A0089", "兰花紫"),
        new("#0078D7", "默认蓝"),
        new("#0063B1", "海军蓝"),

        // 第 3 行：紫影 / 鸢尾 / 青蓝
        new("#8E8CD8", "淡紫影"),
        new("#6B69D6", "暗紫影"),
        new("#8764B8", "浅鸢尾紫"),
        new("#744DA9", "鸢尾紫"),
        new("#B146C2", "浅紫红"),
        new("#881798", "紫红深"),
        new("#0099BC", "冰蓝"),
        new("#2D7D9A", "特殊蓝"),
        new("#00B7C3", "亮海泡绿"),

        // 第 4 行：海泡绿 / 薄荷 / 草绿 / 灰蓝
        new("#038387", "深海泡绿"),
        new("#00B294", "浅薄荷绿"),
        new("#018574", "深薄荷绿"),
        new("#00CC6A", "亮草绿"),
        new("#10893E", "运动绿"),
        new("#7A7574", "灰色"),
        new("#5D5A58", "深灰"),
        new("#68768A", "蓝钢灰"),
        new("#515C6B", "金属蓝"),

        // 第 5 行：苔藓 / 绿 / 灰 / 鼠尾草
        new("#567C73", "淡苔藓绿"),
        new("#486860", "苔藓绿"),
        new("#498205", "草地绿"),
        new("#107C10", "绿色"),
        new("#767676", "浅灰"),
        new("#4C4A48", "风暴灰"),
        new("#69797E", "蓝灰"),
        new("#4A5459", "深蓝灰"),
        new("#647C64", "淡鼠尾草绿"),

        // 第 6 行：鼠尾草 / 迷彩
        new("#525E54", "鼠尾草绿"),
        new("#847545", "迷彩沙漠"),
        new("#7E735F", "迷彩灰"),
    ];

    public static readonly AccentColorRamp DefaultBlueRamp = new(
        Base: ColorHelper.FromArgb(0xFF, 0x00, 0x78, 0xD4),
        Light1: ColorHelper.FromArgb(0xFF, 0x00, 0x91, 0xF8),
        Light2: ColorHelper.FromArgb(0xFF, 0x4C, 0xC2, 0xFF),
        Light3: ColorHelper.FromArgb(0xFF, 0x99, 0xEB, 0xFF),
        Dark1: ColorHelper.FromArgb(0xFF, 0x00, 0x67, 0xC0),
        Dark2: ColorHelper.FromArgb(0xFF, 0x00, 0x3E, 0x92),
        Dark3: ColorHelper.FromArgb(0xFF, 0x00, 0x1A, 0x68));

    public static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    public static string? NormalizeHex(string? raw) =>
        TryParseHex(raw, out var c) ? ToHex(c) : null;

    public static bool TryParseHex(string? raw, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var span = raw.AsSpan().Trim();
        if (span.Length > 0 && span[0] == '#')
        {
            span = span[1..];
        }

        if (span.Length != 6) return false;
        if (!byte.TryParse(span[..2], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var r)
            || !byte.TryParse(span[2..4], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var g)
            || !byte.TryParse(span[4..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
        {
            return false;
        }

        color = ColorHelper.FromArgb(0xFF, r, g, b);
        return true;
    }

    public static string GetDisplayName(string? hex)
    {
        var norm = NormalizeHex(hex);
        if (norm is null) return "自定义";
        foreach (var swatch in WindowsColors)
        {
            if (string.Equals(swatch.Hex, norm, StringComparison.OrdinalIgnoreCase))
            {
                return swatch.Name;
            }
        }
        return norm;
    }

    public static AccentColorRamp CaptureSystemRamp(UISettings? uiSettings = null)
    {
        try
        {
            var ui = uiSettings ?? new UISettings();
            var baseCol = ui.GetColorValue(UIColorType.Accent);
            var l1 = ui.GetColorValue(UIColorType.AccentLight1);
            var l2 = ui.GetColorValue(UIColorType.AccentLight2);
            var l3 = ui.GetColorValue(UIColorType.AccentLight3);
            var d1 = ui.GetColorValue(UIColorType.AccentDark1);
            var d2 = ui.GetColorValue(UIColorType.AccentDark2);
            var d3 = ui.GetColorValue(UIColorType.AccentDark3);
            return new AccentColorRamp(baseCol, l1, l2, l3, d1, d2, d3);
        }
        catch
        {
            return DefaultBlueRamp;
        }
    }

    /// <summary>
    /// 从任意基准主色按 Fluent 2 HSL 亮度阶梯派生 Light1~3 / Dark1~3 六档强调色，
    /// 保证在浅色模式（Dark1/Dark2）和深色模式（Light2/Light3）下均具备良好对比度。
    /// </summary>
    public static AccentColorRamp ComputeRamp(Color baseColor)
    {
        var opaque = ColorHelper.FromArgb(0xFF, baseColor.R, baseColor.G, baseColor.B);
        RgbToHsl(opaque, out var h, out var s, out var l);

        var l1 = Math.Clamp(l + (1.0 - l) * 0.18, l, 0.90);
        var l2 = Math.Clamp(Math.Max(l + (1.0 - l) * 0.42, 0.58), l1, 0.84);
        var l3 = Math.Clamp(Math.Max(l + (1.0 - l) * 0.65, 0.74), l2, 0.92);

        var d1 = Math.Clamp(Math.Min(l * 0.88, 0.45), 0.16, Math.Max(l, 0.16));
        var d2 = Math.Clamp(Math.Min(l * 0.68, 0.36), 0.12, d1);
        var d3 = Math.Clamp(l * 0.48, 0.08, d2);

        return new AccentColorRamp(
            Base: opaque,
            Light1: HslToRgb(h, s, l1),
            Light2: HslToRgb(h, s, l2),
            Light3: HslToRgb(h, s, l3),
            Dark1: HslToRgb(h, s, d1),
            Dark2: HslToRgb(h, s, d2),
            Dark3: HslToRgb(h, s, d3));
    }

    /// <summary>
    /// 按相对亮度计算强调色上的最佳前景色（白色或黑色），对齐 Windows 11 Fluent 2 视觉习惯：
    /// 饱和蓝/红/绿/紫等中深色使用白色前景，亮黄/浅蓝/亮青等高亮度色使用黑色前景。
    /// </summary>
    public static Color GetContrastTextColor(Color background)
    {
        var lum = RelativeLuminance(background);
        return lum <= 0.30 ? Colors.White : Colors.Black;
    }

    /// <summary>
    /// 按 WCAG 2.1 精确等对比度拐点（相对亮度 L = sqrt(0.0525) - 0.05 ≈ 0.1791）返回纯白或纯黑前景，
    /// 数学上对任意不透明背景色恒满足对比度 ≥ 4.58:1（WCAG AA），适用于多档热力图色块文字。
    /// </summary>
    public static Color GetWcagContrastTextColor(Color opaqueBackground)
    {
        var lum = RelativeLuminance(opaqueBackground);
        return lum <= 0.1791 ? Colors.White : Colors.Black;
    }

    public static Color WithAlpha(Color c, byte alpha) =>
        ColorHelper.FromArgb(alpha, c.R, c.G, c.B);

    private static double RelativeLuminance(Color c)
    {
        static double Lin(byte ch)
        {
            var s = ch / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    private static void RgbToHsl(Color c, out double h, out double s, out double l)
    {
        var r = c.R / 255.0;
        var g = c.G / 255.0;
        var b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;
        l = (max + min) * 0.5;

        if (delta < 1e-6)
        {
            h = 0;
            s = 0;
            return;
        }

        s = l > 0.5 ? delta / (2.0 - max - min) : delta / (max + min);
        if (Math.Abs(max - r) < 1e-6)
        {
            h = ((g - b) / delta) + (g < b ? 6.0 : 0.0);
        }
        else if (Math.Abs(max - g) < 1e-6)
        {
            h = ((b - r) / delta) + 2.0;
        }
        else
        {
            h = ((r - g) / delta) + 4.0;
        }

        h /= 6.0;
    }

    private static Color HslToRgb(double h, double s, double l)
    {
        if (s < 1e-6)
        {
            var v = ToByte(l);
            return ColorHelper.FromArgb(0xFF, v, v, v);
        }

        var q = l < 0.5 ? l * (1.0 + s) : l + s - l * s;
        var p = 2.0 * l - q;

        static double Hue2Rgb(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6.0) return p + (q - p) * 6.0 * t;
            if (t < 0.5) return q;
            if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6.0;
            return p;
        }

        return ColorHelper.FromArgb(
            0xFF,
            ToByte(Hue2Rgb(p, q, h + 1.0 / 3.0)),
            ToByte(Hue2Rgb(p, q, h)),
            ToByte(Hue2Rgb(p, q, h - 1.0 / 3.0)));
    }

    private static byte ToByte(double v) =>
        (byte)Math.Clamp((int)Math.Round(v * 255.0), 0, 255);
}
