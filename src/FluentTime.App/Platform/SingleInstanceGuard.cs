using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;
using FluentTime.App.Interop;

namespace FluentTime.App.Platform;

internal static partial class SingleInstanceGuard
{
    private const string BaseInstanceKey = "FluentTime.App.Main";
    private const string ProtocolScheme = "fluenttime";
    private const string SnoozePrefix = "fluenttime://snooze/";
    private const int SW_RESTORE = 9;

    private static readonly Lock Gate = new();
    private static AppInstance? _primaryInstance;
    private static Window? _primaryWindow;
    private static DispatcherQueue? _primaryDispatcher;
    private static bool _hasActivated;
    private static Action<string, bool>? _pageRouteHandler;
    private static string? _pendingPageRoute;

    internal static void SetPageRouteHandler(Action<string, bool>? handler)
    {
        string? pending = null;
        lock (Gate)
        {
            _pageRouteHandler = handler;
            if (handler is not null && _pendingPageRoute is not null)
            {
                pending = _pendingPageRoute;
                _pendingPageRoute = null;
            }
        }

        if (pending is not null)
        {
            try { handler!(pending, true); } catch { }
        }
    }

    internal static bool TryExtractInitialSnoozeUri(string[] args, out string snoozeUri)
    {
        foreach (var arg in args)
        {
            var trimmed = arg.Trim().Trim('"');
            if (trimmed.StartsWith(SnoozePrefix, StringComparison.OrdinalIgnoreCase))
            {
                snoozeUri = trimmed;
                return true;
            }
        }

        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();
            var activated = AppInstance.GetCurrent().GetActivatedEventArgs();
            if (TryExtractSnoozeUri(activated, out snoozeUri))
            {
                return true;
            }
        }
        catch { }

        snoozeUri = string.Empty;
        return false;
    }

    internal static bool TryParseOpenPage(string? rawUri, out string page)
    {
        page = string.Empty;
        if (string.IsNullOrWhiteSpace(rawUri)) return false;
        var trimmed = rawUri.Trim().Trim('"');
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, ProtocolScheme, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.Equals(uri.Host, "open", StringComparison.OrdinalIgnoreCase)) return false;
        var rawPath = uri.AbsolutePath.Trim('/');
        if (string.IsNullOrEmpty(rawPath)) rawPath = "home";
        page = string.IsNullOrEmpty(uri.Query) ? rawPath : rawPath + uri.Query;
        return true;
    }

    internal static string ResolveInstanceKey()
    {
        if (!AppDataPaths.IsIsolated) return BaseInstanceKey;
        var normalized = AppDataPaths.DataDir.TrimEnd('\\', '/').ToUpperInvariant();
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return $"{BaseInstanceKey}.{Convert.ToHexString(hash, 0, 8)}";
    }

    internal static bool TryAcquirePrimaryOrRedirect(string[] args)
    {
        try { WinRT.ComWrappersSupport.InitializeComWrappers(); } catch { }

        try
        {
            var keyInstance = AppInstance.FindOrRegisterForKey(ResolveInstanceKey());
            if (keyInstance.IsCurrent)
            {
                lock (Gate) { _primaryInstance = keyInstance; }
                keyInstance.Activated += OnPrimaryActivated;

                foreach (var arg in args)
                {
                    if (TryParseOpenPage(arg, out var page))
                    {
                        DispatchRoute(page, isColdStart: true);
                        break;
                    }
                }

                try
                {
                    var initialArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
                    if (TryExtractRoute(initialArgs, out var coldRoute))
                    {
                        DispatchRoute(coldRoute, isColdStart: true);
                    }
                }
                catch { }

                return true;
            }

            try
            {
                _ = AllowSetForegroundWindow(keyInstance.ProcessId);
                var activatedArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
                RedirectActivationTo(activatedArgs, keyInstance);
            }
            catch { }

            return false;
        }
        catch
        {
            return true;
        }
    }

    internal static void BindPrimaryWindow(Window window, DispatcherQueue dispatcher)
    {
        lock (Gate)
        {
            _primaryWindow = window;
            _primaryDispatcher = dispatcher;
            _hasActivated = false;
        }
    }

    internal static void MarkPrimaryWindowActivated()
    {
        lock (Gate) { _hasActivated = true; }
    }

    internal static bool TryGetPrimaryHwnd(out nint hwnd)
    {
        Window? win;
        lock (Gate) { win = _primaryWindow; }
        if (win is not null)
        {
            try
            {
                hwnd = WinRT.Interop.WindowNative.GetWindowHandle(win);
                return hwnd != 0;
            }
            catch { }
        }
        hwnd = 0;
        return false;
    }

    internal static void ReleasePrimaryOnClosing()
    {
        AppInstance? instance;
        lock (Gate)
        {
            _primaryWindow = null;
            _primaryDispatcher = null;
            _hasActivated = false;
            _pendingPageRoute = null;
            _pageRouteHandler = null;
            instance = _primaryInstance;
            _primaryInstance = null;
        }

        if (instance is null) return;
        try { instance.Activated -= OnPrimaryActivated; } catch { }
        try { instance.UnregisterKey(); } catch { }
    }

    private static unsafe void RedirectActivationTo(AppActivationArguments args, AppInstance keyInstance)
    {
        var evt = CreateEventW(0, true, false, null);
        if (evt == 0) return;

        try
        {
            _ = Task.Run(() =>
            {
                try { keyInstance.RedirectActivationToAsync(args).AsTask().Wait(); }
                catch { }
                finally { _ = SetEvent(evt); }
            });
            var waitHandle = evt;
            _ = CoWaitForMultipleObjects(0, 3000, 1, &waitHandle, out _);
        }
        finally
        {
            _ = CloseHandle(evt);
        }
    }

    private static void OnPrimaryActivated(object? sender, AppActivationArguments e)
    {
        // MSIX 打包模式下，主窗口运行中点击 Toast「稍后提醒」按钮可能会重定向激活至主实例：
        // 静默转发至后台守护进程，不抢占前台窗口焦点。
        if (TryExtractSnoozeUri(e, out var snoozeUri))
        {
            _ = Task.Run(() => CoreBridge.ForwardSnoozeUriSync(snoozeUri));
            return;
        }

        if (TryExtractRoute(e, out var route))
        {
            DispatchRoute(route, isColdStart: false);
        }

        Window? window;
        DispatcherQueue? dispatcher;
        bool hasActivated;
        lock (Gate)
        {
            window = _primaryWindow;
            dispatcher = _primaryDispatcher;
            hasActivated = _hasActivated;
        }

        if (window is null || dispatcher is null || !hasActivated) return;
        try { _ = dispatcher.TryEnqueue(() => BringToFront(window)); } catch { }
    }

    private static bool TryExtractSnoozeUri(AppActivationArguments? args, out string snoozeUri)
    {
        snoozeUri = string.Empty;
        try
        {
            if (args is { Kind: ExtendedActivationKind.Protocol, Data: IProtocolActivatedEventArgs protocolArgs })
            {
                var uri = protocolArgs.Uri?.AbsoluteUri;
                if (!string.IsNullOrWhiteSpace(uri)
                    && uri.StartsWith(SnoozePrefix, StringComparison.OrdinalIgnoreCase))
                {
                    snoozeUri = uri;
                    return true;
                }
            }

            if (args is { Kind: ExtendedActivationKind.Launch, Data: ILaunchActivatedEventArgs launchArgs }
                && !string.IsNullOrWhiteSpace(launchArgs.Arguments))
            {
                foreach (var token in EnumerateCommandLineTokens(launchArgs.Arguments))
                {
                    if (token.StartsWith(SnoozePrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        snoozeUri = token;
                        return true;
                    }
                }
            }
        }
        catch { }
        return false;
    }

    private static bool TryExtractRoute(AppActivationArguments? args, out string page)
    {
        page = string.Empty;
        try
        {
            if (args is { Kind: ExtendedActivationKind.Protocol, Data: IProtocolActivatedEventArgs protocolArgs })
            {
                return TryParseOpenPage(protocolArgs.Uri?.AbsoluteUri, out page);
            }

            if (args is { Kind: ExtendedActivationKind.Launch, Data: ILaunchActivatedEventArgs launchArgs })
            {
                return TryParseOpenPageFromCommandLine(launchArgs.Arguments, out page);
            }
        }
        catch { }
        return false;
    }

    private static bool TryParseOpenPageFromCommandLine(string? commandLine, out string page)
    {
        page = string.Empty;
        if (string.IsNullOrWhiteSpace(commandLine)) return false;
        if (TryParseOpenPage(commandLine, out page)) return true;

        foreach (var token in EnumerateCommandLineTokens(commandLine))
        {
            if (TryParseOpenPage(token, out page))
            {
                return true;
            }
        }

        return false;
    }

    private static System.Collections.Generic.List<string> EnumerateCommandLineTokens(string commandLine)
    {
        var tokens = new System.Collections.Generic.List<string>();
        var span = commandLine.AsSpan();
        var i = 0;
        while (i < span.Length)
        {
            while (i < span.Length && char.IsWhiteSpace(span[i])) i++;
            if (i >= span.Length) break;

            int start;
            int length;
            if (span[i] == '"')
            {
                i++;
                start = i;
                while (i < span.Length && span[i] != '"') i++;
                length = i - start;
                if (i < span.Length && span[i] == '"') i++;
            }
            else
            {
                start = i;
                while (i < span.Length && !char.IsWhiteSpace(span[i])) i++;
                length = i - start;
            }

            if (length > 0)
            {
                tokens.Add(span.Slice(start, length).ToString());
            }
        }

        return tokens;
    }

    private static void DispatchRoute(string page, bool isColdStart)
    {
        Action<string, bool>? handler;
        DispatcherQueue? dispatcher;
        lock (Gate)
        {
            handler = _pageRouteHandler;
            dispatcher = _primaryDispatcher;
            if (handler is null)
            {
                _pendingPageRoute = page;
                return;
            }
        }

        if (dispatcher is not null && !dispatcher.HasThreadAccess)
        {
            try
            {
                _ = dispatcher.TryEnqueue(() =>
                {
                    try { handler(page, isColdStart); } catch { }
                });
            }
            catch { }
            return;
        }

        try { handler(page, isColdStart); } catch { }
    }

    private static void BringToFront(Window window)
    {
        lock (Gate)
        {
            if (!ReferenceEquals(_primaryWindow, window)) return;
        }

        try
        {
            if (window.AppWindow?.Presenter is OverlappedPresenter presenter
                && presenter.State == OverlappedPresenterState.Minimized)
            {
                presenter.Restore();
            }

            var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(window);
            if (hwnd != 0)
            {
                if (IsIconic(hwnd)) _ = ShowWindow(hwnd, SW_RESTORE);
                _ = SetForegroundWindow(hwnd);
            }

            window.Activate();
        }
        catch { }
    }

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateEventW(nint lpEventAttributes, [MarshalAs(UnmanagedType.Bool)] bool bManualReset, [MarshalAs(UnmanagedType.Bool)] bool bInitialState, string? lpName);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetEvent(nint hEvent);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint hObject);

    [LibraryImport("ole32.dll")]
    private static unsafe partial int CoWaitForMultipleObjects(uint dwFlags, uint dwMilliseconds, uint nHandles, nint* pHandles, out uint lpdwIndex);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint dwProcessId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsIconic(nint hWnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(nint hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint hWnd);
}
