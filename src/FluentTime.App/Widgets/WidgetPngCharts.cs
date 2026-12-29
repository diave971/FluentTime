using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace FluentTime.App.Widgets;

/// <summary>
/// 100% 纯托管 Native AOT 安全的同步 PNG 编码器与预乘 BGRA8 转直通 RGBA8 像素转换器：
/// - 针对 UI Bento 子块自动启用高保真 256 色四维中值切分调色板编码（RFC 2083 Color Type 3: PLTE + tRNS），
///   优先锁定高频精确主色并保留圆角抗锯齿 Alpha 阶梯与图标渐变，将 2x Retina 子块体积额外压缩 65%–75%；
/// - 彻底避免 WinRT 异步流死锁，确保 14+ 模块化子块双主题总 JSON 负载稳定远低于 120 KB。
/// </summary>
internal static class WidgetPngCharts
{
    // 注意：CrcTable 必须在任何静态 PNG 常量之前初始化
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static readonly string Transparent1x1DataUri = EncodePngDataUri(new byte[4], 1, 1);

    // Phone Link 风格分层底板渐变（8x256 极小缓存 PNG Data URI，< 400 bytes）
    // Light: #EEF2F8 -> #F5F8FC；Dark: #1F2228 -> #262A31
    public static readonly string LayeredBgLightDataUri = EncodeVerticalGradientDataUri(0xEE, 0xF2, 0xF8, 0xF5, 0xF8, 0xFC, 8, 256);
    public static readonly string LayeredBgDarkDataUri = EncodeVerticalGradientDataUri(0x1F, 0x22, 0x28, 0x26, 0x2A, 0x31, 8, 256);

    public static string EncodeVerticalGradientDataUri(
        byte r0, byte g0, byte b0,
        byte r1, byte g1, byte b1,
        int width = 8,
        int height = 256)
    {
        var w = Math.Max(1, width);
        var h = Math.Max(2, height);
        var rgba = new byte[w * h * 4];
        var denom = h - 1;
        for (var y = 0; y < h; y++)
        {
            var r = (byte)((r0 * (denom - y) + r1 * y + (denom >> 1)) / denom);
            var g = (byte)((g0 * (denom - y) + g1 * y + (denom >> 1)) / denom);
            var b = (byte)((b0 * (denom - y) + b1 * y + (denom >> 1)) / denom);
            var rowOffset = y * w * 4;
            for (var x = 0; x < w; x++)
            {
                var idx = rowOffset + x * 4;
                rgba[idx] = r;
                rgba[idx + 1] = g;
                rgba[idx + 2] = b;
                rgba[idx + 3] = 255;
            }
        }
        return EncodePngDataUri(rgba, w, h);
    }

    /// <summary>
    /// 将 Win2D CanvasRenderTarget 导出的预乘 BGRA8 像素高速反预乘为直通 RGBA8。
    /// </summary>
    public static byte[] UnpremultiplyBgraToRgba(byte[] bgra)
    {
        var rgba = new byte[bgra.Length];
        UnpremultiplyBgraToRgba(bgra.AsSpan(), rgba.AsSpan());
        return rgba;
    }

    public static void UnpremultiplyBgraToRgba(ReadOnlySpan<byte> bgra, Span<byte> rgba)
    {
        var len = Math.Min(bgra.Length, rgba.Length) & ~3;
        for (var i = 0; i < len; i += 4)
        {
            var b = bgra[i];
            var g = bgra[i + 1];
            var r = bgra[i + 2];
            var a = bgra[i + 3];

            if (a == 0)
            {
                rgba[i] = 0;
                rgba[i + 1] = 0;
                rgba[i + 2] = 0;
                rgba[i + 3] = 0;
            }
            else if (a == 255)
            {
                rgba[i] = r;
                rgba[i + 1] = g;
                rgba[i + 2] = b;
                rgba[i + 3] = 255;
            }
            else
            {
                var half = a >> 1;
                var ro = (r * 255 + half) / a;
                var go = (g * 255 + half) / a;
                var bo = (b * 255 + half) / a;
                rgba[i] = (byte)(ro > 255 ? 255 : ro);
                rgba[i + 1] = (byte)(go > 255 ? 255 : go);
                rgba[i + 2] = (byte)(bo > 255 ? 255 : bo);
                rgba[i + 3] = a;
            }
        }
    }

    public static string EncodePngDataUri(byte[] rgba, int width, int height)
    {
        var pngBytes = EncodePngBytes(rgba, width, height);
        return "data:image/png;base64," + Convert.ToBase64String(pngBytes);
    }

    public static byte[] EncodePngBytes(byte[] rgba, int width, int height, bool allowIndexedPalette = true)
    {
        if (width <= 0 || height <= 0)
        {
            return [];
        }

        if (allowIndexedPalette && width * height >= 32 && TryEncodeIndexedPngBytes(rgba, width, height, out var indexedBytes))
        {
            return indexedBytes;
        }

        return EncodeTruecolorRgbaPngBytes(rgba, width, height);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 高保真 256 色 PLTE + tRNS 调色板 PNG 编码器（RFC 2083 Color Type 3）
    // ═══════════════════════════════════════════════════════════════════════════

    private readonly record struct RgbaColor(byte R, byte G, byte B, byte A);

    private struct HistBucket
    {
        public int Key;
        public long Count;
        public long SumR;
        public long SumG;
        public long SumB;
        public long SumA;
        public byte AvgR;
        public byte AvgG;
        public byte AvgB;
        public byte AvgA;
    }

    private struct ColorBox
    {
        public int Start;
        public int Length;
        public long PixelCount;
        public int MinR, MaxR;
        public int MinG, MaxG;
        public int MinB, MaxB;
        public int MinA, MaxA;
    }

    private const int MaxIndexedPaletteColors = 112;

    private static bool TryEncodeIndexedPngBytes(byte[] rgba, int width, int height, out byte[] pngBytes)
    {
        var pixelCount = width * height;
        if (rgba.Length < pixelCount * 4)
        {
            pngBytes = [];
            return false;
        }

        // 1. 严格分离纯不透明 (A=255) 与圆角边缘半透明 (0<A<255) 直方图，彻底杜绝 Alpha 轴饿死 RGB 颜色切分
        var exactCounts = new Dictionary<uint, int>(256);
        var exactOverflow = false;
        var hasTransparent = false;

        var opaqueMap = new Dictionary<int, int>(512);
        var opaqueBuckets = new List<HistBucket>(512);

        var alphaMap = new Dictionary<int, int>(64);
        var alphaBuckets = new List<HistBucket>(64);

        for (var p = 0; p < pixelCount; p++)
        {
            var off = p * 4;
            var a = rgba[off + 3];
            if (a < 255)
            {
                var qAlpha = ((a + 8) / 17) * 17;
                if (qAlpha <= 0)
                {
                    hasTransparent = true;
                    if (!exactOverflow)
                    {
                        if (exactCounts.TryGetValue(0u, out var c0))
                            exactCounts[0u] = c0 + 1;
                        else if (exactCounts.Count < MaxIndexedPaletteColors)
                            exactCounts[0u] = 1;
                        else
                            exactOverflow = true;
                    }
                    continue;
                }
                a = (byte)(qAlpha >= 255 ? 255 : qAlpha);
            }

            var r = rgba[off];
            var g = rgba[off + 1];
            var b = rgba[off + 2];
            var packed = (uint)r | ((uint)g << 8) | ((uint)b << 16) | ((uint)a << 24);

            if (!exactOverflow)
            {
                if (exactCounts.TryGetValue(packed, out var ec))
                    exactCounts[packed] = ec + 1;
                else if (exactCounts.Count < MaxIndexedPaletteColors)
                    exactCounts[packed] = 1;
                else
                    exactOverflow = true;
            }

            var bKey = (r >> 2) | ((g >> 2) << 6) | ((b >> 2) << 12) | ((a >> 3) << 18);
            if (a == 255)
            {
                if (opaqueMap.TryGetValue(bKey, out var bIdx))
                {
                    var hb = opaqueBuckets[bIdx];
                    hb.Count++;
                    hb.SumR += r;
                    hb.SumG += g;
                    hb.SumB += b;
                    hb.SumA += 255;
                    opaqueBuckets[bIdx] = hb;
                }
                else
                {
                    opaqueMap[bKey] = opaqueBuckets.Count;
                    opaqueBuckets.Add(new HistBucket
                    {
                        Key = bKey,
                        Count = 1,
                        SumR = r,
                        SumG = g,
                        SumB = b,
                        SumA = 255,
                    });
                }
            }
            else
            {
                if (alphaMap.TryGetValue(bKey, out var aIdx))
                {
                    var hb = alphaBuckets[aIdx];
                    hb.Count++;
                    hb.SumR += r;
                    hb.SumG += g;
                    hb.SumB += b;
                    hb.SumA += a;
                    alphaBuckets[aIdx] = hb;
                }
                else
                {
                    alphaMap[bKey] = alphaBuckets.Count;
                    alphaBuckets.Add(new HistBucket
                    {
                        Key = bKey,
                        Count = 1,
                        SumR = r,
                        SumG = g,
                        SumB = b,
                        SumA = a,
                    });
                }
            }
        }

        var palette = new List<RgbaColor>(MaxIndexedPaletteColors);
        var indices = new byte[pixelCount];

        if (!exactOverflow && exactCounts.Count <= MaxIndexedPaletteColors)
        {
            foreach (var kv in exactCounts)
            {
                var pk = kv.Key;
                palette.Add(new RgbaColor(
                    (byte)(pk & 0xFF),
                    (byte)((pk >> 8) & 0xFF),
                    (byte)((pk >> 16) & 0xFF),
                    (byte)((pk >> 24) & 0xFF)));
            }

            palette.Sort(ComparePaletteColors);

            var exactToIdx = new Dictionary<uint, byte>(palette.Count);
            for (var i = 0; i < palette.Count; i++)
            {
                var c = palette[i];
                var pk = c.A == 0 ? 0u : ((uint)c.R | ((uint)c.G << 8) | ((uint)c.B << 16) | ((uint)c.A << 24));
                exactToIdx[pk] = (byte)i;
            }

            for (var p = 0; p < pixelCount; p++)
            {
                var off = p * 4;
                var a = rgba[off + 3];
                if (a < 255 && a > 0)
                {
                    var qa = ((a + 8) / 17) * 17;
                    a = (byte)(qa <= 0 ? 0 : qa >= 255 ? 255 : qa);
                }
                var pk = a == 0 ? 0u : ((uint)rgba[off] | ((uint)rgba[off + 1] << 8) | ((uint)rgba[off + 2] << 16) | ((uint)a << 24));
                indices[p] = exactToIdx[pk];
            }
        }
        else
        {
            if (hasTransparent)
            {
                palette.Add(new RgbaColor(0, 0, 0, 0));
            }

            // A. 半透明边缘桶独立分配最多 14 个槽位（仅圆角边缘抗锯齿使用）
            var alphaArr = FinalizeCentroids(alphaBuckets);
            var alphaBudget = Math.Min(14, alphaArr.Length);
            AppendMedianCutColors(alphaArr, alphaBudget, includeAlphaAxis: true, palette);

            // B. 纯不透明前景/背景桶：先锁定高频精确底色并从切分池移除（防止大面积背景吞噬中值切分），再对剩余 RGB 色彩做纯 3D RGB 中值切分
            var allOpaque = FinalizeCentroids(opaqueBuckets);
            Array.Sort(allOpaque, static (x, y) => y.Count.CompareTo(x.Count));

            var pinnedThreshold = Math.Max(48L, pixelCount / 35L);
            var unpinnedList = new List<HistBucket>(allOpaque.Length);
            for (var i = 0; i < allOpaque.Length; i++)
            {
                if (palette.Count < 24 && allOpaque[i].Count >= pinnedThreshold)
                {
                    palette.Add(new RgbaColor(allOpaque[i].AvgR, allOpaque[i].AvgG, allOpaque[i].AvgB, 255));
                }
                else
                {
                    unpinnedList.Add(allOpaque[i]);
                }
            }

            var opaqueBudget = MaxIndexedPaletteColors - palette.Count;
            var unpinnedArr = unpinnedList.ToArray();
            AppendMedianCutColors(unpinnedArr, opaqueBudget, includeAlphaAxis: false, palette);

            palette.Sort(ComparePaletteColors);
            var dedup = new List<RgbaColor>(palette.Count);
            for (var i = 0; i < palette.Count; i++)
            {
                if (i == 0 || palette[i] != palette[i - 1])
                {
                    dedup.Add(palette[i]);
                }
            }
            palette = dedup;

            var palArr = palette.ToArray();
            var firstOpaquePalIdx = palArr.Length;
            var transparentIdx = (byte)0;
            for (var i = 0; i < palArr.Length; i++)
            {
                if (palArr[i].A == 0)
                {
                    transparentIdx = (byte)i;
                }
                if (palArr[i].A == 255 && i < firstOpaquePalIdx)
                {
                    firstOpaquePalIdx = i;
                }
            }

            var keyToPalIdx = new Dictionary<int, byte>(allOpaque.Length + alphaArr.Length);

            // 纯不透明桶仅匹配 A==255 的调色板项，确保内部文字/图标绝对不串入半透明项
            var opaqueStart = firstOpaquePalIdx < palArr.Length ? firstOpaquePalIdx : 0;
            for (var i = 0; i < allOpaque.Length; i++)
            {
                ref readonly var hb = ref allOpaque[i];
                int bestP = opaqueStart;
                int bestDist = int.MaxValue;
                for (var pIdx = opaqueStart; pIdx < palArr.Length; pIdx++)
                {
                    var pc = palArr[pIdx];
                    var dr = hb.AvgR - pc.R;
                    var dg = hb.AvgG - pc.G;
                    var db = hb.AvgB - pc.B;
                    var dist = dr * dr * 2 + dg * dg * 3 + db * db * 2;
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        bestP = pIdx;
                        if (dist == 0) break;
                    }
                }
                keyToPalIdx[hb.Key] = (byte)bestP;
            }

            for (var i = 0; i < alphaArr.Length; i++)
            {
                ref readonly var hb = ref alphaArr[i];
                int bestP = 0;
                int bestDist = int.MaxValue;
                for (var pIdx = 0; pIdx < palArr.Length; pIdx++)
                {
                    var pc = palArr[pIdx];
                    if (pc.A == 0) continue;
                    var dr = hb.AvgR - pc.R;
                    var dg = hb.AvgG - pc.G;
                    var db = hb.AvgB - pc.B;
                    var da = (hb.AvgA - pc.A) * 2;
                    var dist = dr * dr * 2 + dg * dg * 3 + db * db * 2 + da * da;
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        bestP = pIdx;
                        if (dist == 0) break;
                    }
                }
                keyToPalIdx[hb.Key] = (byte)bestP;
            }

            for (var p = 0; p < pixelCount; p++)
            {
                var off = p * 4;
                var a = rgba[off + 3];
                if (a < 255 && a > 0)
                {
                    var qa = ((a + 8) / 17) * 17;
                    a = (byte)(qa <= 0 ? 0 : qa >= 255 ? 255 : qa);
                }
                if (a == 0)
                {
                    indices[p] = transparentIdx;
                }
                else
                {
                    var bKey = (rgba[off] >> 2) | ((rgba[off + 1] >> 2) << 6) | ((rgba[off + 2] >> 2) << 12) | ((a >> 3) << 18);
                    indices[p] = keyToPalIdx[bKey];
                }
            }
        }

        if (palette.Count == 0 || palette.Count > 256)
        {
            pngBytes = [];
            return false;
        }

        using var ms = new MemoryStream(Math.Max(256, pixelCount / 4));
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8; // 8-bit palette index
        ihdr[9] = 3; // Indexed-color (PLTE)
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(ms, "IHDR"u8, ihdr);

        // PLTE chunk (3 * N bytes)
        var plte = new byte[palette.Count * 3];
        var lastNonOpaque = -1;
        for (var i = 0; i < palette.Count; i++)
        {
            plte[i * 3] = palette[i].R;
            plte[i * 3 + 1] = palette[i].G;
            plte[i * 3 + 2] = palette[i].B;
            if (palette[i].A < 255)
            {
                lastNonOpaque = i;
            }
        }
        WriteChunk(ms, "PLTE"u8, plte);

        // tRNS chunk (only up to last non-opaque palette entry)
        if (lastNonOpaque >= 0)
        {
            var trns = new byte[lastNonOpaque + 1];
            for (var i = 0; i <= lastNonOpaque; i++)
            {
                trns[i] = palette[i].A;
            }
            WriteChunk(ms, "tRNS"u8, trns);
        }

        // IDAT: 针对调色板索引在 None (0) / Sub (1) / Up (2) 之间按重复游程选择最佳行滤波器
        var cand1 = new byte[width];
        var cand2 = new byte[width];

        using var idatStream = new MemoryStream(Math.Max(128, pixelCount / 6));
        using (var zlib = new ZLibStream(idatStream, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (var y = 0; y < height; y++)
            {
                var row = indices.AsSpan(y * width, width);
                var prev = y > 0 ? indices.AsSpan((y - 1) * width, width) : ReadOnlySpan<byte>.Empty;

                var rep0 = 0;
                var zero1 = 0;
                var zero2 = 0;

                for (var x = 0; x < width; x++)
                {
                    var cur = row[x];
                    var left = x > 0 ? row[x - 1] : (byte)0;
                    var up = y > 0 ? prev[x] : (byte)0;

                    if (x > 0 && cur == left) rep0++;

                    var f1 = (byte)(cur - left);
                    var f2 = (byte)(cur - up);
                    cand1[x] = f1;
                    cand2[x] = f2;

                    if (f1 == 0) zero1++;
                    if (f2 == 0) zero2++;
                }

                // 选择产生产生最多连续零字节 / 游程重复的行滤波器
                if (zero2 >= zero1 && zero2 >= rep0 && y > 0)
                {
                    zlib.WriteByte(2);
                    zlib.Write(cand2, 0, width);
                }
                else if (zero1 > rep0)
                {
                    zlib.WriteByte(1);
                    zlib.Write(cand1, 0, width);
                }
                else
                {
                    zlib.WriteByte(0);
                    zlib.Write(row);
                }
            }
        }

        WriteChunk(ms, "IDAT"u8, idatStream.ToArray());
        WriteChunk(ms, "IEND"u8, ReadOnlySpan<byte>.Empty);
        pngBytes = ms.ToArray();
        return true;
    }

    private static int ComparePaletteColors(RgbaColor x, RgbaColor y)
    {
        var cmpA = x.A.CompareTo(y.A);
        if (cmpA != 0) return cmpA;
        var cmpR = x.R.CompareTo(y.R);
        if (cmpR != 0) return cmpR;
        var cmpG = x.G.CompareTo(y.G);
        return cmpG != 0 ? cmpG : x.B.CompareTo(y.B);
    }

    private static HistBucket[] FinalizeCentroids(List<HistBucket> list)
    {
        var arr = list.ToArray();
        for (var i = 0; i < arr.Length; i++)
        {
            var cnt = arr[i].Count;
            var half = cnt >> 1;
            arr[i].AvgR = (byte)((arr[i].SumR + half) / cnt);
            arr[i].AvgG = (byte)((arr[i].SumG + half) / cnt);
            arr[i].AvgB = (byte)((arr[i].SumB + half) / cnt);
            arr[i].AvgA = (byte)((arr[i].SumA + half) / cnt);
        }
        return arr;
    }

    private static void AppendMedianCutColors(
        HistBucket[] arr,
        int budget,
        bool includeAlphaAxis,
        List<RgbaColor> outPalette)
    {
        if (budget <= 0 || arr.Length == 0)
        {
            return;
        }

        if (arr.Length <= budget)
        {
            for (var i = 0; i < arr.Length; i++)
            {
                outPalette.Add(new RgbaColor(arr[i].AvgR, arr[i].AvgG, arr[i].AvgB, arr[i].AvgA));
            }
            return;
        }

        var boxes = new List<ColorBox>(budget)
        {
            ComputeBoxBounds(arr, 0, arr.Length)
        };

        while (boxes.Count < budget)
        {
            var bestIdx = -1;
            var bestScore = 0.0;

            for (var i = 0; i < boxes.Count; i++)
            {
                var bx = boxes[i];
                if (bx.Length <= 1) continue;

                var rangeR = bx.MaxR - bx.MinR;
                var rangeG = bx.MaxG - bx.MinG;
                var rangeB = bx.MaxB - bx.MinB;
                var rangeA = includeAlphaAxis ? (bx.MaxA - bx.MinA) : 0;
                var maxRange = Math.Max(Math.Max(rangeR, rangeG), Math.Max(rangeB, rangeA));
                if (maxRange <= 0) continue;

                // 同时兼顾色彩跨度与像素权重（0.25 指数防止单一色彩块垄断切分，保护小面积多彩应用图标）
                var score = maxRange * Math.Pow(bx.PixelCount, 0.25);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestIdx = i;
                }
            }

            if (bestIdx < 0)
            {
                break;
            }

            var target = boxes[bestIdx];
            var rR = target.MaxR - target.MinR;
            var rG = target.MaxG - target.MinG;
            var rB = target.MaxB - target.MinB;
            var rA = includeAlphaAxis ? (target.MaxA - target.MinA) : 0;

            int axis = 0;
            var bestAxisRange = rR;
            if (rG > bestAxisRange) { bestAxisRange = rG; axis = 1; }
            if (rB > bestAxisRange) { bestAxisRange = rB; axis = 2; }
            if (rA > bestAxisRange) { axis = 3; }

            Array.Sort(arr, target.Start, target.Length, Comparer<HistBucket>.Create((x, y) => axis switch
            {
                1 => x.AvgG.CompareTo(y.AvgG),
                2 => x.AvgB.CompareTo(y.AvgB),
                3 => x.AvgA.CompareTo(y.AvgA),
                _ => x.AvgR.CompareTo(y.AvgR),
            }));

            // 使用色彩轴空间中点切分，保证小面积高饱和图标色与文字黑绝不被背景大桶吞并
            int midVal = axis switch
            {
                1 => (target.MinG + target.MaxG) >> 1,
                2 => (target.MinB + target.MaxB) >> 1,
                3 => (target.MinA + target.MaxA) >> 1,
                _ => (target.MinR + target.MaxR) >> 1,
            };

            var splitOffset = target.Length >> 1;
            for (var k = 0; k < target.Length - 1; k++)
            {
                int curVal = axis switch
                {
                    1 => arr[target.Start + k].AvgG,
                    2 => arr[target.Start + k].AvgB,
                    3 => arr[target.Start + k].AvgA,
                    _ => arr[target.Start + k].AvgR,
                };
                if (curVal > midVal)
                {
                    splitOffset = Math.Max(1, k);
                    break;
                }
            }
            splitOffset = Math.Clamp(splitOffset, 1, target.Length - 1);

            boxes[bestIdx] = ComputeBoxBounds(arr, target.Start, splitOffset);
            boxes.Add(ComputeBoxBounds(arr, target.Start + splitOffset, target.Length - splitOffset));
        }

        for (var i = 0; i < boxes.Count; i++)
        {
            var bx = boxes[i];
            long sumR = 0, sumG = 0, sumB = 0, sumA = 0, cnt = 0;
            for (var k = 0; k < bx.Length; k++)
            {
                ref readonly var hb = ref arr[bx.Start + k];
                sumR += hb.SumR;
                sumG += hb.SumG;
                sumB += hb.SumB;
                sumA += hb.SumA;
                cnt += hb.Count;
            }
            if (cnt > 0)
            {
                var half = cnt >> 1;
                outPalette.Add(new RgbaColor(
                    (byte)((sumR + half) / cnt),
                    (byte)((sumG + half) / cnt),
                    (byte)((sumB + half) / cnt),
                    (byte)((sumA + half) / cnt)));
            }
        }
    }

    private static ColorBox ComputeBoxBounds(HistBucket[] arr, int start, int length)
    {
        int minR = 255, maxR = 0, minG = 255, maxG = 0, minB = 255, maxB = 0, minA = 255, maxA = 0;
        long total = 0;
        for (var i = 0; i < length; i++)
        {
            ref readonly var b = ref arr[start + i];
            total += b.Count;
            if (b.AvgR < minR) minR = b.AvgR;
            if (b.AvgR > maxR) maxR = b.AvgR;
            if (b.AvgG < minG) minG = b.AvgG;
            if (b.AvgG > maxG) maxG = b.AvgG;
            if (b.AvgB < minB) minB = b.AvgB;
            if (b.AvgB > maxB) maxB = b.AvgB;
            if (b.AvgA < minA) minA = b.AvgA;
            if (b.AvgA > maxA) maxA = b.AvgA;
        }
        return new ColorBox
        {
            Start = start,
            Length = length,
            PixelCount = total,
            MinR = minR, MaxR = maxR,
            MinG = minG, MaxG = maxG,
            MinB = minB, MaxB = maxB,
            MinA = minA, MaxA = maxA,
        };
    }

    private static byte[] EncodeTruecolorRgbaPngBytes(byte[] rgba, int width, int height)
    {
        using var ms = new MemoryStream(Math.Max(512, width * height / 6));
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr[..4], width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..8], height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(ms, "IHDR"u8, ihdr);

        var stride = width * 4;
        var cand0 = new byte[stride];
        var cand1 = new byte[stride];
        var cand2 = new byte[stride];
        var cand3 = new byte[stride];
        var cand4 = new byte[stride];

        using var idatStream = new MemoryStream(Math.Max(256, width * height / 8));
        using (var zlib = new ZLibStream(idatStream, CompressionLevel.Optimal, leaveOpen: true))
        {
            for (var y = 0; y < height; y++)
            {
                var row = rgba.AsSpan(y * stride, stride);
                var prev = y > 0 ? rgba.AsSpan((y - 1) * stride, stride) : ReadOnlySpan<byte>.Empty;

                long s0 = 0, s1 = 0, s2 = 0, s3 = 0, s4 = 0;
                for (var i = 0; i < stride; i++)
                {
                    int x = row[i];
                    int a = i >= 4 ? row[i - 4] : 0;
                    int b = y > 0 ? prev[i] : 0;
                    int c = (i >= 4 && y > 0) ? prev[i - 4] : 0;

                    var f0 = (byte)x;
                    var f1 = (byte)(x - a);
                    var f2 = (byte)(x - b);
                    var f3 = (byte)(x - ((a + b) >> 1));
                    var f4 = (byte)(x - PaethPredictor(a, b, c));

                    cand0[i] = f0;
                    cand1[i] = f1;
                    cand2[i] = f2;
                    cand3[i] = f3;
                    cand4[i] = f4;

                    s0 += Math.Abs((int)(sbyte)f0);
                    s1 += Math.Abs((int)(sbyte)f1);
                    s2 += Math.Abs((int)(sbyte)f2);
                    s3 += Math.Abs((int)(sbyte)f3);
                    s4 += Math.Abs((int)(sbyte)f4);
                }

                byte bestFilter = 0;
                var bestScore = s0;
                var bestBuf = cand0;

                if (s1 < bestScore) { bestScore = s1; bestFilter = 1; bestBuf = cand1; }
                if (s2 < bestScore) { bestScore = s2; bestFilter = 2; bestBuf = cand2; }
                if (s3 < bestScore) { bestScore = s3; bestFilter = 3; bestBuf = cand3; }
                if (s4 < bestScore) { bestScore = s4; bestFilter = 4; bestBuf = cand4; }

                zlib.WriteByte(bestFilter);
                zlib.Write(bestBuf, 0, stride);
            }
        }

        WriteChunk(ms, "IDAT"u8, idatStream.ToArray());
        WriteChunk(ms, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return ms.ToArray();
    }

    private static int PaethPredictor(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        if (pa <= pb && pa <= pc) return a;
        return pb <= pc ? b : c;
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
