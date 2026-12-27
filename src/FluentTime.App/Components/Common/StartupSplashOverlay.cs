using System;
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Composition;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Advanced;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Windows.Foundation;
using Windows.System;
using Windows.UI;
using FluentTime.App.Localization;
using static Microsoft.UI.Reactor.Advanced.Factories;
using static Microsoft.UI.Reactor.Factories;

namespace FluentTime.App.Components.Common;

internal sealed record StartupSplashProps(
    bool IsDark,
    bool IsHighContrast,
    bool IsShellMounted,
    Action OnPrepareShell,
    Action OnCompleted);

/// <summary>
/// FluentTime 原生硬件加速启动动画叠层（Plan A · 灵动快启动，~1.0s 独立 DirectX SwapChain 满帧播完）。
/// <para>
/// 核心架构（借鉴 Outlook 轻量首屏 + Windows 11 原生独立合成管线）：
/// 1. <b>独立 Win2DAnimatedCanvas 游戏线程</b>：脱离 UI 线程，按显示器原生刷新率（60/120/144Hz）1:1 推送 DXGI 帧，彻底杜绝 <c>CanvasControl.Invalidate()</c> 半频掉帧。
/// 2. <b>首帧上屏起表 + 步长钳制</b>：首次真实 <c>OnDraw</c> 后才记 <c>t = 0</c>，单帧步长钳制 ≤ 33.3ms，绝不因冷启动吞掉前半段。
/// 3. <b>持久 Z-Order 护栏 + 错峰挂载主页</b>：终帧 <c>p = 1.0</c> 绘制确认后，在 <c>ZIndex = 100</c> 的开屏幕布之后挂载已命中缓存的主页，待主页完成首帧布局且停稳 120ms 后，再执行 220ms DirectComposition 柔和淡出揭幕。
/// 4. <b>全静态层 GPU 离屏预烘焙</b>：GaussianBlurEffect 折射与三层阴影按设备 DPI 仅烘焙一次，逐帧仅纹理合成 + 轻量矢量绘制（&lt; 0.3ms/帧）。
/// </para>
/// </summary>
internal sealed class StartupSplashOverlay : Component<StartupSplashProps>
{
    private const float CanvasDipWidth = 260f;
    private const float CanvasDipHeight = 276f;
    private const float IconDipSize = 168f;
    private const float IconOriginX = (CanvasDipWidth - IconDipSize) * 0.5f;
    private const float IconOriginY = 30f;
    private const float VectorExtent = 1024f;
    private const float Scale = IconDipSize / VectorExtent;
    private const float WordmarkBaseY = IconOriginY + (852f * Scale) + 22f;

    // 方案 A · 灵动快启动：680ms 展开 + ≥120ms 终帧落稳 + 220ms 合成器淡出 ≈ 1.02s
    private const double RevealDurationMs = 680.0;
    private const double SettleHoldMs = 120.0;
    private const double ShellWaitSafetyCapMs = 650.0;
    private const int ExitDurationMs = 220;
    private const double MaxFrameDeltaMs = 33.333;

    private static readonly CanvasGradientStop[] BackWinStops =
    [
        new() { Position = 0.00f, Color = Hex(0xFF, 0x1A, 0x8A, 0xF0) },
        new() { Position = 0.48f, Color = Hex(0xFF, 0x00, 0x69, 0xC7) },
        new() { Position = 1.00f, Color = Hex(0xFF, 0x00, 0x4B, 0x96) },
    ];

    private static readonly CanvasGradientStop[] BackHdrStops =
    [
        new() { Position = 0.00f, Color = Hex(0xFF, 0x3B, 0xA3, 0xFA) },
        new() { Position = 0.65f, Color = Hex(0xFF, 0x23, 0x8B, 0xE8) },
        new() { Position = 1.00f, Color = Hex(0xFF, 0x1B, 0x7C, 0xD8) },
    ];

    private static readonly CanvasGradientStop[] GlassBaseStops =
    [
        new() { Position = 0.00f, Color = Hex(0xFF, 0xE7, 0xF0, 0xF9) },
        new() { Position = 0.52f, Color = Hex(0xFF, 0xF2, 0xF6, 0xFB) },
        new() { Position = 1.00f, Color = Hex(0xFF, 0xFD, 0xFE, 0xFF) },
    ];

    private static readonly CanvasGradientStop[] GlassBodyStops =
    [
        new() { Position = 0.00f, Color = Hex(128, 0xF1, 0xF6, 0xFA) },
        new() { Position = 0.45f, Color = Hex(156, 0xF4, 0xF8, 0xFC) },
        new() { Position = 0.78f, Color = Hex(224, 0xFA, 0xFC, 0xFF) },
        new() { Position = 1.00f, Color = Hex(247, 0xFF, 0xFF, 0xFF) },
    ];

    private static readonly CanvasGradientStop[] GlassHdrStops =
    [
        new() { Position = 0.00f, Color = Hex(41, 0xF6, 0xFA, 0xFF) },
        new() { Position = 0.55f, Color = Hex(56, 0xD7, 0xE5, 0xF4) },
        new() { Position = 1.00f, Color = Hex(77, 0xCB, 0xDC, 0xEF) },
    ];

    private static readonly CanvasGradientStop[] GlassRimStops =
    [
        new() { Position = 0.00f, Color = Hex(66, 0xFF, 0xFF, 0xFF) },
        new() { Position = 1.00f, Color = Hex(46, 0xB8, 0xCA, 0xE0) },
    ];

    private static readonly CanvasGradientStop[] Bar1Stops =
    [
        new() { Position = 0.00f, Color = Hex(0xFF, 0x5C, 0xEB, 0xFF) },
        new() { Position = 1.00f, Color = Hex(0xFF, 0x25, 0xC9, 0xFA) },
    ];

    private static readonly CanvasGradientStop[] Bar2Stops =
    [
        new() { Position = 0.00f, Color = Hex(0xFF, 0x34, 0xB5, 0xFF) },
        new() { Position = 1.00f, Color = Hex(0xFF, 0x15, 0x8A, 0xF0) },
    ];

    private static readonly CanvasGradientStop[] Bar3Stops =
    [
        new() { Position = 0.00f, Color = Hex(0xFF, 0x0D, 0x84, 0xE8) },
        new() { Position = 1.00f, Color = Hex(0xFF, 0x00, 0x5D, 0xB8) },
    ];

    private static readonly CanvasGradientStop[] Bar4Stops =
    [
        new() { Position = 0.00f, Color = Hex(0xFF, 0x7B, 0x6E, 0xC6) },
        new() { Position = 1.00f, Color = Hex(0xFF, 0x5B, 0x4F, 0xA4) },
    ];

    private static readonly CanvasGradientStop[] ClockStops =
    [
        new() { Position = 0.00f, Color = Hex(0xFF, 0x70, 0xEC, 0xFF) },
        new() { Position = 0.46f, Color = Hex(0xFF, 0x27, 0xB2, 0xFA) },
        new() { Position = 1.00f, Color = Hex(0xFF, 0x0A, 0x6F, 0xD8) },
    ];

    private static readonly CanvasGradientStop[] ClockRimStops =
    [
        new() { Position = 0.00f, Color = Hex(41, 0xFF, 0xFF, 0xFF) },
        new() { Position = 1.00f, Color = Hex(8, 0xFF, 0xFF, 0xFF) },
    ];

    /// <summary>
    /// 按当前 CanvasDevice + DPI + 主题预烘焙的离屏 GPU 静态资源（仅游戏线程访问）。
    /// </summary>
    private sealed class BakedGpuLayers : IDisposable
    {
        public CanvasDevice Device = null!;
        public float Dpi;
        public bool IsDark;
        public bool IsHighContrast;

        public CanvasGeometry BackWinClip = null!;
        public CanvasGeometry FrontWinClip = null!;
        public CanvasGeometry BarsBaselineClip = null!;
        public CanvasStrokeStyle RoundStroke = null!;
        public CanvasTextFormat WordmarkFormat = null!;

        public CanvasRenderTarget? BackShadow;
        public CanvasRenderTarget? FrontShadow;
        public CanvasRenderTarget? AcrylicBleed;
        public CanvasRenderTarget? ClockDiscAndShadow;

        public bool Matches(CanvasDevice device, float dpi, bool isDark, bool isHighContrast) =>
            ReferenceEquals(Device, device)
            && MathF.Abs(Dpi - dpi) < 0.5f
            && IsDark == isDark
            && IsHighContrast == isHighContrast;

        public void Dispose()
        {
            BackShadow?.Dispose();
            FrontShadow?.Dispose();
            AcrylicBleed?.Dispose();
            ClockDiscAndShadow?.Dispose();
            BackWinClip?.Dispose();
            FrontWinClip?.Dispose();
            BarsBaselineClip?.Dispose();
            RoundStroke?.Dispose();
            WordmarkFormat?.Dispose();
        }
    }

    private sealed class SplashRuntime
    {
        public readonly object CacheLock = new();

        // 跨线程共享快照（UI 线程写配置、Win2D 游戏线程读）
        public volatile bool IsDark;
        public volatile bool IsHighContrast;
        public volatile bool ShellReadyForReveal;
        public volatile bool Disposed;
        public volatile bool ExitDispatched;
        public volatile bool FirstDrawSeen;
        public volatile bool FinalFrameDrawn;
        public volatile bool ShellPrepareDispatched;
        public volatile uint WordmarkArgb = PackArgb(0xE4, 0x00, 0x00, 0x00);

        // 游戏线程独占计时状态
        public long LastUpdateTimestamp;
        public double AnimElapsedMs;
        public double HoldElapsedMs;
        public float Progress;

        // UI 线程引用
        public DispatcherQueue? UiDispatcher;
        public Grid? RootGrid;
        public CanvasAnimatedControl? AnimatedCanvas;
        public bool Exiting;
        public bool Completed;
        public bool ShellPaintScheduled;
        public Microsoft.UI.Dispatching.DispatcherQueueTimer? ExitFallbackTimer;
        public Action? OnPrepareShell;
        public Action? OnCompleted;
        public BakedGpuLayers? Cache;

#if DEBUG
        public double? DebugFreezeMs;
        public string? DebugDumpPath;
        public bool DebugDumpDone;
        public bool DebugTrace;
        public long MountTimestamp;
        public int UpdateCount;
        public int DrawCount;
#endif
    }

    public static bool IsSkippedByEnvironment()
    {
        var raw = Environment.GetEnvironmentVariable("FLUENTTIME_SKIP_SPLASH");
        return string.Equals(raw?.Trim(), "1", StringComparison.Ordinal)
            || string.Equals(raw?.Trim(), "true", StringComparison.OrdinalIgnoreCase);
    }

    public override Element Render()
    {
        var runtimeRef = UseRef<SplashRuntime?>(null);
        var runtime = runtimeRef.Current ??= CreateRuntime();

        runtime.IsDark = Props.IsDark;
        runtime.IsHighContrast = Props.IsHighContrast;
        var wmColor = ResolveWordmarkColor(Props.IsDark, Props.IsHighContrast);
        runtime.WordmarkArgb = PackArgb(wmColor.A, wmColor.R, wmColor.G, wmColor.B);
        runtime.OnPrepareShell = Props.OnPrepareShell;
        runtime.OnCompleted = Props.OnCompleted;
        runtime.UiDispatcher ??= DispatcherQueue.GetForCurrentThread();

        // 主页在幕后挂载后，等当前 UI 帧提交完成后立刻通知游戏线程允许淡出揭幕
        if (Props.IsShellMounted && !runtime.ShellPaintScheduled)
        {
            runtime.ShellPaintScheduled = true;
            var dq = runtime.UiDispatcher;
            if (dq is not null)
            {
                dq.TryEnqueue(DispatcherQueuePriority.Normal, () =>
                {
                    if (!runtime.Disposed)
                    {
                        runtime.ShellReadyForReveal = true;
#if DEBUG
                        if (runtime.DebugTrace)
                        {
                            var wall = (Stopwatch.GetTimestamp() - runtime.MountTimestamp) * 1000.0 / Stopwatch.Frequency;
                            Console.Error.WriteLine($"[SplashTrace] ShellReadyForReveal=True @ wall={wall:F1}ms hold={runtime.HoldElapsedMs:F1}ms");
                        }
#endif
                    }
                });
            }
            else
            {
                runtime.ShellReadyForReveal = true;
            }
        }

        UseEffect(() =>
        {
            var rt = runtimeRef.Current;
            if (rt is null) return () => { };
            rt.Disposed = false;
            rt.UiDispatcher ??= DispatcherQueue.GetForCurrentThread();
#if DEBUG
            rt.MountTimestamp = Stopwatch.GetTimestamp();
#endif
            return () =>
            {
                rt.Disposed = true;
                StopFallbackTimer(rt);
                PauseAnimatedCanvas(rt);
                DisposeCache(rt);
            };
        });

        void RequestSkip()
        {
            var rt = runtimeRef.Current;
            if (rt is null || rt.Disposed || rt.Exiting || rt.Completed) return;
            if (!rt.ShellPrepareDispatched)
            {
                rt.ShellPrepareDispatched = true;
                rt.OnPrepareShell?.Invoke();
            }
            rt.ExitDispatched = true;
            BeginExitTransition(rt);
        }

        var animatedLogo = (Win2DAnimatedCanvas(
            onUpdate: static (args, stateObj) =>
            {
                if (stateObj is SplashRuntime rt)
                {
                    StepAnimationOnGameThread(rt);
                }
            },
            onDraw: static (session, args, stateObj) =>
            {
                if (stateObj is not SplashRuntime rt || rt.Disposed) return;

                rt.FirstDrawSeen = true;
                var p = rt.Progress;
                DrawAnimatedSplash(session, rt, p);
                if (p >= 0.999f)
                {
                    rt.FinalFrameDrawn = true;
                }
#if DEBUG
                rt.DrawCount++;
                if (!rt.DebugDumpDone && !string.IsNullOrEmpty(rt.DebugDumpPath) && rt.DebugFreezeMs is not null)
                {
                    rt.DebugDumpDone = true;
                    DumpDebugCanvasFrame(session.Device, session.Dpi, rt, p, rt.DebugDumpPath);
                }
#endif
            },
            drawState: runtime,
            isPaused: false) with
        {
            ClearColor = Colors.Transparent,
            UseSharedDevice = true,
            TargetElapsedTime = TimeSpan.FromTicks(TimeSpan.TicksPerSecond / 120),
            Setters =
            [
                ctrl =>
                {
                    ctrl.IsFixedTimeStep = true;
                    if (runtimeRef.Current is { } rt)
                    {
                        rt.AnimatedCanvas = ctrl;
                        rt.UiDispatcher ??= ctrl.DispatcherQueue;
                    }
                }
            ]
        })
        .Size(CanvasDipWidth, CanvasDipHeight)
        .HAlign(HorizontalAlignment.Center)
        .VAlign(VerticalAlignment.Center)
        .Margin(0, 0, 0, 12)
        .OnUnmount(fe =>
        {
            if (fe is CanvasAnimatedControl ctrl)
            {
                try { ctrl.Paused = true; } catch { }
            }
            if (runtimeRef.Current is { } rt)
            {
                rt.AnimatedCanvas = null;
                DisposeCache(rt);
            }
        })
        .AccessibilityHidden();

        var backdropRef = Props.IsHighContrast
            ? Theme.Ref("SystemColorWindowColorBrush")
            : Theme.Ref("SolidBackgroundFillColorBaseBrush");

        return Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Star()],
                animatedLogo)
            .Background(backdropRef)
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch)
            .OnPointerPressed((_, _) => RequestSkip())
            .OnKeyDown((_, e) =>
            {
                if (e.Key is VirtualKey.Escape or VirtualKey.Space or VirtualKey.Enter)
                {
                    e.Handled = true;
                    RequestSkip();
                }
            })
            .IsTabStop(true)
            .Set(grid =>
            {
                Microsoft.UI.Xaml.Controls.Canvas.SetZIndex(grid, 100);
                if (runtimeRef.Current is { } rt)
                {
                    rt.RootGrid = grid;
                    rt.UiDispatcher ??= grid.DispatcherQueue;
                }
            })
            .OnUnmount(fe =>
            {
                if (runtimeRef.Current is { } rt)
                {
                    rt.RootGrid = null;
                    StopFallbackTimer(rt);
                    PauseAnimatedCanvas(rt);
                    DisposeCache(rt);
                }
                if (fe is UIElement el)
                {
                    try
                    {
                        var v = ElementCompositionPreview.GetElementVisual(el);
                        v.StopAnimation("Opacity");
                        v.StopAnimation("Scale");
                    }
                    catch { }
                }
            })
            .AutomationName(L10n.T("FluentTime 启动动画"));
    }

    private static SplashRuntime CreateRuntime()
    {
        var rt = new SplashRuntime();
#if DEBUG
        rt.DebugTrace = string.Equals(
            Environment.GetEnvironmentVariable("FLUENTTIME_SPLASH_TRACE")?.Trim(),
            "1",
            StringComparison.Ordinal);
        rt.DebugDumpPath = Environment.GetEnvironmentVariable("FLUENTTIME_SPLASH_DUMP_RAW")?.Trim();
        var freezeRaw = Environment.GetEnvironmentVariable("FLUENTTIME_SPLASH_FREEZE_MS");
        if (!string.IsNullOrWhiteSpace(freezeRaw)
            && double.TryParse(freezeRaw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var freezeMs)
            && freezeMs >= 0)
        {
            rt.DebugFreezeMs = freezeMs;
            rt.Progress = Math.Clamp((float)(freezeMs / RevealDurationMs), 0f, 1f);
        }
#endif
        return rt;
    }

    private static Color ResolveWordmarkColor(bool isDark, bool isHighContrast)
    {
        if (isHighContrast)
        {
            try
            {
                if (Application.Current?.Resources.TryGetValue("SystemColorWindowTextColor", out var cObj) == true
                    && cObj is Color hcColor)
                {
                    return hcColor;
                }
            }
            catch { }
            return isDark ? Colors.White : Colors.Black;
        }

        // Fluent 2 TextFillColorPrimary: Light #E4000000 / Dark #FFFFFFFF
        return isDark ? Colors.White : Hex(0xE4, 0x00, 0x00, 0x00);
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Win2D 游戏线程状态机（纯数值演算，零 WinUI 控件访问）
    // ──────────────────────────────────────────────────────────────────────────

    private static void StepAnimationOnGameThread(SplashRuntime rt)
    {
        if (rt.Disposed || rt.ExitDispatched) return;

#if DEBUG
        if (rt.DebugFreezeMs is { } frozen)
        {
            rt.Progress = Math.Clamp((float)(frozen / RevealDurationMs), 0f, 1f);
            return;
        }
#endif

        // 严格等待首次真实 OnDraw 上屏后再起表，杜绝冷启动吞掉前半段动作
        if (!rt.FirstDrawSeen) return;

        var now = Stopwatch.GetTimestamp();
        double dtMs;
        if (rt.LastUpdateTimestamp == 0)
        {
            rt.LastUpdateTimestamp = now;
            dtMs = 0.0;
        }
        else
        {
            var rawDt = (now - rt.LastUpdateTimestamp) * 1000.0 / Stopwatch.Frequency;
            rt.LastUpdateTimestamp = now;
            dtMs = Math.Clamp(rawDt, 0.0, MaxFrameDeltaMs);
        }

#if DEBUG
        rt.UpdateCount++;
#endif

        if (rt.AnimElapsedMs < RevealDurationMs)
        {
            rt.AnimElapsedMs = Math.Min(RevealDurationMs, rt.AnimElapsedMs + dtMs);
            rt.Progress = (float)(rt.AnimElapsedMs / RevealDurationMs);

            // p >= 0.40 起由独立游戏线程继续 120fps 顺滑播完，同时让 UI 线程于 ZIndex=100 幕布后并行挂载已命中缓存的主页
            if (rt.Progress >= 0.40f && !rt.ShellPrepareDispatched)
            {
                rt.ShellPrepareDispatched = true;
                DispatchToUi(rt, static state => state.OnPrepareShell?.Invoke());
            }

#if DEBUG
            if (rt.DebugTrace && (rt.UpdateCount <= 5 || rt.UpdateCount % 15 == 0 || rt.Progress >= 1f))
            {
                Console.Error.WriteLine($"[SplashTrace] Upd #{rt.UpdateCount} anim={rt.AnimElapsedMs:F1}ms p={rt.Progress:F3} draws={rt.DrawCount}");
            }
#endif
            return;
        }

        rt.Progress = 1f;
        if (!rt.FinalFrameDrawn) return;

        // 兜底确保主页已挂载
        if (!rt.ShellPrepareDispatched)
        {
            rt.ShellPrepareDispatched = true;
            DispatchToUi(rt, static state => state.OnPrepareShell?.Invoke());
        }

        rt.HoldElapsedMs += dtMs;
        var readyToExit = (rt.HoldElapsedMs >= SettleHoldMs && rt.ShellReadyForReveal)
                       || rt.HoldElapsedMs >= ShellWaitSafetyCapMs;

        if (readyToExit && !rt.ExitDispatched)
        {
            rt.ExitDispatched = true;
#if DEBUG
            if (rt.DebugTrace)
            {
                var wall = (Stopwatch.GetTimestamp() - rt.MountTimestamp) * 1000.0 / Stopwatch.Frequency;
                Console.Error.WriteLine($"[SplashTrace] Exit triggered: anim={rt.AnimElapsedMs:F1}ms hold={rt.HoldElapsedMs:F1}ms shellReady={rt.ShellReadyForReveal} wall={wall:F1}ms updates={rt.UpdateCount} draws={rt.DrawCount}");
            }
#endif
            DispatchToUi(rt, BeginExitTransition);
        }
    }

    private static void DispatchToUi(SplashRuntime rt, Action<SplashRuntime> action)
    {
        if (rt.Disposed) return;
        var dq = rt.UiDispatcher;
        if (dq is not null)
        {
            dq.TryEnqueue(() =>
            {
                if (!rt.Disposed)
                {
                    action(rt);
                }
            });
        }
    }

    private static void PauseAnimatedCanvas(SplashRuntime rt)
    {
        if (rt.AnimatedCanvas is { } ctrl)
        {
            try { ctrl.Paused = true; } catch { }
        }
    }

    private static void DisposeCache(SplashRuntime rt)
    {
        lock (rt.CacheLock)
        {
            if (rt.Cache is { } cache)
            {
                rt.Cache = null;
                try { cache.Dispose(); } catch { }
            }
        }
    }

    private static void BeginExitTransition(SplashRuntime rt)
    {
        if (rt.Exiting || rt.Completed || rt.Disposed) return;
        rt.Exiting = true;

        // 终帧已定格在 SwapChain，立即暂停游戏循环，仅由 DirectComposition 执行 220ms 淡出揭幕
        PauseAnimatedCanvas(rt);

        var root = rt.RootGrid;
        if (root is null)
        {
            FinishSplash(rt);
            return;
        }

        root.IsHitTestVisible = false;

        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(root);
            var compositor = visual.Compositor;

            var w = (float)Math.Max(1.0, root.ActualWidth);
            var h = (float)Math.Max(1.0, root.ActualHeight);
            visual.CenterPoint = new Vector3(w * 0.5f, h * 0.5f, 0f);

            var easing = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.1f, 0.9f),
                new Vector2(0.2f, 1.0f));
            var duration = TimeSpan.FromMilliseconds(ExitDurationMs);

            var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);

            var opacityAnim = compositor.CreateScalarKeyFrameAnimation();
            opacityAnim.InsertKeyFrame(0f, 1f);
            opacityAnim.InsertKeyFrame(1f, 0f, easing);
            opacityAnim.Duration = duration;

            var scaleAnim = compositor.CreateVector3KeyFrameAnimation();
            scaleAnim.InsertKeyFrame(0f, Vector3.One);
            scaleAnim.InsertKeyFrame(1f, new Vector3(1.028f, 1.028f, 1f), easing);
            scaleAnim.Duration = duration;

            visual.StartAnimation("Opacity", opacityAnim);
            visual.StartAnimation("Scale", scaleAnim);

            batch.End();
            batch.Completed += (_, _) =>
            {
                if (rt.Disposed || rt.Completed) return;
                if (root.DispatcherQueue is { } dq && !dq.HasThreadAccess)
                {
                    dq.TryEnqueue(() => FinishSplash(rt));
                }
                else
                {
                    FinishSplash(rt);
                }
            };

            if (root.DispatcherQueue is { } fallbackDq)
            {
                var timer = fallbackDq.CreateTimer();
                timer.Interval = TimeSpan.FromMilliseconds(ExitDurationMs + 140);
                timer.IsRepeating = false;
                timer.Tick += (_, _) => FinishSplash(rt);
                rt.ExitFallbackTimer = timer;
                timer.Start();
            }
        }
        catch
        {
            FinishSplash(rt);
        }
    }

    private static void StopFallbackTimer(SplashRuntime rt)
    {
        if (rt.ExitFallbackTimer is { } timer)
        {
            rt.ExitFallbackTimer = null;
            try { timer.Stop(); } catch { }
        }
    }

    private static void FinishSplash(SplashRuntime rt)
    {
        if (rt.Completed) return;
        rt.Completed = true;
        StopFallbackTimer(rt);
        PauseAnimatedCanvas(rt);
        DisposeCache(rt);
#if DEBUG
        if (rt.DebugTrace)
        {
            var wall = (Stopwatch.GetTimestamp() - rt.MountTimestamp) * 1000.0 / Stopwatch.Frequency;
            Console.Error.WriteLine($"[SplashTrace] FinishSplash wall={wall:F1}ms draws={rt.DrawCount}");
        }
#endif
        if (!rt.Disposed)
        {
            rt.OnCompleted?.Invoke();
        }
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Win2D GPU 离屏预烘焙（按设备/DPI/主题仅烘焙一次，单帧绘制 < 0.3ms）
    // ──────────────────────────────────────────────────────────────────────────

    private static BakedGpuLayers EnsureGpuCache(
        CanvasDrawingSession session,
        SplashRuntime rt,
        bool isDark,
        bool isHighContrast)
    {
        var device = session.Device;
        var dpi = session.Dpi;
        lock (rt.CacheLock)
        {
            if (rt.Cache is { } existing && existing.Matches(device, dpi, isDark, isHighContrast))
            {
                return existing;
            }

            if (rt.Cache is { } old)
            {
                rt.Cache = null;
                try { old.Dispose(); } catch { }
            }

            var cache = new BakedGpuLayers
            {
                Device = device,
                Dpi = dpi,
                IsDark = isDark,
                IsHighContrast = isHighContrast,
                BackWinClip = CanvasGeometry.CreateRoundedRectangle(device, ToDipRect(62f, 148f, 620f, 524f), 46f * Scale, 46f * Scale),
                FrontWinClip = CanvasGeometry.CreateRoundedRectangle(device, ToDipRect(198f, 326f, 632f, 526f), 46f * Scale, 46f * Scale),
                BarsBaselineClip = CanvasGeometry.CreateRectangle(device, ToDipRect(240f, 420f, 550f, 358f)),
                RoundStroke = new CanvasStrokeStyle
                {
                    StartCap = CanvasCapStyle.Round,
                    EndCap = CanvasCapStyle.Round,
                    LineJoin = CanvasLineJoin.Round
                },
                WordmarkFormat = new CanvasTextFormat
                {
                    FontFamily = "Segoe UI Variable Display, Segoe UI",
                    FontSize = 26f,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = CanvasHorizontalAlignment.Center,
                    VerticalAlignment = CanvasVerticalAlignment.Top
                }
            };

            if (!isHighContrast)
            {
                cache.BackShadow = BakeRectShadow(
                    device, dpi,
                    ToDipRect(62f, 148f, 620f, 524f), 46f * Scale,
                    0f, 18f * Scale, 24f * Scale,
                    Hex(isDark ? (byte)108 : (byte)56, 0x00, 0x2B, 0x5C));

                cache.FrontShadow = BakeRectShadow(
                    device, dpi,
                    ToDipRect(198f, 326f, 632f, 526f), 46f * Scale,
                    0f, 22f * Scale, 28f * Scale,
                    Hex(isDark ? (byte)98 : (byte)46, 0x00, 0x22, 0x4A));

                var bleedTarget = new CanvasRenderTarget(device, CanvasDipWidth, CanvasDipHeight, dpi);
                using (var tds = bleedTarget.CreateDrawingSession())
                {
                    tds.Clear(Colors.Transparent);
                    tds.Antialiasing = CanvasAntialiasing.Antialiased;
                    using var bleedCmd = new CanvasCommandList(device);
                    using (var bds = bleedCmd.CreateDrawingSession())
                    {
                        bds.Antialiasing = CanvasAntialiasing.Antialiased;
                        using var backBrush = CreateLinearBrush(bds, BackWinStops, 62f, 148f, 682f, 672f);
                        bds.FillRoundedRectangle(ToDipRect(62f, 148f, 620f, 524f), 46f * Scale, 46f * Scale, backBrush);
                    }

                    using var blur = new GaussianBlurEffect
                    {
                        Source = bleedCmd,
                        BlurAmount = 52f * Scale,
                        BorderMode = EffectBorderMode.Soft
                    };
                    tds.DrawImage(blur);
                }
                cache.AcrylicBleed = bleedTarget;
            }

            var clockTarget = new CanvasRenderTarget(device, CanvasDipWidth, CanvasDipHeight, dpi);
            using (var cds = clockTarget.CreateDrawingSession())
            {
                cds.Clear(Colors.Transparent);
                cds.Antialiasing = CanvasAntialiasing.Antialiased;
                var center = ToDipPoint(824f, 336f);

                using var discCmd = new CanvasCommandList(device);
                using (var dds = discCmd.CreateDrawingSession())
                {
                    dds.Antialiasing = CanvasAntialiasing.Antialiased;
                    using var discBrush = CreateLinearBrush(dds, ClockStops, 726f, 238f, 928f, 440f);
                    dds.FillCircle(center, 134f * Scale, discBrush);
                }

                if (!isHighContrast)
                {
                    using var shadow = new ShadowEffect
                    {
                        Source = discCmd,
                        BlurAmount = 20f * Scale,
                        ShadowColor = Hex(isDark ? (byte)118 : (byte)77, 0x00, 0x4A, 0x9E)
                    };
                    cds.DrawImage(shadow, -2f * Scale, 14f * Scale);
                }

                cds.DrawImage(discCmd);
            }
            cache.ClockDiscAndShadow = clockTarget;

            rt.Cache = cache;
            return cache;
        }
    }

    private static CanvasRenderTarget BakeRectShadow(
        CanvasDevice device,
        float dpi,
        Rect rect,
        float rx,
        float dx,
        float dy,
        float blurAmount,
        Color shadowColor)
    {
        var target = new CanvasRenderTarget(device, CanvasDipWidth, CanvasDipHeight, dpi);
        using var tds = target.CreateDrawingSession();
        tds.Clear(Colors.Transparent);
        tds.Antialiasing = CanvasAntialiasing.Antialiased;

        using var maskCmd = new CanvasCommandList(device);
        using (var mds = maskCmd.CreateDrawingSession())
        {
            mds.Antialiasing = CanvasAntialiasing.Antialiased;
            mds.FillRoundedRectangle(rect, rx, rx, Colors.Black);
        }

        using var shadow = new ShadowEffect
        {
            Source = maskCmd,
            BlurAmount = blurAmount,
            ShadowColor = shadowColor
        };
        tds.DrawImage(shadow, dx, dy);
        return target;
    }

    // ──────────────────────────────────────────────────────────────────────────
    // 同帧同步绘制图标与 DirectWrite 品牌字标（60/120/144Hz 绝对锁帧）
    // ──────────────────────────────────────────────────────────────────────────

    private static void DrawAnimatedSplash(CanvasDrawingSession session, SplashRuntime rt, float p)
    {
        var isDark = rt.IsDark;
        var isHighContrast = rt.IsHighContrast;

        session.Antialiasing = CanvasAntialiasing.Antialiased;
        session.TextAntialiasing = CanvasTextAntialiasing.Grayscale;
        var cache = EnsureGpuCache(session, rt, isDark, isHighContrast);

        // 1. 底层蓝色窗口 (#back-window): 4% -> 30%
        var backOpacity = SampleSettle(WindowProgress(p, 0.04f, 0.14f));
        if (backOpacity > 0.002f)
        {
            var backMove = SampleFluentDecel(WindowProgress(p, 0.04f, 0.30f));
            var backTx = Lerp(-14f, 0f, backMove);
            var backTy = Lerp(16f, 0f, backMove);
            var backScale = Lerp(0.92f, 1f, backMove);

            var backHdrT = SampleSettle(WindowProgress(p, 0.09f, 0.33f));
            DrawBackWindow(session, cache, backOpacity, backTx, backTy, backScale, backHdrT, Lerp(-10f, 0f, backHdrT));
        }

        // 2. 前景 Acrylic 磨砂分析窗口 (#front-window): 15% -> 48%
        var frontOpacity = SampleSettle(WindowProgress(p, 0.15f, 0.27f));
        if (frontOpacity > 0.002f)
        {
            float frontTx, frontTy, frontScale;
            if (p <= 0.34f)
            {
                var u = SampleNarrative(WindowProgress(p, 0.15f, 0.34f));
                frontTx = Lerp(22f, 5f, u);
                frontTy = Lerp(38f, 7f, u);
                frontScale = Lerp(0.93f, 0.988f, u);
            }
            else
            {
                var u = SampleSettle(WindowProgress(p, 0.34f, 0.48f));
                frontTx = Lerp(5f, 0f, u);
                frontTy = Lerp(7f, 0f, u);
                frontScale = Lerp(0.988f, 1f, u);
            }

            var acrylicBloom = SampleRefract(WindowProgress(p, 0.24f, 0.56f));
            var frontHdrT = SampleFluentDecel(WindowProgress(p, 0.26f, 0.52f));
            var frontRimAlpha = Lerp(0.30f, 1f, SampleRefract(WindowProgress(p, 0.72f, 0.97f)));

            DrawFrontWindow(session, cache, p, frontOpacity, frontTx, frontTy, frontScale, acrylicBloom, frontHdrT, frontRimAlpha);
        }

        // 3. 右上悬浮圆形时钟徽章 (#clock-badge): 40% -> 76% + 指针 56% -> 100%
        var clockOpacity = SampleSettle(WindowProgress(p, 0.40f, 0.49f));
        if (clockOpacity > 0.002f)
        {
            float clockTx, clockTy, clockScale;
            if (p <= 0.55f)
            {
                var u = SampleNarrative(WindowProgress(p, 0.40f, 0.55f));
                clockTx = Lerp(26f, 4f, u);
                clockTy = Lerp(-24f, -10f, u);
                clockScale = Lerp(0.76f, 0.985f, u);
            }
            else if (p <= 0.65f)
            {
                var u = SampleNarrative(WindowProgress(p, 0.55f, 0.65f));
                clockTx = Lerp(4f, 0f, u);
                clockTy = Lerp(-10f, 0f, u);
                clockScale = Lerp(0.985f, 1.024f, u);
            }
            else
            {
                var u = SampleSettle(WindowProgress(p, 0.65f, 0.76f));
                clockTx = 0f;
                clockTy = 0f;
                clockScale = Lerp(1.024f, 1f, u);
            }

            DrawClockBadge(session, cache, p, clockOpacity, clockTx, clockTy, clockScale, isHighContrast);
        }

        // 4. DirectWrite 品牌字标同步浮现（52% -> 88%，与指针合拢同帧锁定）
        var wordT = SampleFluentDecel(WindowProgress(p, 0.52f, 0.88f));
        if (wordT > 0.002f)
        {
            var y = WordmarkBaseY + (1f - wordT) * 8f;
            var baseCol = UnpackArgb(rt.WordmarkArgb);
            var col = Color.FromArgb((byte)Math.Clamp((int)MathF.Round(baseCol.A * wordT), 0, 255), baseCol.R, baseCol.G, baseCol.B);
            session.DrawText("FluentTime", new Rect(0, y, CanvasDipWidth, 44), col, cache.WordmarkFormat);
        }
    }

    private static void DrawBackWindow(
        CanvasDrawingSession session,
        BakedGpuLayers cache,
        float opacity,
        float tx,
        float ty,
        float scale,
        float hdrOpacity,
        float hdrDy)
    {
        var prev = session.Transform;
        session.Transform = PivotTransform(372f, 410f, tx, ty, scale) * prev;
        using (session.CreateLayer(opacity))
        {
            if (cache.BackShadow is not null)
            {
                session.DrawImage(cache.BackShadow);
            }

            var rect = ToDipRect(62f, 148f, 620f, 524f);
            using (session.CreateLayer(1f, cache.BackWinClip))
            {
                using var bodyBrush = CreateLinearBrush(session, BackWinStops, 62f, 148f, 682f, 672f);
                session.FillRectangle(rect, bodyBrush);

                if (hdrOpacity > 0.002f)
                {
                    using var hdrBrush = CreateLinearBrush(session, BackHdrStops, 62f, 148f + hdrDy, 682f, 232f + hdrDy);
                    using (session.CreateLayer(hdrOpacity))
                    {
                        session.FillRectangle(ToDipRect(62f, 148f + hdrDy, 620f, 84f), hdrBrush);
                    }
                }
            }

            session.DrawRoundedRectangle(ToDipRect(63f, 149f, 618f, 522f), 45f * Scale, 45f * Scale, Hex(15, 0xFF, 0xFF, 0xFF), 2f * Scale);
        }
        session.Transform = prev;
    }

    private static void DrawFrontWindow(
        CanvasDrawingSession session,
        BakedGpuLayers cache,
        float p,
        float opacity,
        float tx,
        float ty,
        float scale,
        float acrylicBloom,
        float hdrT,
        float rimAlpha)
    {
        var prev = session.Transform;
        session.Transform = PivotTransform(514f, 589f, tx, ty, scale) * prev;
        using (session.CreateLayer(opacity))
        {
            if (cache.FrontShadow is not null)
            {
                session.DrawImage(cache.FrontShadow);
            }

            var rect = ToDipRect(198f, 326f, 632f, 526f);
            using (session.CreateLayer(1f, cache.FrontWinClip))
            {
                using var baseBrush = CreateLinearBrush(session, GlassBaseStops, 198f, 326f, 830f, 852f);
                session.FillRectangle(rect, baseBrush);

                if (acrylicBloom > 0.002f && cache.AcrylicBleed is not null)
                {
                    using (session.CreateLayer(0.62f * acrylicBloom))
                    {
                        session.DrawImage(cache.AcrylicBleed);
                    }
                }

                using var bodyBrush = CreateLinearBrush(session, GlassBodyStops, 198f, 326f, 830f, 852f);
                session.FillRectangle(rect, bodyBrush);

                if (hdrT > 0.002f)
                {
                    var hdrDy = Lerp(-8f, 0f, hdrT);
                    using var hdrBrush = CreateLinearBrush(session, GlassHdrStops, 198f, 326f + hdrDy, 830f, 410f + hdrDy);
                    using (session.CreateLayer(hdrT))
                    {
                        session.FillRectangle(ToDipRect(198f, 326f + hdrDy, 632f, 84f), hdrBrush);
                        session.DrawLine(
                            ToDipPoint(198f, 410f + hdrDy),
                            ToDipPoint(830f, 410f + hdrDy),
                            Hex(97, 0xFF, 0xFF, 0xFF),
                            2f * Scale);
                    }
                }

                using (session.CreateLayer(1f, cache.BarsBaselineClip))
                {
                    DrawUsageBar(session, p, 273f, 662f, 116f, 124f, 0.300f, 0.540f, 0.370f, Bar1Stops);
                    DrawUsageBar(session, p, 405f, 600f, 178f, 186f, 0.350f, 0.595f, 0.420f, Bar2Stops);
                    DrawUsageBar(session, p, 537f, 536f, 242f, 250f, 0.400f, 0.650f, 0.470f, Bar3Stops);
                    DrawUsageBar(session, p, 669f, 474f, 304f, 312f, 0.450f, 0.710f, 0.520f, Bar4Stops);
                }
            }

            using var rimBrush = CreateLinearBrush(session, GlassRimStops, 198f, 326f, 830f, 852f);
            using (session.CreateLayer(rimAlpha))
            {
                session.DrawRoundedRectangle(ToDipRect(199f, 327f, 630f, 524f), 45f * Scale, 45f * Scale, rimBrush, 2f * Scale);
            }
        }
        session.Transform = prev;
    }

    private static void DrawUsageBar(
        CanvasDrawingSession ds,
        float p,
        float x,
        float y,
        float h,
        float startOffsetY,
        float startP,
        float endP,
        float fadeEndP,
        CanvasGradientStop[] stops)
    {
        var alpha = SampleSettle(WindowProgress(p, startP, fadeEndP));
        if (alpha <= 0.002f) return;

        var rise = SampleFluentDecel(WindowProgress(p, startP, endP));
        var dy = Lerp(startOffsetY, 0f, rise);
        var rect = ToDipRect(x, y + dy, 86f, h);
        var rx = 22f * Scale;

        using var brush = CreateLinearBrush(ds, stops, x, y + dy, x, y + h + dy);
        using (ds.CreateLayer(alpha))
        {
            ds.FillRoundedRectangle(rect, rx, rx, brush);
        }
    }

    private static void DrawClockBadge(
        CanvasDrawingSession session,
        BakedGpuLayers cache,
        float p,
        float opacity,
        float tx,
        float ty,
        float scale,
        bool isHighContrast)
    {
        var prev = session.Transform;
        session.Transform = PivotTransform(824f, 336f, tx, ty, scale) * prev;
        using (session.CreateLayer(opacity))
        {
            if (cache.ClockDiscAndShadow is not null)
            {
                session.DrawImage(cache.ClockDiscAndShadow);
            }

            var rimAlpha = Lerp(0.25f, 1f, SampleRefract(WindowProgress(p, 0.76f, 1.00f)));
            using var rimBrush = CreateLinearBrush(session, ClockRimStops, 700f, 210f, 948f, 462f);
            using (session.CreateLayer(rimAlpha))
            {
                session.DrawCircle(ToDipPoint(824f, 336f), 133f * Scale, rimBrush, 2.5f * Scale);
            }

            if (p > 0.56f)
            {
                var hourVis = SampleSettle(WindowProgress(p, 0.59f, 0.62f));
                var hourLen = SampleNarrative(WindowProgress(p, 0.59f, 0.76f));
                var hourDeg = p <= 0.80f
                    ? Lerp(-28f, 2.5f, SampleNarrative(WindowProgress(p, 0.59f, 0.80f)))
                    : Lerp(2.5f, 0f, SampleSettle(WindowProgress(p, 0.80f, 0.89f)));

                var minVis = SampleSettle(WindowProgress(p, 0.63f, 0.66f));
                var minLen = SampleNarrative(WindowProgress(p, 0.63f, 0.80f));
                var minDeg = p <= 0.84f
                    ? Lerp(-44f, 2.2f, SampleNarrative(WindowProgress(p, 0.63f, 0.84f)))
                    : Lerp(2.2f, 0f, SampleSettle(WindowProgress(p, 0.84f, 0.95f)));

                var pivotAlpha = SampleNarrative(WindowProgress(p, 0.56f, 0.65f));
                var pivotScale = p <= 0.65f
                    ? Lerp(0f, 1.10f, pivotAlpha)
                    : Lerp(1.10f, 1f, SampleSettle(WindowProgress(p, 0.65f, 0.73f)));

                if (!isHighContrast)
                {
                    var shadowColor = Hex(72, 0x00, 0x2D, 0x72);
                    var shadowDy = 5.5f * Scale;
                    DrawClockHand(session, 824f, 344f, 776f, 314f, hourLen, hourDeg, hourVis, shadowColor, shadowDy, cache.RoundStroke);
                    DrawClockHand(session, 824f, 344f, 884f, 288f, minLen, minDeg, minVis, shadowColor, shadowDy, cache.RoundStroke);
                    if (pivotAlpha > 0.002f && pivotScale > 0.001f)
                    {
                        using (session.CreateLayer(pivotAlpha))
                        {
                            var pc = ToDipPoint(824f, 344f);
                            session.FillCircle(new Vector2(pc.X, pc.Y + shadowDy), 15.5f * Scale * pivotScale, shadowColor);
                        }
                    }
                }

                DrawClockHand(session, 824f, 344f, 776f, 314f, hourLen, hourDeg, hourVis, Colors.White, 0f, cache.RoundStroke);
                DrawClockHand(session, 824f, 344f, 884f, 288f, minLen, minDeg, minVis, Colors.White, 0f, cache.RoundStroke);

                if (pivotAlpha > 0.002f && pivotScale > 0.001f)
                {
                    using (session.CreateLayer(pivotAlpha))
                    {
                        session.FillCircle(ToDipPoint(824f, 344f), 15f * Scale * pivotScale, Colors.White);
                    }
                }
            }
        }
        session.Transform = prev;
    }

    private static void DrawClockHand(
        CanvasDrawingSession ds,
        float cx,
        float cy,
        float endX,
        float endY,
        float drawFraction,
        float angleDeg,
        float opacity,
        Color color,
        float offsetDipY,
        CanvasStrokeStyle strokeStyle)
    {
        if (drawFraction <= 0.005f || opacity <= 0.002f) return;

        var rad = angleDeg * (MathF.PI / 180f);
        var cos = MathF.Cos(rad);
        var sin = MathF.Sin(rad);
        var dx = (endX - cx) * drawFraction;
        var dy = (endY - cy) * drawFraction;
        var p0 = ToDipPoint(cx, cy);
        var p1 = ToDipPoint(cx + (dx * cos - dy * sin), cy + (dx * sin + dy * cos));

        using (ds.CreateLayer(opacity))
        {
            ds.DrawLine(
                new Vector2(p0.X, p0.Y + offsetDipY),
                new Vector2(p1.X, p1.Y + offsetDipY),
                color,
                21f * Scale,
                strokeStyle);
        }
    }

    // ──────────────────────────────────────────────────────────────────────────
    // 坐标换算与精确 Cubic-Bézier 缓动求解器
    // ──────────────────────────────────────────────────────────────────────────

    private static Vector2 ToDipPoint(float x, float y) =>
        new(IconOriginX + x * Scale, IconOriginY + y * Scale);

    private static Rect ToDipRect(float x, float y, float w, float h) =>
        new(IconOriginX + x * Scale, IconOriginY + y * Scale, w * Scale, h * Scale);

    private static Matrix3x2 PivotTransform(float pivotX, float pivotY, float tx, float ty, float scale)
    {
        var pivot = ToDipPoint(pivotX, pivotY);
        return Matrix3x2.CreateScale(scale, scale, pivot)
             * Matrix3x2.CreateTranslation(tx * Scale, ty * Scale);
    }

    private static CanvasLinearGradientBrush CreateLinearBrush(
        ICanvasResourceCreator creator,
        CanvasGradientStop[] stops,
        float x1,
        float y1,
        float x2,
        float y2) =>
        new(creator, stops)
        {
            StartPoint = ToDipPoint(x1, y1),
            EndPoint = ToDipPoint(x2, y2)
        };

    private static Color Hex(byte a, byte r, byte g, byte b) => Color.FromArgb(a, r, g, b);

    private static uint PackArgb(byte a, byte r, byte g, byte b) =>
        ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;

    private static Color UnpackArgb(uint argb) =>
        Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static float WindowProgress(float p, float start, float end)
    {
        if (p <= start) return 0f;
        if (p >= end) return 1f;
        return (p - start) / (end - start);
    }

    private static float SampleFluentDecel(float x) => SampleCubicBezier(0.10f, 0.90f, 0.20f, 1.00f, x);
    private static float SampleNarrative(float x) => SampleCubicBezier(0.22f, 1.00f, 0.36f, 1.00f, x);
    private static float SampleSettle(float x) => SampleCubicBezier(0.16f, 1.00f, 0.30f, 1.00f, x);
    private static float SampleRefract(float x) => SampleCubicBezier(0.40f, 0.00f, 0.20f, 1.00f, x);

    private static float SampleCubicBezier(float x1, float y1, float x2, float y2, float x)
    {
        if (x <= 0f) return 0f;
        if (x >= 1f) return 1f;

        float lo = 0f, hi = 1f, t = x;
        for (var i = 0; i < 6; i++)
        {
            var bx = EvalBezier(x1, x2, t) - x;
            if (MathF.Abs(bx) < 1e-5f) break;
            if (bx < 0f) lo = t;
            else hi = t;

            var dx = EvalBezierDeriv(x1, x2, t);
            if (dx > 1e-4f)
            {
                var next = t - bx / dx;
                t = next > lo && next < hi ? next : (lo + hi) * 0.5f;
            }
            else
            {
                t = (lo + hi) * 0.5f;
            }
        }

        return EvalBezier(y1, y2, t);
    }

    private static float EvalBezier(float p1, float p2, float t)
    {
        var mt = 1f - t;
        return (3f * mt * mt * t * p1) + (3f * mt * t * t * p2) + (t * t * t);
    }

    private static float EvalBezierDeriv(float p1, float p2, float t)
    {
        var mt = 1f - t;
        return (3f * mt * mt * p1) + (6f * mt * t * (p2 - p1)) + (3f * t * t * (1f - p2));
    }

#if DEBUG
    private static void DumpDebugCanvasFrame(CanvasDevice device, float dpi, SplashRuntime rt, float p, string outPath)
    {
        try
        {
            using var target = new CanvasRenderTarget(device, CanvasDipWidth, CanvasDipHeight, dpi);
            using (var ds = target.CreateDrawingSession())
            {
                ds.Clear(rt.IsDark ? Hex(0xFF, 0x20, 0x20, 0x20) : Hex(0xFF, 0xF3, 0xF3, 0xF3));
                DrawAnimatedSplash(ds, rt, p);
            }
            var bytes = target.GetPixelBytes();
            var w = (int)target.SizeInPixels.Width;
            var h = (int)target.SizeInPixels.Height;
            var parent = System.IO.Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(parent)) System.IO.Directory.CreateDirectory(parent);
            using var fs = System.IO.File.Create(outPath);
            using var bw = new System.IO.BinaryWriter(fs);
            bw.Write(w);
            bw.Write(h);
            bw.Write(bytes);
        }
        catch { }
    }
#endif
}
