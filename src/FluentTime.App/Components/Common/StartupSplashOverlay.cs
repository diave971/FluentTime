using System;
using System.Collections.Generic;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Effects;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Composition;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Windows.Foundation;
using Microsoft.Graphics.DirectX;
using Windows.System;
using Windows.UI;
using FluentTime.App.Localization;
using FluentTime.App.Styling;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using DispatcherQueuePriority = Microsoft.UI.Dispatching.DispatcherQueuePriority;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using static Microsoft.UI.Reactor.Factories;

namespace FluentTime.App.Components.Common;

internal sealed record StartupSplashProps(
    bool IsDark,
    bool IsHighContrast,
    bool IsShellMounted,
    Action OnPrepareShell,
    Action OnBeginReveal,
    Action OnCompleted);

/// <summary>
/// FluentTime 极简纯图标启动动画（纯 DirectComposition LayerVisual + 原生硬件圆角裁切，零 SwapChainPanel / 零方框残影 / 零冗余文字）。
/// <para>
/// 支持任意窗口尺寸（最小窗口、默认中窗、最大化及高分屏全屏）的响应式黄金比例缩放与内容区光学重心校准：
/// 1. 按窗口宽高动态计算图标基准尺寸（<c>168–288 DIP</c>，可见主体高度瞄准窗口高度的 <c>~21%</c>，并在超大屏柔和钳制）；
/// 2. 外层 <c>ScaleHostVisual</c> 监听窗口 <c>SizeChanged</c> 实时同步 GPU 缩放与光学居中，兼容持久化最大化恢复；
/// 3. 全部语义图层一次性高清晰度光栅化到 Premultiplied Alpha 的 <c>CompositionDrawingSurface</c>，由 Windows DWM 合成线程零 CPU 满帧播放。
/// </para>
/// </summary>
internal sealed class StartupSplashOverlay : Component<StartupSplashProps>
{
    // 响应式黄金比例参数：
    // FluentTime 图标在 1024 坐标系内有效包围盒为 x=62..958 (宽 896, 87.5%)、y=148..852 (高 704, 68.75%)
    private const float MinIconDipSize = 168f;
    private const float MaxIconDipSize = 288f;
    private const float CanvasToIconRatio = 1.45f;
    private const float VectorExtent = 1024f;
    private const float OpticalShiftX = 2f;        // 62..958 中心 510 -> 512
    private const float OpticalShiftY = 12f;       // 148..852 中心 500 -> 512
    private const float TitleBarOpticalDropDip = 16f; // 对齐 48 DIP Tall 标题栏下方内容区光学中心

    // 方案 A · 灵动快启动：680ms 展开 + 120ms 稳态落定 + 220ms 柔和浮散揭幕 ≈ 1.02s
    private const double RevealDurationMs = 680.0;
    private const double PrepareShellDelayMs = 240.0;
    private const double SettleHoldMs = 120.0;
    private const double ShellWaitSafetyCapMs = 600.0;
    private const int ExitDurationMs = 220;

    private readonly struct SplashMetrics
    {
        public readonly float IconDip;
        public readonly float CanvasDip;
        public readonly float IconInsetDip;
        public readonly float Scale;

        public SplashMetrics(float iconDip)
        {
            IconDip = iconDip;
            CanvasDip = MathF.Ceiling(iconDip * CanvasToIconRatio);
            IconInsetDip = (CanvasDip - IconDip) * 0.5f;
            Scale = IconDip / VectorExtent;
        }

        public Vector2 ToDipPoint(float x, float y) =>
            new(IconInsetDip + (x + OpticalShiftX) * Scale, IconInsetDip + (y + OpticalShiftY) * Scale);

        public Vector3 ToDipCenter(float x, float y) =>
            new(IconInsetDip + (x + OpticalShiftX) * Scale, IconInsetDip + (y + OpticalShiftY) * Scale, 0f);

        public Rect ToDipRect(float x, float y, float w, float h) =>
            new(IconInsetDip + (x + OpticalShiftX) * Scale, IconInsetDip + (y + OpticalShiftY) * Scale, w * Scale, h * Scale);

        public Vector3 DipOffset(float tx, float ty) =>
            new(tx * Scale, ty * Scale, 0f);
    }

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

    private static readonly CanvasGradientStop[] GlassRimLightStops =
    [
        new() { Position = 0.00f, Color = Hex(66, 0xFF, 0xFF, 0xFF) },
        new() { Position = 1.00f, Color = Hex(46, 0xB8, 0xCA, 0xE0) },
    ];

    private static readonly CanvasGradientStop[] GlassRimDarkStops =
    [
        new() { Position = 0.00f, Color = Hex(44, 0xFF, 0xFF, 0xFF) },
        new() { Position = 1.00f, Color = Hex(24, 0xB8, 0xCA, 0xE0) },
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

    private sealed class CompositionScene : IDisposable
    {
        public ContainerVisual ScaleHostVisual = null!;
        public ContainerVisual RootVisual = null!;
        public SplashMetrics Metrics;
        public readonly List<IDisposable> Owned = new(44);

        public T Track<T>(T obj) where T : IDisposable
        {
            Owned.Add(obj);
            return obj;
        }

        public void Dispose()
        {
            for (var i = Owned.Count - 1; i >= 0; i--)
            {
                try { Owned[i].Dispose(); } catch { }
            }
            Owned.Clear();
        }
    }

    private sealed class SplashRuntime
    {
        public bool Started;
        public bool ShellPrepareDispatched;
        public bool ShellPaintScheduled;
        public bool ShellReadyForReveal;
        public bool RevealAndHoldDone;
        public bool Exiting;
        public bool Completed;
        public bool Disposed;
        public bool IsDark;
        public bool IsHighContrast;
        public Grid? RootGrid;
        public Border? VisualHost;
        public SizeChangedEventHandler? SizeChangedHandler;
        public CompositionScene? Scene;
        public DispatcherQueue? UiDispatcher;
        public DispatcherQueueTimer? PrepareShellTimer;
        public DispatcherQueueTimer? HoldDoneTimer;
        public DispatcherQueueTimer? ShellSafetyTimer;
        public DispatcherQueueTimer? ExitFallbackTimer;
        public Action? OnPrepareShell;
        public Action? OnBeginReveal;
        public Action? OnCompleted;
#if DEBUG
        public bool DebugFreezeEnd;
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
        runtime.OnPrepareShell = Props.OnPrepareShell;
        runtime.OnBeginReveal = Props.OnBeginReveal;
        runtime.OnCompleted = Props.OnCompleted;
        runtime.UiDispatcher ??= DispatcherQueue.GetForCurrentThread();

        // 主页在幕后完成挂载后，等本帧布局提交即就绪；若终帧静置也已满 120ms，立刻同步柔和交接
        if (Props.IsShellMounted && !runtime.ShellPaintScheduled)
        {
            runtime.ShellPaintScheduled = true;
            var dq = runtime.UiDispatcher;
            if (dq is not null)
            {
                dq.TryEnqueue(DispatcherQueuePriority.Normal, () =>
                {
                    if (runtime.Disposed) return;
                    runtime.ShellReadyForReveal = true;
                    TryStartExit(runtime);
                });
            }
            else
            {
                runtime.ShellReadyForReveal = true;
                TryStartExit(runtime);
            }
        }

        UseEffect(() =>
        {
            var rt = runtimeRef.Current;
            if (rt is null) return () => { };
            rt.Disposed = false;
            return () => CleanupRuntime(rt);
        });

        void RequestSkip()
        {
            var rt = runtimeRef.Current;
            if (rt is null || rt.Disposed || rt.Exiting || rt.Completed) return;
            EnsureShellPrepared(rt);
            BeginExitTransition(rt);
        }

        // 铺满整窗的透明 DirectComposition 宿主：由 ScaleHostVisual 通过 GPU Offset/Scale 实现亚像素光学居中与全屏自适应，
        // 避免固定尺寸裁切或 Reactor 重渲染覆盖 Width/Height
        var visualHost = Border(Empty())
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch)
            .Background(FluentThemeResources.SubtleTransparent)
            .Set(border =>
            {
                var rt = runtimeRef.Current;
                if (rt is null || rt.Disposed) return;
                rt.VisualHost = border;
                rt.UiDispatcher ??= border.DispatcherQueue;

                if (rt.SizeChangedHandler is null)
                {
                    rt.SizeChangedHandler = (_, args) => UpdateResponsiveLayout(rt, args.NewSize.Width, args.NewSize.Height);
                    border.SizeChanged += rt.SizeChangedHandler;
                }

                if (!rt.Started)
                {
                    rt.Started = true;
                    // 等 Border 完成首帧挂载拿到准确窗口尺寸与 XamlRoot DPI 后再构建并启动 DWM 动画
                    if (border.IsLoaded)
                    {
                        StartDirectCompositionSplash(rt, border);
                    }
                    else
                    {
                        void OnLoaded(object sender, RoutedEventArgs e)
                        {
                            border.Loaded -= OnLoaded;
                            if (!rt.Disposed && ReferenceEquals(rt.VisualHost, border))
                            {
                                StartDirectCompositionSplash(rt, border);
                            }
                        }
                        border.Loaded += OnLoaded;
                    }
                }
            })
            .OnUnmount(fe =>
            {
                if (runtimeRef.Current is { } rt)
                {
                    if (fe is Border b && rt.SizeChangedHandler is not null)
                    {
                        try { b.SizeChanged -= rt.SizeChangedHandler; } catch { }
                        rt.SizeChangedHandler = null;
                    }
                    if (fe is UIElement el)
                    {
                        try { ElementCompositionPreview.SetElementChildVisual(el, null); } catch { }
                    }
                    rt.VisualHost = null;
                    DisposeScene(rt);
                }
                else if (fe is UIElement el)
                {
                    try { ElementCompositionPreview.SetElementChildVisual(el, null); } catch { }
                }
            })
            .AccessibilityHidden();

        // 非高对比度下完全透明，直接透出 MainShell 根容器托管的深/浅色原生材质（Mica / Mica Alt / Acrylic / 无材质纯色），
        // 避免 WinUI 内置 SolidBackgroundFillColorBaseBrush 在“系统浅色+应用深色”下回退浅色导致露馅
        var rootGrid = Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Star()],
                visualHost)
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch)
            .Background(Props.IsHighContrast
                ? Theme.Ref("SystemColorWindowColorBrush")
                : FluentThemeResources.SubtleTransparent)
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
            .OnUnmount(_ =>
            {
                if (runtimeRef.Current is { } rt)
                {
                    rt.RootGrid = null;
                    CleanupRuntime(rt);
                }
            })
            .AutomationName(L10n.T("FluentTime 启动动画"));

        return rootGrid;
    }

    private static SplashRuntime CreateRuntime()
    {
        var rt = new SplashRuntime();
#if DEBUG
        var freezeRaw = Environment.GetEnvironmentVariable("FLUENTTIME_SPLASH_FREEZE_END")?.Trim();
        rt.DebugFreezeEnd = string.Equals(freezeRaw, "1", StringComparison.Ordinal);
#endif
        return rt;
    }

    private static float ComputeTargetIconDip(double hostWidth, double hostHeight)
    {
        var w = hostWidth > 100.0 ? hostWidth : 1120.0;
        var h = hostHeight > 100.0 ? hostHeight : 740.0;
        // 有效主体高 = IconDip * 0.6875，宽 = IconDip * 0.875：
        // 目标高度占比 ~21%（h * 0.21 / 0.6875 ≈ h * 0.3055），宽占比上限 ~22.3%（w * 0.255）
        var byHeight = h * 0.3055;
        var byWidth = w * 0.255;
        return (float)Math.Clamp(Math.Min(byHeight, byWidth), MinIconDipSize, MaxIconDipSize);
    }

    private static (double Width, double Height) ResolveHostSize(SplashRuntime rt, Border host)
    {
        if (host.ActualWidth > 100.0 && host.ActualHeight > 100.0)
        {
            return (host.ActualWidth, host.ActualHeight);
        }
        if (rt.RootGrid is { } g && g.ActualWidth > 100.0 && g.ActualHeight > 100.0)
        {
            return (g.ActualWidth, g.ActualHeight);
        }
        if (host.XamlRoot is { } xr && xr.Size.Width > 100.0 && xr.Size.Height > 100.0)
        {
            return (xr.Size.Width, xr.Size.Height);
        }
        return (1120.0, 740.0);
    }

    private static void UpdateResponsiveLayout(SplashRuntime rt, double hostWidth, double hostHeight)
    {
        if (rt.Disposed || rt.Scene is not { } scene) return;
        if (hostWidth <= 100.0 || hostHeight <= 100.0) return;

        var targetIconDip = ComputeTargetIconDip(hostWidth, hostHeight);
        var scaleRatio = targetIconDip / scene.Metrics.IconDip;
        var canvasDip = scene.Metrics.CanvasDip;

        // 水平精确居中；垂直方向补偿 Tall 标题栏高度，落于内容区光学正中
        var offsetX = ((float)hostWidth - canvasDip) * 0.5f;
        var offsetY = ((float)hostHeight - canvasDip) * 0.5f + TitleBarOpticalDropDip;

        scene.ScaleHostVisual.Offset = new Vector3(offsetX, offsetY, 0f);
        scene.ScaleHostVisual.Scale = new Vector3(scaleRatio, scaleRatio, 1f);
    }

    private static void StartDirectCompositionSplash(SplashRuntime rt, Border host)
    {
        if (rt.Disposed || rt.Completed) return;
        try
        {
            var hostVisual = ElementCompositionPreview.GetElementVisual(host);
            var compositor = hostVisual.Compositor;
            var rasterScale = (float)Math.Clamp(host.XamlRoot?.RasterizationScale ?? 1.0, 1.0, 3.0);
            var (hostW, hostH) = ResolveHostSize(rt, host);
            var initialIconDip = ComputeTargetIconDip(hostW, hostH);
            var metrics = new SplashMetrics(initialIconDip);

            // 若开屏首帧后立刻从普通窗口持久化恢复为最大化，保持按上限尺寸的超采样清晰度，放大绝不发虚
            var oversample = MathF.Max(1f, MaxIconDipSize / initialIconDip);
            var dpi = 96f * MathF.Min(rasterScale * oversample, 3.5f);

            var scene = BuildCompositionScene(compositor, dpi, metrics, rt.IsDark, rt.IsHighContrast);
            rt.Scene = scene;
            UpdateResponsiveLayout(rt, hostW, hostH);

#if DEBUG
            if (rt.DebugFreezeEnd)
            {
                ElementCompositionPreview.SetElementChildVisual(host, scene.ScaleHostVisual);
                return;
            }
#endif

            // 先绑定首帧初始态与全部 DWM 关键帧动画，再挂载到可视树，杜绝首帧闪现静态完成态
            ScheduleChoreography(compositor, scene);
            ElementCompositionPreview.SetElementChildVisual(host, scene.ScaleHostVisual);

            var dq = host.DispatcherQueue ?? rt.UiDispatcher;
            if (dq is not null)
            {
                // 240ms 时后台数据已预热完毕，在 DWM 独立播动画的同时静默挂载底层 MainShell（Opacity = 0）
                rt.PrepareShellTimer = StartOneShot(dq, PrepareShellDelayMs, () => EnsureShellPrepared(rt));

                // 680ms 动效 + 120ms 终帧落稳后，若主页已就绪立即同步柔和交接
                rt.HoldDoneTimer = StartOneShot(dq, RevealDurationMs + SettleHoldMs, () =>
                {
                    rt.RevealAndHoldDone = true;
                    EnsureShellPrepared(rt);
                    TryStartExit(rt);
                });

                // 兜底定时器防止极端慢机长期等待主页就绪
                rt.ShellSafetyTimer = StartOneShot(dq, RevealDurationMs + SettleHoldMs + ShellWaitSafetyCapMs, () =>
                {
                    rt.RevealAndHoldDone = true;
                    rt.ShellReadyForReveal = true;
                    EnsureShellPrepared(rt);
                    TryStartExit(rt);
                });
            }
            else
            {
                EnsureShellPrepared(rt);
                BeginExitTransition(rt);
            }
        }
        catch
        {
            EnsureShellPrepared(rt);
            FinishSplash(rt);
        }
    }

    private static void EnsureShellPrepared(SplashRuntime rt)
    {
        if (rt.ShellPrepareDispatched || rt.Disposed) return;
        rt.ShellPrepareDispatched = true;
        rt.OnPrepareShell?.Invoke();
    }

    private static void TryStartExit(SplashRuntime rt)
    {
        if (rt.Disposed || rt.Exiting || rt.Completed) return;
        if (rt.RevealAndHoldDone && rt.ShellReadyForReveal)
        {
            BeginExitTransition(rt);
        }
    }

    private static void BeginExitTransition(SplashRuntime rt)
    {
        if (rt.Exiting || rt.Completed || rt.Disposed) return;
        rt.Exiting = true;
        StopTimers(rt);

        if (rt.RootGrid is { } grid)
        {
            grid.IsHitTestVisible = false;
        }

        // 同步唤醒底层 MainShell 柔和显现（Opacity 0 -> 1, TranslationY 8 -> 0）
        rt.OnBeginReveal?.Invoke();

        var rootVisual = rt.Scene?.RootVisual;
        if (rootVisual is null)
        {
            FinishSplash(rt);
            return;
        }

        try
        {
            var compositor = rootVisual.Compositor;
            var easing = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.10f, 0.90f),
                new Vector2(0.20f, 1.00f));
            var duration = TimeSpan.FromMilliseconds(ExitDurationMs);

            var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);

            var opacityAnim = compositor.CreateScalarKeyFrameAnimation();
            opacityAnim.InsertKeyFrame(0f, 1f);
            opacityAnim.InsertKeyFrame(1f, 0f, easing);
            opacityAnim.Duration = duration;

            var scaleAnim = compositor.CreateVector3KeyFrameAnimation();
            scaleAnim.InsertKeyFrame(0f, Vector3.One);
            scaleAnim.InsertKeyFrame(1f, new Vector3(1.04f, 1.04f, 1f), easing);
            scaleAnim.Duration = duration;

            rootVisual.StartAnimation("Opacity", opacityAnim);
            rootVisual.StartAnimation("Scale", scaleAnim);

            batch.End();
            batch.Completed += (_, _) =>
            {
                if (rt.Disposed || rt.Completed) return;
                var dq = rt.UiDispatcher;
                if (dq is not null && !dq.HasThreadAccess)
                {
                    dq.TryEnqueue(() => FinishSplash(rt));
                }
                else
                {
                    FinishSplash(rt);
                }
            };

            if (rt.UiDispatcher is { } fallbackDq)
            {
                rt.ExitFallbackTimer = StartOneShot(fallbackDq, ExitDurationMs + 140, () => FinishSplash(rt));
            }
        }
        catch
        {
            FinishSplash(rt);
        }
    }

    private static void FinishSplash(SplashRuntime rt)
    {
        if (rt.Completed) return;
        rt.Completed = true;
        StopTimers(rt);
        if (rt.Scene?.RootVisual is { } rv)
        {
            try { rv.Opacity = 0f; } catch { }
        }
        if (rt.VisualHost is { } host)
        {
            if (rt.SizeChangedHandler is not null)
            {
                try { host.SizeChanged -= rt.SizeChangedHandler; } catch { }
                rt.SizeChangedHandler = null;
            }
            try { ElementCompositionPreview.SetElementChildVisual(host, null); } catch { }
        }
        DisposeScene(rt);
        if (!rt.Disposed)
        {
            rt.OnCompleted?.Invoke();
        }
    }

    private static void CleanupRuntime(SplashRuntime rt)
    {
        rt.Disposed = true;
        StopTimers(rt);
        if (rt.Scene?.RootVisual is { } rv)
        {
            try { rv.Opacity = 0f; } catch { }
        }
        if (rt.VisualHost is { } host)
        {
            if (rt.SizeChangedHandler is not null)
            {
                try { host.SizeChanged -= rt.SizeChangedHandler; } catch { }
                rt.SizeChangedHandler = null;
            }
            try { ElementCompositionPreview.SetElementChildVisual(host, null); } catch { }
        }
        DisposeScene(rt);
    }

    private static void DisposeScene(SplashRuntime rt)
    {
        if (rt.Scene is { } scene)
        {
            rt.Scene = null;
            scene.Dispose();
        }
    }

    private static void StopTimers(SplashRuntime rt)
    {
        StopTimer(ref rt.PrepareShellTimer);
        StopTimer(ref rt.HoldDoneTimer);
        StopTimer(ref rt.ShellSafetyTimer);
        StopTimer(ref rt.ExitFallbackTimer);
    }

    private static void StopTimer(ref DispatcherQueueTimer? timer)
    {
        if (timer is not null)
        {
            try { timer.Stop(); } catch { }
            timer = null;
        }
    }

    private static DispatcherQueueTimer StartOneShot(DispatcherQueue dq, double delayMs, Action callback)
    {
        var timer = dq.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(Math.Max(1.0, delayMs));
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            callback();
        };
        timer.Start();
        return timer;
    }

    // ──────────────────────────────────────────────────────────────────────────
    // DirectComposition 视觉树构建：每层一次性 Win2D 预绘 + 硬件单次圆角裁切
    // ──────────────────────────────────────────────────────────────────────────

    private static CompositionScene BuildCompositionScene(
        Compositor compositor,
        float dpi,
        SplashMetrics m,
        bool isDark,
        bool isHighContrast)
    {
        var scene = new CompositionScene { Metrics = m };
        var canvasDevice = CanvasDevice.GetSharedDevice();
        var graphicsDevice = scene.Track(CanvasComposition.CreateCompositionGraphicsDevice(compositor, canvasDevice));

        var pixelSize = new Size(
            Math.Ceiling(m.CanvasDip * dpi / 96.0),
            Math.Ceiling(m.CanvasDip * dpi / 96.0));
        var pixelRect = new Rect(0, 0, pixelSize.Width, pixelSize.Height);
        var dipSize = new Vector2(m.CanvasDip, m.CanvasDip);

        SpriteVisual CreateLayerSprite(Action<CanvasDrawingSession> draw)
        {
            var surface = scene.Track(graphicsDevice.CreateDrawingSurface(
                pixelSize,
                DirectXPixelFormat.B8G8R8A8UIntNormalized,
                DirectXAlphaMode.Premultiplied));
            using (var ds = CanvasComposition.CreateDrawingSession(surface, pixelRect, dpi))
            {
                ds.Clear(Colors.Transparent);
                ds.Antialiasing = CanvasAntialiasing.Antialiased;
                draw(ds);
            }

            var brush = scene.Track(compositor.CreateSurfaceBrush(surface));
            brush.Stretch = CompositionStretch.Fill;

            var sprite = scene.Track(compositor.CreateSpriteVisual());
            sprite.Size = dipSize;
            sprite.Brush = brush;
            return sprite;
        }

        CompositionGeometricClip CreateRoundedClip(float x, float y, float w, float h, float rx)
        {
            var geo = scene.Track(compositor.CreateRoundedRectangleGeometry());
            geo.Offset = m.ToDipPoint(x, y);
            geo.Size = new Vector2(w * m.Scale, h * m.Scale);
            geo.CornerRadius = new Vector2(rx * m.Scale, rx * m.Scale);
            return scene.Track(compositor.CreateGeometricClip(geo));
        }

        // 外层响应式定位/缩放容器（与内层 RootVisual 退场动画正交，互不干扰）
        var scaleHost = scene.Track(compositor.CreateContainerVisual());
        scaleHost.Size = dipSize;
        scaleHost.CenterPoint = new Vector3(m.CanvasDip * 0.5f, m.CanvasDip * 0.5f, 0f);
        scene.ScaleHostVisual = scaleHost;

        var root = scene.Track(compositor.CreateLayerVisual());
        root.Size = dipSize;
        root.CenterPoint = new Vector3(m.CanvasDip * 0.5f, m.CanvasDip * 0.5f, 0f);
        scene.RootVisual = root;
        scaleHost.Children.InsertAtTop(root);

        using var roundStroke = new CanvasStrokeStyle
        {
            StartCap = CanvasCapStyle.Round,
            EndCap = CanvasCapStyle.Round,
            LineJoin = CanvasLineJoin.Round
        };

        // 深色模式下使用纯净中性黑阴影，避免深灰/深黑 Mica 上泛出脏蓝光晕
        var backShadowColor = isDark ? Hex(145, 0x00, 0x00, 0x00) : Hex(56, 0x00, 0x2B, 0x5C);
        var frontShadowColor = isDark ? Hex(135, 0x00, 0x00, 0x00) : Hex(46, 0x00, 0x22, 0x4A);
        var clockShadowColor = isDark ? Hex(140, 0x00, 0x00, 0x00) : Hex(77, 0x00, 0x4A, 0x9E);

        // ── 1. 底层蓝色窗口组 (#back-window，使用 LayerVisual 保证整体淡入零自身阴影透视) ──
        var backGroup = scene.Track(compositor.CreateLayerVisual());
        backGroup.Size = dipSize;
        backGroup.CenterPoint = m.ToDipCenter(372f, 410f);
        backGroup.Comment = "back-window";

        if (!isHighContrast)
        {
            var backShadow = CreateLayerSprite(ds =>
                DrawDropShadow(ds, canvasDevice, m.ToDipRect(62f, 148f, 620f, 524f), 46f * m.Scale, 0f, 18f * m.Scale, 24f * m.Scale, backShadowColor));
            backGroup.Children.InsertAtTop(backShadow);
        }

        // 单次硬件圆角裁切容器：彻底消除多层圆角抗锯齿叠加白边与标题栏滑入露缝
        var backClipGroup = scene.Track(compositor.CreateContainerVisual());
        backClipGroup.Size = dipSize;
        backClipGroup.Clip = CreateRoundedClip(62f, 148f, 620f, 524f, 46f);

        var backBody = CreateLayerSprite(ds =>
        {
            using var bodyBrush = CreateLinearBrush(ds, m, BackWinStops, 62f, 148f, 682f, 672f);
            ds.FillRectangle(m.ToDipRect(50f, 136f, 644f, 548f), bodyBrush);
        });

        var backHeader = CreateLayerSprite(ds =>
        {
            using var hdrBrush = CreateLinearBrush(ds, m, BackHdrStops, 62f, 148f, 682f, 232f);
            ds.FillRectangle(m.ToDipRect(50f, 124f, 644f, 108f), hdrBrush);
        });
        backHeader.Comment = "back-header";

        var backRim = CreateLayerSprite(ds =>
        {
            ds.DrawRoundedRectangle(
                m.ToDipRect(63f, 149f, 618f, 522f),
                45f * m.Scale,
                45f * m.Scale,
                Hex(isDark ? (byte)22 : (byte)15, 0xFF, 0xFF, 0xFF),
                2f * m.Scale);
        });

        backClipGroup.Children.InsertAtTop(backBody);
        backClipGroup.Children.InsertAtTop(backHeader);
        backClipGroup.Children.InsertAtTop(backRim);
        backGroup.Children.InsertAtTop(backClipGroup);
        root.Children.InsertAtTop(backGroup);

        // ── 2. 前景 Acrylic 磨砂玻璃分析窗口组 (#front-window，LayerVisual 统一分组透明) ──
        var frontGroup = scene.Track(compositor.CreateLayerVisual());
        frontGroup.Size = dipSize;
        frontGroup.CenterPoint = m.ToDipCenter(514f, 589f);
        frontGroup.Comment = "front-window";

        if (!isHighContrast)
        {
            var frontShadow = CreateLayerSprite(ds =>
                DrawDropShadow(ds, canvasDevice, m.ToDipRect(198f, 326f, 632f, 526f), 46f * m.Scale, 0f, 22f * m.Scale, 28f * m.Scale, frontShadowColor));
            frontGroup.Children.InsertAtTop(frontShadow);
        }

        // 单次硬件圆角裁切容器：所有前景玻璃层共享唯一一次抗锯齿边缘，深色模式下零白边光晕
        var frontClipGroup = scene.Track(compositor.CreateContainerVisual());
        frontClipGroup.Size = dipSize;
        frontClipGroup.Clip = CreateRoundedClip(198f, 326f, 632f, 526f, 46f);

        var frontBase = CreateLayerSprite(ds =>
        {
            using var baseBrush = CreateLinearBrush(ds, m, GlassBaseStops, 198f, 326f, 830f, 852f);
            ds.FillRectangle(m.ToDipRect(186f, 314f, 656f, 550f), baseBrush);
        });

        var acrylicBleed = CreateLayerSprite(ds =>
        {
            if (isHighContrast) return;
            using var bleedCmd = new CanvasCommandList(canvasDevice);
            using (var bds = bleedCmd.CreateDrawingSession())
            {
                bds.Antialiasing = CanvasAntialiasing.Antialiased;
                using var backBrush = CreateLinearBrush(bds, m, BackWinStops, 62f, 148f, 682f, 672f);
                bds.FillRoundedRectangle(m.ToDipRect(62f, 148f, 620f, 524f), 46f * m.Scale, 46f * m.Scale, backBrush);
            }
            using var blur = new GaussianBlurEffect
            {
                Source = bleedCmd,
                BlurAmount = 52f * m.Scale,
                BorderMode = EffectBorderMode.Soft
            };
            using (ds.CreateLayer(0.62f))
            {
                ds.DrawImage(blur);
            }
        });
        acrylicBleed.Comment = "acrylic-bleed";

        var frontOverlay = CreateLayerSprite(ds =>
        {
            using var bodyBrush = CreateLinearBrush(ds, m, GlassBodyStops, 198f, 326f, 830f, 852f);
            ds.FillRectangle(m.ToDipRect(186f, 314f, 656f, 550f), bodyBrush);
        });

        var frontHeader = CreateLayerSprite(ds =>
        {
            using var hdrBrush = CreateLinearBrush(ds, m, GlassHdrStops, 198f, 326f, 830f, 410f);
            ds.FillRectangle(m.ToDipRect(186f, 302f, 656f, 108f), hdrBrush);
            ds.DrawLine(m.ToDipPoint(186f, 410f), m.ToDipPoint(842f, 410f), Hex(97, 0xFF, 0xFF, 0xFF), 2f * m.Scale);
        });
        frontHeader.Comment = "front-header";

        // 4 根阶梯递增圆角柱状图（在 y=778 精确基线 InsetClip，纯平移升起，零圆角畸变）
        var barsClipGroup = scene.Track(compositor.CreateContainerVisual());
        barsClipGroup.Size = dipSize;
        var barsInsetClip = scene.Track(compositor.CreateInsetClip());
        barsInsetClip.LeftInset = m.IconInsetDip + (240f + OpticalShiftX) * m.Scale;
        barsInsetClip.TopInset = m.IconInsetDip + (420f + OpticalShiftY) * m.Scale;
        barsInsetClip.RightInset = m.CanvasDip - (m.IconInsetDip + (790f + OpticalShiftX) * m.Scale);
        barsInsetClip.BottomInset = m.CanvasDip - (m.IconInsetDip + (778f + OpticalShiftY) * m.Scale);
        barsClipGroup.Clip = barsInsetClip;

        SpriteVisual CreateBarSprite(string id, float x, float y, float h, CanvasGradientStop[] stops)
        {
            var bar = CreateLayerSprite(ds =>
            {
                using var brush = CreateLinearBrush(ds, m, stops, x, y, x, y + h);
                ds.FillRoundedRectangle(m.ToDipRect(x, y, 86f, h), 22f * m.Scale, 22f * m.Scale, brush);
            });
            bar.Comment = id;
            return bar;
        }

        barsClipGroup.Children.InsertAtTop(CreateBarSprite("bar-1", 273f, 662f, 116f, Bar1Stops));
        barsClipGroup.Children.InsertAtTop(CreateBarSprite("bar-2", 405f, 600f, 178f, Bar2Stops));
        barsClipGroup.Children.InsertAtTop(CreateBarSprite("bar-3", 537f, 536f, 242f, Bar3Stops));
        barsClipGroup.Children.InsertAtTop(CreateBarSprite("bar-4", 669f, 474f, 304f, Bar4Stops));

        var frontRim = CreateLayerSprite(ds =>
        {
            using var rimBrush = CreateLinearBrush(ds, m, isDark ? GlassRimDarkStops : GlassRimLightStops, 198f, 326f, 830f, 852f);
            ds.DrawRoundedRectangle(m.ToDipRect(199f, 327f, 630f, 524f), 45f * m.Scale, 45f * m.Scale, rimBrush, 2f * m.Scale);
        });
        frontRim.Comment = "front-rim";

        frontClipGroup.Children.InsertAtTop(frontBase);
        frontClipGroup.Children.InsertAtTop(acrylicBleed);
        frontClipGroup.Children.InsertAtTop(frontOverlay);
        frontClipGroup.Children.InsertAtTop(frontHeader);
        frontClipGroup.Children.InsertAtTop(barsClipGroup);
        frontClipGroup.Children.InsertAtTop(frontRim);
        frontGroup.Children.InsertAtTop(frontClipGroup);
        root.Children.InsertAtTop(frontGroup);

        // ── 3. 右上悬浮圆形时钟徽章组 (#clock-badge，LayerVisual 统一分组透明) ──
        var clockGroup = scene.Track(compositor.CreateLayerVisual());
        clockGroup.Size = dipSize;
        clockGroup.CenterPoint = m.ToDipCenter(824f, 336f);
        clockGroup.Comment = "clock-badge";

        var clockDisc = CreateLayerSprite(ds =>
        {
            var center = m.ToDipPoint(824f, 336f);
            using var discCmd = new CanvasCommandList(canvasDevice);
            using (var dds = discCmd.CreateDrawingSession())
            {
                dds.Antialiasing = CanvasAntialiasing.Antialiased;
                using var discBrush = CreateLinearBrush(dds, m, ClockStops, 726f, 238f, 928f, 440f);
                dds.FillCircle(center, 134f * m.Scale, discBrush);
            }
            if (!isHighContrast)
            {
                using var shadow = new ShadowEffect
                {
                    Source = discCmd,
                    BlurAmount = 20f * m.Scale,
                    ShadowColor = clockShadowColor
                };
                ds.DrawImage(shadow, -2f * m.Scale, 14f * m.Scale);
            }
            ds.DrawImage(discCmd);
        });

        var clockRim = CreateLayerSprite(ds =>
        {
            using var rimBrush = CreateLinearBrush(ds, m, ClockRimStops, 700f, 210f, 948f, 462f);
            ds.DrawCircle(m.ToDipPoint(824f, 336f), 133f * m.Scale, rimBrush, 2.5f * m.Scale);
        });
        clockRim.Comment = "clock-rim";

        var pivotCenter = m.ToDipCenter(824f, 344f);

        var hourHand = CreateLayerSprite(ds =>
        {
            var p0 = m.ToDipPoint(824f, 344f);
            var p1 = m.ToDipPoint(776f, 314f);
            if (!isHighContrast)
            {
                var dy = 5.5f * m.Scale;
                ds.DrawLine(new Vector2(p0.X, p0.Y + dy), new Vector2(p1.X, p1.Y + dy), Hex(72, 0x00, 0x2D, 0x72), 21f * m.Scale, roundStroke);
            }
            ds.DrawLine(p0, p1, Colors.White, 21f * m.Scale, roundStroke);
        });
        hourHand.CenterPoint = pivotCenter;
        hourHand.Comment = "clock-hand-hour";

        var minHand = CreateLayerSprite(ds =>
        {
            var p0 = m.ToDipPoint(824f, 344f);
            var p1 = m.ToDipPoint(884f, 288f);
            if (!isHighContrast)
            {
                var dy = 5.5f * m.Scale;
                ds.DrawLine(new Vector2(p0.X, p0.Y + dy), new Vector2(p1.X, p1.Y + dy), Hex(72, 0x00, 0x2D, 0x72), 21f * m.Scale, roundStroke);
            }
            ds.DrawLine(p0, p1, Colors.White, 21f * m.Scale, roundStroke);
        });
        minHand.CenterPoint = pivotCenter;
        minHand.Comment = "clock-hand-minute";

        var clockPivot = CreateLayerSprite(ds =>
        {
            var pc = m.ToDipPoint(824f, 344f);
            if (!isHighContrast)
            {
                var dy = 5.5f * m.Scale;
                ds.FillCircle(new Vector2(pc.X, pc.Y + dy), 15.5f * m.Scale, Hex(72, 0x00, 0x2D, 0x72));
            }
            ds.FillCircle(pc, 15f * m.Scale, Colors.White);
        });
        clockPivot.CenterPoint = pivotCenter;
        clockPivot.Comment = "clock-pivot";

        clockGroup.Children.InsertAtTop(clockDisc);
        clockGroup.Children.InsertAtTop(clockRim);
        clockGroup.Children.InsertAtTop(hourHand);
        clockGroup.Children.InsertAtTop(minHand);
        clockGroup.Children.InsertAtTop(clockPivot);
        root.Children.InsertAtTop(clockGroup);

        return scene;
    }

    // ──────────────────────────────────────────────────────────────────────────
    // 统一 680ms 单时钟 DirectComposition 关键帧编排（DWM 独立合成线程 60/120/144/240Hz）
    // ──────────────────────────────────────────────────────────────────────────

    private static void ScheduleChoreography(Compositor compositor, CompositionScene scene)
    {
        var m = scene.Metrics;
        var dur = TimeSpan.FromMilliseconds(RevealDurationMs);
        var fluentDecel = compositor.CreateCubicBezierEasingFunction(new Vector2(0.10f, 0.90f), new Vector2(0.20f, 1.00f));
        var narrative = compositor.CreateCubicBezierEasingFunction(new Vector2(0.22f, 1.00f), new Vector2(0.36f, 1.00f));
        var settle = compositor.CreateCubicBezierEasingFunction(new Vector2(0.16f, 1.00f), new Vector2(0.30f, 1.00f));
        var refract = compositor.CreateCubicBezierEasingFunction(new Vector2(0.40f, 0.00f), new Vector2(0.20f, 1.00f));

        Visual? Find(string comment)
        {
            foreach (var obj in scene.Owned)
            {
                if (obj is Visual v && string.Equals(v.Comment, comment, StringComparison.Ordinal))
                {
                    return v;
                }
            }
            return null;
        }

        // 1. Back Window: 4% -> 30%
        if (Find("back-window") is { } backWin)
        {
            backWin.Opacity = 0f;
            AnimateScalar(compositor, backWin, "Opacity", dur, (0f, 0f, null), (0.04f, 0f, null), (0.14f, 1f, settle), (1f, 1f, null));
            AnimateVec3(compositor, backWin, "Offset", dur,
                (0f, m.DipOffset(-14f, 16f), null), (0.04f, m.DipOffset(-14f, 16f), null), (0.30f, Vector3.Zero, fluentDecel), (1f, Vector3.Zero, null));
            AnimateVec3(compositor, backWin, "Scale", dur,
                (0f, UniformScale(0.92f), null), (0.04f, UniformScale(0.92f), null), (0.30f, Vector3.One, fluentDecel), (1f, Vector3.One, null));
        }

        if (Find("back-header") is { } backHdr)
        {
            backHdr.Opacity = 0f;
            AnimateScalar(compositor, backHdr, "Opacity", dur, (0f, 0f, null), (0.09f, 0f, null), (0.33f, 1f, settle), (1f, 1f, null));
            AnimateVec3(compositor, backHdr, "Offset", dur,
                (0f, m.DipOffset(0f, -10f), null), (0.09f, m.DipOffset(0f, -10f), null), (0.33f, Vector3.Zero, settle), (1f, Vector3.Zero, null));
        }

        // 2. Front Acrylic Window: 15% -> 34% -> 48%
        if (Find("front-window") is { } frontWin)
        {
            frontWin.Opacity = 0f;
            AnimateScalar(compositor, frontWin, "Opacity", dur, (0f, 0f, null), (0.15f, 0f, null), (0.27f, 1f, settle), (1f, 1f, null));
            AnimateVec3(compositor, frontWin, "Offset", dur,
                (0f, m.DipOffset(22f, 38f), null), (0.15f, m.DipOffset(22f, 38f), null),
                (0.34f, m.DipOffset(5f, 7f), narrative), (0.48f, Vector3.Zero, settle), (1f, Vector3.Zero, null));
            AnimateVec3(compositor, frontWin, "Scale", dur,
                (0f, UniformScale(0.93f), null), (0.15f, UniformScale(0.93f), null),
                (0.34f, UniformScale(0.988f), narrative), (0.48f, Vector3.One, settle), (1f, Vector3.One, null));
        }

        if (Find("acrylic-bleed") is { } bleed)
        {
            bleed.Opacity = 0f;
            AnimateScalar(compositor, bleed, "Opacity", dur, (0f, 0f, null), (0.24f, 0f, null), (0.56f, 1f, refract), (1f, 1f, null));
        }

        if (Find("front-header") is { } frontHdr)
        {
            frontHdr.Opacity = 0f;
            AnimateScalar(compositor, frontHdr, "Opacity", dur, (0f, 0f, null), (0.26f, 0f, null), (0.52f, 1f, fluentDecel), (1f, 1f, null));
            AnimateVec3(compositor, frontHdr, "Offset", dur,
                (0f, m.DipOffset(0f, -8f), null), (0.26f, m.DipOffset(0f, -8f), null), (0.52f, Vector3.Zero, fluentDecel), (1f, Vector3.Zero, null));
        }

        if (Find("front-rim") is { } frontRim)
        {
            frontRim.Opacity = 0.30f;
            AnimateScalar(compositor, frontRim, "Opacity", dur, (0f, 0.30f, null), (0.72f, 0.30f, null), (0.97f, 1f, refract), (1f, 1f, null));
        }

        // 3. 4 Ascending Usage Bars (clipped at y=778 baseline, zero corner distortion)
        AnimateBar("bar-1", 124f, 0.300f, 0.540f, 0.370f);
        AnimateBar("bar-2", 186f, 0.350f, 0.595f, 0.420f);
        AnimateBar("bar-3", 250f, 0.400f, 0.650f, 0.470f);
        AnimateBar("bar-4", 312f, 0.450f, 0.710f, 0.520f);

        void AnimateBar(string name, float startDy, float startP, float endP, float fadeEndP)
        {
            if (Find(name) is not { } bar) return;
            bar.Opacity = 0f;
            AnimateScalar(compositor, bar, "Opacity", dur, (0f, 0f, null), (startP, 0f, null), (fadeEndP, 1f, settle), (1f, 1f, null));
            AnimateVec3(compositor, bar, "Offset", dur,
                (0f, m.DipOffset(0f, startDy), null), (startP, m.DipOffset(0f, startDy), null), (endP, Vector3.Zero, fluentDecel), (1f, Vector3.Zero, null));
        }

        // 4. Floating Clock Badge: curved arc + 2.4% restrained settle
        if (Find("clock-badge") is { } clock)
        {
            clock.Opacity = 0f;
            AnimateScalar(compositor, clock, "Opacity", dur, (0f, 0f, null), (0.40f, 0f, null), (0.49f, 1f, settle), (1f, 1f, null));
            AnimateVec3(compositor, clock, "Offset", dur,
                (0f, m.DipOffset(26f, -24f), null), (0.40f, m.DipOffset(26f, -24f), null),
                (0.55f, m.DipOffset(4f, -10f), narrative), (0.65f, Vector3.Zero, narrative), (1f, Vector3.Zero, null));
            AnimateVec3(compositor, clock, "Scale", dur,
                (0f, UniformScale(0.76f), null), (0.40f, UniformScale(0.76f), null),
                (0.55f, UniformScale(0.985f), narrative), (0.65f, UniformScale(1.024f), narrative),
                (0.76f, Vector3.One, settle), (1f, Vector3.One, null));
        }

        if (Find("clock-rim") is { } clockRim)
        {
            clockRim.Opacity = 0.25f;
            AnimateScalar(compositor, clockRim, "Opacity", dur, (0f, 0.25f, null), (0.76f, 0.25f, null), (1f, 1f, refract));
        }

        if (Find("clock-pivot") is { } pivot)
        {
            pivot.Opacity = 0f;
            AnimateScalar(compositor, pivot, "Opacity", dur, (0f, 0f, null), (0.56f, 0f, null), (0.65f, 1f, narrative), (1f, 1f, null));
            AnimateVec3(compositor, pivot, "Scale", dur,
                (0f, UniformScale(0.01f), null), (0.56f, UniformScale(0.01f), null),
                (0.65f, UniformScale(1.10f), narrative), (0.73f, Vector3.One, settle), (1f, Vector3.One, null));
        }

        if (Find("clock-hand-hour") is { } hour)
        {
            hour.Opacity = 0f;
            AnimateScalar(compositor, hour, "Opacity", dur, (0f, 0f, null), (0.59f, 0f, null), (0.65f, 1f, settle), (1f, 1f, null));
            AnimateVec3(compositor, hour, "Scale", dur,
                (0f, UniformScale(0.35f), null), (0.59f, UniformScale(0.35f), null), (0.76f, Vector3.One, narrative), (1f, Vector3.One, null));
            AnimateScalar(compositor, hour, "RotationAngleInDegrees", dur,
                (0f, -28f, null), (0.59f, -28f, null), (0.80f, 2.5f, narrative), (0.89f, 0f, settle), (1f, 0f, null));
        }

        if (Find("clock-hand-minute") is { } min)
        {
            min.Opacity = 0f;
            AnimateScalar(compositor, min, "Opacity", dur, (0f, 0f, null), (0.63f, 0f, null), (0.69f, 1f, settle), (1f, 1f, null));
            AnimateVec3(compositor, min, "Scale", dur,
                (0f, UniformScale(0.35f), null), (0.63f, UniformScale(0.35f), null), (0.80f, Vector3.One, narrative), (1f, Vector3.One, null));
            AnimateScalar(compositor, min, "RotationAngleInDegrees", dur,
                (0f, -44f, null), (0.63f, -44f, null), (0.84f, 2.2f, narrative), (0.95f, 0f, settle), (1f, 0f, null));
        }
    }

    private static void AnimateScalar(
        Compositor compositor,
        Visual visual,
        string property,
        TimeSpan duration,
        params (float Key, float Value, CompositionEasingFunction? Easing)[] frames)
    {
        var anim = compositor.CreateScalarKeyFrameAnimation();
        anim.Duration = duration;
        foreach (var (k, v, e) in frames)
        {
            if (e is not null) anim.InsertKeyFrame(k, v, e);
            else anim.InsertKeyFrame(k, v);
        }
        visual.StartAnimation(property, anim);
    }

    private static void AnimateVec3(
        Compositor compositor,
        Visual visual,
        string property,
        TimeSpan duration,
        params (float Key, Vector3 Value, CompositionEasingFunction? Easing)[] frames)
    {
        var anim = compositor.CreateVector3KeyFrameAnimation();
        anim.Duration = duration;
        foreach (var (k, v, e) in frames)
        {
            if (e is not null) anim.InsertKeyFrame(k, v, e);
            else anim.InsertKeyFrame(k, v);
        }
        visual.StartAnimation(property, anim);
    }

    private static void DrawDropShadow(
        CanvasDrawingSession ds,
        CanvasDevice device,
        Rect rect,
        float rx,
        float dx,
        float dy,
        float blurAmount,
        Color shadowColor)
    {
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
        ds.DrawImage(shadow, dx, dy);
    }

    private static Vector3 UniformScale(float s) => new(s, s, 1f);

    private static CanvasLinearGradientBrush CreateLinearBrush(
        ICanvasResourceCreator creator,
        SplashMetrics m,
        CanvasGradientStop[] stops,
        float x1,
        float y1,
        float x2,
        float y2) =>
        new(creator, stops)
        {
            StartPoint = m.ToDipPoint(x1, y1),
            EndPoint = m.ToDipPoint(x2, y2)
        };

    private static Color Hex(byte a, byte r, byte g, byte b) => Color.FromArgb(a, r, g, b);
}
