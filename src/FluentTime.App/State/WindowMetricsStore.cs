using System;
using System.Threading;
using Microsoft.UI.Reactor;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;

namespace FluentTime.App.State;

/// <summary>
/// 窗口宽度与可见/最小化状态单一事件源（均运行于主窗口 UI 线程）：全进程仅在主窗口挂载一次
/// <c>Window.SizeChanged</c>、<c>Window.VisibilityChanged</c> 与 <c>AppWindow.Changed</c>，
/// 过滤亚像素抖动（&lt; 0.5 DIP）后按需分发给断点订阅者，并供首页轮询在窗口最小化/隐藏时暂停空转。
/// </summary>
internal static class WindowMetricsStore
{
    private const double MinDeltaDip = 0.5;
    private static double _currentWidth;
    private static bool _isWindowMinimized;
    private static bool _isWindowVisible = true;

    public static event Action<double>? WidthChanged;

    /// <summary>
    /// 当窗口进入/离开“最小化或不可见”状态时触发（参数为 true 表示已最小化或隐藏，false 表示恢复可见）。
    /// </summary>
    public static event Action<bool>? WindowMinimizedOrHiddenChanged;

    public static double CurrentWidth => _currentWidth;

    public static bool IsWindowMinimized => Volatile.Read(ref _isWindowMinimized);

    public static bool IsWindowVisible => Volatile.Read(ref _isWindowVisible);

    public static bool ShouldSuspendBackgroundPolling => IsWindowMinimized || !IsWindowVisible;

    public static double ResolveCurrentWidth(ReactorWindow? owningWindow)
    {
        try
        {
            var boundsWidth = owningWindow?.NativeWindow.Bounds.Width ?? 0.0;
            if (boundsWidth > 0)
            {
                _currentWidth = boundsWidth;
                return boundsWidth;
            }
        }
        catch
        {
        }

        return _currentWidth > 0 ? _currentWidth : 1120.0;
    }

    public static Action AttachWindow(Window window)
    {
        try
        {
            var initial = window.Bounds.Width;
            if (initial > 0)
            {
                PublishWidth(initial);
            }
        }
        catch
        {
        }

        void RefreshWindowState(bool? visibleOverride = null)
        {
            var minimized = false;
            var visible = visibleOverride ?? true;
            try
            {
                if (window.AppWindow is { } appWin)
                {
                    if (!visibleOverride.HasValue)
                    {
                        visible = appWin.IsVisible;
                    }
                    if (appWin.Presenter is OverlappedPresenter presenter)
                    {
                        minimized = presenter.State == OverlappedPresenterState.Minimized;
                    }
                }
            }
            catch
            {
            }

            PublishWindowState(minimized, visible);
        }

        void OnSizeChanged(object sender, WindowSizeChangedEventArgs args)
        {
            if (args.Size.Width > 0)
            {
                PublishWidth(args.Size.Width);
            }
            RefreshWindowState();
        }

        void OnVisibilityChanged(object sender, WindowVisibilityChangedEventArgs args)
        {
            RefreshWindowState(visibleOverride: args.Visible);
        }

        AppWindow? appWindow = null;
        void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
        {
            if (args.DidPresenterChange || args.DidVisibilityChange || args.DidSizeChange)
            {
                RefreshWindowState();
            }
        }

        window.SizeChanged += OnSizeChanged;
        window.VisibilityChanged += OnVisibilityChanged;
        try
        {
            appWindow = window.AppWindow;
            if (appWindow is not null)
            {
                appWindow.Changed += OnAppWindowChanged;
            }
        }
        catch
        {
            appWindow = null;
        }

        RefreshWindowState();

        return () =>
        {
            try { window.SizeChanged -= OnSizeChanged; } catch { }
            try { window.VisibilityChanged -= OnVisibilityChanged; } catch { }
            if (appWindow is not null)
            {
                try { appWindow.Changed -= OnAppWindowChanged; } catch { }
            }
        };
    }

    private static void PublishWindowState(bool minimized, bool visible)
    {
        var prevSuspended = ShouldSuspendBackgroundPolling;
        Volatile.Write(ref _isWindowMinimized, minimized);
        Volatile.Write(ref _isWindowVisible, visible);
        var nextSuspended = minimized || !visible;
        if (prevSuspended != nextSuspended)
        {
            WindowMinimizedOrHiddenChanged?.Invoke(nextSuspended);
        }
    }

    private static void PublishWidth(double width)
    {
        if (_currentWidth > 0 && Math.Abs(width - _currentWidth) < MinDeltaDip)
        {
            return;
        }

        _currentWidth = width;
        WidthChanged?.Invoke(width);
    }
}
