using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Brushes;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.Text;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using FluentTime.App.Components.Charts;
using FluentTime.App.Components.Common;
using FluentTime.App.Interop;
using FluentTime.App.Localization;
using FluentTime.App.Navigation;
using FluentTime.App.Styling;
using static Microsoft.UI.Reactor.Advanced.Factories;
using static Microsoft.UI.Reactor.Factories;

namespace FluentTime.App.Components.Keyboard;

internal sealed record KeyboardPageProps(
    int DataVersion,
    bool IsDark,
    string Mode,
    string? Anchor,
    Action<long, string, string?> OnOpenAppDetail,
    bool IsActive = true,
    int RouteNonce = 0,
    int RefreshEpoch = 0,
    Action<AppRoute.Keyboard>? OnLiveStateChanged = null,
    Action<Action?>? OnRegisterScrollSaver = null);

internal sealed class KeyboardPage : ResponsiveComponent<KeyboardPageProps>
{
    private (int DataVersion, bool IsDark, string Mode, string? Anchor, int RouteNonce, int RefreshEpoch, AppLocale Locale) _lastRendered;
    private volatile bool _isActive = true;

    protected override bool ShouldUpdate(KeyboardPageProps? oldProps, KeyboardPageProps? newProps)
    {
        _isActive = newProps?.IsActive ?? false;
        if (newProps is null || !newProps.IsActive) return false;
        return _lastRendered != (newProps.DataVersion, newProps.IsDark, newProps.Mode, newProps.Anchor, newProps.RouteNonce, newProps.RefreshEpoch, L10n.Locale);
    }
    private readonly record struct KeyCapSpec(int? Vk, string CapLabel, string FullName, double Units);
    private readonly record struct NumpadKeySpec(int Vk, string CapLabel, string FullName, int Row, int Col, int RowSpan = 1, int ColSpan = 1);
    private readonly record struct KeyboardRouteKey(string Mode, string Anchor);
    private readonly record struct SavedKeyboardState(string Mode, string? Anchor);

    private static readonly Dictionary<KeyboardRouteKey, double> ScrollOffsetCache = new();
    private static readonly Dictionary<KeyboardRouteKey, SavedKeyboardState> ReturnSnapshotCache = new();

    internal static void ClearReturnSnapshots()
    {
        ReturnSnapshotCache.Clear();
        ScrollOffsetCache.Clear();
    }

    private static KeyboardRouteKey MakeCacheKey(string mode, string? anchor) =>
        new(mode, anchor ?? string.Empty);

    private static void SaveScrollOffset(KeyboardRouteKey key, double offset)
    {
        if (ScrollOffsetCache.Count >= 32 && !ScrollOffsetCache.ContainsKey(key))
        {
            ScrollOffsetCache.Clear();
        }
        ScrollOffsetCache[key] = Math.Max(0.0, offset);
    }

    private static void SaveReturnSnapshot(KeyboardRouteKey key, SavedKeyboardState state)
    {
        if (ReturnSnapshotCache.Count >= 16 && !ReturnSnapshotCache.ContainsKey(key))
        {
            ReturnSnapshotCache.Clear();
        }
        ReturnSnapshotCache[key] = state;
    }

    private static bool TryConsumeReturnSnapshot(KeyboardRouteKey key, out SavedKeyboardState state)
    {
        if (ReturnSnapshotCache.TryGetValue(key, out state))
        {
            ReturnSnapshotCache.Remove(key);
            return true;
        }
        return false;
    }

    private const double ClusterGapUnits = 0.4;
    private const double DefaultKeyboardCanvasHeight = 232.0;

    // 标准 ANSI 主键区（每行精确合计 15.0u）
    private static readonly KeyCapSpec[][] MainRows =
    [
        // Row 0: Function row (1 + 1 + 4 + 0.5 + 4 + 0.5 + 4 = 15.0u)
        [
            new(0x1B, "Esc", "Esc", 1.0),
            new(null, "", "", 1.0),
            new(0x70, "F1", "F1", 1.0),
            new(0x71, "F2", "F2", 1.0),
            new(0x72, "F3", "F3", 1.0),
            new(0x73, "F4", "F4", 1.0),
            new(null, "", "", 0.5),
            new(0x74, "F5", "F5", 1.0),
            new(0x75, "F6", "F6", 1.0),
            new(0x76, "F7", "F7", 1.0),
            new(0x77, "F8", "F8", 1.0),
            new(null, "", "", 0.5),
            new(0x78, "F9", "F9", 1.0),
            new(0x79, "F10", "F10", 1.0),
            new(0x7A, "F11", "F11", 1.0),
            new(0x7B, "F12", "F12", 1.0),
        ],
        // Row 1: Number row (13 * 1 + 2 = 15.0u)
        [
            new(0xC0, "`", "`", 1.0),
            new(0x31, "1", "1", 1.0),
            new(0x32, "2", "2", 1.0),
            new(0x33, "3", "3", 1.0),
            new(0x34, "4", "4", 1.0),
            new(0x35, "5", "5", 1.0),
            new(0x36, "6", "6", 1.0),
            new(0x37, "7", "7", 1.0),
            new(0x38, "8", "8", 1.0),
            new(0x39, "9", "9", 1.0),
            new(0x30, "0", "0", 1.0),
            new(0xBD, "-", "-", 1.0),
            new(0xBB, "=", "=", 1.0),
            new(0x08, "⌫", "Backspace", 2.0),
        ],
        // Row 2: QWERTY (1.5 + 12 * 1 + 1.5 = 15.0u)
        [
            new(0x09, "Tab", "Tab", 1.5),
            new(0x51, "Q", "Q", 1.0),
            new(0x57, "W", "W", 1.0),
            new(0x45, "E", "E", 1.0),
            new(0x52, "R", "R", 1.0),
            new(0x54, "T", "T", 1.0),
            new(0x59, "Y", "Y", 1.0),
            new(0x55, "U", "U", 1.0),
            new(0x49, "I", "I", 1.0),
            new(0x4F, "O", "O", 1.0),
            new(0x50, "P", "P", 1.0),
            new(0xDB, "[", "[", 1.0),
            new(0xDD, "]", "]", 1.0),
            new(0xDC, "\\", "\\", 1.5),
        ],
        // Row 3: ASDF (1.75 + 11 * 1 + 2.25 = 15.0u)
        [
            new(0x14, "Caps", "Caps Lock", 1.75),
            new(0x41, "A", "A", 1.0),
            new(0x53, "S", "S", 1.0),
            new(0x44, "D", "D", 1.0),
            new(0x46, "F", "F", 1.0),
            new(0x47, "G", "G", 1.0),
            new(0x48, "H", "H", 1.0),
            new(0x4A, "J", "J", 1.0),
            new(0x4B, "K", "K", 1.0),
            new(0x4C, "L", "L", 1.0),
            new(0xBA, ";", ";", 1.0),
            new(0xDE, "'", "'", 1.0),
            new(0x0D, "Enter", "Enter", 2.25),
        ],
        // Row 4: ZXCV (2.25 + 10 * 1 + 2.75 = 15.0u)
        [
            new(0xA0, "Shift", "LShift", 2.25),
            new(0x5A, "Z", "Z", 1.0),
            new(0x58, "X", "X", 1.0),
            new(0x43, "C", "C", 1.0),
            new(0x56, "V", "V", 1.0),
            new(0x42, "B", "B", 1.0),
            new(0x4E, "N", "N", 1.0),
            new(0x4D, "M", "M", 1.0),
            new(0xBC, ",", ",", 1.0),
            new(0xBE, ".", ".", 1.0),
            new(0xBF, "/", "/", 1.0),
            new(0xA1, "Shift", "RShift", 2.75),
        ],
        // Row 5: Bottom row (1.25 * 3 + 6.25 + 1.25 * 4 = 15.0u)
        [
            new(0xA2, "Ctrl", "LCtrl", 1.25),
            new(0x5B, "Win", "LWin", 1.25),
            new(0xA4, "Alt", "LAlt", 1.25),
            new(0x20, "Space", "Space", 6.25),
            new(0xA5, "Alt", "RAlt", 1.25),
            new(0x5C, "Win", "RWin", 1.25),
            new(0x5D, "Menu", "Menu", 1.25),
            new(0xA3, "Ctrl", "RCtrl", 1.25),
        ],
    ];

    // 标准 JIS 日文主键区（严格对照 Windows kbd106.dll 与主流桌面 108/91 配列，每行精确合计 15.0u；Row 2/3 末尾为倒 L 形大回车预留）
    private static readonly KeyCapSpec[][] JisMainRows =
    [
        // Row 0: Function row (1 + 1 + 4 + 0.5 + 4 + 0.5 + 4 = 15.0u)
        [
            new(0x1B, "Esc", "Esc", 1.0),
            new(null, "", "", 1.0),
            new(0x70, "F1", "F1", 1.0),
            new(0x71, "F2", "F2", 1.0),
            new(0x72, "F3", "F3", 1.0),
            new(0x73, "F4", "F4", 1.0),
            new(null, "", "", 0.5),
            new(0x74, "F5", "F5", 1.0),
            new(0x75, "F6", "F6", 1.0),
            new(0x76, "F7", "F7", 1.0),
            new(0x77, "F8", "F8", 1.0),
            new(null, "", "", 0.5),
            new(0x78, "F9", "F9", 1.0),
            new(0x79, "F10", "F10", 1.0),
            new(0x7A, "F11", "F11", 1.0),
            new(0x7B, "F12", "F12", 1.0),
        ],
        // Row 1: Number row (15 * 1.0 = 15.0u; SC 0x29->0xF3, 0x0C->0xBD, 0x0D->0xDE, 0x7D->0xDC)
        [
            new(0xF3, "半/全", "Hankaku/Zenkaku", 1.0),
            new(0x31, "1", "1", 1.0),
            new(0x32, "2", "2", 1.0),
            new(0x33, "3", "3", 1.0),
            new(0x34, "4", "4", 1.0),
            new(0x35, "5", "5", 1.0),
            new(0x36, "6", "6", 1.0),
            new(0x37, "7", "7", 1.0),
            new(0x38, "8", "8", 1.0),
            new(0x39, "9", "9", 1.0),
            new(0x30, "0", "0", 1.0),
            new(0xBD, "-", "-", 1.0),
            new(0xDE, "^", "^", 1.0),
            new(0xDC, "¥", "¥", 1.0),
            new(0x08, "⌫", "Backspace", 1.0),
        ],
        // Row 2: QWERTY (1.5 + 12 * 1.0 + 1.5 Enter top wing = 15.0u; SC 0x1A->0xC0, 0x1B->0xDB)
        [
            new(0x09, "Tab", "Tab", 1.5),
            new(0x51, "Q", "Q", 1.0),
            new(0x57, "W", "W", 1.0),
            new(0x45, "E", "E", 1.0),
            new(0x52, "R", "R", 1.0),
            new(0x54, "T", "T", 1.0),
            new(0x59, "Y", "Y", 1.0),
            new(0x55, "U", "U", 1.0),
            new(0x49, "I", "I", 1.0),
            new(0x4F, "O", "O", 1.0),
            new(0x50, "P", "P", 1.0),
            new(0xC0, "@", "@", 1.0),
            new(0xDB, "[", "[", 1.0),
            new(null, "", "", 1.5),
        ],
        // Row 3: ASDF (1.75 + 12 * 1.0 + 1.25 Enter bottom leg = 15.0u; SC 0x3A->0x14/0xF0, 0x27->0xBB, 0x28->0xBA, 0x2B->0xDD)
        [
            new(0x14, "Caps", "Caps Lock / Eisu", 1.75),
            new(0x41, "A", "A", 1.0),
            new(0x53, "S", "S", 1.0),
            new(0x44, "D", "D", 1.0),
            new(0x46, "F", "F", 1.0),
            new(0x47, "G", "G", 1.0),
            new(0x48, "H", "H", 1.0),
            new(0x4A, "J", "J", 1.0),
            new(0x4B, "K", "K", 1.0),
            new(0x4C, "L", "L", 1.0),
            new(0xBB, ";", ";", 1.0),
            new(0xBA, ":", ":", 1.0),
            new(0xDD, "]", "]", 1.0),
            new(null, "", "", 1.25),
        ],
        // Row 4: ZXCV (2.25 + 11 * 1.0 + 1.75 = 15.0u; SC 0x73->0xE2)
        [
            new(0xA0, "Shift", "LShift", 2.25),
            new(0x5A, "Z", "Z", 1.0),
            new(0x58, "X", "X", 1.0),
            new(0x43, "C", "C", 1.0),
            new(0x56, "V", "V", 1.0),
            new(0x42, "B", "B", 1.0),
            new(0x4E, "N", "N", 1.0),
            new(0x4D, "M", "M", 1.0),
            new(0xBC, ",", ",", 1.0),
            new(0xBE, ".", ".", 1.0),
            new(0xBF, "/", "/", 1.0),
            new(0xE2, "\\", "\\", 1.0),
            new(0xA1, "Shift", "RShift", 1.75),
        ],
        // Row 5: Bottom row — 主流桌面 JIS 108 比例（左 5.0u + Space 4.5u 居中 + 右 5.5u = 15.0u; SC 0x7B->0x1D, 0x79->0x1C, 0x70->0xF2）
        [
            new(0xA2, "Ctrl", "LCtrl", 1.25),
            new(0x5B, "Win", "LWin", 1.25),
            new(0xA4, "Alt", "LAlt", 1.25),
            new(0x1D, "無変換", "Muhenkan", 1.25),
            new(0x20, "Space", "Space", 4.5),
            new(0x1C, "変換", "Henkan", 1.0),
            new(0xF2, "かな", "Kana", 1.0),
            new(0xA5, "Alt", "RAlt", 1.0),
            new(0x5D, "Menu", "Menu", 1.25),
            new(0xA3, "Ctrl", "RCtrl", 1.25),
        ],
    ];

    // 导航与方向键区（3 × 1.0u = 3.0u，与主键区严格同宽）
    private static readonly KeyCapSpec[][] NavRows =
    [
        [
            new(0x2C, "Prt", "Print Screen", 1.0),
            new(0x91, "Scr", "Scroll Lock", 1.0),
            new(0x13, "Pau", "Pause", 1.0),
        ],
        [
            new(0x2D, "Ins", "Insert", 1.0),
            new(0x24, "Home", "Home", 1.0),
            new(0x21, "PgUp", "Page Up", 1.0),
        ],
        [
            new(0x2E, "Del", "Delete", 1.0),
            new(0x23, "End", "End", 1.0),
            new(0x22, "PgDn", "Page Down", 1.0),
        ],
        [
            new(null, "", "", 3.0),
        ],
        [
            new(null, "", "", 1.0),
            new(0x26, "↑", "Up", 1.0),
            new(null, "", "", 1.0),
        ],
        [
            new(0x25, "←", "Left", 1.0),
            new(0x28, "↓", "Down", 1.0),
            new(0x27, "→", "Right", 1.0),
        ],
    ];

    // 标准 ANSI 104 键右侧小键盘区（4 列 × 5 行，含 2u 纵向 + / Enter 与 2u 横向 0）
    private static readonly NumpadKeySpec[] NumpadKeys =
    [
        new(0x90, "Num", "Num Lock", 0, 0),
        new(0x6F, "/", "Numpad /", 0, 1),
        new(0x6A, "*", "Numpad *", 0, 2),
        new(0x6D, "-", "Numpad -", 0, 3),

        new(0x67, "7", "Numpad 7", 1, 0),
        new(0x68, "8", "Numpad 8", 1, 1),
        new(0x69, "9", "Numpad 9", 1, 2),
        new(0x6B, "+", "Numpad +", 1, 3, RowSpan: 2),

        new(0x64, "4", "Numpad 4", 2, 0),
        new(0x65, "5", "Numpad 5", 2, 1),
        new(0x66, "6", "Numpad 6", 2, 2),

        new(0x61, "1", "Numpad 1", 3, 0),
        new(0x62, "2", "Numpad 2", 3, 1),
        new(0x63, "3", "Numpad 3", 3, 2),
        new(0xE8, "Ent", "Numpad Enter", 3, 3, RowSpan: 2),

        new(0x60, "0", "Numpad 0", 4, 0, ColSpan: 2),
        new(0x6E, ".", "Numpad .", 4, 2),
    ];

    public override Element Render()
    {
        _isActive = Props.IsActive;
        _lastRendered = (Props.DataVersion, Props.IsDark, Props.Mode, Props.Anchor, Props.RouteNonce, Props.RefreshEpoch, L10n.Locale);

        var routeKey = new KeyboardRouteKey(NormalizeMode(Props.Mode), Props.Anchor ?? string.Empty);
        var restoredStateRef = UseRef<SavedKeyboardState?>(null);
        var restoredCheckedRef = UseRef(false);
        if (!restoredCheckedRef.Current)
        {
            restoredCheckedRef.Current = true;
            if (TryConsumeReturnSnapshot(routeKey, out var saved))
            {
                restoredStateRef.Current = saved;
            }
        }

        var initialMode = restoredStateRef.Current?.Mode ?? routeKey.Mode;
        var initialAnchor = restoredStateRef.Current is { } restored ? restored.Anchor : Props.Anchor;

        var cachedPeriod = PageDataCache.TryGetKeyboardPeriod(initialMode, initialAnchor, out var cacheFresh);

        // 所有 Hooks 严格位于顶部无条件调用
        var (mode, setMode) = UseState(initialMode);
        var (anchor, setAnchor) = UseState(initialAnchor);
        var (period, setPeriod) = UseState<KeyboardPeriodDto?>(cachedPeriod, threadSafe: true);
        var (loading, setLoading) = UseState(cachedPeriod is null, threadSafe: true);
        var (errorText, setErrorText) = UseState<string?>(null, threadSafe: true);
        var (selectedVk, setSelectedVk) = UseState<int?>(null);
        var (refreshTick, setRefreshTick) = UseState(0);
        var (scrollRestoreSeq, setScrollRestoreSeq) = UseState(0);

        var lastPropModeRef = UseRef(Props.Mode);
        var lastPropAnchorRef = UseRef(Props.Anchor);
        var lastRouteNonceRef = UseRef(Props.RouteNonce);
        var hasLoadedOnceRef = UseRef(false);
        var initialCacheFreshRef = UseRef(cachedPeriod is not null && cacheFresh);
        var loadedRequestRef = UseRef<(string Mode, string? Anchor)?>(
            cachedPeriod is not null ? (initialMode, initialAnchor) : null);
        var loadedDataVersionRef = UseRef(Props.DataVersion);
        var scrollViewerRef = UseRef<ScrollViewer?>(null);
        var initialKey = MakeCacheKey(initialMode, initialAnchor);
        var currentViewKeyRef = UseRef(initialKey);
        var pendingRestoreRef = UseRef<(KeyboardRouteKey Key, double Offset)?>(
            ScrollOffsetCache.TryGetValue(initialKey, out var cachedOffset) && cachedOffset > 0.5
                ? (initialKey, cachedOffset)
                : null);
        var dataLoadedRef = UseRef(false);
        var periodReadyRef = UseRef(false);

        var isUltraWide = UseBreakpoint(1040);
        var isWide = UseBreakpoint(PageChrome.WideBreakpoint);
        var isMedium = UseBreakpoint(PageChrome.MediumBreakpoint);
        var isHighContrast = UseHighContrast();
        var reduceMotion = PageChrome.ShouldReduceMotion(UseReducedMotion());

        currentViewKeyRef.Current = MakeCacheKey(mode, anchor);
        dataLoadedRef.Current = period is not null;
        if (Props.IsActive)
        {
            Props.OnLiveStateChanged?.Invoke(new AppRoute.Keyboard(mode, anchor));
        }

        UseEffect(() =>
        {
            void SaveCurrentScroll()
            {
                if (scrollViewerRef.Current is { } sv)
                {
                    SaveScrollOffset(currentViewKeyRef.Current, sv.VerticalOffset);
                }
            }

            Props.OnRegisterScrollSaver?.Invoke(SaveCurrentScroll);
            return () => Props.OnRegisterScrollSaver?.Invoke(null);
        });

        // 外部路由状态变化时同步本地 mode / anchor（支持保活页二次返回恢复状态与滚动偏移）
        UseEffect(() =>
        {
            var routeForced = Props.RouteNonce != lastRouteNonceRef.Current;
            if (routeForced)
            {
                lastRouteNonceRef.Current = Props.RouteNonce;
            }

            var nextMode = mode;
            var nextAnchor = anchor;

            if (routeForced || !string.Equals(Props.Mode, lastPropModeRef.Current, StringComparison.Ordinal))
            {
                lastPropModeRef.Current = Props.Mode;
                nextMode = NormalizeMode(Props.Mode);
                if (!string.Equals(nextMode, mode, StringComparison.Ordinal))
                {
                    setMode(nextMode);
                }
            }

            if (routeForced || !string.Equals(Props.Anchor, lastPropAnchorRef.Current, StringComparison.Ordinal))
            {
                lastPropAnchorRef.Current = Props.Anchor;
                nextAnchor = Props.Anchor;
                if (!string.Equals(nextAnchor, anchor, StringComparison.Ordinal))
                {
                    setAnchor(nextAnchor);
                }
            }

            if (routeForced)
            {
                if (loadedRequestRef.Current is not { } loaded
                    || !string.Equals(loaded.Mode, nextMode, StringComparison.Ordinal)
                    || !string.Equals(loaded.Anchor, nextAnchor, StringComparison.Ordinal))
                {
                    var cachedTarget = PageDataCache.TryGetKeyboardPeriod(nextMode, nextAnchor);
                    if (cachedTarget is not null)
                    {
                        loadedRequestRef.Current = (nextMode, nextAnchor);
                        setPeriod(cachedTarget);
                        setLoading(false);
                    }
                }

                var targetKey = MakeCacheKey(nextMode, nextAnchor);
                var targetOffset = ScrollOffsetCache.TryGetValue(targetKey, out var savedOffset) ? savedOffset : 0.0;
                pendingRestoreRef.Current = (targetKey, targetOffset);
                setScrollRestoreSeq(scrollRestoreSeq + 1);
            }
        }, Props.Mode, Props.Anchor ?? string.Empty, Props.RouteNonce);

        UseEffect(() =>
        {
            var isFirstEffect = !hasLoadedOnceRef.Current;
            hasLoadedOnceRef.Current = true;
            if (isFirstEffect && initialCacheFreshRef.Current && period is not null)
            {
                return () => { };
            }

            var cts = new CancellationTokenSource();
            var disposed = false;
            var dispatcher = DispatcherQueue.GetForCurrentThread();

            void Dispatch(Action action)
            {
                if (disposed || cts.IsCancellationRequested) return;
                if (dispatcher is not null && !dispatcher.HasThreadAccess)
                {
                    dispatcher.TryEnqueue(() =>
                    {
                        if (!disposed && !cts.IsCancellationRequested) action();
                    });
                }
                else
                {
                    action();
                }
            }

            if (period is null)
            {
                setLoading(true);
            }

            var reqMode = mode;
            var reqAnchor = anchor;
            var reqDataVersion = Props.DataVersion;

            _ = Task.Run(async () =>
            {
                try
                {
                    var res = await CoreBridge.GetKeyboardPeriodAsync(reqMode, reqAnchor, cts.Token).ConfigureAwait(false);
                    if (disposed || cts.IsCancellationRequested) return;

                    Dispatch(() =>
                    {
                        if (res.IsOk && res.Data is not null)
                        {
                            PageDataCache.SetKeyboardPeriod(reqMode, reqAnchor, res.Data);
                            loadedRequestRef.Current = (reqMode, reqAnchor);
                            loadedDataVersionRef.Current = reqDataVersion;
                            setPeriod(res.Data);
                            setErrorText(null);
                        }
                        else
                        {
                            loadedDataVersionRef.Current = reqDataVersion;
                            setErrorText(res.ErrorMessage ?? L10n.T("无法读取键鼠统计数据"));
                        }
                        setLoading(false);
                    });
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    if (!disposed && !cts.IsCancellationRequested)
                    {
                        Dispatch(() =>
                        {
                            loadedDataVersionRef.Current = reqDataVersion;
                            setErrorText(ex.Message);
                            setLoading(false);
                        });
                    }
                }
            });

            return () =>
            {
                disposed = true;
                try { cts.Cancel(); } catch { }
                cts.Dispose();
            };
        }, mode, anchor ?? string.Empty, Props.DataVersion, Props.RefreshEpoch, refreshTick);

        var routeSynced = Props.RouteNonce == lastRouteNonceRef.Current;
        var periodMatchesCurrent = period is not null
            && loadedRequestRef.Current is { } loadedReq
            && string.Equals(loadedReq.Mode, mode, StringComparison.Ordinal)
            && string.Equals(loadedReq.Anchor, anchor, StringComparison.Ordinal);
        var periodReadyForScroll = routeSynced && periodMatchesCurrent && loadedDataVersionRef.Current == Props.DataVersion;
        periodReadyRef.Current = periodReadyForScroll;

        UseEffect(() =>
        {
            var cancelled = false;
            if (Props.IsActive
                && periodReadyForScroll
                && pendingRestoreRef.Current is { } pending
                && pending.Key == currentViewKeyRef.Current)
            {
                var targetKey = pending.Key;
                var targetOffset = pending.Offset;
                var dispatcher = DispatcherQueue.GetForCurrentThread();
                void ApplyScroll()
                {
                    if (cancelled || currentViewKeyRef.Current != targetKey) return;
                    if (scrollViewerRef.Current is { } sv)
                    {
                        sv.UpdateLayout();
                        var clamped = Math.Clamp(targetOffset, 0.0, sv.ScrollableHeight);
                        if (Math.Abs(sv.VerticalOffset - clamped) > 1.0)
                        {
                            sv.ChangeView(null, clamped, null, disableAnimation: true);
                        }
                    }
                    if (pendingRestoreRef.Current is { } cur && cur.Key == targetKey)
                    {
                        pendingRestoreRef.Current = null;
                    }
                }

                if (dispatcher is not null) dispatcher.TryEnqueue(DispatcherQueuePriority.Low, ApplyScroll);
                else ApplyScroll();
            }

            return () => { cancelled = true; };
        }, Props.IsActive, periodReadyForScroll, scrollRestoreSeq, mode, anchor ?? string.Empty);

        var keyMap = UseMemo<IReadOnlyDictionary<int, KeyHeatDto>>(() =>
        {
            var list = period?.Keys;
            if (list is null || list.Count == 0)
            {
                return new Dictionary<int, KeyHeatDto>();
            }
            var dict = new Dictionary<int, KeyHeatDto>(list.Count);
            foreach (var k in list)
            {
                dict[k.Vk] = k;
            }
            return dict;
        }, (object?)period ?? string.Empty);

        var pageInset = PageChrome.PageInset(isWide, isMedium);
        var modeIndex = mode switch
        {
            "week" => 1,
            "month" => 2,
            _ => 0
        };

        void SwitchMode(int idx)
        {
            var next = idx switch
            {
                1 => "week",
                2 => "month",
                _ => "day"
            };
            if (!string.Equals(next, mode, StringComparison.Ordinal))
            {
                setMode(next);
            }
        }

        var logicalToday = PageChrome.ResolveLogicalToday(
            anchor,
            periodMatchesCurrent ? period?.Anchor : null);
        var selectedDate = TryParseDayKey(
            periodMatchesCurrent && !string.IsNullOrWhiteSpace(period?.Anchor)
                ? period!.Anchor
                : anchor) ?? logicalToday;

        void StepPeriod(int direction)
        {
            var nextDate = mode switch
            {
                "week" => selectedDate.AddDays(direction * 7),
                "month" => selectedDate.AddMonths(direction),
                _ => selectedDate.AddDays(direction)
            };
            var nextAnchor = direction > 0
                ? PageChrome.NormalizePeriodAnchor(mode, nextDate, logicalToday)
                : nextDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            setAnchor(nextAnchor);
        }

        void SelectDate(DateOnly picked)
        {
            setAnchor(PageChrome.NormalizePeriodAnchor(mode, picked, logicalToday));
        }

        void GoToday()
        {
            setAnchor(null);
        }

        void OpenAppDetail(long appId, string detailMode, string? detailAnchor)
        {
            if (scrollViewerRef.Current is { } sv)
            {
                SaveScrollOffset(MakeCacheKey(mode, anchor), sv.VerticalOffset);
            }
            SaveReturnSnapshot(routeKey, new SavedKeyboardState(mode, anchor));
            Props.OnOpenAppDetail(appId, detailMode, detailAnchor);
        }

        void RefreshNow() => setRefreshTick(refreshTick + 1);

        var rangeLabel = periodMatchesCurrent && !string.IsNullOrWhiteSpace(period!.RangeLabel)
            ? period.RangeLabel
            : PageChrome.FormatPeriodRangeLabel(mode, anchor);
        var canGoNext = periodMatchesCurrent
            ? period!.CanGoNext
            : !string.IsNullOrWhiteSpace(anchor);

        var headerBar = PageChrome.PageHeader(
            L10n.T("键盘与鼠标"),
            subtitle: null,
            trailing: PageChrome.PeriodToolbar(
                mode,
                modeIndex,
                rangeLabel,
                canGoNext,
                SwitchMode,
                StepPeriod,
                GoToday,
                RefreshNow,
                keyPrefix: "kb-mode",
                refreshTooltip: L10n.T("刷新键鼠统计"),
                refreshAutomationName: L10n.T("刷新键鼠统计"),
                selectedDate: selectedDate,
                maxDate: logicalToday,
                onSelectDate: SelectDate),
            isWide: isWide);

        var bodyChildren = new List<Element>();

        if (!string.IsNullOrWhiteSpace(errorText))
        {
            bodyChildren.Add(
                (InfoBar(L10n.T("加载键鼠统计数据失败"), errorText) with
                {
                    IsOpen = true,
                    IsClosable = true,
                    Severity = InfoBarSeverity.Warning,
                    ActionButtonContent = L10n.T("重试"),
                    OnActionButtonClick = RefreshNow,
                    OnClosed = () => setErrorText(null)
                })
                .WithKey("kb-err"));
        }

        if (loading && period is null)
        {
            bodyChildren.Add(
                PageChrome.PageLoadingState(L10n.T("正在汇总键盘与鼠标统计…"))
                    .WithKey("kb-loading"));
        }
        else if (period is not null)
        {
            // 1. 首屏顶部紧凑 4 列无框瑞士键鼠汇总条（36px 按键总数 + 次按键 + 换算提示、鼠标点击、鼠标里程、最常按键）
            bodyChildren.Add(RenderInputMetricsStrip(period, isWide).WithKey("kb-metrics-strip"));

            // 2. 首屏视觉主角：键盘立体热力图（配列偏好由「设置 -> 键盘热力图布局」持久化控制，支持 ANSI 104 / 87 TKL / JIS 109）
            var layoutSetting = PageDataCache.GetSettings()?.KeyboardLayout ?? period.KeyboardLayout;
            var isJisLayout = string.Equals(layoutSetting, "jis109", StringComparison.OrdinalIgnoreCase);
            var isTklLayout = string.Equals(layoutSetting, "tkl87", StringComparison.OrdinalIgnoreCase);
            var showNumpad = !isTklLayout && isUltraWide;
            var showNavCluster = isWide;

            bodyChildren.Add(RenderKeyboardHeatmapCard(
                period,
                keyMap,
                selectedVk,
                vk => setSelectedVk(selectedVk == vk ? null : vk),
                () => setSelectedVk(null),
                Props.IsDark,
                isJisLayout,
                showNavCluster,
                showNumpad,
                isHighContrast,
                reduceMotion)
                .WithKey("kb-heatmap"));

            // 3. 底部 2×2 严格等高双栏卡片（左：快捷键立体键帽 / 鼠标行为；右：24h 分布 / 应用输入排行）
            var shortcutsCard = RenderShortcutsCard(period);
            var hourlyCard = RenderHourlyKeysCard(period);
            bodyChildren.Add(TwoColumnOrStack(shortcutsCard, hourlyCard, isWide, "kb-mid-row"));

            var mouseCard = RenderMouseDetailCard(period);
            var appInputsCard = RenderAppInputsCard(period, OpenAppDetail);
            bodyChildren.Add(TwoColumnOrStack(mouseCard, appInputsCard, isWide, "kb-bot-row"));
        }

        return PageChrome.VerticalScroll(
            PageChrome.PageLayout(
                pageInset,
                headerBar,
                isReady: period is not null || !string.IsNullOrWhiteSpace(errorText),
                bodyChildren,
                skipEntrance: pendingRestoreRef.Current is { Offset: > 0.5 })
        )
        .ViewChanged(_ =>
        {
            if (!_isActive || !dataLoadedRef.Current || !periodReadyRef.Current || pendingRestoreRef.Current is not null) return;
            if (scrollViewerRef.Current is { } sv)
            {
                SaveScrollOffset(currentViewKeyRef.Current, sv.VerticalOffset);
            }
        })
        .Set(sv => scrollViewerRef.Current = sv);
    }

    /// <summary>
    /// 首屏顶部 4 列无框瑞士键鼠数值条（左缘 x=0 对齐）：突出 36px SemiBold 按键总数与换算提示，
    /// 并排呈现鼠标点击、鼠标里程与最常按键，保持紧凑不挤占下方按键热力图首屏视野。
    /// </summary>
    private static Element RenderInputMetricsStrip(KeyboardPeriodDto period, bool isWide)
    {
        var keysValue = period.Input.KeysText;
        var hasConvert = !string.IsNullOrWhiteSpace(period.KeysConvertText);
        var hasKeysDelta = !string.IsNullOrWhiteSpace(period.KeysDeltaText);
        var keysHint = hasConvert
            ? period.KeysConvertText
            : (hasKeysDelta ? period.KeysDeltaText! : L10n.T("仅计数，不记录按键内容"));

        Element keysTopRow = hasConvert && hasKeysDelta
            ? HStack(8,
                Caption(L10n.T("键盘敲击")).Foreground(Theme.SecondaryText).VAlign(VerticalAlignment.Center),
                UsageCharts.NeutralDeltaBadge(period.KeysDeltaText!))
            : Caption(L10n.T("键盘敲击")).Foreground(Theme.SecondaryText);

        var mKeys = VStack(4,
            keysTopRow,
            HStack(6,
                TitleLarge(keysValue)
                    .FontSize(36)
                    .SemiBold()
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .Set(PageChrome.SetTabularNumerals)
                    .Foreground(Theme.PrimaryText)
                    .VAlign(VerticalAlignment.Bottom)
                    .ToolTip(L10n.F("{0} 次按键", keysValue)),
                Body(L10n.T("次按键"))
                    .Foreground(Theme.SecondaryText)
                    .Margin(0, 0, 0, 5)
                    .VAlign(VerticalAlignment.Bottom)
            ).MinHeight(44),
            Caption(keysHint)
                .TextTrimming(TextTrimming.CharacterEllipsis)
                .Foreground(Theme.TertiaryText)
                .ToolTip(keysHint)
        )
        .Padding(0, 4, 0, 4)
        .WithKey("kb-m-keys");

        Element MetricColumn(string label, string value, string sub, string key) =>
            VStack(4,
                Caption(label).Foreground(Theme.SecondaryText),
                Border(
                    Subtitle(value)
                        .FontSize(28)
                        .SemiBold()
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .Set(PageChrome.SetTabularNumerals)
                        .Foreground(Theme.PrimaryText)
                        .VAlign(VerticalAlignment.Bottom)
                        .ToolTip(value)
                ).MinHeight(44),
                Caption(sub)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .Foreground(Theme.TertiaryText)
                    .ToolTip(sub)
            )
            .Padding(0, 4, 0, 4)
            .WithKey(key);

        var clicksSub = !string.IsNullOrWhiteSpace(period.ClicksDeltaText)
            ? period.ClicksDeltaText!
            : L10n.F("左 {0} · 右 {1}", FormatCompactCount(period.Input.Lclick), FormatCompactCount(period.Input.Rclick));
        var mouseSub = !string.IsNullOrWhiteSpace(period.MouseConvertText)
            ? period.MouseConvertText
            : (!string.IsNullOrWhiteSpace(period.MouseDeltaText) ? period.MouseDeltaText! : L10n.T("估算桌面指针移动距离"));
        var topKeyValue = !string.IsNullOrWhiteSpace(period.TopKeyLabel) ? period.TopKeyLabel! : "—";
        var topKeySub = !string.IsNullOrWhiteSpace(period.TopKeyCountText)
            ? L10n.F("敲击 {0} 次", period.TopKeyCountText)
            : (period.Mode == "day" ? L10n.T("当前周期最常按下") : L10n.F("日均 {0} 次", period.DailyAvgKeysText));

        var mClicks = MetricColumn(L10n.T("鼠标点击"), period.Input.ClicksText, clicksSub, "kb-m-clicks");
        var mMouse = MetricColumn(L10n.T("鼠标里程"), period.Input.MouseDistanceText, mouseSub, "kb-m-mouse");
        var mTopKey = MetricColumn(L10n.T("最常按键"), topKeyValue, topKeySub, "kb-m-topkey");

        Element VerticalRule(string key) =>
            Border(Empty())
                .Width(1)
                .Background(UsageCharts.CardStroke)
                .Margin(0, 6, 0, 6)
                .VAlign(VerticalAlignment.Stretch)
                .WithKey(key);

        if (isWide)
        {
            return (Grid(
                columns:
                [
                    GridSize.Star(1.35), GridSize.Px(1),
                    GridSize.Star(1.0), GridSize.Px(1),
                    GridSize.Star(1.0), GridSize.Px(1),
                    GridSize.Star(1.0)
                ],
                rows: [GridSize.Auto],
                mKeys.Grid(column: 0),
                VerticalRule("kb-m-div-0").Grid(column: 1),
                mClicks.Grid(column: 2),
                VerticalRule("kb-m-div-1").Grid(column: 3),
                mMouse.Grid(column: 4),
                VerticalRule("kb-m-div-2").Grid(column: 5),
                mTopKey.Grid(column: 6)) with
            {
                ColumnSpacing = 16
            });
        }

        return (Grid(
            columns: [GridSize.Star(), GridSize.Star()],
            rows: [GridSize.Auto, GridSize.Auto],
            mKeys.Grid(row: 0, column: 0),
            mClicks.Grid(row: 0, column: 1),
            mMouse.Grid(row: 1, column: 0),
            mTopKey.Grid(row: 1, column: 1)) with
        {
            ColumnSpacing = 16,
            RowSpacing = 12
        });
    }

    private readonly record struct KeyHitRect(
        int Vk,
        string CapLabel,
        string FullName,
        double Units,
        float X,
        float Y,
        float W,
        float H,
        bool IsJisEnter = false,
        float X2 = 0f,
        float Y2 = 0f,
        float W2 = 0f,
        float H2 = 0f);

    private readonly record struct KeyboardLayoutMetrics(
        float UnitW,
        float RowPitch,
        float FuncPitch,
        float FuncGap,
        float TotalHeight);

    private sealed class KeyboardCanvasState
    {
        public IReadOnlyDictionary<int, KeyHeatDto> KeyMap = null!;
        public int? SelectedVk;
        public bool IsJis;
        public bool ShowNavCluster;
        public bool ShowNumpad;
        public bool IsDark;
        public bool IsHighContrast;
        public bool ReduceMotion;
        public Action<int> OnToggleKey = null!;
        public int HoveredVk = -1;
        public bool PointerInside;
        public float PointerX;
        public float PointerY;
        public float LastGlowX = float.NaN;
        public float LastGlowY = float.NaN;
        public long LastGlowTick;
        public float LastLayoutWidth = -1f;
        public bool LastLayoutIsJis;
        public bool LastLayoutNav;
        public bool LastLayoutNumpad;
        public float LastHeightSyncedWidth = -1f;
        public int LastHeightDeltaSign;
        public long LastHeightSyncTick;
        public KeyboardLayoutMetrics LayoutMetrics;
        public KeyHitRect[] HitRects = Array.Empty<KeyHitRect>();
        public bool Bound;
    }

    private sealed class TopKeyChipHolder
    {
        public StackPanel? Row;
        public TextBlock? LabelBlock;
        public TextBlock? CountBlock;
    }

    private static readonly ConditionalWeakTable<CanvasControl, KeyboardCanvasState> HeatmapCanvases = new();
    private static readonly ConditionalWeakTable<Button, TopKeyChipHolder> TopChipHolders = new();

    private static readonly CanvasTextFormat KeyFmt12Normal = CreateKeyTextFormat(12f, false);
    private static readonly CanvasTextFormat KeyFmt12Semi = CreateKeyTextFormat(12f, true);
    private static readonly CanvasTextFormat KeyFmt11Normal = CreateKeyTextFormat(11f, false);
    private static readonly CanvasTextFormat KeyFmt11Semi = CreateKeyTextFormat(11f, true);
    private static readonly CanvasTextFormat KeyFmt10Normal = CreateKeyTextFormat(10f, false);
    private static readonly CanvasTextFormat KeyFmt10Semi = CreateKeyTextFormat(10f, true);
    private static readonly CanvasTextFormat KeyFmt9Normal = CreateKeyTextFormat(9.2f, false);
    private static readonly CanvasTextFormat KeyFmt9Semi = CreateKeyTextFormat(9.2f, true);
    private static readonly CanvasTextFormat KeyFmt8Normal = CreateKeyTextFormat(8.2f, false);
    private static readonly CanvasTextFormat KeyFmt8Semi = CreateKeyTextFormat(8.2f, true);

    private static double EffectiveLabelChars(string label)
    {
        var score = 0.0;
        for (var i = 0; i < label.Length; i++)
        {
            var ch = label[i];
            score += ch > 0x2E80 ? 1.85 : 1.0;
        }
        return score;
    }

    private static CanvasTextFormat SelectKeyTextFormat(string label, double units, float unitW, bool semiBold)
    {
        var effChars = EffectiveLabelChars(label);
        var availPx = (float)(units * unitW) - 6f;
        if (effChars >= 4.0)
        {
            if (availPx < effChars * 5.0f)
            {
                return semiBold ? KeyFmt8Semi : KeyFmt8Normal;
            }
            if (availPx < effChars * 6.3f || (units <= 1.05 && unitW < 38f))
            {
                return semiBold ? KeyFmt9Semi : KeyFmt9Normal;
            }
            if (units <= 1.30)
            {
                return semiBold ? KeyFmt10Semi : KeyFmt10Normal;
            }
        }
        else if (units <= 1.25 && effChars >= 3.0)
        {
            return units <= 1.05
                ? (semiBold ? KeyFmt10Semi : KeyFmt10Normal)
                : (semiBold ? KeyFmt11Semi : KeyFmt11Normal);
        }

        return semiBold ? KeyFmt12Semi : KeyFmt12Normal;
    }

    private static CanvasGeometry BuildJisEnterGeometry(
        ICanvasResourceCreator creator,
        float xTop0,
        float xBot0,
        float x1,
        float yTop0,
        float yTop1,
        float yBot1,
        float radius)
    {
        var r = MathF.Max(1f, MathF.Min(radius, MathF.Min((x1 - xBot0) * 0.45f, (yTop1 - yTop0) * 0.45f)));
        var stepW = MathF.Max(0f, xBot0 - xTop0);
        var rStep = MathF.Max(0.5f, MathF.Min(r, MathF.Min(stepW * 0.45f, MathF.Min((yTop1 - yTop0) * 0.45f, (yBot1 - yTop1) * 0.45f))));

        using var pb = new CanvasPathBuilder(creator);
        pb.BeginFigure(xTop0 + r, yTop0);
        pb.AddLine(x1 - r, yTop0);
        pb.AddQuadraticBezier(new Vector2(x1, yTop0), new Vector2(x1, yTop0 + r));
        pb.AddLine(x1, yBot1 - r);
        pb.AddQuadraticBezier(new Vector2(x1, yBot1), new Vector2(x1 - r, yBot1));
        pb.AddLine(xBot0 + r, yBot1);
        pb.AddQuadraticBezier(new Vector2(xBot0, yBot1), new Vector2(xBot0, yBot1 - r));
        pb.AddLine(xBot0, yTop1 + rStep);
        pb.AddQuadraticBezier(new Vector2(xBot0, yTop1), new Vector2(xBot0 - rStep, yTop1));
        pb.AddLine(xTop0 + rStep, yTop1);
        pb.AddQuadraticBezier(new Vector2(xTop0, yTop1), new Vector2(xTop0, yTop1 - rStep));
        pb.AddLine(xTop0, yTop0 + r);
        pb.AddQuadraticBezier(new Vector2(xTop0, yTop0), new Vector2(xTop0 + r, yTop0));
        pb.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(pb);
    }

    private static CanvasTextFormat CreateKeyTextFormat(float size, bool semiBold) => new()
    {
        FontFamily = "Segoe UI Variable Text, Segoe UI",
        FontSize = size,
        FontWeight = semiBold ? FontWeights.SemiBold : FontWeights.Normal,
        HorizontalAlignment = CanvasHorizontalAlignment.Center,
        VerticalAlignment = CanvasVerticalAlignment.Center,
        WordWrapping = CanvasWordWrapping.NoWrap
    };

    private static float SnapEdge(float dip, float dpiScale) =>
        MathF.Round(dip * dpiScale) / dpiScale;

    private static Color ResolveBrushColor(Brush? brush, Color fallback) =>
        brush is SolidColorBrush sb ? sb.Color : fallback;

    private static KeyboardLayoutMetrics ComputeKeyboardMetrics(float width, bool showNavCluster, bool showNumpad)
    {
        var includeNav = showNumpad || showNavCluster;
        var totalUnits = showNumpad
            ? (15.0 + ClusterGapUnits + 3.0 + ClusterGapUnits + 4.0)
            : (includeNav ? (15.0 + ClusterGapUnits + 3.0) : 15.0);
        var unitW = (float)(width / totalUnits);
        // 1U 键帽维持约 1.05:1 的方正微扁比例；F 功能行高度为主键的 78%，与主键区隔 30% 行高
        var rowPitch = Math.Clamp(unitW * 0.96f, 28f, 44f);
        var funcPitch = MathF.Max(24f, MathF.Round(rowPitch * 0.78f));
        var funcGap = MathF.Max(6f, MathF.Round(rowPitch * 0.30f));
        var totalHeight = MathF.Round(funcPitch + funcGap + 5f * rowPitch);
        return new KeyboardLayoutMetrics(unitW, rowPitch, funcPitch, funcGap, totalHeight);
    }

    private static void SyncCanvasHeight(CanvasControl ctrl, KeyboardCanvasState state, bool fromResize)
    {
        var w = (float)ctrl.ActualWidth;
        if (w <= 8f)
        {
            if (double.IsNaN(ctrl.Height) || ctrl.Height <= 0)
            {
                ctrl.Height = DefaultKeyboardCanvasHeight;
            }
            return;
        }

        if (fromResize && MathF.Abs(w - state.LastHeightSyncedWidth) < 2f)
        {
            return;
        }

        var metrics = ComputeKeyboardMetrics(w, state.ShowNavCluster, state.ShowNumpad);
        var targetH = Math.Clamp((double)metrics.TotalHeight, 184.0, 272.0);
        var currentH = ctrl.Height;

        if (double.IsNaN(currentH) || Math.Abs(currentH - targetH) >= 2.0)
        {
            var now = Environment.TickCount64;
            var deltaSign = double.IsNaN(currentH) ? 0 : Math.Sign(targetH - currentH);
            // 防护“始终显示滚动条”临界宽度下的双向高度振荡
            if (fromResize
                && deltaSign != 0
                && state.LastHeightDeltaSign == -deltaSign
                && now - state.LastHeightSyncTick < 120)
            {
                return;
            }

            state.LastHeightSyncedWidth = w;
            state.LastHeightDeltaSign = deltaSign;
            state.LastHeightSyncTick = now;
            ctrl.Height = targetH;
        }
        else
        {
            state.LastHeightSyncedWidth = w;
        }
    }

    private static void OnHeatmapSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is not CanvasControl ctrl || !HeatmapCanvases.TryGetValue(ctrl, out var state)) return;
        if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) >= 1.0)
        {
            SyncCanvasHeight(ctrl, state, fromResize: true);
        }
    }

    private static KeyHitRect[] ComputeKeyHitRects(
        float width,
        bool isJis,
        bool showNavCluster,
        bool showNumpad,
        out KeyboardLayoutMetrics metrics)
    {
        if (width <= 8f)
        {
            metrics = default;
            return Array.Empty<KeyHitRect>();
        }

        var includeNav = showNumpad || showNavCluster;
        metrics = ComputeKeyboardMetrics(width, showNavCluster, showNumpad);
        var unitW = metrics.UnitW;
        var rowPitch = metrics.RowPitch;
        var funcPitch = metrics.FuncPitch;
        var bodyStartY = funcPitch + metrics.FuncGap;
        const float margin = 2f;

        var activeMainRows = isJis ? JisMainRows : MainRows;
        var rects = new List<KeyHitRect>(112);

        void AppendRowSpecs(KeyCapSpec[] specs, ref float curX, float rowY, float rowH)
        {
            for (var c = 0; c < specs.Length; c++)
            {
                var spec = specs[c];
                var cellW = (float)(spec.Units * unitW);
                if (spec.Vk is int vk)
                {
                    var rx = curX + margin;
                    var ry = rowY + margin;
                    var rw = MathF.Max(2f, cellW - margin * 2f);
                    var rh = MathF.Max(2f, rowH - margin * 2f);
                    rects.Add(new KeyHitRect(vk, spec.CapLabel, spec.FullName, spec.Units, rx, ry, rw, rh));
                }
                curX += cellW;
            }
        }

        // Row 0: Function row（更紧凑的功能行高度，下方接清晰分区间距）
        {
            var curX = 0f;
            AppendRowSpecs(activeMainRows[0], ref curX, 0f, funcPitch);
            if (includeNav)
            {
                curX += (float)(ClusterGapUnits * unitW);
                AppendRowSpecs(NavRows[0], ref curX, 0f, funcPitch);
            }
        }

        // Rows 1..5: 主键区与导航区，等比行距
        for (var r = 1; r <= 5; r++)
        {
            var rowY = bodyStartY + (r - 1) * rowPitch;
            var curX = 0f;
            AppendRowSpecs(activeMainRows[r], ref curX, rowY, rowPitch);
            if (includeNav)
            {
                curX += (float)(ClusterGapUnits * unitW);
                AppendRowSpecs(NavRows[r], ref curX, rowY, rowPitch);
            }
        }

        // JIS 倒 L 形大回车：横跨 Row 2 右侧 1.5u（上翼）与 Row 3 右侧 1.25u（下柱）
        if (isJis)
        {
            var topX = (float)(13.5 * unitW) + margin;
            var topY = bodyStartY + rowPitch + margin;
            var topW = MathF.Max(2f, (float)(1.5 * unitW) - margin * 2f);
            var topH = MathF.Max(2f, rowPitch - margin * 2f);

            var botX = (float)(13.75 * unitW) + margin;
            var botY = topY;
            var botW = MathF.Max(2f, (float)(1.25 * unitW) - margin * 2f);
            var botH = MathF.Max(2f, 2f * rowPitch - margin * 2f);

            rects.Add(new KeyHitRect(
                0x0D,
                "Enter",
                "Enter",
                1.25,
                topX,
                topY,
                topW,
                topH,
                IsJisEnter: true,
                X2: botX,
                Y2: botY,
                W2: botW,
                H2: botH));
        }

        // Numpad: 4 列严格 1.0u，与主键/导航区统一宽度基准
        if (showNumpad)
        {
            var numStartX = (float)((15.0 + ClusterGapUnits + 3.0 + ClusterGapUnits) * unitW);
            for (var i = 0; i < NumpadKeys.Length; i++)
            {
                var nk = NumpadKeys[i];
                var rx = numStartX + nk.Col * unitW + margin;
                var ry = bodyStartY + nk.Row * rowPitch + margin;
                var rw = MathF.Max(2f, nk.ColSpan * unitW - margin * 2f);
                var rh = MathF.Max(2f, nk.RowSpan * rowPitch - margin * 2f);
                rects.Add(new KeyHitRect(nk.Vk, nk.CapLabel, nk.FullName, nk.ColSpan, rx, ry, rw, rh));
            }
        }

        return rects.ToArray();
    }

    private static KeyHitRect[] EnsureHitRects(KeyboardCanvasState state, float width, out KeyboardLayoutMetrics metrics)
    {
        if (MathF.Abs(state.LastLayoutWidth - width) > 0.5f
            || state.LastLayoutIsJis != state.IsJis
            || state.LastLayoutNav != state.ShowNavCluster
            || state.LastLayoutNumpad != state.ShowNumpad)
        {
            state.LastLayoutWidth = width;
            state.LastLayoutIsJis = state.IsJis;
            state.LastLayoutNav = state.ShowNavCluster;
            state.LastLayoutNumpad = state.ShowNumpad;
            state.HitRects = ComputeKeyHitRects(width, state.IsJis, state.ShowNavCluster, state.ShowNumpad, out var computed);
            state.LayoutMetrics = computed;
        }
        metrics = state.LayoutMetrics;
        return state.HitRects;
    }

    private static int HitTestKey(KeyHitRect[] rects, float x, float y)
    {
        for (var i = 0; i < rects.Length; i++)
        {
            var r = rects[i];
            if ((x >= r.X && x <= r.X + r.W && y >= r.Y && y <= r.Y + r.H)
                || (r.IsJisEnter && x >= r.X2 && x <= r.X2 + r.W2 && y >= r.Y2 && y <= r.Y2 + r.H2))
            {
                return i;
            }
        }
        return -1;
    }

    private static void OnHeatmapPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not CanvasControl ctrl || !HeatmapCanvases.TryGetValue(ctrl, out var state)) return;
        var w = (float)ctrl.ActualWidth;
        if (w <= 8f) return;

        var pt = e.GetCurrentPoint(ctrl).Position;
        var px = (float)pt.X;
        var py = (float)pt.Y;
        var wasInside = state.PointerInside;
        state.PointerInside = true;
        state.PointerX = px;
        state.PointerY = py;

        var rects = EnsureHitRects(state, w, out _);
        var idx = HitTestKey(rects, px, py);
        var nextVk = idx >= 0 ? rects[idx].Vk : -1;
        var needInvalidate = false;

        if (state.HoveredVk != nextVk)
        {
            state.HoveredVk = nextVk;
            if (idx >= 0)
            {
                var hit = rects[idx];
                state.KeyMap.TryGetValue(hit.Vk, out var heat);
                var count = heat?.Count ?? 0;
                var countText = heat?.CountText ?? "0";
                var pctText = heat is not null ? $"{Math.Round(heat.Share * 100, 1):0.#}%" : "0%";
                var fullName = LocalizeKeyFullName(hit.FullName);
                var tip = count > 0
                    ? L10n.F("{0}\n{1} 次 · 占比 {2}", fullName, countText, pctText)
                    : L10n.F("{0}\n当前周期未按下", fullName);
                ToolTipService.SetToolTip(ctrl, tip);
            }
            else
            {
                ToolTipService.SetToolTip(ctrl, null);
            }
            needInvalidate = true;
        }

        // 随鼠标微动的邻键边缘微光：3.5px 位移死区 + 16ms 帧节流（锁定 ≤60fps，防止高回报率鼠标空刷 UI 线程）
        if (!state.IsHighContrast && !state.ReduceMotion)
        {
            var now = Environment.TickCount64;
            var dx = px - state.LastGlowX;
            var dy = py - state.LastGlowY;
            var movedEnough = !wasInside || float.IsNaN(state.LastGlowX) || (dx * dx + dy * dy) >= 12.25f;
            if (needInvalidate || (movedEnough && now - state.LastGlowTick >= 16))
            {
                state.LastGlowX = px;
                state.LastGlowY = py;
                state.LastGlowTick = now;
                needInvalidate = true;
            }
        }

        if (needInvalidate)
        {
            ctrl.Invalidate();
        }
    }

    private static void OnHeatmapPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not CanvasControl ctrl || !HeatmapCanvases.TryGetValue(ctrl, out var state)) return;
        if (state.HoveredVk != -1 || state.PointerInside)
        {
            state.HoveredVk = -1;
            state.PointerInside = false;
            state.LastGlowX = float.NaN;
            state.LastGlowY = float.NaN;
            ToolTipService.SetToolTip(ctrl, null);
            ctrl.Invalidate();
        }
    }

    private static void OnHeatmapPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is not CanvasControl ctrl || !HeatmapCanvases.TryGetValue(ctrl, out var state)) return;
        if (!e.GetCurrentPoint(ctrl).Properties.IsLeftButtonPressed) return;
        var w = (float)ctrl.ActualWidth;
        if (w <= 8f) return;

        var pt = e.GetCurrentPoint(ctrl).Position;
        var rects = EnsureHitRects(state, w, out _);
        var idx = HitTestKey(rects, (float)pt.X, (float)pt.Y);
        if (idx >= 0)
        {
            state.OnToggleKey(rects[idx].Vk);
        }
    }

    private static void SyncNativeTopChip(Button nativeBtn, string label, string countText, Brush? countBrush)
    {
        var holder = TopChipHolders.GetOrCreateValue(nativeBtn);
        var labelTb = holder.LabelBlock ??= new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (!string.Equals(labelTb.Text, label, StringComparison.Ordinal))
        {
            labelTb.Text = label;
        }

        var countTb = holder.CountBlock ??= CreateTabularCountBlock();
        if (!string.Equals(countTb.Text, countText, StringComparison.Ordinal))
        {
            countTb.Text = countText;
        }
        if (!ReferenceEquals(countTb.Foreground, countBrush))
        {
            countTb.Foreground = countBrush;
        }

        var row = holder.Row ??= CreateTopChipRow(labelTb, countTb);
        if (!ReferenceEquals(nativeBtn.Content, row))
        {
            nativeBtn.Content = row;
        }
    }

    private static TextBlock CreateTabularCountBlock()
    {
        var tb = new TextBlock
        {
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        };
        PageChrome.SetTabularNumerals(tb);
        return tb;
    }

    private static StackPanel CreateTopChipRow(TextBlock labelTb, TextBlock countTb)
    {
        var row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };
        row.Children.Add(labelTb);
        row.Children.Add(countTb);
        return row;
    }

    private static void DetachNativeTopChip(FrameworkElement fe)
    {
        if (fe is Button nativeBtn
            && TopChipHolders.TryGetValue(nativeBtn, out var holder)
            && ReferenceEquals(nativeBtn.Content, holder.Row))
        {
            nativeBtn.Content = null;
        }
    }

    private static Element RenderKeyboardHeatmapCard(
        KeyboardPeriodDto period,
        IReadOnlyDictionary<int, KeyHeatDto> keyMap,
        int? selectedVk,
        Action<int> onToggleKey,
        Action onClearSelection,
        bool isDark,
        bool isJisLayout,
        bool showNavCluster,
        bool showNumpad,
        bool isHighContrast,
        bool reduceMotion)
    {
        var baseCapBg = FluentThemeResources.TryGetBrush(FluentThemeResources.KeyCapBackgroundKey, isDark, isHighContrast);
        var baseCapStroke = FluentThemeResources.TryGetBrush(FluentThemeResources.KeyCapStrokeKey, isDark, isHighContrast);
        var selectedCapStroke = isHighContrast
            ? (FluentThemeResources.TryGetBrush(FluentThemeResources.CardHoverKey, isDark, isHighContrast) ?? baseCapStroke)
            : new SolidColorBrush(DataVizPalette.ResolveSystemAccentColor(isDark));
        var primaryTextBrush = FluentThemeResources.TryGetBrush(FluentThemeResources.TextPrimaryKey, isDark, isHighContrast);
        var secondaryTextBrush = FluentThemeResources.TryGetBrush(FluentThemeResources.TextSecondaryKey, isDark, isHighContrast);

        // 单张 Win2D GPU 扁平 Fluent 2 键盘热力图（去拟物 1px 均质描边 + 等比动态高度 + 随动中性边缘微光）
        var baseCapBgColor = ResolveBrushColor(
            baseCapBg,
            isDark ? ColorHelper.FromArgb(0xFF, 0x31, 0x31, 0x31) : Colors.White);
        var baseCapStrokeColor = ResolveBrushColor(
            baseCapStroke,
            isDark ? ColorHelper.FromArgb(0x28, 0xFF, 0xFF, 0xFF) : ColorHelper.FromArgb(0x24, 0x00, 0x00, 0x00));
        var selectedStrokeColor = ResolveBrushColor(
            selectedCapStroke,
            DataVizPalette.ResolveSystemAccentColor(isDark));
        var textOnAccentColor = ResolveBrushColor(
            FluentThemeResources.TryGetBrush(FluentThemeResources.TextOnAccentKey, isDark, isHighContrast),
            isDark ? Colors.Black : Colors.White);
        var textPrimaryColor = ResolveBrushColor(
            primaryTextBrush,
            isDark ? Colors.White : ColorHelper.FromArgb(0xE4, 0x00, 0x00, 0x00));
        var textSecondaryColor = ResolveBrushColor(
            secondaryTextBrush,
            isDark ? ColorHelper.FromArgb(0xC5, 0xFF, 0xFF, 0xFF) : ColorHelper.FromArgb(0x9E, 0x00, 0x00, 0x00));
        var hoverOverlayColor = isHighContrast
            ? ColorHelper.FromArgb(48, selectedStrokeColor.R, selectedStrokeColor.G, selectedStrokeColor.B)
            : (isDark ? ColorHelper.FromArgb(20, 255, 255, 255) : ColorHelper.FromArgb(10, 0, 0, 0));
        var hoverBorderColor = isHighContrast
            ? selectedStrokeColor
            : (isDark ? ColorHelper.FromArgb(128, 255, 255, 255) : ColorHelper.FromArgb(88, 0, 0, 0));

        // 邻键边缘微光使用纯中性明度色阶（浅色炭灰 / 深色柔白），绝不引入色相污染 0-4 档热力数据
        var glowStops = isDark
            ? new CanvasGradientStop[]
            {
                new() { Position = 0.0f, Color = ColorHelper.FromArgb(132, 255, 255, 255) },
                new() { Position = 0.48f, Color = ColorHelper.FromArgb(56, 255, 255, 255) },
                new() { Position = 1.0f, Color = ColorHelper.FromArgb(0, 255, 255, 255) },
            }
            : new CanvasGradientStop[]
            {
                new() { Position = 0.0f, Color = ColorHelper.FromArgb(86, 0, 0, 0) },
                new() { Position = 0.48f, Color = ColorHelper.FromArgb(34, 0, 0, 0) },
                new() { Position = 1.0f, Color = ColorHelper.FromArgb(0, 0, 0, 0) },
            };

        // 1-4 档热力色预合成到不透明键帽基底，隔绝壁纸透色并按 WCAG 拐点精确推导每档前景色
        var heatColors = new[]
        {
            baseCapBgColor,
            DataVizPalette.HeatLevelCompositedColor(1, isDark, baseCapBgColor),
            DataVizPalette.HeatLevelCompositedColor(2, isDark, baseCapBgColor),
            DataVizPalette.HeatLevelCompositedColor(3, isDark, baseCapBgColor),
            DataVizPalette.HeatLevelCompositedColor(4, isDark, baseCapBgColor),
        };
        var heatFgColors = isHighContrast
            ? new[] { textSecondaryColor, textPrimaryColor, textPrimaryColor, textOnAccentColor, textOnAccentColor }
            : new[]
            {
                textSecondaryColor,
                AccentPalette.GetWcagContrastTextColor(heatColors[1]),
                AccentPalette.GetWcagContrastTextColor(heatColors[2]),
                AccentPalette.GetWcagContrastTextColor(heatColors[3]),
                AccentPalette.GetWcagContrastTextColor(heatColors[4]),
            };

        var heatLevel0 = new SolidColorBrush(heatColors[0]);
        var heatLevel1 = new SolidColorBrush(heatColors[1]);
        var heatLevel2 = new SolidColorBrush(heatColors[2]);
        var heatLevel3 = new SolidColorBrush(heatColors[3]);
        var heatLevel4 = new SolidColorBrush(heatColors[4]);

        var heatLegend = HStack(4,
            Caption(L10n.T("少")).Foreground(Theme.TertiaryText).Margin(0, 0, 2, 0).VAlign(VerticalAlignment.Center),
            Border(Empty()).Size(12, 12).CornerRadius(2).Background(heatLevel0).WithBorder(UsageCharts.KeyCapStroke, 1),
            Border(Empty()).Size(12, 12).CornerRadius(2).Background(heatLevel1),
            Border(Empty()).Size(12, 12).CornerRadius(2).Background(heatLevel2),
            Border(Empty()).Size(12, 12).CornerRadius(2).Background(heatLevel3),
            Border(Empty()).Size(12, 12).CornerRadius(2).Background(heatLevel4),
            Caption(L10n.T("多")).Foreground(Theme.TertiaryText).Margin(2, 0, 0, 0).VAlign(VerticalAlignment.Center)
        ).VAlign(VerticalAlignment.Center);

        var subtitle = period.TopKeyLabel is not null && period.TopKeyCountText is not null
            ? L10n.F("最常按键：{0}（{1} 次） · 点击或悬停任意键帽查看频次", period.TopKeyLabel, period.TopKeyCountText)
            : L10n.T("点击或悬停任意键帽查看周期内敲击频次");

        var header = UsageCharts.SwissSectionHeader(
            L10n.T("按键热力图"),
            subtitle,
            trailing: heatLegend);

        var layoutTag = isJisLayout
            ? (showNumpad ? "JIS 108" : (showNavCluster ? "JIS 91" : "JIS 78"))
            : (showNumpad ? "104" : (showNavCluster ? "87" : "60"));
        var redrawKey = (
            period.Mode,
            period.Anchor ?? string.Empty,
            period.Input.Keys,
            period.Keys.Count,
            period.TopKeyLabel ?? string.Empty,
            selectedVk ?? -1,
            layoutTag,
            isDark,
            isHighContrast,
            reduceMotion,
            heatColors[4]);

        CanvasControl? host = null;

        var heatmapCanvas = (Win2DCanvas(
            (session, _) =>
            {
                var w = (float)(host?.ActualWidth ?? 0);
                if (w <= 8f) return;

                KeyboardCanvasState? state = null;
                if (host is not null)
                {
                    HeatmapCanvases.TryGetValue(host, out state);
                }

                KeyboardLayoutMetrics metrics;
                var rects = state is not null
                    ? EnsureHitRects(state, w, out metrics)
                    : ComputeKeyHitRects(w, isJisLayout, showNavCluster, showNumpad, out metrics);

                var liveKeyMap = state?.KeyMap ?? keyMap;
                var liveSelectedVk = state?.SelectedVk ?? selectedVk;
                var liveHoveredVk = state?.HoveredVk ?? -1;
                var liveHighContrast = state?.IsHighContrast ?? isHighContrast;
                var liveReduceMotion = state?.ReduceMotion ?? reduceMotion;
                var showEdgeGlow = !liveHighContrast && !liveReduceMotion && (state?.PointerInside == true);
                var glowX = state?.PointerX ?? 0f;
                var glowY = state?.PointerY ?? 0f;
                var glowRadius = MathF.Max(68f, metrics.UnitW * 2.35f);

                var dpiScale = MathF.Max(1f, session.Dpi / 96f);
                var px = 1f / dpiScale;
                const float radius = 4f;

                session.Antialiasing = CanvasAntialiasing.Antialiased;

                using var edgeGlowBrush = showEdgeGlow
                    ? new CanvasRadialGradientBrush(session, glowStops)
                    {
                        Center = new Vector2(glowX, glowY),
                        RadiusX = glowRadius,
                        RadiusY = glowRadius
                    }
                    : null;

                for (var i = 0; i < rects.Length; i++)
                {
                    var r = rects[i];
                    liveKeyMap.TryGetValue(r.Vk, out var heat);
                    var level = heat?.Level ?? 0;
                    var isSel = liveSelectedVk == r.Vk;
                    var isHover = liveHoveredVk == r.Vk;

                    var clampedLevel = Math.Clamp((int)level, 0, 4);
                    var fillColor = heatColors[clampedLevel];
                    var strokeW = isSel ? 2f : MathF.Max(1f, px);
                    var inset = strokeW * 0.5f;
                    var strokeColor = isSel
                        ? selectedStrokeColor
                        : (isHover ? hoverBorderColor : baseCapStrokeColor);
                    var semiBold = level >= 2 || isSel;
                    var fgColor = heatFgColors[clampedLevel];

                    if (r.IsJisEnter)
                    {
                        var xTop0 = SnapEdge(r.X, dpiScale);
                        var xBot0 = SnapEdge(r.X2, dpiScale);
                        var x1 = SnapEdge(r.X + r.W, dpiScale);
                        var yTop0 = SnapEdge(r.Y, dpiScale);
                        var yTop1 = SnapEdge(r.Y + r.H, dpiScale);
                        var yBot1 = SnapEdge(r.Y2 + r.H2, dpiScale);

                        using var fillGeo = BuildJisEnterGeometry(session, xTop0, xBot0, x1, yTop0, yTop1, yBot1, radius);
                        session.FillGeometry(fillGeo, fillColor);
                        if (isHover)
                        {
                            session.FillGeometry(fillGeo, hoverOverlayColor);
                        }

                        var strokeR = MathF.Max(1f, radius - inset);
                        using var strokeGeo = BuildJisEnterGeometry(
                            session,
                            xTop0 + inset,
                            xBot0 + inset,
                            x1 - inset,
                            yTop0 + inset,
                            yTop1 - inset,
                            yBot1 - inset,
                            strokeR);
                        session.DrawGeometry(strokeGeo, strokeColor, strokeW);

                        if (edgeGlowBrush is not null
                            && !isSel
                            && !isHover
                            && x1 >= glowX - glowRadius && xTop0 <= glowX + glowRadius
                            && yBot1 >= glowY - glowRadius && yTop0 <= glowY + glowRadius)
                        {
                            session.DrawGeometry(strokeGeo, edgeGlowBrush, strokeW);
                        }

                        var labelRect = new Rect(xBot0, yTop0, MathF.Max(2f, x1 - xBot0), MathF.Max(2f, yBot1 - yTop0));
                        var fmt = SelectKeyTextFormat(r.CapLabel, r.Units, metrics.UnitW, semiBold);
                        session.DrawText(r.CapLabel, labelRect, fgColor, fmt);
                    }
                    else
                    {
                        var x0 = SnapEdge(r.X, dpiScale);
                        var y0 = SnapEdge(r.Y, dpiScale);
                        var x1 = SnapEdge(r.X + r.W, dpiScale);
                        var y1 = SnapEdge(r.Y + r.H, dpiScale);
                        var rw = MathF.Max(2f, x1 - x0);
                        var rh = MathF.Max(2f, y1 - y0);
                        var capRect = new Rect(x0, y0, rw, rh);

                        session.FillRoundedRectangle(capRect, radius, radius, fillColor);

                        if (isHover)
                        {
                            session.FillRoundedRectangle(capRect, radius, radius, hoverOverlayColor);
                        }

                        // 纯平 1px 均质描边（选中态 2px Accent，悬停态 1px 焦点边，去拟物底厚边）
                        var strokeRect = new Rect(x0 + inset, y0 + inset, MathF.Max(1f, rw - strokeW), MathF.Max(1f, rh - strokeW));
                        var strokeR = MathF.Max(1f, radius - inset);
                        session.DrawRoundedRectangle(strokeRect, strokeR, strokeR, strokeColor, strokeW);

                        // 随指针微动的邻键中性 1px 边缘微光（只裁剪绘制半径内邻键，不改动热力填色）
                        if (edgeGlowBrush is not null
                            && !isSel
                            && !isHover
                            && x1 >= glowX - glowRadius && x0 <= glowX + glowRadius
                            && y1 >= glowY - glowRadius && y0 <= glowY + glowRadius)
                        {
                            session.DrawRoundedRectangle(strokeRect, strokeR, strokeR, edgeGlowBrush, strokeW);
                        }

                        // 键帽字形（兼顾拉丁与 CJK 全角字宽，杜绝窄单键裁切溢边）
                        var fmt = SelectKeyTextFormat(r.CapLabel, r.Units, metrics.UnitW, semiBold);
                        session.DrawText(r.CapLabel, capRect, fgColor, fmt);
                    }
                }
            },
            redrawKey) with
        {
            ClearColor = Colors.Transparent,
            UseSharedDevice = true,
            Setters =
            [
                ctrl =>
                {
                    host = ctrl;
                    ctrl.UseLayoutRounding = true;
                    var state = HeatmapCanvases.GetOrCreateValue(ctrl);
                    if (state.IsJis != isJisLayout || state.ShowNavCluster != showNavCluster || state.ShowNumpad != showNumpad)
                    {
                        state.HoveredVk = -1;
                    }
                    state.KeyMap = keyMap;
                    state.SelectedVk = selectedVk;
                    state.IsJis = isJisLayout;
                    state.ShowNavCluster = showNavCluster;
                    state.ShowNumpad = showNumpad;
                    state.IsDark = isDark;
                    state.IsHighContrast = isHighContrast;
                    state.ReduceMotion = reduceMotion;
                    state.OnToggleKey = onToggleKey;

                    SyncCanvasHeight(ctrl, state, fromResize: false);

                    if (!state.Bound)
                    {
                        state.Bound = true;
                        ctrl.SizeChanged += OnHeatmapSizeChanged;
                        ctrl.PointerMoved += OnHeatmapPointerMoved;
                        ctrl.PointerExited += OnHeatmapPointerExited;
                        ctrl.PointerPressed += OnHeatmapPointerPressed;
                        ctrl.Invalidate();
                    }
                }
            ]
        })
        .HAlign(HorizontalAlignment.Stretch)
        .AutomationName(period.TopKeyLabel is not null && period.TopKeyCountText is not null
            ? L10n.F("按键热力图（{0} 键布局），最常按键 {1}，共 {2} 次；可使用下方高频键位按钮定位详情", layoutTag, period.TopKeyLabel, period.TopKeyCountText)
            : L10n.F("按键热力图（{0} 键布局）", layoutTag));

        var keyboardBoard = Border(heatmapCanvas)
            .Background(Theme.SubtleFill)
            .WithBorder(UsageCharts.CardStroke, 1)
            .CornerRadius(8)
            .Padding(12);

        // 底部摘要条：选中键位详情 或 Top 6 高频键胶囊
        Element footerStrip;
        if (selectedVk is int selVk)
        {
            keyMap.TryGetValue(selVk, out var selHeat);
            var selName = selHeat?.Label ?? FindSpecName(selVk, isJisLayout);
            var selDesc = selHeat is not null
                ? L10n.F("{0} 次 · 占总敲击 {1:0.#}% · 热度 {2}/4", selHeat.CountText, Math.Round(selHeat.Share * 100, 1), selHeat.Level)
                : L10n.T("当前周期无按下记录");

            footerStrip = (Grid(
                columns: [GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto],
                HStack(10,
                    UsageCharts.SculptedKeyCap(selName),
                    BodyStrong(selDesc).Set(PageChrome.SetTabularNumerals).Foreground(Theme.PrimaryText).VAlign(VerticalAlignment.Center)
                ).VAlign(VerticalAlignment.Center).Grid(column: 0),
                Button(L10n.T("清除选中"), onClearSelection)
                    .SubtleButton()
                    .MinHeight(28)
                    .Padding(10, 4, 10, 4)
                    .VAlign(VerticalAlignment.Center)
                    .AutomationName(L10n.T("清除选中的键位"))
                    .Grid(column: 1)
            ) with
            {
                ColumnSpacing = 12
            })
            .VAlign(VerticalAlignment.Center);
        }
        else if (period.Keys.Count > 0)
        {
            var topChips = new List<Element>
            {
                Caption(L10n.T("高频键位"))
                    .Foreground(Theme.SecondaryText)
                    .VAlign(VerticalAlignment.Center)
                    .Flex(shrink: 0, minWidth: 0)
                    .WithKey("top-k-lbl")
            };
            foreach (var k in period.Keys.Take(6))
            {
                var capturedVk = k.Vk;
                var chipLabel = k.Label;
                var chipCount = k.CountText;
                topChips.Add(
                    Button((string)null!, () => onToggleKey(capturedVk))
                    .SubtleButton()
                    .Foreground(Theme.PrimaryText)
                    .MinHeight(28)
                    .Padding(8, 4, 8, 4)
                    .CornerRadius(4)
                    .Flex(shrink: 0, minWidth: 0)
                    .AutomationName(L10n.F("定位高频键 {0}，{1} 次", chipLabel, chipCount))
                    .Set(nativeBtn => SyncNativeTopChip(nativeBtn, chipLabel, chipCount, secondaryTextBrush))
                    .OnUnmount(DetachNativeTopChip)
                    .WithKey($"top-k-{k.Vk}"));
            }

            footerStrip = (FlexRow(topChips.ToArray()) with
            {
                Wrap = FlexWrap.Wrap,
                ColumnGap = 6,
                RowGap = 4,
                AlignItems = FlexAlign.Center
            })
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Center);
        }
        else
        {
            footerStrip = Caption(L10n.T("当前周期尚无按键热力图记录。"))
                .Foreground(Theme.SecondaryText)
                .VAlign(VerticalAlignment.Center);
        }

        // 统一锁定底部摘要条最低高度 32px，消除选中/取消选中切换时 4px 纵向高度差
        var stableFooterSlot = Border(footerStrip)
            .MinHeight(32)
            .HAlign(HorizontalAlignment.Stretch);

        var privacyFoot = HStack(6,
            FluentSystemIcons.Glyph(FluentSystemIcons.Shield, size: 13, foreground: Theme.TertiaryText),
            Caption(L10n.T("只统计次数与白名单组合键，绝不记录输入内容或按键顺序"))
                .Foreground(Theme.TertiaryText)
        ).VAlign(VerticalAlignment.Center);

        return UsageCharts.SwissCard(
            VStack(16,
                header,
                keyboardBoard,
                stableFooterSlot,
                privacyFoot));
    }

    private static Element RenderShortcutsCard(KeyboardPeriodDto period)
    {
        var subtitle = period.TotalShortcuts > 0
            ? L10n.F("仅统计白名单组合键 · 合计 {0} 次", period.TotalShortcutsText)
            : L10n.T("仅统计 Ctrl / Alt / Win 白名单组合键");

        var header = UsageCharts.SwissSectionHeader(L10n.T("常用快捷键"), subtitle);

        if (period.Shortcuts.Count == 0)
        {
            return UsageCharts.SwissCard(
                Grid(
                    columns: [GridSize.Star()],
                    rows: [GridSize.Auto, GridSize.Star()],
                    header.Margin(0, 0, 0, 12).Grid(row: 0),
                    Body(L10n.T("当前周期内暂无快捷键使用记录。"))
                        .Foreground(Theme.SecondaryText)
                        .VAlign(VerticalAlignment.Top)
                        .Margin(0, 8, 0, 8)
                        .Grid(row: 1)))
                .VAlign(VerticalAlignment.Stretch);
        }

        var top = period.Shortcuts.Take(8).ToList();
        var maxCount = Math.Max(1L, top[0].Count);
        var rows = new List<Element>(top.Count);

        for (var i = 0; i < top.Count; i++)
        {
            var item = top[i];
            var ratio = Math.Clamp((double)item.Count / maxCount, 0.03, 1.0);
            var pctText = $"{Math.Round(item.Share * 100, 1):0.#}%";

            var bar = Border(
                Grid(
                    columns: [GridSize.Star(ratio), GridSize.Star(Math.Max(0.001, 1.0 - ratio))],
                    rows: [GridSize.Px(4)],
                    Border(Empty()).CornerRadius(2).Background(Theme.Accent).Grid(column: 0),
                    Empty().Grid(column: 1)
                )
            )
            .Height(4)
            .CornerRadius(2)
            .Background(Theme.SubtleFill)
            .VAlign(VerticalAlignment.Center);

            var row = (Grid(
                columns: [GridSize.Px(156), GridSize.Star(), GridSize.Px(92)],
                rows: [GridSize.Auto],
                UsageCharts.ShortcutKeyCapCombo(item.Combo).VAlign(VerticalAlignment.Center).Grid(column: 0),
                bar.Grid(column: 1),
                HStack(6,
                    BodyStrong(item.CountText).Set(PageChrome.SetTabularNumerals),
                    Caption(pctText).TextAlignment(TextAlignment.Right).Set(PageChrome.SetTabularNumerals).Foreground(Theme.SecondaryText).MinWidth(38)
                ).HAlign(HorizontalAlignment.Right).VAlign(VerticalAlignment.Center).Grid(column: 2)
            ) with
            {
                ColumnSpacing = 12
            })
            .MinHeight(36)
            .Padding(0, 4, 0, 4)
            .ToolTip(L10n.F("{0}：{1} 次（占全部白名单快捷键 {2}）", item.Combo, item.CountText, pctText))
            .WithKey($"sc-{item.Combo}");

            rows.Add(row);
        }

        return UsageCharts.SwissCard(
            Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Star()],
                header.Margin(0, 0, 0, 16).Grid(row: 0),
                VStack(2, rows.ToArray()).VAlign(VerticalAlignment.Top).Grid(row: 1)))
            .VAlign(VerticalAlignment.Stretch);
    }

    private Element RenderHourlyKeysCard(KeyboardPeriodDto period)
    {
        var activeHours = period.HourlyKeys.Count(v => v > 0);
        var peakText = period.PeakHour is byte ph
            ? $"{ph:D2}:00 – {(ph + 1) % 24:D2}:00"
            : "—";

        var subtitle = period.PeakHour is byte p
            ? L10n.F("峰值时段 {0:D2}:00 – {1:D2}:00（{2} 次）", p, (p + 1) % 24, FormatCompactCount(period.PeakHourKeys))
            : L10n.T("按本地整点统计敲击次数");

        var header = UsageCharts.SwissSectionHeader(L10n.T("24 小时敲击分布"), subtitle);

        var chart = UsageCharts.HourlyCountBarChart(
            period.HourlyKeys,
            Props.IsDark,
            unitLabel: L10n.T("次"),
            maxHeight: 164);

        var summaryStrip = Border(
            (Grid(
                columns: [GridSize.Star(), GridSize.Star(), GridSize.Star(1.2)],
                rows: [GridSize.Auto],
                RenderMiniStat(L10n.T("区间按键"), period.Input.KeysText).Grid(column: 0),
                RenderMiniStat(L10n.T("活跃时段"), L10n.F("{0} / 24 小时", activeHours)).Grid(column: 1),
                RenderMiniStat(L10n.T("峰值时段"), peakText).Grid(column: 2)
            ) with
            {
                ColumnSpacing = 12
            })
        )
        .Background(Theme.SubtleFill)
        .WithBorder(UsageCharts.CardStroke, 1)
        .CornerRadius(4)
        .Padding(12);

        return UsageCharts.SwissCard(
            Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                header.Margin(0, 0, 0, 16).Grid(row: 0),
                chart.VAlign(VerticalAlignment.Center).Margin(0, 8, 0, 16).Grid(row: 1),
                summaryStrip.Grid(row: 2)
            ))
            .VAlign(VerticalAlignment.Stretch);
    }

    private static Element RenderMouseDetailCard(KeyboardPeriodDto period)
    {
        var inp = period.Input;
        var totalClicks = inp.Clicks;

        var header = UsageCharts.SwissSectionHeader(
            L10n.T("鼠标行为分布"),
            L10n.T("左/右/中键点击构成、滚轮与桌面移动距离"));

        var leftColor = DataVizPalette.ColorAt(0);
        var rightColor = DataVizPalette.ColorAt(1);
        var midColor = DataVizPalette.ColorAt(4);

        string Pct(long part) => totalClicks > 0 ? $"{Math.Round((double)part / totalClicks * 100, 1):0.#}%" : "0%";

        Element clickBar;
        if (totalClicks <= 0)
        {
            clickBar = Border(Empty())
                .Height(8)
                .CornerRadius(4)
                .Background(Theme.SubtleFill)
                .AutomationName(L10n.T("鼠标点击比例条，暂无点击记录"));
        }
        else
        {
            var segCols = new List<GridSize>(3);
            var segNodes = new List<Element>(3);

            void AddSeg(long count, Windows.UI.Color color, string key, string label)
            {
                if (count <= 0) return;
                var idx = segCols.Count;
                var segText = L10n.F("{0}：{1:N0} 次（{2:0.#}%）", label, count, Math.Round((double)count / totalClicks * 100, 1));
                segCols.Add(GridSize.Star(Math.Max(0.02, (double)count / totalClicks)));
                segNodes.Add(Border(Empty())
                    .Background(new SolidColorBrush(color))
                    .ToolTip(segText)
                    .AutomationName(segText)
                    .Grid(column: idx)
                    .WithKey(key));
            }

            AddSeg(inp.Lclick, leftColor, "mc-l", L10n.T("左键"));
            AddSeg(inp.Rclick, rightColor, "mc-r", L10n.T("右键"));
            AddSeg(inp.Mclick, midColor, "mc-m", L10n.T("中键"));

            clickBar = Border(
                (Grid(columns: segCols.ToArray(), rows: [GridSize.Px(8)], segNodes.ToArray()) with
                {
                    ColumnSpacing = 2
                })
            )
            .Height(8)
            .CornerRadius(4)
            .Background(Theme.SubtleFill)
            .AutomationName(L10n.F("鼠标点击比例：左键 {0:N0} 次（{1}），右键 {2:N0} 次（{3}），中键 {4:N0} 次（{5}）", inp.Lclick, Pct(inp.Lclick), inp.Rclick, Pct(inp.Rclick), inp.Mclick, Pct(inp.Mclick)));
        }

        Element ClickLegendItem(string name, long count, Windows.UI.Color color, string key) =>
            VStack(2,
                HStack(6,
                    Border(Empty()).Size(8, 8).CornerRadius(4).Background(new SolidColorBrush(color)).VAlign(VerticalAlignment.Center),
                    Caption(name).Foreground(Theme.SecondaryText)
                ),
                BodyStrong(FormatCompactCount(count)).Set(PageChrome.SetTabularNumerals),
                Caption(Pct(count)).Set(PageChrome.SetTabularNumerals).Foreground(Theme.TertiaryText)
            ).WithKey(key);

        var clickLegend = (Grid(
            columns: [GridSize.Star(), GridSize.Star(), GridSize.Star()],
            rows: [GridSize.Auto],
            ClickLegendItem(L10n.T("左键点击"), inp.Lclick, leftColor, "ml-l").Grid(column: 0),
            ClickLegendItem(L10n.T("右键点击"), inp.Rclick, rightColor, "ml-r").Grid(column: 1),
            ClickLegendItem(L10n.T("中键点击"), inp.Mclick, midColor, "ml-m").Grid(column: 2)
        ) with
        {
            ColumnSpacing = 12
        });

        var scrollDesc = !string.IsNullOrWhiteSpace(period.ScrollConvertText)
            ? period.ScrollConvertText
            : L10n.F("估算垂直滚动约 {0}", period.ScrollDistanceText);
        var mouseDesc = !string.IsNullOrWhiteSpace(period.MouseConvertText)
            ? period.MouseConvertText
            : (period.MouseDeltaText ?? L10n.T("估算桌面指针移动距离"));

        var metricBoxes = (Grid(
            columns: [GridSize.Star(), GridSize.Star()],
            rows: [GridSize.Auto],
            Border(
                VStack(4,
                    Caption(L10n.T("滚轮滚动")).Foreground(Theme.SecondaryText),
                    Subtitle(L10n.F("{0} 格", FormatCompactCount(inp.Scroll))).Set(PageChrome.SetTabularNumerals),
                    Caption(scrollDesc)
                        .TextWrapping(TextWrapping.WrapWholeWords)
                        .Foreground(Theme.TertiaryText)
                )
            )
            .Background(Theme.SubtleFill)
            .WithBorder(UsageCharts.CardStroke, 1)
            .CornerRadius(4)
            .Padding(12)
            .VAlign(VerticalAlignment.Stretch)
            .Grid(column: 0),
            Border(
                VStack(4,
                    Caption(L10n.T("鼠标移动里程")).Foreground(Theme.SecondaryText),
                    Subtitle(inp.MouseDistanceText).Set(PageChrome.SetTabularNumerals),
                    Caption(mouseDesc)
                        .TextWrapping(TextWrapping.WrapWholeWords)
                        .Foreground(Theme.TertiaryText)
                )
            )
            .Background(Theme.SubtleFill)
            .WithBorder(UsageCharts.CardStroke, 1)
            .CornerRadius(4)
            .Padding(12)
            .VAlign(VerticalAlignment.Stretch)
            .Grid(column: 1)
        ) with
        {
            ColumnSpacing = 12
        });

        var keyPerClick = totalClicks > 0
            ? $"{(double)inp.Keys / totalClicks:0.#} : 1"
            : "—";
        var avgMetricLabel = period.Mode == "day" ? L10n.T("周期点击") : L10n.T("日均敲击");
        var avgMetricValue = period.Mode == "day" ? inp.ClicksText : L10n.F("{0} 次", period.DailyAvgKeysText);
        var lrRatio = inp.Rclick > 0
            ? $"{(double)inp.Lclick / inp.Rclick:0.#} : 1"
            : (inp.Lclick > 0 ? L10n.T("全左键") : "—");

        var summaryStrip = Border(
            (Grid(
                columns: [GridSize.Star(), GridSize.Star(), GridSize.Star()],
                rows: [GridSize.Auto],
                RenderMiniStat(avgMetricLabel, avgMetricValue).Grid(column: 0),
                RenderMiniStat(L10n.T("左右键比"), lrRatio).Grid(column: 1),
                RenderMiniStat(L10n.T("键击 / 点击"), keyPerClick).Grid(column: 2)
            ) with
            {
                ColumnSpacing = 12
            })
        )
        .Background(Theme.SubtleFill)
        .WithBorder(UsageCharts.CardStroke, 1)
        .CornerRadius(4)
        .Padding(12);

        return UsageCharts.SwissCard(
            Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Auto, GridSize.Star(), GridSize.Auto],
                header.Margin(0, 0, 0, 16).Grid(row: 0),
                VStack(12, clickBar, clickLegend).Margin(0, 0, 0, 16).Grid(row: 1),
                metricBoxes.VAlign(VerticalAlignment.Top).Margin(0, 0, 0, 16).Grid(row: 2),
                summaryStrip.Grid(row: 3)
            ))
            .VAlign(VerticalAlignment.Stretch);
    }

    private Element RenderAppInputsCard(KeyboardPeriodDto period, Action<long, string, string?> onOpenAppDetail)
    {
        var header = UsageCharts.SwissSectionHeader(
            L10n.T("应用输入排行"),
            L10n.T("按键盘敲击排序 Top 6 · 点击进入应用详情（鼠标侧键可一键返回）"));

        if (period.AppInputs.Count == 0)
        {
            return UsageCharts.SwissCard(
                Grid(
                    columns: [GridSize.Star()],
                    rows: [GridSize.Auto, GridSize.Star()],
                    header.Margin(0, 0, 0, 12).Grid(row: 0),
                    Body(L10n.T("当前周期内暂无应用级键鼠输入记录。"))
                        .Foreground(Theme.SecondaryText)
                        .VAlign(VerticalAlignment.Top)
                        .Margin(0, 8, 0, 8)
                        .Grid(row: 1)))
                .VAlign(VerticalAlignment.Stretch);
        }

        var topApps = period.AppInputs.Take(6).ToList();
        var rows = new List<Element>(topApps.Count);
        for (var i = 0; i < topApps.Count; i++)
        {
            var app = topApps[i];
            var capturedId = app.AppId;
            var pctText = $"{Math.Round(app.KeyShare * 100)}%";
            var shareClamped = Math.Clamp(app.KeyShare, 0.02, 1.0);
            var appColor = DataVizPalette.ColorAt(app.ColorIndex);

            var progressTrack = Border(
                Grid(
                    columns: [GridSize.Star(shareClamped), GridSize.Star(Math.Max(0.001, 1.0 - shareClamped))],
                    rows: [GridSize.Px(4)],
                    Border(Empty())
                        .CornerRadius(2)
                        .Background(new SolidColorBrush(appColor))
                        .Grid(column: 0),
                    Empty().Grid(column: 1)
                )
            )
            .Height(4)
            .CornerRadius(2)
            .Background(Theme.SubtleFill);

            var subLine = L10n.F("点击 {0} · 里程 {1}", app.ClicksText, app.MouseDistanceText);
            var rowContent = (Grid(
                columns: [GridSize.Px(32), GridSize.Star(), GridSize.Px(84), GridSize.Px(14)],
                rows: [GridSize.Auto],
                UsageCharts.AppIcon(app.IconPath, app.ColorIndex, 28)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 0),
                VStack(4,
                    Grid(
                        columns: [GridSize.Star(), GridSize.Auto],
                        rows: [GridSize.Auto],
                        BodyStrong(app.Name)
                            .TextWrapping(TextWrapping.NoWrap)
                            .TextTrimming(TextTrimming.CharacterEllipsis)
                            .ToolTip($"{app.Name} ({app.ExeName})\n{subLine}")
                            .Grid(column: 0),
                        Caption(pctText)
                            .Set(PageChrome.SetTabularNumerals)
                            .Foreground(Theme.SecondaryText)
                            .Margin(8, 0, 0, 0)
                            .Grid(column: 1)
                    ),
                    progressTrack,
                    Caption(subLine)
                        .TextWrapping(TextWrapping.NoWrap)
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .Set(PageChrome.SetTabularNumerals)
                        .Foreground(Theme.TertiaryText)
                ).VAlign(VerticalAlignment.Center).Grid(column: 1),
                BodyStrong(L10n.F("{0} 键", app.KeysText))
                    .Set(PageChrome.SetTabularNumerals)
                    .Foreground(Theme.PrimaryText)
                    .HAlign(HorizontalAlignment.Right)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 2),
                FluentSystemIcons.Glyph(FluentSystemIcons.ChevronRight, size: 12, foreground: Theme.TertiaryText)
                    .HAlign(HorizontalAlignment.Right)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 3)
            ) with
            {
                ColumnSpacing = 12
            });

            rows.Add(
                Button(rowContent, () => onOpenAppDetail(capturedId, period.Mode, period.Anchor))
                    .SubtleButton()
                    .Padding(8, 8, 8, 8)
                    .MinHeight(52)
                    .HAlign(HorizontalAlignment.Stretch)
                    .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                    .PositionInSet(i + 1, topApps.Count)
                    .AutomationName(L10n.F("{0}，按键 {1} 次，{2}，点击查看应用详情", app.Name, app.KeysText, subLine))
                    .WithKey($"kb-app-{app.AppId}"));
        }

        return UsageCharts.SwissCard(
            Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Star()],
                header.Margin(8, 0, 8, 12).Grid(row: 0),
                VStack(2, rows.ToArray()).VAlign(VerticalAlignment.Top).Grid(row: 1)),
            new Thickness(12, 20, 12, 20))
            .VAlign(VerticalAlignment.Stretch);
    }

    private static Element TwoColumnOrStack(
        Element left,
        Element right,
        bool isWide,
        string key) =>
        isWide
            ? (Grid(
                columns: [GridSize.Star(1), GridSize.Star(1)],
                rows: [GridSize.Auto],
                left.VAlign(VerticalAlignment.Stretch).Grid(column: 0),
                right.VAlign(VerticalAlignment.Stretch).Grid(column: 1)) with
            {
                ColumnSpacing = 16
            }).WithKey(key)
            : VStack(16, left, right).WithKey(key);

    private static string FindSpecName(int vk, bool isJis)
    {
        if (isJis && vk == 0x0D) return "Enter";
        var activeMainRows = isJis ? JisMainRows : MainRows;
        foreach (var row in activeMainRows)
            foreach (var spec in row)
                if (spec.Vk == vk) return LocalizeKeyFullName(spec.FullName);
        foreach (var row in NavRows)
            foreach (var spec in row)
                if (spec.Vk == vk) return LocalizeKeyFullName(spec.FullName);
        foreach (var nk in NumpadKeys)
            if (nk.Vk == vk) return LocalizeKeyFullName(nk.FullName);
        return $"VK 0x{vk:X2}";
    }

    private static string LocalizeKeyFullName(string raw)
    {
        if (raw.StartsWith("Numpad ", StringComparison.Ordinal))
        {
            return L10n.F("小键盘 {0}", raw["Numpad ".Length..]);
        }

        return raw switch
        {
            "LShift" => L10n.T("左 Shift"),
            "RShift" => L10n.T("右 Shift"),
            "LCtrl" => L10n.T("左 Ctrl"),
            "LWin" => L10n.T("左 Win"),
            "LAlt" => L10n.T("左 Alt"),
            "Space" => L10n.T("空格"),
            "RAlt" => L10n.T("右 Alt"),
            "RWin" => L10n.T("右 Win"),
            "RCtrl" => L10n.T("右 Ctrl"),
            "Up" => L10n.T("上方向键"),
            "Left" => L10n.T("左方向键"),
            "Down" => L10n.T("下方向键"),
            "Right" => L10n.T("右方向键"),
            "Hankaku/Zenkaku" => L10n.T("半角/全角"),
            "Caps Lock / Eisu" => L10n.T("Caps Lock / 英数"),
            "Muhenkan" => L10n.T("无转换"),
            "Henkan" => L10n.T("转换"),
            "Kana" => L10n.T("平假名/片假名"),
            _ => raw,
        };
    }

    private static Element RenderMiniStat(string label, string value) =>
        VStack(2,
            Caption(label).Foreground(Theme.SecondaryText),
            BodyStrong(value)
                .TextWrapping(TextWrapping.NoWrap)
                .TextTrimming(TextTrimming.CharacterEllipsis)
                .Set(PageChrome.SetTabularNumerals)
                .ToolTip(value)
        );

    private static string NormalizeMode(string? raw) => raw switch
    {
        "week" => "week",
        "month" => "month",
        _ => "day"
    };

    private static DateOnly? TryParseDayKey(string? key) =>
        !string.IsNullOrWhiteSpace(key)
        && DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : null;

    private static string FormatCompactCount(long value)
    {
        if (value >= 1_000_000) return L10n.F("{0:0.#} 万", value / 10_000.0);
        return value.ToString("N0");
    }
}
