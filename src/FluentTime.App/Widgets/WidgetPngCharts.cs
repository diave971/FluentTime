using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using FluentTime.App.Interop;

namespace FluentTime.App.Widgets;

/// <summary>
/// 零 WinUI/Win2D/GDI+ 依赖、100% 纯托管 Native AOT 安全的 2x 超采样抗锯齿 PNG 渲染器与有界应用图标缓存：
/// 为 Windows 11 4 款正交小组件（FluentTimeRing / FluentTimeBars / FluentTimeTrends / FluentTimeInput）
/// 生成像素级对齐的圆环图、小时分类堆叠柱状图、7 日均值虚线趋势图、28 日热力图、24h 按键分布图、
/// 61 键 ANSI 键位热力图及分段比例条（data:image/png;base64,...），严格遵循 DESIGN.md Fluent 2 Light/Dark 色板。
/// </summary>
internal static class WidgetPngCharts
{
    private readonly record struct Rgba(byte R, byte G, byte B, byte A = 255);

    private const int MaxIconCacheEntries = 128;
    private const int MaxIconFileBytes = 32 * 1024;

    // 与 DataVizPalette.SeriesColors 一致的 8 种无障碍序列色
    private static readonly Rgba[] SeriesColors =
    [
        new(0x00, 0x78, 0xD4), // 0: Fluent Blue (Dev)
        new(0x00, 0x99, 0xBC), // 1: Teal (Browser)
        new(0x10, 0x89, 0x3E), // 2: Green (Productivity)
        new(0xCA, 0x50, 0x10), // 3: Orange (Communication)
        new(0x87, 0x64, 0xB8), // 4: Purple (Media)
        new(0xC2, 0x39, 0xB3), // 5: Magenta
        new(0x49, 0x82, 0x05), // 6: Olive
        new(0x7A, 0x75, 0x74), // 7: Warm Gray (Other)
    ];

    // 61 键 60% ANSI 键盘每行精确 15.00u（60 个 0.25u 四分之一键宽单位）
    private static readonly int[][] AnsiRowQuarterUnits =
    [
        [4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 8],      // Row 0 (14): 13×1u + 2u = 15.00u
        [6, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 6],      // Row 1 (14): 1.5u + 12×1u + 1.5u = 15.00u
        [7, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 9],         // Row 2 (13): 1.75u + 11×1u + 2.25u = 15.00u
        [9, 4, 4, 4, 4, 4, 4, 4, 4, 4, 4, 11],           // Row 3 (12): 2.25u + 10×1u + 2.75u = 15.00u
        [5, 5, 5, 25, 5, 5, 5, 5],                       // Row 4 (8):  3×1.25u + 6.25u + 4×1.25u = 15.00u
    ];

    // DESIGN.md Fluent 2 Accent & Neutral Track/Grid 色值
    private static readonly Rgba AccentLight = new(0x00, 0x67, 0xC0);
    private static readonly Rgba AccentDark = new(0x4C, 0xC2, 0xFF);
    private static readonly Rgba TrackLight = new(0x00, 0x00, 0x00, 0x16);
    private static readonly Rgba TrackDark = new(0xFF, 0xFF, 0xFF, 0x20);
    private static readonly Rgba BarInactiveLight = new(0x00, 0x67, 0xC0, 0x58);
    private static readonly Rgba BarInactiveDark = new(0x4C, 0xC2, 0xFF, 0x62);
    private static readonly Rgba SoftAccentLight = new(0x00, 0x67, 0xC0, 0x7E);
    private static readonly Rgba SoftAccentDark = new(0x4C, 0xC2, 0xFF, 0x8A);
    private static readonly Rgba BaselineLight = new(0x00, 0x00, 0x00, 0x20);
    private static readonly Rgba BaselineDark = new(0xFF, 0xFF, 0xFF, 0x28);
    private static readonly Rgba GridLineLight = new(0x00, 0x00, 0x00, 0x12);
    private static readonly Rgba GridLineDark = new(0xFF, 0xFF, 0xFF, 0x18);
    private static readonly Rgba AvgDashLight = new(0x00, 0x3E, 0x92, 0x88);
    private static readonly Rgba AvgDashDark = new(0x99, 0xEB, 0xFF, 0x90);
    private static readonly Rgba TodayOutlineLight = new(0x00, 0x3E, 0x92, 0xDC);
    private static readonly Rgba TodayOutlineDark = new(0xFF, 0xFF, 0xFF, 0xE0);

    // 注意：CrcTable 必须在任何静态 PNG 缓存之前初始化
    private static readonly uint[] CrcTable = BuildCrcTable();
    public static readonly string Transparent1x1DataUri = EncodePngDataUri(new byte[4], 1, 1);
    private static readonly string[] DotCache = BuildDotCache();
    private static readonly string[] FallbackIconCache = BuildFallbackIconCache();

    private static readonly Lock IconCacheGate = new();
    private static readonly Dictionary<string, string> IconDataUriCache = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Queue<string> IconCacheOrder = new();

    public static string GetColorDotDataUri(int colorIndex)
    {
        var idx = ((colorIndex % DotCache.Length) + DotCache.Length) % DotCache.Length;
        return DotCache[idx];
    }

    /// <summary>
    /// 线程安全有界应用图标缓存（&lt;= 128 条）：读取 &lt;= 32 KB 的本地缓存 PNG 转 Data URI，
    /// 缺失或异常时回退到预生成的 24x24 Fluent 圆角色块 PNG，绝不返回空字符串。
    /// </summary>
    public static string GetAppIconDataUri(string? iconPath, int colorIndex)
    {
        var fallbackIdx = ((colorIndex % FallbackIconCache.Length) + FallbackIconCache.Length) % FallbackIconCache.Length;
        var fallback = FallbackIconCache[fallbackIdx];

        if (string.IsNullOrWhiteSpace(iconPath))
        {
            return fallback;
        }

        var normalizedPath = iconPath.Trim();
        lock (IconCacheGate)
        {
            if (IconDataUriCache.TryGetValue(normalizedPath, out var cached))
            {
                return cached;
            }
        }

        try
        {
            var info = new FileInfo(normalizedPath);
            if (!info.Exists || info.Length is < 16 or > MaxIconFileBytes)
            {
                return fallback;
            }

            var bytes = File.ReadAllBytes(normalizedPath);
            if (bytes.Length is < 16 or > MaxIconFileBytes ||
                bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47)
            {
                return fallback;
            }

            var dataUri = "data:image/png;base64," + Convert.ToBase64String(bytes);
            lock (IconCacheGate)
            {
                if (!IconDataUriCache.ContainsKey(normalizedPath))
                {
                    while (IconDataUriCache.Count >= MaxIconCacheEntries && IconCacheOrder.Count > 0)
                    {
                        var evicted = IconCacheOrder.Dequeue();
                        IconDataUriCache.Remove(evicted);
                    }
                    IconDataUriCache[normalizedPath] = dataUri;
                    IconCacheOrder.Enqueue(normalizedPath);
                }
            }
            return dataUri;
        }
        catch
        {
            return fallback;
        }
    }

    /// <summary>
    /// 2x SDF 数学纯同心圆环图（outerR / innerR 精确同心圆）+ 均匀 2.2px 逻辑平行径向切缝（仅 categories &gt; 1 时切割；总时长为 0 时绘制柔和底环）。
    /// </summary>
    public static string CreateDonutDataUri(
        IReadOnlyList<WidgetCategoryRowDto> categories,
        int diameterPx,
        int thicknessPx,
        bool isDark)
    {
        var logicalD = Math.Clamp(diameterPx, 32, 240);
        var logicalT = Math.Clamp(thicknessPx, 6, logicalD / 2 - 4);
        var w = logicalD * 2;
        var h = logicalD * 2;
        var pixels = new byte[w * h * 4];

        var cx = w * 0.5;
        var cy = h * 0.5;
        var outerR = w * 0.5 - 2.0;
        var innerR = Math.Max(6.0, outerR - logicalT * 2.0);

        // 收集活跃分类（secs > 0）
        var activeCount = 0;
        long totalSecs = 0;
        for (var i = 0; i < categories.Count; i++)
        {
            if (categories[i].Secs > 0)
            {
                activeCount++;
                totalSecs += categories[i].Secs;
            }
        }

        // 无数据时仅绘制柔和底环
        if (activeCount == 0 || totalSecs <= 0)
        {
            var track = isDark ? TrackDark : TrackLight;
            for (var y = 0; y < h; y++)
            {
                var dy = (y + 0.5) - cy;
                for (var x = 0; x < w; x++)
                {
                    var dx = (x + 0.5) - cx;
                    var r = Math.Sqrt(dx * dx + dy * dy);
                    var ringCov = Math.Clamp(outerR + 0.5 - r, 0.0, 1.0) * Math.Clamp(r - innerR + 0.5, 0.0, 1.0);
                    if (ringCov > 0.0)
                    {
                        var a = (byte)Math.Round(track.A * ringCov);
                        BlendPixel(pixels, w, x, y, new Rgba(track.R, track.G, track.B, a));
                    }
                }
            }
            return EncodePngDataUri(pixels, w, h);
        }

        // 单一分类时绘制完整纯色同心圆环（无径向切口）
        if (activeCount == 1)
        {
            Rgba singleCol = SeriesColors[0];
            for (var i = 0; i < categories.Count; i++)
            {
                if (categories[i].Secs > 0)
                {
                    singleCol = SeriesColorAt(categories[i].ColorIndex);
                    break;
                }
            }

            for (var y = 0; y < h; y++)
            {
                var dy = (y + 0.5) - cy;
                for (var x = 0; x < w; x++)
                {
                    var dx = (x + 0.5) - cx;
                    var r = Math.Sqrt(dx * dx + dy * dy);
                    var ringCov = Math.Clamp(outerR + 0.5 - r, 0.0, 1.0) * Math.Clamp(r - innerR + 0.5, 0.0, 1.0);
                    if (ringCov > 0.0)
                    {
                        var a = (byte)Math.Round(255.0 * ringCov);
                        BlendPixel(pixels, w, x, y, new Rgba(singleCol.R, singleCol.G, singleCol.B, a));
                    }
                }
            }
            return EncodePngDataUri(pixels, w, h);
        }

        // 多分类：保证极小切片在 innerR 处仍具备清晰可见弧宽（不被 2.2px 平行切缝吞没）
        var sliceColors = new Rgba[activeCount];
        var rawAngles = new double[activeCount];
        var idx = 0;
        const double twoPi = Math.PI * 2.0;
        for (var i = 0; i < categories.Count; i++)
        {
            var c = categories[i];
            if (c.Secs <= 0) continue;
            sliceColors[idx] = SeriesColorAt(c.ColorIndex);
            rawAngles[idx] = (c.Secs / (double)totalSecs) * twoPi;
            idx++;
        }

        // 2x 坐标系下切缝总宽 = 4.4px（逻辑 2.2px），设定最小扇区角使 innerR 处至少保留约 5px 实心弧段
        const double halfGap2x = 2.2;
        var minSpanRad = Math.Min(twoPi / (activeCount * 1.5), 9.4 / innerR);
        double deficit = 0.0;
        double surplusTotal = 0.0;
        for (var i = 0; i < activeCount; i++)
        {
            if (rawAngles[i] < minSpanRad)
            {
                deficit += minSpanRad - rawAngles[i];
                rawAngles[i] = minSpanRad;
            }
            else
            {
                surplusTotal += rawAngles[i] - minSpanRad;
            }
        }

        if (deficit > 0.0 && surplusTotal > 0.0)
        {
            for (var i = 0; i < activeCount; i++)
            {
                var extra = rawAngles[i] - minSpanRad;
                if (extra > 0.0)
                {
                    rawAngles[i] -= deficit * (extra / surplusTotal);
                }
            }
        }

        var bounds = new double[activeCount + 1];
        var rayUx = new double[activeCount];
        var rayUy = new double[activeCount];
        bounds[0] = 0.0;
        for (var i = 0; i < activeCount; i++)
        {
            rayUx[i] = Math.Sin(bounds[i]);
            rayUy[i] = -Math.Cos(bounds[i]);
            bounds[i + 1] = i == activeCount - 1 ? twoPi : bounds[i] + rawAngles[i];
        }

        for (var y = 0; y < h; y++)
        {
            var dy = (y + 0.5) - cy;
            for (var x = 0; x < w; x++)
            {
                var dx = (x + 0.5) - cx;
                var r = Math.Sqrt(dx * dx + dy * dy);
                var ringCov = Math.Clamp(outerR + 0.5 - r, 0.0, 1.0) * Math.Clamp(r - innerR + 0.5, 0.0, 1.0);
                if (ringCov <= 0.0)
                {
                    continue;
                }

                // 平行径向切缝透明遮罩：计算像素点到各条分界射线 { t*(ux, uy) | t >= 0 } 的精确欧氏距离
                var cutCov = 1.0;
                for (var b = 0; b < activeCount; b++)
                {
                    var proj = dx * rayUx[b] + dy * rayUy[b];
                    if (proj <= 0.0)
                    {
                        continue;
                    }

                    var perp = Math.Abs(-dx * rayUy[b] + dy * rayUx[b]);
                    if (perp < halfGap2x + 0.5)
                    {
                        var cCov = Math.Clamp(perp - halfGap2x + 0.5, 0.0, 1.0);
                        if (cCov < cutCov)
                        {
                            cutCov = cCov;
                            if (cutCov <= 0.0) break;
                        }
                    }
                }

                var finalCov = ringCov * cutCov;
                if (finalCov <= 0.0)
                {
                    continue;
                }

                var angle = Math.Atan2(dy, dx) + Math.PI * 0.5;
                if (angle < 0.0) angle += twoPi;
                if (angle >= twoPi) angle -= twoPi;

                var sliceIdx = activeCount - 1;
                for (var s = 0; s < activeCount; s++)
                {
                    if (angle >= bounds[s] && angle < bounds[s + 1])
                    {
                        sliceIdx = s;
                        break;
                    }
                }

                var col = sliceColors[sliceIdx];
                var alpha = (byte)Math.Round(255.0 * finalCov);
                BlendPixel(pixels, w, x, y, new Rgba(col.R, col.G, col.B, alpha));
            }
        }

        return EncodePngDataUri(pixels, w, h);
    }

    /// <summary>
    /// 2x 整数像素对齐的小时分类堆叠柱状图：
    /// slotW / barW 严格取整数，采用单一外层圆顶轮廓遮罩（垂直边缘 100% 笔直，多色接缝处零双抗锯齿凹口），
    /// 配合 60m / 30m / 0m 细腻水平参考线与每 6 小时垂直虚线刻度。
    /// </summary>
    public static string CreateHourlyStackedDataUri(
        IReadOnlyList<WidgetHourlySlotDto> hourlyBars,
        int startHour,
        int hourCount,
        int width,
        int height,
        bool isDark)
    {
        var count = Math.Clamp(hourCount, 1, 24);
        var firstHour = Math.Clamp(startHour, 0, 24 - count);
        var pw = Math.Max(64, width * 2);
        var ph = Math.Max(32, height * 2);
        var pixels = new byte[pw * ph * 4];

        const int topPad = 6;
        const int bottomPad = 4;
        var topY = topPad;
        var baselineY = ph - bottomPad;
        var maxBarH = Math.Max(16, baselineY - topY);
        var midY = topY + maxBarH / 2;

        var slotW = Math.Max(6, pw / count);
        var totalChartW = slotW * count;
        var chartOriginX = (pw - totalChartW) / 2;

        var barW = Math.Max(4, (int)Math.Round(slotW * 0.64));
        if (((slotW - barW) & 1) != 0 && barW > 4)
        {
            barW--;
        }
        var barOffset = (slotW - barW) / 2;

        var gridCol = isDark ? GridLineDark : GridLineLight;
        var baseCol = isDark ? BaselineDark : BaselineLight;

        // 水平参考线：60m（顶线）、30m（中线）、0m（基线）
        FillRect(pixels, pw, ph, chartOriginX, topY, totalChartW, 2, gridCol);
        DrawHorizontalDashedLine(pixels, pw, ph, chartOriginX, chartOriginX + totalChartW, midY, 2, 6, 6, gridCol);
        FillRect(pixels, pw, ph, chartOriginX, baselineY, totalChartW, 2, baseCol);

        // 每 6 小时垂直虚线刻度线
        for (var i = 0; i <= count; i++)
        {
            var clockHour = firstHour + i;
            if (clockHour % 6 == 0)
            {
                var tickX = Math.Min(pw - 2, chartOriginX + i * slotW);
                DrawVerticalDashedLine(pixels, pw, ph, tickX, topY, baselineY, 2, 5, 5, gridCol);
            }
        }

        // 按小时索引快速查找
        Span<int> hourToSlotIdx = stackalloc int[24];
        hourToSlotIdx.Fill(-1);
        for (var i = 0; i < hourlyBars.Count; i++)
        {
            var h = hourlyBars[i].Hour;
            if ((uint)h < 24u)
            {
                hourToSlotIdx[h] = i;
            }
        }

        const double topRadius = 5.0; // 2x 坐标系下 5px = 逻辑 2.5px 圆润顶部

        for (var i = 0; i < count; i++)
        {
            var h = firstHour + i;
            var dtoIdx = hourToSlotIdx[h];
            if (dtoIdx < 0)
            {
                continue;
            }

            var slot = hourlyBars[dtoIdx];
            long segTotal = 0;
            var activeSegCount = 0;
            for (var s = 0; s < slot.Segments.Count; s++)
            {
                if (slot.Segments[s].Secs > 0)
                {
                    segTotal += slot.Segments[s].Secs;
                    activeSegCount++;
                }
            }

            var effectiveSecs = Math.Clamp(slot.TotalSecs > 0 ? slot.TotalSecs : segTotal, 0L, 3600L);
            if (effectiveSecs <= 0)
            {
                continue;
            }

            var barH = Math.Max(6, (int)Math.Round(maxBarH * (effectiveSecs / 3600.0)));
            var barTopY = baselineY - barH;
            var barX = chartOriginX + i * slotW + barOffset;

            // 预计算该柱每一整数行 y 对应的精确分类色（自底向上无缝拼接，零空隙、零重叠）
            if (activeSegCount <= 1 || segTotal <= 0)
            {
                var singleColor = SeriesColors[0];
                for (var s = 0; s < slot.Segments.Count; s++)
                {
                    if (slot.Segments[s].Secs > 0)
                    {
                        singleColor = SeriesColorAt(slot.Segments[s].ColorIndex);
                        break;
                    }
                }
                FillRoundedTopRect(pixels, pw, ph, barX, barTopY, barW, barH, topRadius, singleColor);
                continue;
            }

            var rowColors = new Rgba[barH];
            long cumSecs = 0;
            var prevY = baselineY;
            var seenActive = 0;
            for (var s = 0; s < slot.Segments.Count; s++)
            {
                var seg = slot.Segments[s];
                if (seg.Secs <= 0) continue;

                seenActive++;
                cumSecs += seg.Secs;
                var nextY = seenActive == activeSegCount
                    ? barTopY
                    : Math.Clamp(baselineY - (int)Math.Round(barH * (cumSecs / (double)segTotal)), barTopY, prevY);

                var segCol = SeriesColorAt(seg.ColorIndex);
                for (var y = nextY; y < prevY; y++)
                {
                    rowColors[y - barTopY] = segCol;
                }
                prevY = nextY;
            }

            // 如果因四舍五入顶部仍有未覆盖行，补齐顶段颜色
            if (prevY > barTopY)
            {
                var topCol = rowColors[prevY - barTopY < barH ? prevY - barTopY : 0];
                for (var y = barTopY; y < prevY; y++)
                {
                    rowColors[y - barTopY] = topCol;
                }
            }

            // 统一外层圆顶轮廓遮罩一次性光栅化整根堆叠柱：内部接缝行 cov 恒为 1.0，彻底杜绝双 AA 凹口！
            var r = Math.Min(topRadius, Math.Min(barW * 0.5, barH));
            for (var y = barTopY; y < baselineY; y++)
            {
                var rowCol = rowColors[y - barTopY];
                var py = y + 0.5;
                var inCap = py < barTopY + r;

                for (var x = barX; x < barX + barW; x++)
                {
                    double cov = 1.0;
                    if (inCap)
                    {
                        var px = x + 0.5;
                        var cx = Math.Clamp(px, barX + r, barX + barW - r);
                        var cy = barTopY + r;
                        var dx = px - cx;
                        var dy = py - cy;
                        cov = Math.Clamp(r + 0.5 - Math.Sqrt(dx * dx + dy * dy), 0.0, 1.0);
                    }

                    if (cov > 0.0)
                    {
                        var a = (byte)Math.Round(rowCol.A * cov);
                        BlendPixel(pixels, pw, x, y, new Rgba(rowCol.R, rowCol.G, rowCol.B, a));
                    }
                }
            }
        }

        return EncodePngDataUri(pixels, pw, ph);
    }

    /// <summary>
    /// 2x 整数像素对齐的近 7 日圆顶柱状图 + 柔和水平均值虚线参考线（avgRatio）。
    /// </summary>
    public static string CreateTrend7dDataUri(
        IReadOnlyList<WidgetTrendDayDto> days,
        double avgRatio,
        int width,
        int height,
        bool isDark)
    {
        var pw = Math.Max(140, width * 2);
        var ph = Math.Max(48, height * 2);
        var pixels = new byte[pw * ph * 4];

        const int topPad = 10;
        const int bottomPad = 6;
        var baselineY = ph - bottomPad;
        var maxBarH = Math.Max(16, baselineY - topPad);

        var count = days.Count > 0 ? Math.Min(7, days.Count) : 7;
        var slotW = pw / count;
        var totalW = slotW * count;
        var originX = (pw - totalW) / 2;

        var baseline = isDark ? BaselineDark : BaselineLight;
        FillRect(pixels, pw, ph, originX + 4, baselineY, totalW - 8, 2, baseline);

        var barW = Math.Clamp((int)Math.Round(slotW * 0.48), 14, 44);
        if (((slotW - barW) & 1) != 0)
        {
            barW--;
        }
        var barOffset = (slotW - barW) / 2;

        var todayColor = isDark ? AccentDark : AccentLight;
        var normalColor = isDark ? BarInactiveDark : BarInactiveLight;
        var emptyStubColor = isDark ? TrackDark : TrackLight;

        for (var i = 0; i < count; i++)
        {
            var barX = originX + i * slotW + barOffset;
            if (i >= days.Count || days[i].Secs <= 0)
            {
                FillRoundedTopRect(pixels, pw, ph, barX, baselineY - 6, barW, 6, 3.0, emptyStubColor);
                continue;
            }

            var day = days[i];
            var ratio = Math.Clamp(day.Ratio, 0.0, 1.0);
            var barH = Math.Max(10, (int)Math.Round(maxBarH * ratio));
            var barY = baselineY - barH;
            var color = day.IsToday ? todayColor : normalColor;
            FillRoundedTopRect(pixels, pw, ph, barX, barY, barW, barH, 7.0, color);
        }

        var clampedAvg = Math.Clamp(avgRatio, 0.0, 1.0);
        if (clampedAvg > 0.02)
        {
            var avgY = Math.Clamp(baselineY - (int)Math.Round(maxBarH * clampedAvg), topPad, baselineY - 4);
            var dashCol = isDark ? AvgDashDark : AvgDashLight;
            DrawHorizontalDashedLine(pixels, pw, ph, originX + 4, originX + totalW - 4, avgY, 2, 10, 6, dashCol);
        }

        return EncodePngDataUri(pixels, pw, ph);
    }

    /// <summary>
    /// 2x 28 日 4x7 活跃热力图（rx=3 逻辑圆角，5 档 Fluent 强调色热力等级 0..4，今日高亮描边，未来日期 level &lt; 0 极细轮廓）。
    /// </summary>
    public static string CreateHeatmap28dDataUri(
        IReadOnlyList<WidgetHeatRowDto> heatmapRows,
        int width,
        int height,
        bool isDark)
    {
        const int rows = 4;
        const int cols = 7;
        var pw = Math.Max(140, width * 2);
        var ph = Math.Max(48, height * 2);
        var pixels = new byte[pw * ph * 4];

        const int pad = 4;
        const int gap = 6; // 2x 坐标系下 6px = 逻辑 3px 间距
        var cellW = Math.Max(12, (pw - pad * 2 - gap * (cols - 1)) / cols);
        var cellH = Math.Max(8, (ph - pad * 2 - gap * (rows - 1)) / rows);
        var totalW = cellW * cols + gap * (cols - 1);
        var totalH = cellH * rows + gap * (rows - 1);
        var originX = (pw - totalW) / 2;
        var originY = (ph - totalH) / 2;

        const double radius2x = 6.0; // 逻辑 rx = 3px
        var futureStroke = isDark ? new Rgba(0xFF, 0xFF, 0xFF, 0x1A) : new Rgba(0x00, 0x00, 0x00, 0x16);
        var todayStroke = isDark ? TodayOutlineDark : TodayOutlineLight;

        for (var r = 0; r < rows; r++)
        {
            var rowDto = r < heatmapRows.Count ? heatmapRows[r] : null;
            var todayCol = rowDto?.TodayCol ?? -1;
            var cy = originY + r * (cellH + gap);

            for (var c = 0; c < cols; c++)
            {
                var cx = originX + c * (cellW + gap);
                var level = (rowDto is not null && c < rowDto.Levels.Count) ? rowDto.Levels[c] : 0;

                if (level < 0)
                {
                    StrokeRoundedRect(pixels, pw, ph, cx, cy, cellW, cellH, radius2x, 2.0, futureStroke);
                    continue;
                }

                var fill = HeatColor(level, isDark, isKeycap: false);
                FillRoundedRect(pixels, pw, ph, cx, cy, cellW, cellH, radius2x, fill);

                if (c == todayCol)
                {
                    StrokeRoundedRect(pixels, pw, ph, cx - 2, cy - 2, cellW + 4, cellH + 4, radius2x + 2.0, 2.2, todayStroke);
                }
            }
        }

        return EncodePngDataUri(pixels, pw, ph);
    }

    /// <summary>
    /// 2x 24 小时整数对齐圆顶按键分布柱状图（峰值小时主强调色、活跃小时柔和强调色、零值小时淡轨短桩）。
    /// </summary>
    public static string CreateHourlyKeysDataUri(
        IReadOnlyList<long> hourlyKeys,
        int width,
        int height,
        bool compact,
        bool isDark)
    {
        const int count = 24;
        var pw = Math.Max(144, width * 2);
        var ph = Math.Max(32, height * 2);
        var pixels = new byte[pw * ph * 4];

        var topPad = compact ? 4 : 8;
        var bottomPad = compact ? 2 : 6;
        var baselineY = ph - bottomPad;
        var maxBarH = Math.Max(12, baselineY - topPad);

        var slotW = pw / count;
        var totalW = slotW * count;
        var originX = (pw - totalW) / 2;

        var barW = Math.Max(4, (int)Math.Round(slotW * (compact ? 0.68 : 0.62)));
        if (((slotW - barW) & 1) != 0 && barW > 4)
        {
            barW--;
        }
        var barOffset = (slotW - barW) / 2;

        if (!compact)
        {
            var gridCol = isDark ? GridLineDark : GridLineLight;
            var baseCol = isDark ? BaselineDark : BaselineLight;
            FillRect(pixels, pw, ph, originX, baselineY, totalW, 2, baseCol);
            for (var h = 0; h <= count; h += 6)
            {
                var tickX = Math.Min(pw - 2, originX + h * slotW);
                DrawVerticalDashedLine(pixels, pw, ph, tickX, topPad, baselineY, 2, 5, 5, gridCol);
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

        var peakCol = isDark ? AccentDark : AccentLight;
        var activeCol = isDark ? SoftAccentDark : SoftAccentLight;
        var trackCol = isDark ? TrackDark : TrackLight;
        var stubH = compact ? 3 : 4;
        var radius = compact ? 3.5 : 4.5;

        for (var i = 0; i < count; i++)
        {
            var barX = originX + i * slotW + barOffset;
            var val = i < limit ? hourlyKeys[i] : 0L;
            if (val <= 0 || maxKeys <= 0)
            {
                FillRoundedTopRect(pixels, pw, ph, barX, baselineY - stubH, barW, stubH, 2.0, trackCol);
                continue;
            }

            var ratio = Math.Clamp(val / (double)maxKeys, 0.0, 1.0);
            var barH = Math.Max(compact ? 6 : 8, (int)Math.Round(maxBarH * ratio));
            var barY = baselineY - barH;
            var col = i == peakHour ? peakCol : activeCol;
            FillRoundedTopRect(pixels, pw, ph, barX, barY, barW, barH, radius, col);
        }

        return EncodePngDataUri(pixels, pw, ph);
    }

    /// <summary>
    /// 2x 5 行 61 键无刻字 60% ANSI 键盘热力图（每行精确 15.00u = 60×0.25u，零累积舍入误差，504×164 物理像素 = 252×82 逻辑像素）。
    /// </summary>
    public static string CreateAnsiKeyboardDataUri(IReadOnlyList<int> levels61, bool isDark)
    {
        // 1 个 0.25u 四分之一单位 = 8px (@2x)，整行 60×8 = 480px + 左右各 12px 留白 = 504px (252px 逻辑)
        // 5 行 × 30px 行距（26px 键帽高 + 4px 行距）- 4px + 上下各 9px 留白 = 164px (82px 逻辑)
        const int pw = 504;
        const int ph = 164;
        const int padX = 12;
        const int padY = 9;
        const int pxPerQuarterUnit = 8;
        const int halfKeyGap = 2; // 相邻键帽间距 = 4px (@2x) = 2px 逻辑
        const int keyH = 26;
        const int rowPitch = 30;
        const double keyRadius = 5.0;

        var pixels = new byte[pw * ph * 4];
        var borderCol = isDark ? new Rgba(0xFF, 0xFF, 0xFF, 0x22) : new Rgba(0x00, 0x00, 0x00, 0x1A);

        var keyIndex = 0;
        for (var row = 0; row < AnsiRowQuarterUnits.Length; row++)
        {
            var rowUnits = AnsiRowQuarterUnits[row];
            var ky = padY + row * rowPitch;
            var cumQuarter = 0;

            for (var k = 0; k < rowUnits.Length; k++)
            {
                var q = rowUnits[k];
                var kx = padX + cumQuarter * pxPerQuarterUnit + halfKeyGap;
                var kw = q * pxPerQuarterUnit - halfKeyGap * 2;
                cumQuarter += q;

                var level = keyIndex < levels61.Count ? Math.Clamp(levels61[keyIndex], 0, 4) : 0;
                keyIndex++;

                var fill = HeatColor(level, isDark, isKeycap: true);
                FillRoundedRect(pixels, pw, ph, kx, ky, kw, keyH, keyRadius, fill);
                StrokeRoundedRect(pixels, pw, ph, kx, ky, kw, keyH, keyRadius, 1.6, borderCol);
            }
        }

        return EncodePngDataUri(pixels, pw, ph);
    }

    /// <summary>
    /// 2x 水平胶囊分类比例条（外层完整胶囊轮廓遮罩 + 分类间 2px 逻辑透明间距）。
    /// </summary>
    public static string CreateSegmentedBarDataUri(
        IReadOnlyList<WidgetCategoryRowDto> categories,
        int width,
        int height,
        bool isDark)
    {
        var pw = Math.Max(80, width * 2);
        var ph = Math.Max(12, height * 2);
        var pixels = new byte[pw * ph * 4];
        var pillRadius = ph * 0.5;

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
            FillRoundedRect(pixels, pw, ph, 0, 0, pw, ph, pillRadius, isDark ? TrackDark : TrackLight);
            return EncodePngDataUri(pixels, pw, ph);
        }

        if (active.Count == 1)
        {
            FillRoundedRect(pixels, pw, ph, 0, 0, pw, ph, pillRadius, SeriesColorAt(active[0].ColorIndex));
            return EncodePngDataUri(pixels, pw, ph);
        }

        const int gap2x = 4; // 逻辑 2px 透明间距
        var totalGaps = (active.Count - 1) * gap2x;
        var availW = Math.Max(active.Count * 8, pw - totalGaps);
        var segWidths = new int[active.Count];
        var minSegW = Math.Min(12, availW / active.Count);
        var allocated = 0;

        for (var i = 0; i < active.Count; i++)
        {
            var w = Math.Max(minSegW, (int)Math.Round(availW * (active[i].Secs / (double)totalSecs)));
            segWidths[i] = w;
            allocated += w;
        }

        // 将舍入误差调整到最宽的一段，确保总宽严格等于 pw
        var diff = availW - allocated;
        if (diff != 0)
        {
            var widestIdx = 0;
            for (var i = 1; i < segWidths.Length; i++)
            {
                if (segWidths[i] > segWidths[widestIdx])
                {
                    widestIdx = i;
                }
            }
            segWidths[widestIdx] = Math.Max(minSegW, segWidths[widestIdx] + diff);
        }

        var curX = 0;
        for (var i = 0; i < active.Count; i++)
        {
            var x0 = curX;
            var x1 = Math.Min(pw, x0 + segWidths[i]);
            var col = SeriesColorAt(active[i].ColorIndex);

            for (var y = 0; y < ph; y++)
            {
                var py = y + 0.5;
                for (var x = x0; x < x1; x++)
                {
                    var px = x + 0.5;
                    var cx = Math.Clamp(px, pillRadius, pw - pillRadius);
                    var cy = Math.Clamp(py, pillRadius, ph - pillRadius);
                    var dx = px - cx;
                    var dy = py - cy;
                    var cov = Math.Clamp(pillRadius + 0.5 - Math.Sqrt(dx * dx + dy * dy), 0.0, 1.0);
                    if (cov > 0.0)
                    {
                        var a = (byte)Math.Round(col.A * cov);
                        BlendPixel(pixels, pw, x, y, new Rgba(col.R, col.G, col.B, a));
                    }
                }
            }

            curX = x1 + gap2x;
        }

        return EncodePngDataUri(pixels, pw, ph);
    }

    private static Rgba HeatColor(int level, bool isDark, bool isKeycap)
    {
        if (level <= 0)
        {
            return isKeycap
                ? (isDark ? new Rgba(0xFF, 0xFF, 0xFF, 0x14) : new Rgba(0x00, 0x00, 0x00, 0x0C))
                : (isDark ? new Rgba(0xFF, 0xFF, 0xFF, 0x1A) : new Rgba(0x00, 0x00, 0x00, 0x10));
        }

        var accent = isDark ? AccentDark : AccentLight;
        byte alpha = level switch
        {
            1 => 72,
            2 => 136,
            3 => 198,
            _ => 255,
        };
        return new Rgba(accent.R, accent.G, accent.B, alpha);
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

    private static string[] BuildFallbackIconCache()
    {
        var arr = new string[SeriesColors.Length];
        const int size = 24;
        for (var i = 0; i < SeriesColors.Length; i++)
        {
            var pixels = new byte[size * size * 4];
            FillRoundedRect(pixels, size, size, 0, 0, size, size, 6.0, SeriesColors[i]);
            arr[i] = EncodePngDataUri(pixels, size, size);
        }
        return arr;
    }

    private static Rgba SeriesColorAt(int index)
    {
        var i = ((index % SeriesColors.Length) + SeriesColors.Length) % SeriesColors.Length;
        return SeriesColors[i];
    }

    private static void DrawHorizontalDashedLine(
        byte[] pixels,
        int w,
        int h,
        int x0,
        int x1,
        int y,
        int thickness,
        int dashOn,
        int dashOff,
        Rgba col)
    {
        var period = Math.Max(2, dashOn + dashOff);
        var startX = Math.Max(0, x0);
        var endX = Math.Min(w, x1);
        for (var x = startX; x < endX; x++)
        {
            if (((x - startX) % period) < dashOn)
            {
                FillRect(pixels, w, h, x, y, 1, thickness, col);
            }
        }
    }

    private static void DrawVerticalDashedLine(
        byte[] pixels,
        int w,
        int h,
        int x,
        int y0,
        int y1,
        int thickness,
        int dashOn,
        int dashOff,
        Rgba col)
    {
        var period = Math.Max(2, dashOn + dashOff);
        var startY = Math.Max(0, y0);
        var endY = Math.Min(h, y1);
        for (var y = startY; y < endY; y++)
        {
            if (((y - startY) % period) < dashOn)
            {
                FillRect(pixels, w, h, x, y, thickness, 1, col);
            }
        }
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
        if (rw <= 0 || rh <= 0) return;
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

    private static void StrokeRoundedRect(
        byte[] pixels,
        int w,
        int h,
        int rx,
        int ry,
        int rw,
        int rh,
        double radius,
        double strokeWidth,
        Rgba col)
    {
        if (rw <= 0 || rh <= 0 || strokeWidth <= 0.0) return;
        var rOuter = Math.Min(radius, Math.Min(rw, rh) * 0.5);
        var x0 = Math.Max(0, rx - 1);
        var y0 = Math.Max(0, ry - 1);
        var x1 = Math.Min(w, rx + rw + 1);
        var y1 = Math.Min(h, ry + rh + 1);

        var irx = rx + strokeWidth;
        var iry = ry + strokeWidth;
        var irw = Math.Max(0.0, rw - strokeWidth * 2.0);
        var irh = Math.Max(0.0, rh - strokeWidth * 2.0);
        var rInner = Math.Max(0.0, Math.Min(rOuter - strokeWidth, Math.Min(irw, irh) * 0.5));

        for (var y = y0; y < y1; y++)
        {
            var py = y + 0.5;
            for (var x = x0; x < x1; x++)
            {
                var px = x + 0.5;

                var ocx = Math.Clamp(px, rx + rOuter, rx + rw - rOuter);
                var ocy = Math.Clamp(py, ry + rOuter, ry + rh - rOuter);
                var odx = px - ocx;
                var ody = py - ocy;
                var outerCov = Math.Clamp(rOuter + 0.5 - Math.Sqrt(odx * odx + ody * ody), 0.0, 1.0);
                if (outerCov <= 0.0) continue;

                var innerCov = 0.0;
                if (irw > 0.0 && irh > 0.0)
                {
                    var icx = Math.Clamp(px, irx + rInner, irx + irw - rInner);
                    var icy = Math.Clamp(py, iry + rInner, iry + irh - rInner);
                    var idx = px - icx;
                    var idy = py - icy;
                    innerCov = Math.Clamp(rInner + 0.5 - Math.Sqrt(idx * idx + idy * idy), 0.0, 1.0);
                }

                var cov = outerCov * (1.0 - innerCov);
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
        if (rw <= 0 || rh <= 0) return;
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
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        ihdr[10] = 0; // compression
        ihdr[11] = 0; // filter
        ihdr[12] = 0; // interlace
        WriteChunk(ms, "IHDR"u8, ihdr);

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
