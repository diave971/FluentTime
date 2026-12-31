using System;
using System.Threading;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI.Core;
using FluentTime.App.State;

namespace FluentTime.App.Navigation;

/// <summary>
/// 窗口级后退/前进与键盘快捷输入桥接：统一监听鼠标侧键（XButton1 / XButton2）、
/// Alt+Left / Alt+Right / 浏览器多媒体返回与前进键、Ctrl+F 聚焦搜索与 Esc 关闭 Toast / 二级页快捷返回，
/// 并自动避让模态对话框与下拉弹窗。
/// </summary>
internal static class NavigationInputBridge
{
    private static readonly Lock Gate = new();
    private static Func<bool>? _goBack;
    private static Func<bool>? _goForward;
    private static Action? _focusSearch;
    private static Func<bool>? _escapeBack;
    private static uint _lastPointerFrameId;

    internal static IDisposable Register(
        Func<bool> goBack,
        Func<bool> goForward,
        Action? focusSearch = null,
        Func<bool>? escapeBack = null)
    {
        lock (Gate)
        {
            _goBack = goBack;
            _goForward = goForward;
            _focusSearch = focusSearch;
            _escapeBack = escapeBack;
        }

        return new Registration(goBack, goForward, focusSearch, escapeBack);
    }

    internal static bool TryGoBack(XamlRoot? xamlRoot = null)
    {
        if (IsBlockedByModalPopup(xamlRoot)) return false;

        Func<bool>? handler;
        lock (Gate) { handler = _goBack; }
        if (handler is null) return false;

        try { return handler(); }
        catch { return false; }
    }

    internal static bool TryGoForward(XamlRoot? xamlRoot = null)
    {
        if (IsBlockedByModalPopup(xamlRoot)) return false;

        Func<bool>? handler;
        lock (Gate) { handler = _goForward; }
        if (handler is null) return false;

        try { return handler(); }
        catch { return false; }
    }

    /// <summary>
    /// 绑定到主窗口根 UIElement（使用 handledEventsToo: true 穿透按钮与滚动容器的拦截）。
    /// </summary>
    internal static IDisposable AttachWindow(Window window)
    {
        UIElement? attachedRoot = null;
        PointerEventHandler? pointerHandler = null;
        KeyEventHandler? keyHandler = null;

        void TryAttach()
        {
            if (attachedRoot is not null) return;
            if (window.Content is not UIElement root) return;

            attachedRoot = root;
            pointerHandler = (sender, e) => OnRootPointerPressed(root, e);
            keyHandler = (sender, e) => OnRootKeyDown(root, e);

            root.AddHandler(UIElement.PointerPressedEvent, pointerHandler, handledEventsToo: true);
            root.AddHandler(UIElement.KeyDownEvent, keyHandler, handledEventsToo: false);
        }

        void OnActivated(object sender, Microsoft.UI.Xaml.WindowActivatedEventArgs e) => TryAttach();

        TryAttach();
        window.Activated += OnActivated;

        return new ActionDisposable(() =>
        {
            window.Activated -= OnActivated;
            if (attachedRoot is not null)
            {
                if (pointerHandler is not null)
                {
                    try { attachedRoot.RemoveHandler(UIElement.PointerPressedEvent, pointerHandler); } catch { }
                }
                if (keyHandler is not null)
                {
                    try { attachedRoot.RemoveHandler(UIElement.KeyDownEvent, keyHandler); } catch { }
                }
                attachedRoot = null;
            }
        });
    }

    private static void OnRootPointerPressed(UIElement root, PointerRoutedEventArgs e)
    {
        try
        {
            var point = e.GetCurrentPoint(null);
            var props = point.Properties;
            if (!props.IsXButton1Pressed && !props.IsXButton2Pressed) return;

            // 同一输入帧仅触发一次，防止重复冒泡导致双跳
            lock (Gate)
            {
                if (point.FrameId != 0 && point.FrameId == _lastPointerFrameId) return;
                _lastPointerFrameId = point.FrameId;
            }

            var handled = props.IsXButton1Pressed
                ? TryGoBack(root.XamlRoot)
                : TryGoForward(root.XamlRoot);

            if (handled)
            {
                e.Handled = true;
            }
        }
        catch { }
    }

    private static void OnRootKeyDown(UIElement root, KeyRoutedEventArgs e)
    {
        try
        {
            if (e.Handled) return;

            var key = e.Key;
            if (key == VirtualKey.GoBack)
            {
                if (TryGoBack(root.XamlRoot)) e.Handled = true;
                return;
            }

            if (key == VirtualKey.GoForward)
            {
                if (TryGoForward(root.XamlRoot)) e.Handled = true;
                return;
            }

            if (key == VirtualKey.F)
            {
                var ctrlDown = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) & CoreVirtualKeyStates.Down) != 0;
                var altDown = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu) & CoreVirtualKeyStates.Down) != 0;
                var shiftDown = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) & CoreVirtualKeyStates.Down) != 0;
                if (ctrlDown && !altDown && !shiftDown && !IsBlockedByModalPopup(root.XamlRoot))
                {
                    Action? focus;
                    lock (Gate) { focus = _focusSearch; }
                    if (focus is not null)
                    {
                        focus();
                        e.Handled = true;
                    }
                }
                return;
            }

            if (key == VirtualKey.Escape)
            {
                if (HasAnyOpenPopup(root.XamlRoot)) return;

                if (ToastStore.Current is { } activeToast)
                {
                    ToastStore.Dismiss(activeToast.Id);
                    e.Handled = true;
                    return;
                }

                if (!IsTextInputFocused(root.XamlRoot))
                {
                    Func<bool>? escapeHandler;
                    lock (Gate) { escapeHandler = _escapeBack; }
                    if (escapeHandler is not null && escapeHandler())
                    {
                        e.Handled = true;
                    }
                }
                return;
            }

            if (key is VirtualKey.Left or VirtualKey.Right)
            {
                var altDown = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Menu) & CoreVirtualKeyStates.Down) != 0;
                var ctrlDown = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) & CoreVirtualKeyStates.Down) != 0;
                var shiftDown = (InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift) & CoreVirtualKeyStates.Down) != 0;
                if (altDown && !ctrlDown && !shiftDown)
                {
                    var handled = key == VirtualKey.Left
                        ? TryGoBack(root.XamlRoot)
                        : TryGoForward(root.XamlRoot);
                    if (handled) e.Handled = true;
                }
            }
        }
        catch { }
    }

    private static bool IsBlockedByModalPopup(XamlRoot? xamlRoot)
    {
        if (xamlRoot is null) return false;
        try
        {
            var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot);
            foreach (var popup in popups)
            {
                if (!popup.IsOpen) continue;
                if (popup.Child is ContentDialog || !popup.IsLightDismissEnabled)
                {
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    private static bool HasAnyOpenPopup(XamlRoot? xamlRoot)
    {
        if (xamlRoot is null) return false;
        try
        {
            var popups = VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot);
            foreach (var popup in popups)
            {
                if (popup.IsOpen) return true;
            }
        }
        catch { }
        return false;
    }

    private static bool IsTextInputFocused(XamlRoot? xamlRoot)
    {
        if (xamlRoot is null) return false;
        try
        {
            var focused = FocusManager.GetFocusedElement(xamlRoot);
            if (focused is TextBox or PasswordBox or RichEditBox or AutoSuggestBox or NumberBox or ComboBox { IsEditable: true })
            {
                return true;
            }

            if (focused is DependencyObject dep)
            {
                var cur = VisualTreeHelper.GetParent(dep);
                for (var depth = 0; cur is not null && depth < 8; depth++)
                {
                    if (cur is TextBox or PasswordBox or RichEditBox or AutoSuggestBox or NumberBox or ComboBox { IsEditable: true })
                    {
                        return true;
                    }
                    cur = VisualTreeHelper.GetParent(cur);
                }
            }
        }
        catch { }
        return false;
    }

    private sealed class Registration(Func<bool> goBack, Func<bool> goForward, Action? focusSearch, Func<bool>? escapeBack) : IDisposable
    {
        public void Dispose()
        {
            lock (Gate)
            {
                if (ReferenceEquals(_goBack, goBack)) _goBack = null;
                if (ReferenceEquals(_goForward, goForward)) _goForward = null;
                if (ReferenceEquals(_focusSearch, focusSearch)) _focusSearch = null;
                if (ReferenceEquals(_escapeBack, escapeBack)) _escapeBack = null;
            }
        }
    }

    private sealed class ActionDisposable(Action dispose) : IDisposable
    {
        private Action? _dispose = dispose;
        public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
    }
}
