using System;
using Microsoft.UI.Reactor;
using Microsoft.UI.Xaml;

namespace FluentTime.App.State;

/// <summary>
/// 窗口宽度单一事件源（均运行于主窗口 UI 线程）：全进程仅在主窗口挂载一次 <c>Window.SizeChanged</c>，
/// 过滤亚像素抖动（&lt; 0.5 DIP）后按需分发给断点订阅者，避免 Reactor 内置 <c>UseBreakpoint</c> 逐像素触发全站重渲。
/// </summary>
internal static class WindowMetricsStore
{
    private const double MinDeltaDip = 0.5;
    private static double _currentWidth;

    public static event Action<double>? WidthChanged;

    public static double CurrentWidth => _currentWidth;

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

        void OnSizeChanged(object sender, WindowSizeChangedEventArgs args)
        {
            if (args.Size.Width > 0)
            {
                PublishWidth(args.Size.Width);
            }
        }

        window.SizeChanged += OnSizeChanged;
        return () =>
        {
            try { window.SizeChanged -= OnSizeChanged; } catch { }
        };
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
