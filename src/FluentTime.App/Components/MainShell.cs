using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Navigation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using FluentTime.App.Components.Achievements;
using FluentTime.App.Components.Common;
using FluentTime.App.Components.Home;
using FluentTime.App.Components.Keyboard;
using FluentTime.App.Components.Notifications;
using FluentTime.App.Components.Reports;
using FluentTime.App.Components.Screen;
using FluentTime.App.Components.Settings;
using FluentTime.App.Interop;
using FluentTime.App.Localization;
using FluentTime.App.Navigation;
using FluentTime.App.Platform;
using FluentTime.App.State;
using FluentTime.App.Styling;
using static Microsoft.UI.Reactor.Factories;

namespace FluentTime.App.Components;

internal sealed class MainShell : ResponsiveComponent
{
    private sealed record SearchEntry(string Display, string[] Keywords, Func<string, int, AppRoute> BuildRoute);

    // 统一搜索索引：页面入口 + 具体设置项 / 提醒项（支持 6 语言母语高频同义词检索、滚动到位并短暂高亮）
    private static readonly SearchEntry[] AnchorSearchEntries =
    [
        // 设置项定位
        new("设置 · 界面语言", SearchSynonyms.For("设置 · 界面语言"), (_, n) => new AppRoute.Settings("language", n)),
        new("设置 · 应用主题", SearchSynonyms.For("设置 · 应用主题"), (_, n) => new AppRoute.Settings("theme", n)),
        new("设置 · 窗口背景材质", SearchSynonyms.For("设置 · 窗口背景材质"), (_, n) => new AppRoute.Settings("backdrop", n)),
        new("设置 · 主题色", SearchSynonyms.For("设置 · 主题色"), (_, n) => new AppRoute.Settings("accent", n)),
        new("设置 · 键盘热力图布局", SearchSynonyms.For("设置 · 键盘热力图布局"), (_, n) => new AppRoute.Settings("keyboard-layout", n)),
        new("设置 · 开机自动启动", SearchSynonyms.For("设置 · 开机自动启动"), (_, n) => new AppRoute.Settings("autostart", n)),
        new("设置 · 后台记录", SearchSynonyms.For("设置 · 后台记录"), (_, n) => new AppRoute.Settings("daemon", n)),
        new("设置 · 统计与提醒时区", SearchSynonyms.For("设置 · 统计与提醒时区"), (_, n) => new AppRoute.Settings("tz", n)),
        new("设置 · 逻辑日切换起点", SearchSynonyms.For("设置 · 逻辑日切换起点"), (_, n) => new AppRoute.Settings("daystart", n)),
        new("设置 · 离开空闲判定", SearchSynonyms.For("设置 · 离开空闲判定"), (_, n) => new AppRoute.Settings("idle", n)),
        new("设置 · 应用统计过滤模式", SearchSynonyms.For("设置 · 应用统计过滤模式"), (_, n) => new AppRoute.Settings("filter", n)),
        new("设置 · 本地存储", SearchSynonyms.For("设置 · 本地存储"), (_, n) => new AppRoute.Settings("storage", n)),
        new("设置 · 导出全部数据", SearchSynonyms.For("设置 · 导出全部数据"), (_, n) => new AppRoute.Settings("export", n)),
        new("设置 · 清除全部记录", SearchSynonyms.For("设置 · 清除全部记录"), (_, n) => new AppRoute.Settings("clear", n)),
        new("设置 · 关于", SearchSynonyms.For("设置 · 关于"), (_, n) => new AppRoute.Settings("about", n)),
        // 提醒项定位
        new("提醒与通知 · 久坐提醒", SearchSynonyms.For("提醒与通知 · 久坐提醒"), (_, n) => new AppRoute.Notifications("sedentary", n)),
        new("提醒与通知 · 护眼 20-20-20", SearchSynonyms.For("提醒与通知 · 护眼 20-20-20"), (_, n) => new AppRoute.Notifications("eye", n)),
        new("提醒与通知 · 深夜使用提醒", SearchSynonyms.For("提醒与通知 · 深夜使用提醒"), (_, n) => new AppRoute.Notifications("late", n)),
        new("提醒与通知 · 早安概览", SearchSynonyms.For("提醒与通知 · 早安概览"), (_, n) => new AppRoute.Notifications("morning", n)),
        new("提醒与通知 · 收工总结", SearchSynonyms.For("提醒与通知 · 收工总结"), (_, n) => new AppRoute.Notifications("wrap", n)),
        new("提醒与通知 · 里程碑达成通知", SearchSynonyms.For("提醒与通知 · 里程碑达成通知"), (_, n) => new AppRoute.Notifications("milestone", n)),
        new("提醒与通知 · 固定安静时段", SearchSynonyms.For("提醒与通知 · 固定安静时段"), (_, n) => new AppRoute.Notifications("quiet", n)),
        new("提醒与通知 · 应用每日限额", SearchSynonyms.For("提醒与通知 · 应用每日限额"), (_, n) => new AppRoute.Notifications("limits", n)),
    ];

    private static readonly SearchEntry[] PageSearchEntries =
    [
        new("主页", SearchSynonyms.For("主页"), (_, _) => new AppRoute.Home()),
        new("屏幕使用", SearchSynonyms.For("屏幕使用"), (_, _) => new AppRoute.Screen()),
        new("键盘与鼠标", SearchSynonyms.For("键盘与鼠标"), (_, _) => new AppRoute.Keyboard()),
        new("周期报告", SearchSynonyms.For("周期报告"), (q, _) => new AppRoute.Reports(SearchSynonyms.ResolveReportKindFromQuery(q))),
        new("里程碑", SearchSynonyms.For("里程碑"), (_, _) => new AppRoute.Achievements()),
        new("提醒与通知", SearchSynonyms.For("提醒与通知"), (_, _) => new AppRoute.Notifications()),
        new("设置", SearchSynonyms.For("设置"), (_, _) => new AppRoute.Settings()),
    ];

    private static readonly string? TitleBarLogoUri = ResolveTitleBarLogoUri();
    private static readonly IReadOnlyDictionary<string, int> EmptyRefreshEpochs =
        new Dictionary<string, int>(StringComparer.Ordinal);
    private const long StaleTabRefreshThresholdMs = 60_000;
    private const long ResumeRefreshThresholdMs = 10_000;
    private const float EntranceOffsetY = 36f;
    private static readonly TimeSpan EntranceSlideDuration = TimeSpan.FromMilliseconds(220);
    private const float DrillInStartScale = 0.94f;
    private static readonly TimeSpan DrillInScaleDuration = TimeSpan.FromMilliseconds(280);
    private static readonly TimeSpan DrillInOpacityDuration = TimeSpan.FromMilliseconds(110);

    private sealed class TransitionTokenHolder
    {
        public int Token;
        public bool IsDirty;
        public int LastPlayedTransitionSeq;
        public Action? CancelPending;
        public CompositionScopedBatch? ActiveBatch;
        public Windows.Foundation.TypedEventHandler<object, CompositionBatchCompletedEventArgs>? BatchHandler;
        public Microsoft.UI.Dispatching.DispatcherQueueTimer? CleanupTimer;
        public Windows.Foundation.TypedEventHandler<Microsoft.UI.Dispatching.DispatcherQueueTimer, object>? CleanupTimerHandler;

        public void CancelAll()
        {
            CancelPending?.Invoke();
            CancelPending = null;

            var timer = CleanupTimer;
            var timerHandler = CleanupTimerHandler;
            CleanupTimer = null;
            CleanupTimerHandler = null;
            if (timer is not null)
            {
                if (timerHandler is not null)
                {
                    timer.Tick -= timerHandler;
                }
                try { timer.Stop(); } catch { }
            }

            var batch = ActiveBatch;
            var batchHandler = BatchHandler;
            ActiveBatch = null;
            BatchHandler = null;
            if (batch is not null)
            {
                if (batchHandler is not null)
                {
                    batch.Completed -= batchHandler;
                }
                try { batch.Dispose(); } catch { }
            }
        }
    }
    private sealed class SearchBoxEscapeState
    {
        public bool Hooked;
        public Action? ClearAndReturnFocus;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UIElement, TransitionTokenHolder> TransitionTokens = new();
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<AutoSuggestBox, SearchBoxEscapeState> SearchBoxEscStates = new();
    private static Microsoft.UI.Xaml.Media.SolidColorBrush? _transparentRootBrush;

    private static void OnSearchBoxPreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape) return;
        if (sender is AutoSuggestBox box && SearchBoxEscStates.TryGetValue(box, out var state))
        {
            state.ClearAndReturnFocus?.Invoke();
            e.Handled = true;
        }
    }

    private static string ResolveCanonicalSourceLabel(AppRoute route) => route.ResolveNavTag() switch
    {
        "home" => "主页",
        "keyboard" => "键盘与鼠标",
        "reports" => "周期报告",
        "achievements" => "里程碑",
        "notifications" => "提醒与通知",
        "settings" => "设置",
        _ => "屏幕使用",
    };

    private static void ClearPageReturnSnapshots()
    {
        ScreenTimePage.ClearReturnSnapshots();
        KeyboardPage.ClearReturnSnapshots();
        ReportsPage.ClearReturnSnapshots();
        AppDetailPage.ClearReturnSnapshots();
    }

    private static string? ResolveTitleBarLogoUri()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "logo-256.png");
            return File.Exists(path) ? new Uri(Path.GetFullPath(path)).AbsoluteUri : null;
        }
        catch
        {
            return null;
        }
    }

    private int _dataVersionCounter;
    private int _routeResetCounter;
    private int _detailRefreshEpochCounter;

    public override Element Render()
    {
        // 所有 Hooks 严格位于顶部无条件调用
        var nav = UseNavigation<AppRoute>(new AppRoute.Home());
        var (themeMode, setThemeMode) = UseState(AppThemeStore.ThemeMode, threadSafe: true);
        var (languageMode, setLanguageMode) = UseState(AppLanguageStore.LanguageMode, threadSafe: true);
        var (backdropMode, setBackdropMode) = UseState(AppThemeStore.BackdropMode, threadSafe: true);
        var (appearanceVersion, setAppearanceVersion) = UseState(AppThemeStore.AppearanceRevision, threadSafe: true);
        var (dataVersion, setDataVersion) = UseState(0, threadSafe: true);
        var (routeResetTick, setRouteResetTick) = UseState(0, threadSafe: true);
        var (paneOpen, setPaneOpen) = UseState(true);
        var (searchText, setSearchText) = UseState(string.Empty);
        var (highlightNonce, setHighlightNonce) = UseState(0);
        var (inPageAnchor, setInPageAnchor) = UseState<(string NavTag, string Section, int Nonce)?>(null);
        var (knownApps, setKnownApps) = UseState<IReadOnlyList<KnownAppDto>>(Array.Empty<KnownAppDto>(), threadSafe: true);
        var (daemonStatus, setDaemonStatus) = UseState<DaemonStatusDto?>(null, threadSafe: true);
        var (daemonBusy, setDaemonBusy) = UseState(false, threadSafe: true);
        var (showDaemonDetails, setShowDaemonDetails) = UseState(false);
        var (approachingLimitCount, setApproachingLimitCount) = UseState(0, threadSafe: true);
        var (pendingCelebrations, setPendingCelebrations) = UseState<IReadOnlyList<AchievementItemDto>>(Array.Empty<AchievementItemDto>(), threadSafe: true);
        var (activeToast, setActiveToast) = UseState<ToastMessage?>(ToastStore.Current, threadSafe: true);
        var (toastActionBusy, setToastActionBusy) = UseState(false, threadSafe: true);
        var initialShowSplash = !StartupSplashOverlay.IsSkippedByEnvironment() && !PageChrome.ShouldReduceMotion(false);
        var (splashVisible, setSplashVisible) = UseState(initialShowSplash, threadSafe: true);
        var (shellMounted, setShellMounted) = UseState(!initialShowSplash, threadSafe: true);
        var (shellRevealing, setShellRevealing) = UseState(!initialShowSplash, threadSafe: true);
        var shellRevealAnimatedRef = UseRef(!initialShowSplash);
        var shellRevealSettledRef = UseRef(!initialShowSplash);
        var (staleRefreshEpochs, setStaleRefreshEpochs) = UseState(EmptyRefreshEpochs, threadSafe: true);
        var (detailRefreshEpoch, setDetailRefreshEpoch) = UseState(0, threadSafe: true);
        var staleRefreshEpochsRef = UseRef(EmptyRefreshEpochs);
        staleRefreshEpochsRef.Current = staleRefreshEpochs;
        var renderedDaemonStatusRef = UseRef<DaemonStatusDto?>(null);
        renderedDaemonStatusRef.Current = daemonStatus;
        var latestDaemonStatusRef = UseRef<DaemonStatusDto?>(null);
        var showDaemonDetailsRef = UseRef(false);
        showDaemonDetailsRef.Current = showDaemonDetails;
        var approachingLimitCountRef = UseRef(0);
        approachingLimitCountRef.Current = approachingLimitCount;
        var pendingCelebrationsRef = UseRef<IReadOnlyList<AchievementItemDto>>(Array.Empty<AchievementItemDto>());
        pendingCelebrationsRef.Current = pendingCelebrations;

        var daemonBtnRef = UseRef<DropDownButton?>(null);
        var searchBoxRef = UseRef<AutoSuggestBox?>(null);
        var contentSurfaceRef = UseRef<Border?>(null);
        var navViewRef = UseRef<NavigationView?>(null);
        var toastHoveredRef = UseRef(false);
        var toastFocusedRef = UseRef(false);
        var mountedTopTagsRef = UseRef(new List<string>(7));
        var lastRouteByTagRef = UseRef(new Dictionary<string, AppRoute>(StringComparer.Ordinal));
        var liveRouteByTagRef = UseRef(new Dictionary<string, AppRoute>(StringComparer.Ordinal));
        var scrollSaverByTagRef = UseRef(new Dictionary<string, Action>(StringComparer.Ordinal));
        var routeNonceByTagRef = UseRef(new Dictionary<string, int>(StringComparer.Ordinal));
        var lastActiveTickByTagRef = UseRef(new Dictionary<string, long>(StringComparer.Ordinal));
        var lastRenderedRouteRef = UseRef<AppRoute?>(null);
        var currentRouteRef = UseRef<AppRoute>(nav.CurrentRoute);
        var lastTransitionSlotKeyRef = UseRef<string?>(null);
        var transitionSeqRef = UseRef(0);
        var highlightNonceRef = UseRef(0);
        highlightNonceRef.Current = highlightNonce;
        var hasInPageAnchorRef = UseRef(false);
        hasInPageAnchorRef.Current = inPageAnchor is not null;
        var announce = UseAnnounce();
        var systemIsDark = UseIsDarkTheme();
        var isHighContrast = UseHighContrast();
        var reducedMotion = UseReducedMotion();
        var isWideTitle = UseBreakpoint(1100);
        var isMediumTitle = UseBreakpoint(880);

        var currentRoute = nav.CurrentRoute;
        currentRouteRef.Current = currentRoute;
        var activeNavTag = currentRoute.ResolveNavTag();
        var activeTopTag = currentRoute.IsTopLevel ? activeNavTag : string.Empty;

        void BumpRouteNonce(string tag)
        {
            routeNonceByTagRef.Current[tag] = routeNonceByTagRef.Current.TryGetValue(tag, out var cur) ? cur + 1 : 1;
        }

        void SyncLiveStateBeforeLeaving(bool replaceCurrentFrame)
        {
            var cur = nav.CurrentRoute;
            if (!cur.IsTopLevel) return;
            var curTag = cur.ResolveNavTag();
            if (scrollSaverByTagRef.Current.TryGetValue(curTag, out var saveScroll))
            {
                try { saveScroll(); } catch { }
            }
            if (replaceCurrentFrame
                && liveRouteByTagRef.Current.TryGetValue(curTag, out var live)
                && AppRoute.IsSameTopLevel(cur, live)
                && !Equals(cur, live))
            {
                lastRouteByTagRef.Current[curTag] = live;
                nav.Replace(live);
            }
        }

        bool GoBackSafely()
        {
            if (!nav.CanGoBack) return false;
            if (hasInPageAnchorRef.Current)
            {
                hasInPageAnchorRef.Current = false;
                setInPageAnchor(null);
            }
            SyncLiveStateBeforeLeaving(replaceCurrentFrame: false);
            return nav.GoBack();
        }

        bool GoForwardSafely()
        {
            if (!nav.CanGoForward) return false;
            if (hasInPageAnchorRef.Current)
            {
                hasInPageAnchorRef.Current = false;
                setInPageAnchor(null);
            }
            SyncLiveStateBeforeLeaving(replaceCurrentFrame: false);
            return nav.GoForward();
        }

        void ResetToTopLevelCore(AppRoute target)
        {
            if (hasInPageAnchorRef.Current)
            {
                hasInPageAnchorRef.Current = false;
                setInPageAnchor(null);
            }
            var tag = target.ResolveNavTag();
            var sameCurrent = Equals(nav.CurrentRoute, target);
            var hasLiveDiff = liveRouteByTagRef.Current.TryGetValue(tag, out var live) && !Equals(live, target);
            if (sameCurrent && !hasLiveDiff && !nav.CanGoBack && !nav.CanGoForward) return;
            ClearPageReturnSnapshots();
            BumpRouteNonce(tag);
            lastRouteByTagRef.Current[tag] = target;
            liveRouteByTagRef.Current[tag] = target;
            nav.Reset(target);
            if (sameCurrent)
            {
                setRouteResetTick(Interlocked.Increment(ref _routeResetCounter));
            }
        }

        void PushRouteCore(AppRoute target)
        {
            if (hasInPageAnchorRef.Current)
            {
                hasInPageAnchorRef.Current = false;
                setInPageAnchor(null);
            }
            SyncLiveStateBeforeLeaving(replaceCurrentFrame: true);
            if (target.IsTopLevel)
            {
                var tag = target.ResolveNavTag();
                lastRouteByTagRef.Current[tag] = target;
                liveRouteByTagRef.Current[tag] = target;
                if (Equals(nav.CurrentRoute, target))
                {
                    BumpRouteNonce(tag);
                    setRouteResetTick(Interlocked.Increment(ref _routeResetCounter));
                    return;
                }
            }
            nav.Navigate(target);
        }

        void FocusContentArea()
        {
            try
            {
                if (contentSurfaceRef.Current is { } surface)
                {
                    var first = FocusManager.FindFirstFocusableElement(surface);
                    if (first is Control ctrl && ctrl.Focus(FocusState.Programmatic))
                    {
                        return;
                    }
                }
                navViewRef.Current?.Focus(FocusState.Programmatic);
            }
            catch { }
        }

        if (currentRoute.IsTopLevel)
        {
            if (!mountedTopTagsRef.Current.Contains(activeNavTag))
            {
                mountedTopTagsRef.Current.Add(activeNavTag);
            }
            lastRouteByTagRef.Current[activeNavTag] = currentRoute;
        }

        // 0. 切回已保活但久未访问（>=60s）的顶层统计页时，待切页帧完全稳定后再静默刷新一次（主页已有 10s 定时刷新）
        UseEffect(() =>
        {
            if (string.IsNullOrEmpty(activeTopTag)) return () => { };

            var now = Environment.TickCount64;
            var hasPrev = lastActiveTickByTagRef.Current.TryGetValue(activeTopTag, out var prevTick);
            lastActiveTickByTagRef.Current[activeTopTag] = now;

            if (!hasPrev
                || now - prevTick < StaleTabRefreshThresholdMs
                || string.Equals(activeTopTag, "home", StringComparison.Ordinal)
                || string.Equals(activeTopTag, "settings", StringComparison.Ordinal))
            {
                return () => { };
            }

            var cts = new CancellationTokenSource();
            var ct = cts.Token;
            var targetTag = activeTopTag;

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(300, ct).ConfigureAwait(false);
                    if (ct.IsCancellationRequested) return;

                    var next = new Dictionary<string, int>(staleRefreshEpochsRef.Current, StringComparer.Ordinal);
                    next[targetTag] = next.TryGetValue(targetTag, out var cur) ? cur + 1 : 1;
                    staleRefreshEpochsRef.Current = next;
                    setStaleRefreshEpochs(next);
                }
                catch (OperationCanceledException) { }
            }, ct);

            return () =>
            {
                cts.Cancel();
                cts.Dispose();
            };
        }, activeTopTag);

        // 1. 绑定全局鼠标侧键、Alt+←/→ 返回/前进、Ctrl+F 聚焦搜索框与二级页 Esc 快捷返回
        UseEffect(() =>
        {
            var binding = NavigationInputBridge.Register(
                goBack: GoBackSafely,
                goForward: GoForwardSafely,
                focusSearch: () =>
                {
                    try { searchBoxRef.Current?.Focus(FocusState.Programmatic); } catch { }
                },
                escapeBack: () =>
                {
                    if (currentRouteRef.Current is AppRoute.AppDetail detail)
                    {
                        if (nav.CanGoBack) return GoBackSafely();
                        ResetToTopLevelCore(AppRoute.FromNavTag(detail.ResolveNavTag()));
                        return true;
                    }
                    return false;
                });
            return () => binding.Dispose();
        });

        // 2. 订阅外观（主题 / 窗口材质 / 强调色）热切换、语言热切换与全局底部 Toast
        UseEffect(() =>
        {
            void OnAppearanceChanged(int rev)
            {
                setThemeMode(AppThemeStore.ThemeMode);
                setBackdropMode(AppThemeStore.BackdropMode);
                setAppearanceVersion(rev);
            }
            void OnLanguageChanged(string lang)
            {
                PageDataCache.ClearAll();
                ClearPageReturnSnapshots();
                setLanguageMode(lang);
                setDataVersion(Interlocked.Increment(ref _dataVersionCounter));
            }
            void OnToastChanged(ToastMessage? next) => setActiveToast(next);
            AppThemeStore.AppearanceChanged += OnAppearanceChanged;
            AppLanguageStore.LanguageChanged += OnLanguageChanged;
            ToastStore.ToastChanged += OnToastChanged;
            return () =>
            {
                AppThemeStore.AppearanceChanged -= OnAppearanceChanged;
                AppLanguageStore.LanguageChanged -= OnLanguageChanged;
                ToastStore.ToastChanged -= OnToastChanged;
            };
        });

        // 2b. 底部 Toast 自动消失（悬停或聚焦时不消失）+ 读屏播报
        UseEffect(() =>
        {
            toastHoveredRef.Current = false;
            toastFocusedRef.Current = false;

            var toast = activeToast;
            if (toast is null)
            {
                return () => { };
            }

            try
            {
                var spoken = string.IsNullOrWhiteSpace(toast.ActionLabel)
                    ? toast.Message
                    : L10n.F("{0}，可执行{1}", toast.Message, toast.ActionLabel);
                announce.Announce(spoken);
            }
            catch { }

            var cts = new CancellationTokenSource();
            var ct = cts.Token;
            var toastId = toast.Id;
            var delayMs = toast.DurationMs;

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(delayMs, ct).ConfigureAwait(false);
                    while (!ct.IsCancellationRequested && (toastHoveredRef.Current || toastFocusedRef.Current))
                    {
                        await Task.Delay(600, ct).ConfigureAwait(false);
                    }
                    if (!ct.IsCancellationRequested)
                    {
                        ToastStore.Dismiss(toastId);
                    }
                }
                catch (OperationCanceledException) { }
            }, ct);

            return () =>
            {
                cts.Cancel();
                cts.Dispose();
            };
        }, activeToast?.Id ?? 0L);

        void ApplyDaemonStatusIfChanged(DaemonStatusDto next, bool force = false)
        {
            latestDaemonStatusRef.Current = next;
            if (!force && AreDaemonStatusUiEqual(renderedDaemonStatusRef.Current, next, includeFlushDetail: showDaemonDetailsRef.Current))
            {
                return;
            }
            renderedDaemonStatusRef.Current = next;
            setDaemonStatus(next);
        }

        void ApplyPendingCelebrationsIfChanged(IReadOnlyList<AchievementItemDto> next)
        {
            if (AreCelebrationsEqual(pendingCelebrationsRef.Current, next))
            {
                return;
            }
            pendingCelebrationsRef.Current = next;
            setPendingCelebrations(next);
        }

        void ToggleShowDaemonDetails(bool nextShow)
        {
            showDaemonDetailsRef.Current = nextShow;
            if (nextShow
                && latestDaemonStatusRef.Current is { } latest
                && !AreDaemonStatusUiEqual(renderedDaemonStatusRef.Current, latest, includeFlushDetail: true))
            {
                renderedDaemonStatusRef.Current = latest;
                setDaemonStatus(latest);
            }
            setShowDaemonDetails(nextShow);
        }

        // 3. 定时与按需同步设置、已知应用清单、后台状态、接近上限的应用数与未读里程碑
        UseEffect(() =>
        {
            var cts = new CancellationTokenSource();
            var ct = cts.Token;

            async Task RefreshSecondaryBadgesAsync()
            {
                var notifRes = await CoreBridge.GetNotificationsAsync(ct).ConfigureAwait(false);
                if (!ct.IsCancellationRequested && notifRes.IsOk && notifRes.Data is not null)
                {
                    PageDataCache.SetNotifications(NotificationsPage.CloneOverview(notifRes.Data));
                    var count = notifRes.Data.AppLimits.Count(l =>
                        l.Enabled && l.MinutesPerDay > 0 && l.UsedSecs >= l.MinutesPerDay * 60.0 * 0.8);
                    if (count != approachingLimitCountRef.Current)
                    {
                        approachingLimitCountRef.Current = count;
                        setApproachingLimitCount(count);
                    }
                }

                var achRes = await CoreBridge.GetAchievementsAsync(ct).ConfigureAwait(false);
                if (!ct.IsCancellationRequested && achRes.IsOk && achRes.Data is not null)
                {
                    PageDataCache.SetAchievements(achRes.Data);
                    ApplyPendingCelebrationsIfChanged(achRes.Data.PendingCelebrations);
                }
            }

            async Task WarmTopLevelSnapshotsAsync()
            {
                if (!ct.IsCancellationRequested && PageDataCache.TryGetScreenPeriod("day", null) is null)
                {
                    var screenRes = await CoreBridge.GetScreenPeriodAsync("day", null, ct).ConfigureAwait(false);
                    if (!ct.IsCancellationRequested && screenRes.IsOk && screenRes.Data is not null)
                    {
                        PageDataCache.SetScreenPeriod("day", null, screenRes.Data);
                    }
                }

                if (!ct.IsCancellationRequested && PageDataCache.TryGetKeyboardPeriod("day", null) is null)
                {
                    var kbRes = await CoreBridge.GetKeyboardPeriodAsync("day", null, ct).ConfigureAwait(false);
                    if (!ct.IsCancellationRequested && kbRes.IsOk && kbRes.Data is not null)
                    {
                        PageDataCache.SetKeyboardPeriod("day", null, kbRes.Data);
                    }
                }

                if (!ct.IsCancellationRequested && PageDataCache.TryGetReport("week", null) is null)
                {
                    var repRes = await CoreBridge.GetReportAsync("week", null, ct).ConfigureAwait(false);
                    if (!ct.IsCancellationRequested && repRes.IsOk && repRes.Data is not null)
                    {
                        PageDataCache.SetReport("week", null, repRes.Data);
                    }
                }
            }

            async Task RefreshShellMetaAsync()
            {
                try
                {
                    var settingsTask = CoreBridge.GetSettingsAsync(ct);
                    Task<CoreResult<HomeSummaryDto>>? homeTask = PageDataCache.GetHomeSummary() is null
                        ? CoreBridge.GetHomeSummaryAsync(null, ct)
                        : null;

                    if (homeTask is not null)
                    {
                        await Task.WhenAll(settingsTask, homeTask).ConfigureAwait(false);
                        var homeRes = homeTask.Result;
                        if (!ct.IsCancellationRequested && homeRes.IsOk && homeRes.Data is not null)
                        {
                            PageDataCache.SetHomeSummary(homeRes.Data);
                        }
                    }

                    var res = await settingsTask.ConfigureAwait(false);
                    if (!ct.IsCancellationRequested && res.IsOk && res.Data is not null)
                    {
                        PageDataCache.SetSettings(SettingsPage.CloneSettings(res.Data));
                        AppThemeStore.ApplySnapshot(
                            res.Data.Theme,
                            res.Data.Backdrop,
                            res.Data.AccentMode,
                            res.Data.AccentColor);
                        AppLanguageStore.SetLanguageMode(res.Data.Language);
                        setKnownApps(res.Data.KnownApps);
                        ApplyDaemonStatusIfChanged(res.Data.Daemon);
                    }

                    await RefreshSecondaryBadgesAsync().ConfigureAwait(false);
                    await WarmTopLevelSnapshotsAsync().ConfigureAwait(false);
                }
                catch (OperationCanceledException) { }
                catch { }
            }

            _ = RefreshShellMetaAsync();

            var timer = new PeriodicTimer(TimeSpan.FromSeconds(15));
            _ = Task.Run(async () =>
            {
                var tickCount = 0;
                try
                {
                    while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
                    {
                        if (WindowMetricsStore.ShouldSuspendBackgroundPolling) continue;
                        tickCount++;
                        var statusRes = await CoreBridge.GetDaemonStatusAsync(ct).ConfigureAwait(false);
                        if (!ct.IsCancellationRequested && statusRes.IsOk && statusRes.Data is not null)
                        {
                            ApplyDaemonStatusIfChanged(statusRes.Data);
                        }

                        if (tickCount % 4 == 0)
                        {
                            await RefreshSecondaryBadgesAsync().ConfigureAwait(false);
                        }
                    }
                }
                catch (OperationCanceledException) { }
                catch { }
            }, ct);

            return () =>
            {
                cts.Cancel();
                timer.Dispose();
                cts.Dispose();
            };
        }, dataVersion);

        // 3b. 窗口持续最小化/隐藏 ≥ 10 秒后恢复可见时静默补查守护状态并刷新当前统计页（跳过 home / settings / notifications）
        UseEffect(() =>
        {
            var suspendedAtTick = 0L;
            var cts = new CancellationTokenSource();
            var ct = cts.Token;

            void OnWindowSuspensionChanged(bool suspended)
            {
                if (suspended)
                {
                    Interlocked.CompareExchange(ref suspendedAtTick, Math.Max(1L, Environment.TickCount64), 0L);
                    return;
                }

                var leftAt = Interlocked.Exchange(ref suspendedAtTick, 0L);
                if (leftAt <= 0 || Environment.TickCount64 - leftAt < ResumeRefreshThresholdMs)
                {
                    return;
                }

                _ = Task.Run(async () =>
                {
                    try
                    {
                        var statusRes = await CoreBridge.GetDaemonStatusAsync(ct).ConfigureAwait(false);
                        if (!ct.IsCancellationRequested && statusRes.IsOk && statusRes.Data is not null)
                        {
                            ApplyDaemonStatusIfChanged(statusRes.Data);
                        }
                    }
                    catch (OperationCanceledException) { }
                    catch { }
                }, ct);

                var route = currentRouteRef.Current;
                if (route is AppRoute.AppDetail)
                {
                    setDetailRefreshEpoch(Interlocked.Increment(ref _detailRefreshEpochCounter));
                    return;
                }

                if (route.IsTopLevel)
                {
                    var tag = route.ResolveNavTag();
                    if (tag is "screen" or "keyboard" or "reports" or "achievements")
                    {
                        var next = new Dictionary<string, int>(staleRefreshEpochsRef.Current, StringComparer.Ordinal);
                        next[tag] = next.TryGetValue(tag, out var cur) ? cur + 1 : 1;
                        staleRefreshEpochsRef.Current = next;
                        setStaleRefreshEpochs(next);
                    }
                }
            }

            WindowMetricsStore.WindowMinimizedOrHiddenChanged += OnWindowSuspensionChanged;
            return () =>
            {
                WindowMetricsStore.WindowMinimizedOrHiddenChanged -= OnWindowSuspensionChanged;
                cts.Cancel();
                cts.Dispose();
            };
        });

        // 4. 绑定 fluenttime://open/<route> 协议深链路由（冷启动 Reset，热唤醒压栈保留返回历史）
        UseEffect(() =>
        {
            void ParseDeepLinkAndNavigate(string rawRoute, bool isColdStart)
            {
                var trimmed = (rawRoute ?? string.Empty).Trim();
                var hashIdx = trimmed.IndexOf('#');
                if (hashIdx >= 0)
                {
                    trimmed = trimmed[..hashIdx];
                }

                var qIdx = trimmed.IndexOf('?');
                var rawPath = (qIdx >= 0 ? trimmed[..qIdx] : trimmed).Trim().Trim('/');
                var rawQuery = qIdx >= 0 && qIdx + 1 < trimmed.Length ? trimmed[(qIdx + 1)..] : string.Empty;
                var normalizedPath = string.IsNullOrEmpty(rawPath) ? "home" : rawPath.ToLowerInvariant();
                var query = ParseDeepLinkQuery(rawQuery);

                if (normalizedPath.StartsWith("app/", StringComparison.Ordinal)
                    || string.Equals(normalizedPath, "app", StringComparison.Ordinal))
                {
                    var idPart = normalizedPath.Length > 4 ? normalizedPath[4..].Trim('/') : string.Empty;
                    var mode = ResolveDeepLinkPeriodMode(query);
                    var anchor = ResolveDeepLinkDayAnchor(query);
                    if (long.TryParse(idPart, NumberStyles.Integer, CultureInfo.InvariantCulture, out var appId) && appId > 0)
                    {
                        if (isColdStart)
                        {
                            var parentScreen = new AppRoute.Screen(mode, anchor);
                            ResetToTopLevelCore(parentScreen);
                            nav.Navigate(new AppRoute.AppDetail(appId, mode, anchor, "屏幕使用"));
                        }
                        else
                        {
                            if (nav.CurrentRoute is AppRoute.AppDetail curDet
                                && curDet.AppId == appId
                                && string.Equals(curDet.Mode, mode, StringComparison.Ordinal)
                                && string.Equals(curDet.Anchor, anchor, StringComparison.Ordinal))
                            {
                                return;
                            }
                            var sourceLabel = ResolveCanonicalSourceLabel(nav.CurrentRoute);
                            PushRouteCore(new AppRoute.AppDetail(appId, mode, anchor, sourceLabel));
                        }
                    }
                    else
                    {
                        var fallbackScreen = new AppRoute.Screen(mode, anchor);
                        if (isColdStart) ResetToTopLevelCore(fallbackScreen);
                        else PushRouteCore(fallbackScreen);
                    }
                    return;
                }

                AppRoute target;
                string? targetSection = null;
                var targetNonce = 0;

                switch (normalizedPath)
                {
                    case "home":
                        target = new AppRoute.Home();
                        break;

                    case "screen":
                    {
                        var mode = ResolveDeepLinkPeriodMode(query);
                        var anchor = ResolveDeepLinkDayAnchor(query);
                        var q = ResolveDeepLinkTrimmedParam(query, "q");
                        var group = ResolveDeepLinkTrimmedParam(query, "group");
                        var groupByCategory = string.Equals(group, "category", StringComparison.OrdinalIgnoreCase);
                        target = new AppRoute.Screen(mode, anchor, q, groupByCategory);
                        break;
                    }

                    case "keyboard":
                    {
                        var mode = ResolveDeepLinkPeriodMode(query);
                        var anchor = ResolveDeepLinkDayAnchor(query);
                        target = new AppRoute.Keyboard(mode, anchor);
                        break;
                    }

                    case "reports":
                    case "report":
                    case "weekly":
                    case "report/weekly":
                    case "report/monthly":
                    case "report/yearly":
                    {
                        var defaultKind = normalizedPath switch
                        {
                            "report/monthly" => "month",
                            "report/yearly" => "year",
                            _ => "week"
                        };
                        var kind = ResolveDeepLinkReportKind(query, defaultKind);
                        var anchor = ResolveDeepLinkDayAnchor(query);
                        target = new AppRoute.Reports(kind, anchor);
                        break;
                    }

                    case "achievements":
                    case "milestones":
                        target = new AppRoute.Achievements();
                        break;

                    case "notifications":
                    {
                        targetSection = ResolveDeepLinkTrimmedParam(query, "section");
                        if (targetSection is not null)
                        {
                            targetNonce = ++highlightNonceRef.Current;
                            setHighlightNonce(targetNonce);
                        }
                        target = new AppRoute.Notifications(targetSection, targetNonce);
                        break;
                    }

                    case "settings":
                    {
                        targetSection = ResolveDeepLinkTrimmedParam(query, "section");
                        if (targetSection is not null)
                        {
                            targetNonce = ++highlightNonceRef.Current;
                            setHighlightNonce(targetNonce);
                        }
                        target = new AppRoute.Settings(targetSection, targetNonce);
                        break;
                    }

                    default:
                        target = new AppRoute.Home();
                        break;
                }

                if (isColdStart)
                {
                    ResetToTopLevelCore(target);
                    return;
                }

                if (!string.IsNullOrEmpty(targetSection) && AppRoute.IsSameTopLevel(nav.CurrentRoute, target))
                {
                    hasInPageAnchorRef.Current = true;
                    setInPageAnchor((nav.CurrentRoute.ResolveNavTag(), targetSection, targetNonce));
                    return;
                }

                var cur = nav.CurrentRoute;
                var curEffective = cur.IsTopLevel
                    && liveRouteByTagRef.Current.TryGetValue(cur.ResolveNavTag(), out var liveCur)
                    && AppRoute.IsSameTopLevel(cur, liveCur)
                        ? liveCur
                        : cur;

                if (Equals(curEffective, target))
                {
                    if (!nav.CanGoBack)
                    {
                        ResetToTopLevelCore(target);
                    }
                    return;
                }

                PushRouteCore(target);
            }

            SingleInstanceGuard.SetPageRouteHandler(ParseDeepLinkAndNavigate);
            return () => SingleInstanceGuard.SetPageRouteHandler(null);
        });

        // 5. 静态侧边栏结构（随界面语言同步更新，单色图标与 InfoBadge 由 NavIconDecorator 托管）
        var navMenuItems = UseMemo<NavigationViewItemData[]>(() =>
        [
            NavItem(L10n.T("主页"), tag: "home"),
            NavItemHeader(L10n.T("统计与洞察")),
            NavItem(L10n.T("屏幕使用"), tag: "screen"),
            NavItem(L10n.T("键盘与鼠标"), tag: "keyboard"),
            NavItem(L10n.T("周期报告"), tag: "reports"),
            NavItem(L10n.T("里程碑"), tag: "achievements"),
            NavItem(L10n.T("提醒与通知"), tag: "notifications"),
        ], languageMode);

        // 6. 顶部全局搜索框联想候选（页面 + 具体设置/提醒项 + 已知应用，最多 8 条）
        var suggestions = UseMemo(() =>
        {
            var q = searchText.Trim();
            if (string.IsNullOrEmpty(q))
            {
                return Array.Empty<string>();
            }

            var list = new List<string>(8);
            foreach (var entry in PageSearchEntries)
            {
                if (list.Count >= 8) break;
                var display = L10n.T(entry.Display);
                if (MatchesEntry(entry, display, q))
                {
                    list.Add(display);
                }
            }

            foreach (var entry in AnchorSearchEntries)
            {
                if (list.Count >= 8) break;
                var display = L10n.T(entry.Display);
                if (MatchesEntry(entry, display, q) && !list.Contains(display, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(display);
                }
            }

            foreach (var app in knownApps)
            {
                if (list.Count >= 8) break;
                if (app.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || app.ExeName.Contains(q, StringComparison.OrdinalIgnoreCase))
                {
                    if (!list.Contains(app.Name, StringComparer.OrdinalIgnoreCase))
                    {
                        list.Add(app.Name);
                    }
                }
            }

            return list.ToArray();
        }, searchText, knownApps, languageMode);

        var requestedTheme = themeMode switch
        {
            "light" => ElementTheme.Light,
            "dark" => ElementTheme.Dark,
            _ => ElementTheme.Default
        };

        var titleBarTheme = themeMode switch
        {
            "light" => WindowTitleBarTheme.Light,
            "dark" => WindowTitleBarTheme.Dark,
            _ => WindowTitleBarTheme.UseDefaultAppMode
        };

        var isDark = themeMode == "dark" || (themeMode == "system" && systemIsDark);

        void ResetToTopLevel(AppRoute target) => ResetToTopLevelCore(target);

        void NavigateToAnchor(AppRoute targetRoute, int nonce)
        {
            var section = targetRoute switch
            {
                AppRoute.Settings { TargetSection: { Length: > 0 } s } => s,
                AppRoute.Notifications { TargetSection: { Length: > 0 } n } => n,
                _ => null
            };

            if (!string.IsNullOrEmpty(section) && AppRoute.IsSameTopLevel(nav.CurrentRoute, targetRoute))
            {
                hasInPageAnchorRef.Current = true;
                setInPageAnchor((nav.CurrentRoute.ResolveNavTag(), section, nonce));
                return;
            }

            PushRouteCore(targetRoute);
        }

        void NavigateIfChanged(AppRoute target)
        {
            var cur = nav.CurrentRoute;
            var curEffective = cur.IsTopLevel
                && liveRouteByTagRef.Current.TryGetValue(cur.ResolveNavTag(), out var liveCur)
                && AppRoute.IsSameTopLevel(cur, liveCur)
                    ? liveCur
                    : cur;
            if (Equals(curEffective, target)) return;
            PushRouteCore(target);
        }

        void NavigateParameterized(AppRoute target) => PushRouteCore(target);

        void NotifyDataMutated() => setDataVersion(Interlocked.Increment(ref _dataVersionCounter));

        void ExecuteDaemonAction(Func<Task<CoreResult<DaemonStatusDto>>> action)
        {
            if (daemonBusy) return;
            setDaemonBusy(true);
            _ = Task.Run(async () =>
            {
                try
                {
                    var res = await action().ConfigureAwait(false);
                    if (res.IsOk && res.Data is not null)
                    {
                        ApplyDaemonStatusIfChanged(res.Data, force: true);
                        NotifyDataMutated();
                    }
                }
                catch { }
                finally
                {
                    setDaemonBusy(false);
                }
            });
        }

        void HandleSearchSubmit(string rawQuery)
        {
            var q = (rawQuery ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(q)) return;

            var nextNonce = highlightNonce + 1;

            // 1. 优先精确命中下拉候选（具体设置项 / 提醒项 / 页面）
            var exactAnchor = AnchorSearchEntries.FirstOrDefault(e =>
                L10n.T(e.Display).Equals(q, StringComparison.OrdinalIgnoreCase)
                || e.Display.Equals(q, StringComparison.OrdinalIgnoreCase));
            if (exactAnchor is not null)
            {
                setHighlightNonce(nextNonce);
                setSearchText(string.Empty);
                NavigateToAnchor(exactAnchor.BuildRoute(q, nextNonce), nextNonce);
                return;
            }

            var exactPage = PageSearchEntries.FirstOrDefault(e =>
                L10n.T(e.Display).Equals(q, StringComparison.OrdinalIgnoreCase)
                || e.Display.Equals(q, StringComparison.OrdinalIgnoreCase));
            if (exactPage is not null)
            {
                setSearchText(string.Empty);
                var pageRoute = exactPage.BuildRoute(q, nextNonce);
                if (pageRoute is AppRoute.Reports)
                {
                    routeNonceByTagRef.Current["reports"] = routeNonceByTagRef.Current.TryGetValue("reports", out var cur) ? cur + 1 : 1;
                }
                ResetToTopLevel(pageRoute);
                return;
            }

            // 2. 关键词命中具体设置项 / 提醒项（直达并滚动高亮）
            var keywordAnchor = AnchorSearchEntries.FirstOrDefault(e => MatchesEntry(e, L10n.T(e.Display), q));
            if (keywordAnchor is not null)
            {
                setHighlightNonce(nextNonce);
                setSearchText(string.Empty);
                NavigateToAnchor(keywordAnchor.BuildRoute(q, nextNonce), nextNonce);
                return;
            }

            // 3. 关键词命中页面
            var keywordPage = PageSearchEntries.FirstOrDefault(e => MatchesEntry(e, L10n.T(e.Display), q));
            if (keywordPage is not null)
            {
                setSearchText(string.Empty);
                var pageRoute = keywordPage.BuildRoute(q, nextNonce);
                if (pageRoute is AppRoute.Reports)
                {
                    routeNonceByTagRef.Current["reports"] = routeNonceByTagRef.Current.TryGetValue("reports", out var cur) ? cur + 1 : 1;
                }
                ResetToTopLevel(pageRoute);
                return;
            }

            // 4. 精确命中已知应用则直达应用详情，否则跳转屏幕使用页筛选
            var exactApp = knownApps.FirstOrDefault(a =>
                a.Name.Equals(q, StringComparison.OrdinalIgnoreCase)
                || a.ExeName.Equals(q, StringComparison.OrdinalIgnoreCase));

            if (exactApp is not null)
            {
                setSearchText(string.Empty);
                var canonicalSource = ResolveCanonicalSourceLabel(currentRoute);
                PushRouteCore(new AppRoute.AppDetail(
                    exactApp.AppId,
                    Mode: "day",
                    Anchor: null,
                    SourceLabel: canonicalSource));
                return;
            }

            setSearchText(q);
            NavigateParameterized(new AppRoute.Screen(Mode: "day", Anchor: null, SearchQuery: q));
        }

        var showSplash = splashVisible && !PageChrome.ShouldReduceMotion(reducedMotion);
        var mountShell = shellMounted || !showSplash;
        var reduceMotion = PageChrome.ShouldReduceMotion(reducedMotion);
        var activeSlotKey = currentRoute is AppRoute.AppDetail activeDetail
            ? $"detail:{activeDetail.AppId}"
            : $"top:{activeNavTag}";
        var shouldAnimateTransition = mountShell
            && lastTransitionSlotKeyRef.Current is not null
            && !string.Equals(lastTransitionSlotKeyRef.Current, activeSlotKey, StringComparison.Ordinal);
        var currentTransitionSeq = 0;
        if (mountShell)
        {
            if (lastRenderedRouteRef.Current is not null
                && !Equals(lastRenderedRouteRef.Current, currentRoute)
                && currentRoute.IsTopLevel)
            {
                BumpRouteNonce(activeNavTag);
            }
            lastRenderedRouteRef.Current = currentRoute;

            lastTransitionSlotKeyRef.Current = activeSlotKey;
            if (shouldAnimateTransition)
            {
                currentTransitionSeq = ++transitionSeqRef.Current;
            }
        }

        Element shellContent = Empty();
        if (mountShell)
        {
            // ── 顶部 48px Tall TitleBar（胶囊搜索宽度自适应且上限 480px，窄窗下不重叠且保留拖动区） ──
            var searchWidth = isWideTitle ? 460.0 : (isMediumTitle ? 300.0 : 196.0);

            var searchBox = (AutoSuggestBox(
                text: searchText,
                onTextChanged: setSearchText,
                onQuerySubmitted: HandleSearchSubmit) with
            {
                Suggestions = suggestions
            })
            .PlaceholderText(L10n.T("搜索应用、页面或设置..."))
            .QueryIcon(FluentSystemIcons.IconData(FluentSystemIcons.Search, size: 16))
            .SuggestionChosen(HandleSearchSubmit)
            .CornerRadius(16)
            .Width(searchWidth)
            .MaxWidth(480)
            .HAlign(HorizontalAlignment.Center)
            .VAlign(VerticalAlignment.Center)
            .AutomationName(L10n.T("搜索应用、页面或设置"))
            .Set(a =>
            {
                searchBoxRef.Current = a;
                AutoSuggestBoxHelper.SetKeepInteriorCornersSquare(a, false);
                var escState = SearchBoxEscStates.GetOrCreateValue(a);
                escState.ClearAndReturnFocus = () =>
                {
                    a.IsSuggestionListOpen = false;
                    a.Text = string.Empty;
                    setSearchText(string.Empty);
                    FocusContentArea();
                };
                if (!escState.Hooked)
                {
                    escState.Hooked = true;
                    a.PreviewKeyDown += OnSearchBoxPreviewKeyDown;
                }
            });

            var daemonBadge = BuildDaemonStatusFlyoutButton(
                daemonStatus,
                daemonBusy,
                showDaemonDetails,
                ToggleShowDaemonDetails,
                compactLabel: !isMediumTitle,
                daemonBtnRef,
                onPauseMinutes: mins => ExecuteDaemonAction(() => CoreBridge.PauseDaemonAsync(minutes: mins)),
                onPauseUntilTomorrow: () => ExecuteDaemonAction(() => CoreBridge.PauseDaemonAsync(null, untilTomorrow: true)),
                onResume: () => ExecuteDaemonAction(() => CoreBridge.ResumeDaemonAsync()),
                onLaunch: () => ExecuteDaemonAction(() => CoreBridge.LaunchDaemonAsync()),
                onOpenSettings: () =>
                {
                    try { daemonBtnRef.Current?.Flyout?.Hide(); } catch { }
                    ResetToTopLevel(new AppRoute.Settings());
                });

#if DEBUG
            var hidePreviewBadge = string.Equals(
                Environment.GetEnvironmentVariable("FLUENTTIME_HIDE_PREVIEW_BADGE"),
                "1",
                StringComparison.Ordinal);
#else
            const bool hidePreviewBadge = false;
#endif

            var titleBar = (TitleBar("FluentTime") with
            {
                Subtitle = AppDataPaths.IsIsolated && isMediumTitle && !hidePreviewBadge ? L10n.T("预览模式") : null,
                Content = searchBox,
                RightHeader = daemonBadge
            })
            .Tall()
            .PreferredTheme(titleBarTheme)
            .BackButtonVisible(nav.CanGoBack)
            .BackButtonEnabled(nav.CanGoBack)
            .BackRequested(() => GoBackSafely())
            .PaneToggleButtonVisible(true)
            .PaneToggleRequested(() => setPaneOpen(!paneOpen));

            if (!string.IsNullOrEmpty(TitleBarLogoUri))
            {
                titleBar = titleBar.Icon(TitleBarLogoUri);
            }

            // ── 统一强类型路由宿主：7 个顶层页按首次访问懒挂载并以原生 Visibility 保活（切页零 COM 重建、零模板重算，非激活页 ShouldUpdate 0ms 短路）；子钻取页 AppDetail 随用随毁 ──
            var mountedTags = mountedTopTagsRef.Current;
            var slotElements = new List<Element>(mountedTags.Count + 1);

            foreach (var tag in mountedTags)
            {
                var isSlotActive = currentRoute.IsTopLevel && string.Equals(activeNavTag, tag, StringComparison.Ordinal);
                var slotRoute = lastRouteByTagRef.Current.TryGetValue(tag, out var savedRoute)
                    ? savedRoute
                    : AppRoute.FromNavTag(tag);
                var routeNonce = routeNonceByTagRef.Current.TryGetValue(tag, out var rn) ? rn : 0;
                var refreshEpoch = staleRefreshEpochs.TryGetValue(tag, out var ep) ? ep : 0;

                Element slotPage = tag switch
                {
                    "home" => Component<HomePage, HomePageProps>(
                        new HomePageProps(
                            DataVersion: dataVersion,
                            IsDark: isDark,
                            OnOpenScreen: (mode, day) => NavigateParameterized(new AppRoute.Screen(mode ?? "day", day)),
                            OnOpenAppDetail: (appId, day) => PushRouteCore(new AppRoute.AppDetail(appId, "day", day, "主页")),
                            OnOpenKeyboard: () => NavigateIfChanged(new AppRoute.Keyboard()),
                            OnOpenReports: () => NavigateIfChanged(new AppRoute.Reports("week")),
                            OnOpenNotifications: () => NavigateIfChanged(new AppRoute.Notifications()),
                            OnOpenSettings: () => NavigateIfChanged(new AppRoute.Settings()),
                            OnDataMutated: NotifyDataMutated,
                            IsActive: isSlotActive,
                            RefreshEpoch: refreshEpoch)),

                    "screen" => BuildScreenPage(slotRoute as AppRoute.Screen ?? new AppRoute.Screen(), isSlotActive, routeNonce, refreshEpoch),

                    "keyboard" => BuildKeyboardPage(slotRoute as AppRoute.Keyboard ?? new AppRoute.Keyboard(), isSlotActive, routeNonce, refreshEpoch),

                    "reports" => BuildReportsPage(slotRoute as AppRoute.Reports ?? new AppRoute.Reports(), isSlotActive, routeNonce, refreshEpoch),

                    "achievements" => Component<AchievementsPage, AchievementsPageProps>(
                        new AchievementsPageProps(
                            DataVersion: dataVersion,
                            IsDark: isDark,
                            OnCelebrationsCleared: () => ApplyPendingCelebrationsIfChanged(Array.Empty<AchievementItemDto>()),
                            IsActive: isSlotActive,
                            PendingCelebrationCount: pendingCelebrations.Count,
                            RefreshEpoch: refreshEpoch)),

                    "notifications" => BuildNotificationsPage(slotRoute as AppRoute.Notifications ?? new AppRoute.Notifications(), isSlotActive, refreshEpoch),

                    "settings" => BuildSettingsPage(slotRoute as AppRoute.Settings ?? new AppRoute.Settings(), isSlotActive),

                    _ => Empty()
                };

                var transitionSeq = isSlotActive && shouldAnimateTransition ? currentTransitionSeq : 0;
                var slotVisible = isSlotActive;
                var skipMotion = reduceMotion;

                slotElements.Add(
                    Border(slotPage)
                        .HAlign(HorizontalAlignment.Stretch)
                        .VAlign(VerticalAlignment.Stretch)
                        .IsVisible(slotVisible)
                        .Set(b =>
                        {
                            if (!slotVisible || skipMotion)
                            {
                                if (transitionSeq > 0)
                                {
                                    TransitionTokens.GetOrCreateValue(b).LastPlayedTransitionSeq = transitionSeq;
                                }
                                ResetTransitionVisual(b);
                            }
                            else if (transitionSeq > 0)
                            {
                                // Reactor 局部子组件重渲会复用父级 _currentTree 并重跑脏路径祖先的 Setters：
                                // 用单调递增的 transitionSeq 保证每次真实切页仅触发一次入场动效，杜绝页内 setState 重放位移动画。
                                var holder = TransitionTokens.GetOrCreateValue(b);
                                if (holder.LastPlayedTransitionSeq != transitionSeq)
                                {
                                    holder.LastPlayedTransitionSeq = transitionSeq;
                                    StartTopEntranceAnimation(b);
                                }
                            }
                        })
                        .OnUnmount(ResetTransitionVisual)
                        .WithKey($"page-slot-{tag}"));
            }

            if (currentRoute is AppRoute.AppDetail detail)
            {
                var detailTransitionSeq = shouldAnimateTransition ? currentTransitionSeq : 0;
                var skipMotion = reduceMotion;

                slotElements.Add(
                    Border(
                        Component<AppDetailPage, AppDetailPageProps>(
                            new AppDetailPageProps(
                                DataVersion: dataVersion,
                                IsDark: isDark,
                                AppId: detail.AppId,
                                Mode: detail.Mode,
                                Anchor: detail.Anchor,
                                SourceLabel: detail.SourceLabel,
                                OnGoBack: () =>
                                {
                                    if (nav.CanGoBack) GoBackSafely();
                                    else
                                    {
                                        var fallbackTag = detail.ResolveNavTag();
                                        ResetToTopLevel(string.Equals(fallbackTag, "screen", StringComparison.Ordinal)
                                            ? new AppRoute.Screen(detail.Mode, detail.Anchor)
                                            : AppRoute.FromNavTag(fallbackTag));
                                    }
                                },
                                OnJumpToDay: (dayKey, detailMode, detailAnchor) =>
                                {
                                    if (nav.CurrentRoute is AppRoute.AppDetail curDetail)
                                    {
                                        var syncedDetail = curDetail with { Mode = detailMode, Anchor = detailAnchor };
                                        if (!Equals(curDetail, syncedDetail))
                                        {
                                            nav.Replace(syncedDetail);
                                        }
                                    }
                                    NavigateParameterized(new AppRoute.Screen("day", dayKey));
                                },
                                OnDataMutated: NotifyDataMutated,
                                RefreshEpoch: detailRefreshEpoch)))
                        .HAlign(HorizontalAlignment.Stretch)
                        .VAlign(VerticalAlignment.Stretch)
                        .Set(b =>
                        {
                            if (skipMotion)
                            {
                                if (detailTransitionSeq > 0)
                                {
                                    TransitionTokens.GetOrCreateValue(b).LastPlayedTransitionSeq = detailTransitionSeq;
                                }
                                ResetTransitionVisual(b);
                            }
                            else if (detailTransitionSeq > 0)
                            {
                                var holder = TransitionTokens.GetOrCreateValue(b);
                                if (holder.LastPlayedTransitionSeq != detailTransitionSeq)
                                {
                                    holder.LastPlayedTransitionSeq = detailTransitionSeq;
                                    StartDrillInAnimation(b);
                                }
                            }
                        })
                        .OnUnmount(ResetTransitionVisual)
                        .WithKey($"page-slot-detail-{detail.AppId}"));
            }

            Element BuildScreenPage(AppRoute.Screen s, bool isSlotActive, int routeNonce, int refreshEpoch) =>
                Component<ScreenTimePage, ScreenTimePageProps>(
                    new ScreenTimePageProps(
                        DataVersion: dataVersion,
                        IsDark: isDark,
                        Mode: s.Mode,
                        Anchor: s.Anchor,
                        SearchQuery: s.SearchQuery,
                        OnOpenAppDetail: (appId, mode, anchor) =>
                            PushRouteCore(new AppRoute.AppDetail(appId, mode, anchor, "屏幕使用")),
                        OnOpenReports: (kind, anchor) =>
                            NavigateParameterized(new AppRoute.Reports(kind, anchor)),
                        IsActive: isSlotActive,
                        RouteNonce: routeNonce,
                        RefreshEpoch: refreshEpoch,
                        GroupByCategory: s.GroupByCategory,
                        OnLiveStateChanged: live => liveRouteByTagRef.Current["screen"] = live,
                        OnRegisterScrollSaver: saver =>
                        {
                            if (saver is not null) scrollSaverByTagRef.Current["screen"] = saver;
                            else scrollSaverByTagRef.Current.Remove("screen");
                        },
                        OnDataMutated: NotifyDataMutated));

            Element BuildKeyboardPage(AppRoute.Keyboard kb, bool isSlotActive, int routeNonce, int refreshEpoch) =>
                Component<KeyboardPage, KeyboardPageProps>(
                    new KeyboardPageProps(
                        DataVersion: dataVersion,
                        IsDark: isDark,
                        Mode: kb.Mode,
                        Anchor: kb.Anchor,
                        OnOpenAppDetail: (appId, mode, anchor) =>
                            PushRouteCore(new AppRoute.AppDetail(appId, mode, anchor, "键盘与鼠标")),
                        IsActive: isSlotActive,
                        RouteNonce: routeNonce,
                        RefreshEpoch: refreshEpoch,
                        OnLiveStateChanged: live => liveRouteByTagRef.Current["keyboard"] = live,
                        OnRegisterScrollSaver: saver =>
                        {
                            if (saver is not null) scrollSaverByTagRef.Current["keyboard"] = saver;
                            else scrollSaverByTagRef.Current.Remove("keyboard");
                        }));

            Element BuildReportsPage(AppRoute.Reports rep, bool isSlotActive, int routeNonce, int refreshEpoch) =>
                Component<ReportsPage, ReportsPageProps>(
                    new ReportsPageProps(
                        DataVersion: dataVersion,
                        IsDark: isDark,
                        Kind: rep.Kind,
                        Anchor: rep.Anchor,
                        OnOpenAppDetail: (appId, mode, anchor) =>
                            PushRouteCore(new AppRoute.AppDetail(appId, mode, anchor, "周期报告")),
                        OnOpenDay: dayKey => NavigateParameterized(new AppRoute.Screen("day", dayKey)),
                        IsActive: isSlotActive,
                        RouteNonce: routeNonce,
                        RefreshEpoch: refreshEpoch,
                        OnLiveStateChanged: live => liveRouteByTagRef.Current["reports"] = live,
                        OnRegisterScrollSaver: saver =>
                        {
                            if (saver is not null) scrollSaverByTagRef.Current["reports"] = saver;
                            else scrollSaverByTagRef.Current.Remove("reports");
                        }));

            Element BuildNotificationsPage(AppRoute.Notifications notif, bool isSlotActive, int refreshEpoch) =>
                Component<NotificationsPage, NotificationsPageProps>(
                    new NotificationsPageProps(
                        DataVersion: dataVersion,
                        IsDark: isDark,
                        OnDataMutated: NotifyDataMutated,
                        OnOpenSettings: () => NavigateIfChanged(new AppRoute.Settings()),
                        OnOpenAppDetail: appId => PushRouteCore(new AppRoute.AppDetail(appId, "day", null, "提醒与通知")),
                        TargetSection: inPageAnchor is { NavTag: "notifications" } notifIpa && notifIpa.Nonce >= notif.HighlightNonce
                            ? notifIpa.Section
                            : notif.TargetSection,
                        HighlightNonce: inPageAnchor is { NavTag: "notifications" } notifIpa2 && notifIpa2.Nonce >= notif.HighlightNonce
                            ? notifIpa2.Nonce
                            : notif.HighlightNonce,
                        FallbackDaemon: daemonStatus,
                        IsActive: isSlotActive,
                        RefreshEpoch: refreshEpoch));

            Element BuildSettingsPage(AppRoute.Settings st, bool isSlotActive) =>
                Component<SettingsPage, SettingsPageProps>(
                    new SettingsPageProps(
                        DataVersion: dataVersion,
                        OnDataMutated: NotifyDataMutated,
                        TargetSection: inPageAnchor is { NavTag: "settings" } stIpa && stIpa.Nonce >= st.HighlightNonce
                            ? stIpa.Section
                            : st.TargetSection,
                        HighlightNonce: inPageAnchor is { NavTag: "settings" } stIpa2 && stIpa2.Nonce >= st.HighlightNonce
                            ? stIpa2.Nonce
                            : st.HighlightNonce,
                        IsDark: isDark,
                        IsActive: isSlotActive));

            var pageHost = Grid(
                    columns: [GridSize.Star()],
                    rows: [GridSize.Star()],
                    slotElements.ToArray())
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Stretch);

            Element celebrationBanner = Empty();
            if (pendingCelebrations.Count > 0 && currentRoute is not AppRoute.Achievements)
            {
                var first = pendingCelebrations[0];
                var msg = pendingCelebrations.Count == 1
                    ? $"{first.Name} — {first.Description}"
                    : L10n.F("已新达成「{0}」等 {1} 项里程碑", first.Name, pendingCelebrations.Count);

                celebrationBanner = (InfoBar(L10n.T("新达成里程碑"), msg) with
                {
                    IsOpen = true,
                    IsClosable = true,
                    Severity = InfoBarSeverity.Success,
                    ActionButtonContent = L10n.T("查看里程碑"),
                    OnActionButtonClick = () =>
                    {
                        ApplyPendingCelebrationsIfChanged(Array.Empty<AchievementItemDto>());
                        PageDataCache.ClearAchievementCelebrations();
                        _ = CoreBridge.ClearAchievementCelebrationsAsync();
                        ResetToTopLevel(new AppRoute.Achievements());
                    },
                    OnClosed = () =>
                    {
                        ApplyPendingCelebrationsIfChanged(Array.Empty<AchievementItemDto>());
                        PageDataCache.ClearAchievementCelebrations();
                        _ = CoreBridge.ClearAchievementCelebrationsAsync();
                    }
                })
                .Margin(24, 12, 24, 0)
                .WithKey("shell-celebration-banner");
            }

            var contentInner = Grid(
                    columns: [GridSize.Star()],
                    rows: [GridSize.Auto, GridSize.Star()],
                    celebrationBanner.Grid(row: 0),
                    pageHost.Grid(row: 1).WithKey("shell-page-host"))
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Stretch);

            var contentSurface = Border(contentInner)
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Stretch)
                .Set(b => contentSurfaceRef.Current = b);

            var transparentBrush = _transparentRootBrush ??= new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);

            // ── 左侧 NavigationView（单色官方矢量图标 + 动态 InfoBadge + 原生设置齿轮） ──
            var navView = (NavigationView(navMenuItems, contentSurface) with
            {
                SelectedTag = string.Equals(activeNavTag, "settings", StringComparison.Ordinal)
                    ? NavigationViewElement.SettingsTag
                    : activeNavTag,
                IsSettingsVisible = true,
                IsPaneToggleButtonVisible = false,
                IsTitleBarAutoPaddingEnabled = false,
                PaneDisplayMode = NavigationViewPaneDisplayMode.Auto,
                CompactModeThresholdWidth = 641,
                ExpandedModeThresholdWidth = 1008,
                CompactPaneLength = 48,
                OpenPaneLength = 236
            })
            .Resources(r =>
            {
                // 非高对比度下内容区背景与边框恒为透明静态画刷（ThemeRefs=0，避免页内重渲重刷 Resources）；
                // 高对比度模式下改用 ThemeRef 实时跟随系统高对比度配色方案切换。
                if (isHighContrast)
                {
                    r.Set("NavigationViewContentBackground", FluentThemeResources.NavContentBackground);
                }
                else
                {
                    r.Set("NavigationViewContentBackground", transparentBrush);
                }
                r.Set("NavigationViewContentGridBorderBrush", transparentBrush);
                r.Set("NavigationViewContentGridBorderThickness", new Thickness(0));
                r.Set("NavigationViewItemContentPresenterMargin", new Thickness(4, -2, 8, 0));
            })
            .BackButtonVisible(NavigationViewBackButtonVisible.Collapsed)
            .IsPaneOpen(paneOpen, setPaneOpen)
            .SelectedTagChanged(tag =>
            {
                if (string.IsNullOrEmpty(tag)) return;
                var normalizedTag = string.Equals(tag, NavigationViewElement.SettingsTag, StringComparison.Ordinal)
                    ? "settings"
                    : tag;
                if (string.Equals(nav.CurrentRoute.ResolveNavTag(), normalizedTag, StringComparison.Ordinal)) return;
                ResetToTopLevel(AppRoute.FromNavTag(normalizedTag));
            })
            .SettingsSelected(() =>
            {
                if (string.Equals(nav.CurrentRoute.ResolveNavTag(), "settings", StringComparison.Ordinal)) return;
                ResetToTopLevel(new AppRoute.Settings());
            })
            .ItemInvoked(tag =>
            {
                if (string.IsNullOrEmpty(tag)) return;
                var normalizedTag = string.Equals(tag, NavigationViewElement.SettingsTag, StringComparison.Ordinal)
                    ? "settings"
                    : tag;

                if (nav.CurrentRoute is AppRoute.AppDetail
                    && string.Equals(nav.CurrentRoute.ResolveNavTag(), normalizedTag, StringComparison.Ordinal)
                    && nav.CanGoBack
                    && nav.BackStack.Count > 0
                    && nav.BackStack[^1].IsTopLevel
                    && string.Equals(nav.BackStack[^1].ResolveNavTag(), normalizedTag, StringComparison.Ordinal))
                {
                    GoBackSafely();
                    return;
                }

                ResetToTopLevel(AppRoute.FromNavTag(normalizedTag));
            })
            .Set(nv =>
            {
                navViewRef.Current = nv;
                NavIconDecorator.Sync(
                    nv,
                    activeNavTag,
                    isDark,
                    isHighContrast,
                    approachingLimitCount,
                    pendingCelebrations.Count);
            });

            shellContent = Grid(
                    columns: [GridSize.Star()],
                    rows: [GridSize.Auto, GridSize.Star()],
                    titleBar.Grid(row: 0),
                    navView.Grid(row: 1))
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Stretch)
                .WithKey("main-shell-content");
        }

        Element toastOverlay = Empty();
        if (activeToast is { } toast)
        {
            var (glyph, glyphColor) = toast.Kind switch
            {
                ToastKind.Warning => (FluentSystemIcons.Warning, Theme.SystemCaution),
                ToastKind.Info => (FluentSystemIcons.Info, Theme.AccentText),
                _ => (FluentSystemIcons.CheckmarkCircle, Theme.SystemSuccess)
            };

            var pillItems = new List<Element>
            {
                FluentSystemIcons.Glyph(glyph, size: 16, foreground: glyphColor)
                    .VAlign(VerticalAlignment.Center),
                Body(toast.Message)
                    .Foreground(Theme.PrimaryText)
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .MaxWidth(420)
                    .VAlign(VerticalAlignment.Center)
            };

            if (!string.IsNullOrWhiteSpace(toast.ActionLabel) && toast.OnAction is not null)
            {
                var captured = toast;
                pillItems.Add(
                    Button(captured.ActionLabel, () =>
                    {
                        if (toastActionBusy) return;
                        setToastActionBusy(true);
                        ToastStore.Dismiss(captured.Id);
                        _ = Task.Run(async () =>
                        {
                            try
                            {
                                await captured.OnAction!().ConfigureAwait(false);
                            }
                            catch (Exception ex)
                            {
                                ToastStore.Show(L10n.F("操作失败：{0}", ex.Message), kind: ToastKind.Warning);
                            }
                            finally
                            {
                                setToastActionBusy(false);
                            }
                        });
                    })
                    .SubtleButton()
                    .Foreground(Theme.AccentText)
                    .CornerRadius(14)
                    .MinHeight(26)
                    .Padding(10, 2, 10, 2)
                    .IsEnabled(!toastActionBusy)
                    .AutomationName(captured.ActionLabel));
            }

            var dismissToastId = toast.Id;
            pillItems.Add(
                PageChrome.IconButton(
                    FluentSystemIcons.Dismiss,
                    () => ToastStore.Dismiss(dismissToastId),
                    iconSize: 12)
                    .SubtleButton()
                    .Size(24, 24)
                    .MinWidth(24)
                    .MinHeight(24)
                    .Padding(0)
                    .CornerRadius(12)
                    .VAlign(VerticalAlignment.Center)
                    .ToolTip(L10n.T("关闭提示"))
                    .AutomationName(L10n.T("关闭提示")));

            toastOverlay = Border(
                HStack(8, pillItems.ToArray()).VAlign(VerticalAlignment.Center))
                .MinHeight(36)
                .Padding(16, 4, 8, 4)
                .CornerRadius(18)
                .Background(FluentThemeResources.ElevatedSurface)
                .BorderBrush(FluentThemeResources.FlyoutStroke)
                .BorderThickness(isHighContrast ? 2 : 1)
                .HAlign(HorizontalAlignment.Center)
                .VAlign(VerticalAlignment.Bottom)
                .Margin(16, 0, 16, 24)
                .OnPointerEntered((_, _) => toastHoveredRef.Current = true)
                .OnPointerExited((_, _) => toastHoveredRef.Current = false)
                .OnGotFocus((_, _) => toastFocusedRef.Current = true)
                .OnLostFocus((_, _) => toastFocusedRef.Current = false)
                .Set(b =>
                {
                    b.BackgroundSizing = BackgroundSizing.InnerBorderEdge;
                    b.Shadow ??= new Microsoft.UI.Xaml.Media.ThemeShadow();
                    b.Translation = new System.Numerics.Vector3(0, 0, 32);
                    if (PageChrome.ShouldReduceMotion(reducedMotion))
                    {
                        b.Transitions = null;
                    }
                })
                .WithKey($"toast-{toast.Id}");
        }

        Element splashOverlay = showSplash
            ? Component<StartupSplashOverlay, StartupSplashProps>(
                new StartupSplashProps(
                    IsDark: isDark,
                    IsHighContrast: isHighContrast,
                    IsShellMounted: mountShell,
                    OnPrepareShell: () => setShellMounted(true),
                    OnBeginReveal: () => setShellRevealing(true),
                    OnCompleted: () =>
                    {
                        setShellRevealing(true);
                        setSplashVisible(false);
                    }))
                .WithKey("startup-splash-overlay")
            : Empty();

        var revealShellNow = shellRevealing || !showSplash;
        var shellHost = Border(shellContent)
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch)
            .IsHitTestVisible(revealShellNow)
            .Set(b =>
            {
                if (shellRevealSettledRef.Current)
                {
                    return;
                }

                try
                {
                    var holder = TransitionTokens.GetOrCreateValue(b);
                    if (!revealShellNow)
                    {
                        if (holder.IsDirty) return;
                        holder.CancelAll();
                        holder.IsDirty = true;
                        ElementCompositionPreview.SetIsTranslationEnabled(b, true);
                        var visual = ElementCompositionPreview.GetElementVisual(b);
                        visual.StopAnimation("Opacity");
                        visual.StopAnimation("Translation");
                        visual.Opacity = 0f;
                        visual.Properties.InsertVector3("Translation", new Vector3(0f, 8f, 0f));
                    }
                    else if (!shellRevealAnimatedRef.Current)
                    {
                        shellRevealAnimatedRef.Current = true;
                        holder.CancelAll();
                        if (reduceMotion)
                        {
                            holder.IsDirty = false;
                            CommitSteadyTransitionVisual(b);
                            shellRevealSettledRef.Current = true;
                            return;
                        }
                        var token = ++holder.Token;
                        holder.IsDirty = true;

                        ElementCompositionPreview.SetIsTranslationEnabled(b, true);
                        var visual = ElementCompositionPreview.GetElementVisual(b);
                        var compositor = visual.Compositor;
                        var easing = compositor.CreateCubicBezierEasingFunction(
                            new Vector2(0.10f, 0.90f),
                            new Vector2(0.20f, 1.00f));
                        var dur = TimeSpan.FromMilliseconds(240);

                        var opAnim = compositor.CreateScalarKeyFrameAnimation();
                        opAnim.InsertKeyFrame(0f, 0f);
                        opAnim.InsertKeyFrame(1f, 1f, easing);
                        opAnim.Duration = dur;

                        var trAnim = compositor.CreateVector3KeyFrameAnimation();
                        trAnim.InsertKeyFrame(0f, new Vector3(0f, 8f, 0f));
                        trAnim.InsertKeyFrame(1f, Vector3.Zero, easing);
                        trAnim.Duration = dur;

                        RunWithTransitionCleanup(
                            b,
                            holder,
                            token,
                            compositor,
                            dur,
                            () =>
                            {
                                visual.StartAnimation("Opacity", opAnim);
                                visual.StartAnimation("Translation", trAnim);
                            },
                            onSettled: () => shellRevealSettledRef.Current = true);
                    }
                }
                catch
                {
                    shellRevealSettledRef.Current = true;
                    ResetTransitionVisual(b);
                }
            })
            .OnUnmount(ResetTransitionVisual)
            .WithKey("main-shell-host");

        _ = appearanceVersion;
        _ = routeResetTick;
        var resolvedBackdrop = isHighContrast
            ? BackdropKind.None
            : BackdropPolicy.ResolveMode(backdropMode);

        // 启用 Mica/Acrylic 时使用静态透明画刷而非 ThemeRef，避免每次 MainShell 重渲对整窗根 Grid 执行 Style 清零双写
        var rootGrid = Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Star()],
                shellHost,
                toastOverlay,
                splashOverlay,
                Border(announce.Region).IsHitTestVisible(false))
            .Backdrop(resolvedBackdrop)
            .RequestedTheme(requestedTheme);

        return resolvedBackdrop == BackdropKind.None
            ? rootGrid.Background(FluentThemeResources.SolidBackground)
            : rootGrid.Background(_transparentRootBrush ??= new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent));
    }

    private static void StartTopEntranceAnimation(UIElement element)
    {
        try
        {
            var holder = TransitionTokens.GetOrCreateValue(element);
            holder.CancelAll();
            var token = ++holder.Token;
            holder.IsDirty = true;

            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            var visual = ElementCompositionPreview.GetElementVisual(element);

            visual.StopAnimation("Opacity");
            visual.StopAnimation("Translation");
            visual.StopAnimation("Scale");
            visual.StopAnimation("CenterPoint");
            visual.Scale = Vector3.One;

            // Reactor ApplySetters 早于 ApplyModifiers.IsVisible：
            // 先在 Opacity=0（DWM 直接裁剪，零离屏 RenderTarget）下停驻起点，
            // 通过 UI DispatcherQueue 延后到本帧 Reconcile 与初次布局提交后再播纯 GPU 位移，
            // 避免订阅线程级全局 LayoutUpdated 导致无关布局事件提前抢跑，播完后立即归位并解除接管层。
            visual.Opacity = 0f;
            visual.Properties.InsertVector3("Translation", new Vector3(0f, EntranceOffsetY, 0f));

            void BeginSlide()
            {
                holder.CancelPending = null;
                if (holder.Token != token || element.Visibility != Visibility.Visible) return;
                try
                {
                    var v = ElementCompositionPreview.GetElementVisual(element);
                    var compositor = v.Compositor;

                    v.Opacity = 1f;

                    var decelerate = compositor.CreateCubicBezierEasingFunction(
                        new Vector2(0.1f, 0.9f),
                        new Vector2(0.2f, 1.0f));

                    var translateAnim = compositor.CreateVector3KeyFrameAnimation();
                    translateAnim.InsertKeyFrame(0f, new Vector3(0f, EntranceOffsetY, 0f));
                    translateAnim.InsertKeyFrame(1f, Vector3.Zero, decelerate);
                    translateAnim.Duration = EntranceSlideDuration;

                    RunWithTransitionCleanup(
                        element,
                        holder,
                        token,
                        compositor,
                        EntranceSlideDuration,
                        () => v.StartAnimation("Translation", translateAnim));
                }
                catch
                {
                    ResetTransitionVisual(element);
                }
            }

            if (element.DispatcherQueue is { } dq)
            {
                if (!dq.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Normal, BeginSlide))
                {
                    BeginSlide();
                }
            }
            else
            {
                BeginSlide();
            }
        }
        catch
        {
            ResetTransitionVisual(element);
        }
    }

    private static void StartDrillInAnimation(UIElement element)
    {
        try
        {
            var holder = TransitionTokens.GetOrCreateValue(element);
            holder.CancelAll();
            var token = ++holder.Token;
            holder.IsDirty = true;

            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            var visual = ElementCompositionPreview.GetElementVisual(element);
            var compositor = visual.Compositor;

            visual.StopAnimation("Opacity");
            visual.StopAnimation("Translation");
            visual.StopAnimation("Scale");
            visual.StopAnimation("CenterPoint");
            visual.Properties.InsertVector3("Translation", Vector3.Zero);

            var centerExpr = compositor.CreateExpressionAnimation("Vector3(target.Size.X / 2, target.Size.Y / 2, 0)");
            centerExpr.SetReferenceParameter("target", visual);
            visual.StartAnimation("CenterPoint", centerExpr);

            var scaleEasing = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.1f, 0.9f),
                new Vector2(0.2f, 1.0f));
            var opacityEasing = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.17f, 0.17f),
                new Vector2(0.0f, 1.0f));

            var startScale = new Vector3(DrillInStartScale, DrillInStartScale, 1f);
            visual.Scale = startScale;
            visual.Opacity = 0f;

            var scaleAnim = compositor.CreateVector3KeyFrameAnimation();
            scaleAnim.InsertKeyFrame(0f, startScale);
            scaleAnim.InsertKeyFrame(1f, Vector3.One, scaleEasing);
            scaleAnim.Duration = DrillInScaleDuration;

            var opacityAnim = compositor.CreateScalarKeyFrameAnimation();
            opacityAnim.InsertKeyFrame(0f, 0f);
            opacityAnim.InsertKeyFrame(1f, 1f, opacityEasing);
            opacityAnim.Duration = DrillInOpacityDuration;

            RunWithTransitionCleanup(
                element,
                holder,
                token,
                compositor,
                DrillInScaleDuration,
                () =>
                {
                    visual.StartAnimation("Scale", scaleAnim);
                    visual.StartAnimation("Opacity", opacityAnim);
                });
        }
        catch
        {
            ResetTransitionVisual(element);
        }
    }

    private static void RunWithTransitionCleanup(
        UIElement element,
        TransitionTokenHolder holder,
        int token,
        Compositor compositor,
        TimeSpan duration,
        Action startAnimations,
        Action? onSettled = null)
    {
        var dispatcher = element.DispatcherQueue;
        var elementRef = new WeakReference<UIElement>(element);

        void FinishOnUiThread()
        {
            if (holder.Token != token) return;
            holder.CancelAll();
            holder.IsDirty = false;
            if (elementRef.TryGetTarget(out var live))
            {
                CommitSteadyTransitionVisual(live);
            }
            onSettled?.Invoke();
        }

        void DispatchFinish()
        {
            if (dispatcher is { HasThreadAccess: false })
            {
                dispatcher.TryEnqueue(FinishOnUiThread);
            }
            else
            {
                FinishOnUiThread();
            }
        }

        CompositionScopedBatch? batch = null;
        var batchEnded = false;
        try
        {
            batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            Windows.Foundation.TypedEventHandler<object, CompositionBatchCompletedEventArgs> completedHandler =
                (_, _) => DispatchFinish();
            holder.ActiveBatch = batch;
            holder.BatchHandler = completedHandler;
            batch.Completed += completedHandler;

            if (dispatcher is not null)
            {
                var watchdog = dispatcher.CreateTimer();
                watchdog.IsRepeating = false;
                watchdog.Interval = duration + TimeSpan.FromMilliseconds(180);
                Windows.Foundation.TypedEventHandler<Microsoft.UI.Dispatching.DispatcherQueueTimer, object> watchdogHandler =
                    (_, _) => FinishOnUiThread();
                holder.CleanupTimer = watchdog;
                holder.CleanupTimerHandler = watchdogHandler;
                watchdog.Tick += watchdogHandler;
                watchdog.Start();
            }

            startAnimations();
            batch.End();
            batchEnded = true;
        }
        catch
        {
            if (batch is not null && !batchEnded)
            {
                try { batch.End(); } catch { }
            }
            FinishOnUiThread();
        }
    }

    private static void CommitSteadyTransitionVisual(UIElement element)
    {
        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(element);
            visual.StopAnimation("Opacity");
            visual.StopAnimation("Translation");
            visual.StopAnimation("Scale");
            visual.StopAnimation("CenterPoint");
            visual.Opacity = 1f;
            visual.Scale = Vector3.One;
            visual.Properties.InsertVector3("Translation", Vector3.Zero);
            ElementCompositionPreview.SetIsTranslationEnabled(element, false);
        }
        catch
        {
        }
    }

    private static void ResetTransitionVisual(UIElement element)
    {
        try
        {
            if (!TransitionTokens.TryGetValue(element, out var holder) || !holder.IsDirty)
            {
                return;
            }

            holder.Token++;
            holder.CancelAll();
            holder.IsDirty = false;
            CommitSteadyTransitionVisual(element);
        }
        catch
        {
        }
    }

    private static bool AreDaemonStatusUiEqual(DaemonStatusDto? a, DaemonStatusDto? b, bool includeFlushDetail)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a is null || b is null) return false;
        if (a.Running != b.Running
            || a.Paused != b.Paused
            || a.Pid != b.Pid
            || !string.Equals(a.PauseStatusText, b.PauseStatusText, StringComparison.Ordinal))
        {
            return false;
        }
        return !includeFlushDetail || string.Equals(a.LastFlushLabel, b.LastFlushLabel, StringComparison.Ordinal);
    }

    private static bool AreCelebrationsEqual(IReadOnlyList<AchievementItemDto> a, IReadOnlyList<AchievementItemDto> b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a.Count != b.Count) return false;
        for (var i = 0; i < a.Count; i++)
        {
            if (!string.Equals(a[i].Id, b[i].Id, StringComparison.Ordinal)
                || !string.Equals(a[i].Name, b[i].Name, StringComparison.Ordinal)
                || !string.Equals(a[i].Description, b[i].Description, StringComparison.Ordinal))
            {
                return false;
            }
        }
        return true;
    }

    private static Dictionary<string, string> ParseDeepLinkQuery(string rawQuery)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(rawQuery)) return result;

        var pairs = rawQuery.Split('&', StringSplitOptions.RemoveEmptyEntries);
        foreach (var pair in pairs)
        {
            var eqIdx = pair.IndexOf('=');
            string rawKey;
            string rawVal;
            if (eqIdx >= 0)
            {
                rawKey = pair[..eqIdx];
                rawVal = eqIdx + 1 < pair.Length ? pair[(eqIdx + 1)..] : string.Empty;
            }
            else
            {
                rawKey = pair;
                rawVal = string.Empty;
            }

            var key = UnescapeDeepLinkQueryPart(rawKey).Trim();
            if (string.IsNullOrEmpty(key)) continue;
            result[key] = UnescapeDeepLinkQueryPart(rawVal);
        }

        return result;
    }

    private static string UnescapeDeepLinkQueryPart(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        var normalized = raw.IndexOf('+') >= 0 ? raw.Replace('+', ' ') : raw;
        try
        {
            return Uri.UnescapeDataString(normalized);
        }
        catch
        {
            return normalized;
        }
    }

    private static string ResolveDeepLinkPeriodMode(Dictionary<string, string> query)
    {
        if (query.TryGetValue("mode", out var rawMode) && !string.IsNullOrWhiteSpace(rawMode))
        {
            var m = rawMode.Trim();
            if (string.Equals(m, "week", StringComparison.OrdinalIgnoreCase)) return "week";
            if (string.Equals(m, "month", StringComparison.OrdinalIgnoreCase)) return "month";
        }
        return "day";
    }

    private static string ResolveDeepLinkReportKind(Dictionary<string, string> query, string defaultKind = "week")
    {
        if (query.TryGetValue("kind", out var rawKind) && !string.IsNullOrWhiteSpace(rawKind))
        {
            var k = rawKind.Trim();
            if (string.Equals(k, "week", StringComparison.OrdinalIgnoreCase)) return "week";
            if (string.Equals(k, "month", StringComparison.OrdinalIgnoreCase)) return "month";
            if (string.Equals(k, "year", StringComparison.OrdinalIgnoreCase)) return "year";
        }
        return defaultKind;
    }

    private static string? ResolveDeepLinkDayAnchor(Dictionary<string, string> query)
    {
        if (query.TryGetValue("day", out var rawDay) && TryNormalizeIsoDay(rawDay, out var validDay))
        {
            return validDay;
        }
        if (query.TryGetValue("anchor", out var rawAnchor) && TryNormalizeIsoDay(rawAnchor, out var validAnchor))
        {
            return validAnchor;
        }
        return null;
    }

    private static bool TryNormalizeIsoDay(string? raw, out string normalized)
    {
        if (!string.IsNullOrWhiteSpace(raw))
        {
            var candidate = raw.Trim();
            if (DateOnly.TryParseExact(candidate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            {
                normalized = candidate;
                return true;
            }
        }
        normalized = string.Empty;
        return false;
    }

    private static string? ResolveDeepLinkTrimmedParam(Dictionary<string, string> query, string key)
    {
        return query.TryGetValue(key, out var raw) && !string.IsNullOrWhiteSpace(raw)
            ? raw.Trim()
            : null;
    }

    private static bool MatchesEntry(SearchEntry entry, string localizedDisplay, string query)
    {
        if (localizedDisplay.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        if (entry.Display.Contains(query, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var kw in entry.Keywords)
        {
            if (kw.Contains(query, StringComparison.OrdinalIgnoreCase)
                || query.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static Element BuildDaemonStatusFlyoutButton(
        DaemonStatusDto? status,
        bool busy,
        bool showDetails,
        Action<bool> setShowDetails,
        bool compactLabel,
        Ref<DropDownButton?> btnRef,
        Action<uint> onPauseMinutes,
        Action onPauseUntilTomorrow,
        Action onResume,
        Action onLaunch,
        Action onOpenSettings)
    {
        ThemeRef dotColor;
        string label;
        string headline;
        string summaryLine;
        string? techDetail = null;

        if (status is null)
        {
            dotColor = Theme.SystemNeutral;
            label = L10n.T("检测中");
            headline = L10n.T("正在检测后台记录");
            summaryLine = L10n.T("等待后台响应…");
        }
        else if (!status.Running)
        {
            dotColor = Theme.SystemNeutral;
            label = L10n.T("未记录");
            headline = L10n.T("后台记录未运行");
            summaryLine = L10n.T("启动后台记录后自动统计本机活跃时长");
        }
        else if (status.Paused)
        {
            dotColor = Theme.SystemCaution;
            label = L10n.T("已暂停");
            headline = L10n.T("后台记录已暂停");
            summaryLine = string.IsNullOrWhiteSpace(status.PauseStatusText)
                ? L10n.T("暂停期间不记录活跃时长与提醒")
                : status.PauseStatusText;
            var flushText = string.IsNullOrWhiteSpace(status.LastFlushLabel) ? L10n.T("刚刚") : status.LastFlushLabel;
            techDetail = L10n.F("PID {0} · 上次落盘：{1}", status.Pid, flushText);
        }
        else
        {
            dotColor = Theme.SystemSuccess;
            label = L10n.T("记录中");
            headline = L10n.T("后台记录运行中");
            summaryLine = L10n.T("仅计数与时长，数据保存在本机");
            var flushText = string.IsNullOrWhiteSpace(status.LastFlushLabel) ? L10n.T("刚刚") : status.LastFlushLabel;
            techDetail = L10n.F("PID {0} · 上次落盘：{1}", status.Pid, flushText);
        }

        var flyoutItems = new List<Element>
        {
            HStack(8,
                Border(Empty())
                    .Size(8, 8)
                    .CornerRadius(4)
                    .Background(dotColor)
                    .VAlign(VerticalAlignment.Center),
                VStack(2,
                    BodyStrong(headline).Foreground(Theme.PrimaryText),
                    Caption(summaryLine)
                        .Foreground(Theme.SecondaryText)
                        .TextWrapping(TextWrapping.WrapWholeWords)
                )
            ).WithKey("fly-hdr")
        };

        if (techDetail is not null)
        {
            flyoutItems.Add(
                VStack(4,
                    PageChrome.GlyphTextButton(
                        showDetails ? FluentSystemIcons.ChevronUp : FluentSystemIcons.ChevronDown,
                        showDetails ? L10n.T("收起详情") : L10n.T("查看详情"),
                        () => setShowDetails(!showDetails),
                        iconSize: 12,
                        fontSize: 12,
                        spacing: 4,
                        trailingGlyph: true)
                        .SubtleButton()
                        .Foreground(Theme.SecondaryText)
                        .Padding(6, 2, 6, 2)
                        .HAlign(HorizontalAlignment.Left)
                        .AutomationName(showDetails ? L10n.T("收起后台记录详情") : L10n.T("查看后台记录详情")),
                    showDetails
                        ? Caption(techDetail)
                            .Foreground(Theme.TertiaryText)
                            .Margin(6, 0, 0, 0)
                        : Empty()
                ).WithKey("fly-detail"));
        }

        flyoutItems.Add(Border(Empty())
            .Height(1)
            .Background(FluentThemeResources.CardStroke)
            .Margin(0, 4, 0, 4)
            .WithKey("fly-sep-1"));

        if (status is null || !status.Running)
        {
            flyoutItems.Add(
                PageChrome.GlyphTextButton(
                    FluentSystemIcons.Play,
                    busy ? L10n.T("正在启动…") : L10n.T("立即启动后台记录"),
                    onLaunch,
                    iconSize: 14,
                    fontSize: 14,
                    spacing: 8)
                .AccentButton()
                .IsEnabled(!busy)
                .HAlign(HorizontalAlignment.Stretch)
                .HorizontalContentAlignment(HorizontalAlignment.Center)
                .AutomationName(L10n.T("立即启动后台记录"))
                .WithKey("fly-launch"));
        }
        else if (status.Paused)
        {
            flyoutItems.Add(
                PageChrome.GlyphTextButton(
                    FluentSystemIcons.Play,
                    busy ? L10n.T("正在恢复…") : L10n.T("立即恢复记录"),
                    onResume,
                    iconSize: 14,
                    fontSize: 14,
                    spacing: 8)
                .AccentButton()
                .IsEnabled(!busy)
                .HAlign(HorizontalAlignment.Stretch)
                .HorizontalContentAlignment(HorizontalAlignment.Center)
                .AutomationName(L10n.T("立即恢复后台记录"))
                .WithKey("fly-resume"));
        }
        else
        {
            flyoutItems.Add(
                Caption(L10n.T("快速暂停记录"))
                    .Foreground(Theme.SecondaryText)
                    .WithKey("fly-pause-lbl"));

            flyoutItems.Add(
                (Grid(
                    columns: [GridSize.Star(), GridSize.Star(), GridSize.Star()],
                    rows: [GridSize.Auto],
                    Button(L10n.T("30 分钟"), () => onPauseMinutes(30))
                        .IsEnabled(!busy)
                        .HAlign(HorizontalAlignment.Stretch)
                        .AutomationName(L10n.T("暂停后台记录 30 分钟"))
                        .Grid(column: 0),
                    Button(L10n.T("1 小时"), () => onPauseMinutes(60))
                        .IsEnabled(!busy)
                        .HAlign(HorizontalAlignment.Stretch)
                        .AutomationName(L10n.T("暂停后台记录 1 小时"))
                        .Grid(column: 1),
                    Button(L10n.T("至明天"), onPauseUntilTomorrow)
                        .IsEnabled(!busy)
                        .HAlign(HorizontalAlignment.Stretch)
                        .AutomationName(L10n.T("暂停后台记录至明天"))
                        .Grid(column: 2)) with
                {
                    ColumnSpacing = 8
                })
                .WithKey("fly-pause-grid"));
        }

        flyoutItems.Add(Border(Empty())
            .Height(1)
            .Background(FluentThemeResources.CardStroke)
            .Margin(0, 4, 0, 4)
            .WithKey("fly-sep-2"));

        flyoutItems.Add(
            Button(
                (Grid(
                    columns: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                    rows: [GridSize.Auto],
                    FluentSystemIcons.Glyph(FluentSystemIcons.Settings, size: 16, foreground: Theme.SecondaryText)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(column: 0),
                    Body(L10n.T("管理后台记录与隐私设置"))
                        .Foreground(Theme.PrimaryText)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(column: 1),
                    FluentSystemIcons.Glyph(FluentSystemIcons.ChevronRight, size: 12, foreground: Theme.TertiaryText)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(column: 2)) with
                {
                    ColumnSpacing = 8
                }),
                onOpenSettings)
            .SubtleButton()
            .HAlign(HorizontalAlignment.Stretch)
            .HorizontalContentAlignment(HorizontalAlignment.Stretch)
            .Padding(8, 6, 8, 6)
            .AutomationName(L10n.T("管理后台记录与隐私设置"))
            .WithKey("fly-settings"));

        var flyoutBody = VStack(8, flyoutItems.ToArray())
            .Width(272)
            .Padding(4);

        var dotEl = Border(Empty())
            .Size(8, 8)
            .CornerRadius(4)
            .Background(dotColor)
            .VAlign(VerticalAlignment.Center);

        Element badgeContent = compactLabel
            ? dotEl
            : HStack(8,
                dotEl,
                Caption(label)
                    .Foreground(Theme.PrimaryText)
                    .VAlign(VerticalAlignment.Center)
            ).VAlign(VerticalAlignment.Center);

        return DropDownButton(badgeContent)
            .WithFlyout(ContentFlyout(flyoutBody, FlyoutPlacementMode.BottomEdgeAlignedRight))
            .Set(ddb => btnRef.Current = ddb)
            .Resources(r => r
                .Set("ButtonBackground", FluentThemeResources.SubtleTransparent)
                .Set("ButtonBackgroundPointerOver", FluentThemeResources.SubtleHover)
                .Set("ButtonBackgroundPressed", FluentThemeResources.SubtlePressed)
                .Set("ButtonBackgroundDisabled", FluentThemeResources.SubtleTransparent)
                .Set("ButtonBorderBrush", FluentThemeResources.SubtleTransparent)
                .Set("ButtonBorderBrushPointerOver", FluentThemeResources.SubtleTransparent)
                .Set("ButtonBorderBrushPressed", FluentThemeResources.SubtleTransparent)
                .Set("ButtonBorderBrushDisabled", FluentThemeResources.SubtleTransparent))
            .MinHeight(32)
            .Padding(compactLabel ? 8 : 10, 4, compactLabel ? 8 : 10, 4)
            .CornerRadius(4)
            .Margin(0, 0, 8, 0)
            .VAlign(VerticalAlignment.Center)
            .ToolTip(L10n.F("{0} · 点击展开快捷控制", headline))
            .AutomationName(L10n.F("后台记录状态：{0}", label));
    }
}
