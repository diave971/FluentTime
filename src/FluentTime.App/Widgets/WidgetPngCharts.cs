using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using FluentTime.App.Interop;

namespace FluentTime.App.Widgets;

/// <summary>
/// 零 WinUI/GDI+ 依赖、纯托管 Native AOT 安全的微型 PNG 渲染器：
/// 为 Adaptive Cards 生成像素对齐的 Fluent 2 色点、占比条与 7 日趋势柱图（data:image/png;base64,...），
/// 规避 SVG 宿主字体差异与安全拦截，并严格遵循 DESIGN.md Light/Dark 色板。
/// </summary>
internal static class WidgetPngCharts
{
    private readonly record struct Rgba(byte R, byte G, byte B, byte A = 255);

    // 与 DataVizPalette.SeriesColors 一致的 8 种无障碍序列色
    private static readonly Rgba[] SeriesColors =
    [
        new(0x00, 0x78, 0xD4), // Fluent Blue
        new(0x00, 0x99, 0xBC), // Teal
        new(0x10, 0x89, 0x3E), // Green
        new(0xCA, 0x50, 0x10), // Orange
        new(0x87, 0x64, 0xB8), // Purple
        new(0xC2, 0x39, 0xB3), // Magenta
        new(0x49, 0x82, 0x05), // Olive
        new(0x7A, 0x75, 0x74), // Warm Gray
    ];

    // DESIGN.md Fluent 2 Accent & Neutral Track/Bar 色值
    private static readonly Rgba AccentLight = new(0x00, 0x67, 0xC0);
    private static readonly Rgba AccentDark = new(0x4C, 0xC2, 0xFF);
    private static readonly Rgba TrackLight = new(0x00, 0x00, 0x00, 0x18);
    private static readonly Rgba TrackDark = new(0xFF, 0xFF, 0xFF, 0x22);
    private static readonly Rgba BarInactiveLight = new(0x00, 0x67, 0xC0, 0x52);
    private static readonly Rgba BarInactiveDark = new(0x4C, 0xC2, 0xFF, 0x5C);
    private static readonly Rgba BaselineLight = new(0x00, 0x00, 0x00, 0x1C);
    private static readonly Rgba BaselineDark = new(0xFF, 0xFF, 0xFF, 0x24);

    // 注意：CrcTable 必须在 DotCache 之前初始化，因为 BuildDotCache() 会立即调用 ComputeCrc32()
    private static readonly uint[] CrcTable = BuildCrcTable();
    private static readonly string[] DotCache = BuildDotCache();

    public static string GetColorDotDataUri(int colorIndex)
    {
        var idx = ((colorIndex % DotCache.Length) + DotCache.Length) % DotCache.Length;
        return DotCache[idx];
    }

    public static string CreateProgressBarDataUri(double share, int colorIndex, bool isDark)
    {
        const int width = 96;
        const int height = 10;
        var pixels = new byte[width * height * 4];

        var track = isDark ? TrackDark : TrackLight;
        FillRoundedRect(pixels, width, height, 0, 1, width, height - 2, 4.0, track);

        var clamped = Math.Clamp(share, 0.0, 1.0);
        if (clamped > 0.0)
        {
            var fillWidth = Math.Max(8, (int)Math.Round(width * clamped));
            var fill = SeriesColorAt(colorIndex);
            FillRoundedRect(pixels, width, height, 0, 1, fillWidth, height - 2, 4.0, fill);
        }

        return EncodePngDataUri(pixels, width, height);
    }

    public static string CreateTrend7dDataUri(IReadOnlyList<WidgetTrendDayDto> days, bool isDark)
    {
        const int width = 280;
        const int height = 64;
        const int topPad = 6;
        const int bottomPad = 4;
        const int baselineY = height - bottomPad;
        const int maxBarH = baselineY - topPad;

        var pixels = new byte[width * height * 4];

        // 1px 细腻基线
        var baseline = isDark ? BaselineDark : BaselineLight;
        FillRect(pixels, width, height, 4, baselineY, width - 8, 1, baseline);

        var count = Math.Min(7, days.Count);
        if (count == 0)
        {
            return EncodePngDataUri(pixels, width, height);
        }

        var slotWidth = (double)width / count;
        var barWidth = 18;
        var todayColor = isDark ? AccentDark : AccentLight;
        var normalColor = isDark ? BarInactiveDark : BarInactiveLight;
        var emptyStubColor = isDark ? TrackDark : TrackLight;

        for (var i = 0; i < count; i++)
        {
            var day = days[i];
            var centerX = slotWidth * (i + 0.5);
            var barX = (int)Math.Round(centerX - barWidth * 0.5);

            if (day.Secs <= 0)
            {
                FillRoundedTopRect(pixels, width, height, barX, baselineY - 4, barWidth, 4, 2.0, emptyStubColor);
                continue;
            }

            var ratio = Math.Clamp(day.Ratio, 0.0, 1.0);
            var barH = Math.Max(6, (int)Math.Round(maxBarH * ratio));
            var barY = baselineY - barH;
            var color = day.IsToday ? todayColor : normalColor;
            FillRoundedTopRect(pixels, width, height, barX, barY, barWidth, barH, 4.0, color);
        }

        return EncodePngDataUri(pixels, width, height);
    }

    private static string[] BuildDotCache()
    {
        var arr = new string[SeriesColors.Length];
        const int size = 16;
        const double center = (size - 1) * 0.5;
        const double radius = 6.2;

        for (var i = 0; i < SeriesColors.Length; i++)
        {
            var pixels = new byte[size * size * 4];
            var col = SeriesColors[i];
            for (var y = 0; y < size; y++)
            {
                for (var x = 0; x < size; x++)
                {
                    var dx = x - center;
                    var dy = y - center;
                    var dist = Math.Sqrt(dx * dx + dy * dy);
                    var cov = Math.Clamp(radius + 0.5 - dist, 0.0, 1.0);
                    if (cov > 0.0)
                    {
                        var a = (byte)Math.Round(col.A * cov);
                        BlendPixel(pixels, size, x, y, new Rgba(col.R, col.G, col.B, a));
                    }
                }
            }
            arr[i] = EncodePngDataUri(pixels, size, size);
        }
        return arr;
    }

    private static Rgba SeriesColorAt(int index)
    {
        var i = ((index % SeriesColors.Length) + SeriesColors.Length) % SeriesColors.Length;
        return SeriesColors[i];
    }

    private static void FillRect(byte[] pixels, int w, int h, int rx, int ry, int rw, int rh, Rgba col)
    {
        var x0 = Math.Max(0, rx);
        var y0 = Math.Max(0, ry);
        var x1 = Math.Min(w, rx + rw);
        var y1 = Math.Min(h, ry + rh);
        for (var y = y0; y < y1; y++)
        {
            for (var x = x0; x < x1; x++)
            {
                BlendPixel(pixels, w, x, y, col);
            }
        }
    }

    private static void FillRoundedRect(byte[] pixels, int w, int h, int rx, int ry, int rw, int rh, double radius, Rgba col)
    {
        var r = Math.Min(radius, Math.Min(rw, rh) * 0.5);
        var x0 = Math.Max(0, rx);
        var y0 = Math.Max(0, ry);
        var x1 = Math.Min(w, rx + rw);
        var y1 = Math.Min(h, ry + rh);

        for (var y = y0; y < y1; y++)
        {
            for (var x = x0; x < x1; x++)
            {
                var px = x + 0.5;
                var py = y + 0.5;
                var cx = Math.Clamp(px, rx + r, rx + rw - r);
                var cy = Math.Clamp(py, ry + r, ry + rh - r);
                var dx = px - cx;
                var dy = py - cy;
                var dist = Math.Sqrt(dx * dx + dy * dy);
                var cov = Math.Clamp(r + 0.5 - dist, 0.0, 1.0);
                if (cov > 0.0)
                {
                    var a = (byte)Math.Round(col.A * cov);
                    BlendPixel(pixels, w, x, y, new Rgba(col.R, col.G, col.B, a));
                }
            }
        }
    }

    private static void FillRoundedTopRect(byte[] pixels, int w, int h, int rx, int ry, int rw, int rh, double radius, Rgba col)
    {
        var r = Math.Min(radius, Math.Min(rw * 0.5, rh));
        var x0 = Math.Max(0, rx);
        var y0 = Math.Max(0, ry);
        var x1 = Math.Min(w, rx + rw);
        var y1 = Math.Min(h, ry + rh);

        for (var y = y0; y < y1; y++)
        {
            for (var x = x0; x < x1; x++)
            {
                var px = x + 0.5;
                var py = y + 0.5;
                double cov = 1.0;
                if (py < ry + r)
                {
                    var cx = Math.Clamp(px, rx + r, rx + rw - r);
                    var cy = ry + r;
                    var dx = px - cx;
                    var dy = py - cy;
                    var dist = Math.Sqrt(dx * dx + dy * dy);
                    cov = Math.Clamp(r + 0.5 - dist, 0.0, 1.0);
                }

                if (cov > 0.0)
                {
                    var a = (byte)Math.Round(col.A * cov);
                    BlendPixel(pixels, w, x, y, new Rgba(col.R, col.G, col.B, a));
                }
            }
        }
    }

    private static void BlendPixel(byte[] pixels, int width, int x, int y, Rgba src)
    {
        if (src.A == 0) return;
        var idx = (y * width + x) * 4;
        var sa = src.A / 255.0;
        var da = pixels[idx + 3] / 255.0;
        var outA = sa + da * (1.0 - sa);
        if (outA <= 0.0) return;

        var outR = (src.R * sa + pixels[idx] * da * (1.0 - sa)) / outA;
        var outG = (src.G * sa + pixels[idx + 1] * da * (1.0 - sa)) / outA;
        var outB = (src.B * sa + pixels[idx + 2] * da * (1.0 - sa)) / outA;

        pixels[idx] = (byte)Math.Clamp((int)Math.Round(outR), 0, 255);
        pixels[idx + 1] = (byte)Math.Clamp((int)Math.Round(outG), 0, 255);
        pixels[idx + 2] = (byte)Math.Clamp((int)Math.Round(outB), 0, 255);
        pixels[idx + 3] = (byte)Math.Clamp((int)Math.Round(outA * 255.0), 0, 255);
    }

    private static string EncodePngDataUri(byte[] rgba, int width, int height)
    {
        using var ms = new MemoryStream(512);
        // PNG Signature
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        // IHDR
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        ihdr[10] = 0; // compression
        ihdr[11] = 0; // filter
        ihdr[12] = 0; // interlace
        WriteChunk(ms, "IHDR"u8, ihdr);

        // IDAT (zlib compressed scanlines with filter byte 0)
        using var idatStream = new MemoryStream(256);
        using (var zlib = new ZLibStream(idatStream, CompressionLevel.Optimal, leaveOpen: true))
        {
            var stride = width * 4;
            for (var y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(rgba, y * stride, stride);
            }
        }
        WriteChunk(ms, "IDAT"u8, idatStream.ToArray());

        // IEND
        WriteChunk(ms, "IEND"u8, ReadOnlySpan<byte>.Empty);

        return "data:image/png;base64," + Convert.ToBase64String(ms.GetBuffer(), 0, (int)ms.Length);
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBytes, data.Length);
        output.Write(lenBytes);
        output.Write(type);
        output.Write(data);

        var crc = ComputeCrc32(type, data);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        output.Write(crcBytes);
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }
            table[n] = c;
        }
        return table;
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in type)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        foreach (var b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        return crc ^ 0xFFFFFFFFu;
    }
}
