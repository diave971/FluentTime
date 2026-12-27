using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Navigation;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using FluentTime.App.Components.Achievements;
using FluentTime.App.Components.Home;
using FluentTime.App.Components.Keyboard;
using FluentTime.App.Components.Notifications;
using FluentTime.App.Components.Reports;
using FluentTime.App.Components.Screen;
using FluentTime.App.Components.Settings;
using FluentTime.App.Interop;
using FluentTime.App.Navigation;
using FluentTime.App.Platform;
using FluentTime.App.State;
using FluentTime.App.Styling;
using static Microsoft.UI.Reactor.Factories;

namespace FluentTime.App.Components;

internal sealed class MainShell : Component
{
    private sealed record SearchEntry(string Display, string[] Keywords, Func<string, int, AppRoute> BuildRoute);

    // 统一搜索索引：页面入口 + 具体设置项 / 提醒项（支持滚动到位并短暂高亮，沿用全部既有关键词）
    private static readonly SearchEntry[] AnchorSearchEntries =
    [
        // 设置项定位
        new("设置 · 应用主题", ["主题", "深色", "浅色", "外观", "theme"], (_, n) => new AppRoute.Settings("theme", n)),
        new("设置 · 窗口背景材质", ["材质", "窗口背景", "背景材质", "mica", "mica alt", "acrylic", "亚克力", "纯色", "无材质", "backdrop"], (_, n) => new AppRoute.Settings("backdrop", n)),
        new("设置 · 主题色", ["主题色", "强调色", "颜色", "配色", "取色", "accent", "color"], (_, n) => new AppRoute.Settings("accent", n)),
        new("设置 · 开机自动启动", ["自启", "开机", "启动"], (_, n) => new AppRoute.Settings("autostart", n)),
        new("设置 · 后台记录", ["后台记录", "后台", "暂停", "守护", "daemon"], (_, n) => new AppRoute.Settings("daemon", n)),
        new("设置 · 统计与提醒时区", ["时区", "timezone", "utc"], (_, n) => new AppRoute.Settings("tz", n)),
        new("设置 · 逻辑日切换起点", ["逻辑日", "起始时间", "分界", "daystart"], (_, n) => new AppRoute.Settings("daystart", n)),
        new("设置 · 离开空闲判定", ["空闲", "离开", "idle"], (_, n) => new AppRoute.Settings("idle", n)),
        new("设置 · 应用统计过滤模式", ["排除", "白名单", "过滤", "名单", "filter"], (_, n) => new AppRoute.Settings("filter", n)),
        new("设置 · 本地存储", ["本地存储", "数据目录", "日志", "数据库"], (_, n) => new AppRoute.Settings("storage", n)),
        new("设置 · 导出全部数据", ["导出", "csv", "json", "export"], (_, n) => new AppRoute.Settings("export", n)),
        new("设置 · 清除全部记录", ["清除", "删除", "隐私", "privacy"], (_, n) => new AppRoute.Settings("clear", n)),
        new("设置 · 关于", ["关于", "开源", "许可", "about"], (_, n) => new AppRoute.Settings("about", n)),
        // 提醒项定位
        new("提醒与通知 · 久坐提醒", ["久坐", "起身", "sedentary"], (_, n) => new AppRoute.Notifications("sedentary", n)),
        new("提醒与通知 · 护眼 20-20-20", ["护眼", "远眺", "eye"], (_, n) => new AppRoute.Notifications("eye", n)),
        new("提醒与通知 · 深夜使用提醒", ["深夜", "熬夜", "late"], (_, n) => new AppRoute.Notifications("late", n)),
        new("提醒与通知 · 早安概览", ["早安", "morning"], (_, n) => new AppRoute.Notifications("morning", n)),
        new("提醒与通知 · 收工总结", ["收工", "总结", "wrap"], (_, n) => new AppRoute.Notifications("wrap", n)),
        new("提醒与通知 · 里程碑达成通知", ["里程碑通知"], (_, n) => new AppRoute.Notifications("milestone", n)),
        new("提醒与通知 · 固定安静时段", ["免打扰", "安静", "勿扰", "dnd", "quiet"], (_, n) => new AppRoute.Notifications("quiet", n)),
        new("提醒与通知 · 应用每日限额", ["限额", "额度", "上限", "limit"], (_, n) => new AppRoute.Notifications("limits", n)),
    ];

    private static readonly SearchEntry[] PageSearchEntries =
    [
        new("主页", ["主页", "home"], (_, _) => new AppRoute.Home()),
        new("屏幕使用", ["屏幕使用", "screen"], (_, _) => new AppRoute.Screen()),
        new("键盘与鼠标", ["键盘与鼠标", "键盘", "鼠标", "keyboard"], (_, _) => new AppRoute.Keyboard()),
        new("周期报告", ["周期报告", "报告", "周报", "月报", "年报", "年度", "分享", "脱敏", "report", "weekly", "monthly", "yearly"], (q, _) =>
        {
            var kind = q.Contains("年", StringComparison.OrdinalIgnoreCase) || q.Contains("year", StringComparison.OrdinalIgnoreCase) ? "year"
                : q.Contains("月", StringComparison.OrdinalIgnoreCase) || q.Contains("month", StringComparison.OrdinalIgnoreCase) ? "month"
                : "week";
            return new AppRoute.Reports(kind);
        }),
        new("里程碑", ["里程碑", "成就", "徽章", "解锁", "achievements", "milestones"], (_, _) => new AppRoute.Achievements()),
        new("提醒与通知", ["提醒与通知", "通知", "提醒", "notifications", "reminder"], (_, _) => new AppRoute.Notifications()),
        new("设置", ["设置", "settings"], (_, _) => new AppRoute.Settings()),
    ];

    private static readonly string? TitleBarLogoUri = ResolveTitleBarLogoUri();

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

    public override Element Render()
    {
        // 所有 Hooks 严格位于顶部无条件调用
        var nav = UseNavigation<AppRoute>(new AppRoute.Home());
        var (themeMode, setThemeMode) = UseState(AppThemeStore.ThemeMode, threadSafe: true);
        var (backdropMode, setBackdropMode) = UseState(AppThemeStore.BackdropMode, threadSafe: true);
        var (appearanceVersion, setAppearanceVersion) = UseState(AppThemeStore.AppearanceRevision, threadSafe: true);
        var (dataVersion, setDataVersion) = UseState(0, threadSafe: true);
        var (paneOpen, setPaneOpen) = UseState(true);
        var (searchText, setSearchText) = UseState(string.Empty);
        var (highlightNonce, setHighlightNonce) = UseState(0);
        var (knownApps, setKnownApps) = UseState<IReadOnlyList<KnownAppDto>>(Array.Empty<KnownAppDto>(), threadSafe: true);
        var (daemonStatus, setDaemonStatus) = UseState<DaemonStatusDto?>(null, threadSafe: true);
        var (daemonBusy, setDaemonBusy) = UseState(false, threadSafe: true);
        var (showDaemonDetails, setShowDaemonDetails) = UseState(false);
        var (approachingLimitCount, setApproachingLimitCount) = UseState(0, threadSafe: true);
        var (pendingCelebrations, setPendingCelebrations) = UseState<IReadOnlyList<AchievementItemDto>>(Array.Empty<AchievementItemDto>(), threadSafe: true);
        var (activeToast, setActiveToast) = UseState<ToastMessage?>(ToastStore.Current, threadSafe: true);
        var (toastActionBusy, setToastActionBusy) = UseState(false, threadSafe: true);

        var daemonBtnRef = UseRef<DropDownButton?>(null);
        var searchBoxRef = UseRef<AutoSuggestBox?>(null);
        var toastHoveredRef = UseRef(false);
        var toastFocusedRef = UseRef(false);
        var announce = UseAnnounce();
        var systemIsDark = UseIsDarkTheme();
        var isHighContrast = UseHighContrast();
        var reducedMotion = UseReducedMotion();
        var isWideTitle = UseBreakpoint(1100);
        var isMediumTitle = UseBreakpoint(880);

        var currentRoute = nav.CurrentRoute;
        var activeNavTag = currentRoute.ResolveNavTag();

        // 1. 绑定全局鼠标侧键、Alt+←/→ 返回/前进 与 Ctrl+F 聚焦搜索框
        UseEffect(() =>
        {
            var binding = NavigationInputBridge.Register(
                goBack: () => nav.CanGoBack && nav.GoBack(),
                goForward: () => nav.CanGoForward && nav.GoForward(),
                focusSearch: () =>
                {
                    try { searchBoxRef.Current?.Focus(FocusState.Programmatic); } catch { }
                });
            return () => binding.Dispose();
        });

        // 2. 订阅外观（主题 / 窗口材质 / 强调色）热切换与全局底部 Toast
        UseEffect(() =>
        {
            void OnAppearanceChanged(int rev)
            {
                setThemeMode(AppThemeStore.ThemeMode);
                setBackdropMode(AppThemeStore.BackdropMode);
                setAppearanceVersion(rev);
            }
            void OnToastChanged(ToastMessage? next) => setActiveToast(next);
            AppThemeStore.AppearanceChanged += OnAppearanceChanged;
            ToastStore.ToastChanged += OnToastChanged;
            return () =>
            {
                AppThemeStore.AppearanceChanged -= OnAppearanceChanged;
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
                    : $"{toast.Message}，可执行{toast.ActionLabel}";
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
                    var count = notifRes.Data.AppLimits.Count(l =>
                        l.Enabled && l.MinutesPerDay > 0 && l.UsedSecs >= l.MinutesPerDay * 60.0 * 0.8);
                    setApproachingLimitCount(count);
                }

                var achRes = await CoreBridge.GetAchievementsAsync(ct).ConfigureAwait(false);
                if (!ct.IsCancellationRequested && achRes.IsOk && achRes.Data is not null)
                {
                    setPendingCelebrations(achRes.Data.PendingCelebrations);
                }
            }

            async Task RefreshShellMetaAsync()
            {
                try
                {
                    var res = await CoreBridge.GetSettingsAsync(ct).ConfigureAwait(false);
                    if (!ct.IsCancellationRequested && res.IsOk && res.Data is not null)
                    {
                        AppThemeStore.ApplySnapshot(
                            res.Data.Theme,
                            res.Data.Backdrop,
                            res.Data.AccentMode,
                            res.Data.AccentColor);
                        setKnownApps(res.Data.KnownApps);
                        setDaemonStatus(res.Data.Daemon);
                    }

                    await RefreshSecondaryBadgesAsync().ConfigureAwait(false);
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
                        tickCount++;
                        var statusRes = await CoreBridge.GetDaemonStatusAsync(ct).ConfigureAwait(false);
                        if (!ct.IsCancellationRequested && statusRes.IsOk && statusRes.Data is not null)
                        {
                            setDaemonStatus(statusRes.Data);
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

        // 4. 绑定 fluenttime://open/<page> 协议路由（顶层直达并重置导航栈）
        UseEffect(() =>
        {
            SingleInstanceGuard.SetPageRouteHandler(page =>
            {
                var target = page switch
                {
                    "screen" => (AppRoute)new AppRoute.Screen(),
                    "keyboard" => new AppRoute.Keyboard(),
                    "reports" or "report" or "weekly" or "report/weekly" => new AppRoute.Reports("week"),
                    "achievements" or "milestones" => new AppRoute.Achievements(),
                    "notifications" => new AppRoute.Notifications(),
                    "settings" => new AppRoute.Settings(),
                    _ => new AppRoute.Home()
                };
                nav.Reset(target);
            });

            return () => SingleInstanceGuard.SetPageRouteHandler(null);
        });

        // 5. 静态侧边栏结构（单色图标与 InfoBadge 由 NavIconDecorator 托管）
        var navMenuItems = UseMemo<NavigationViewItemData[]>(() =>
        [
            NavItem("主页", tag: "home"),
            NavItemHeader("统计与洞察"),
            NavItem("屏幕使用", tag: "screen"),
            NavItem("键盘与鼠标", tag: "keyboard"),
            NavItem("周期报告", tag: "reports"),
            NavItem("里程碑", tag: "achievements"),
            NavItem("提醒与通知", tag: "notifications"),
        ]);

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
                if (MatchesEntry(entry, q))
                {
                    list.Add(entry.Display);
                }
            }

            foreach (var entry in AnchorSearchEntries)
            {
                if (list.Count >= 8) break;
                if (MatchesEntry(entry, q) && !list.Contains(entry.Display, StringComparer.OrdinalIgnoreCase))
                {
                    list.Add(entry.Display);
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
        }, searchText, knownApps);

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

        void ResetToTopLevel(AppRoute target)
        {
            if (Equals(nav.CurrentRoute, target) && !nav.CanGoBack && !nav.CanGoForward) return;
            nav.Reset(target);
        }

        void NavigateIfChanged(AppRoute target)
        {
            if (Equals(nav.CurrentRoute, target)) return;
            nav.Navigate(target);
        }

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
                        setDaemonStatus(res.Data);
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
                e.Display.Equals(q, StringComparison.OrdinalIgnoreCase));
            if (exactAnchor is not null)
            {
                setHighlightNonce(nextNonce);
                setSearchText(string.Empty);
                nav.Navigate(exactAnchor.BuildRoute(q, nextNonce));
                return;
            }

            var exactPage = PageSearchEntries.FirstOrDefault(e =>
                e.Display.Equals(q, StringComparison.OrdinalIgnoreCase));
            if (exactPage is not null)
            {
                setSearchText(string.Empty);
                ResetToTopLevel(exactPage.BuildRoute(q, nextNonce));
                return;
            }

            // 2. 关键词命中具体设置项 / 提醒项（直达并滚动高亮）
            var keywordAnchor = AnchorSearchEntries.FirstOrDefault(e => MatchesEntry(e, q));
            if (keywordAnchor is not null)
            {
                setHighlightNonce(nextNonce);
                setSearchText(string.Empty);
                nav.Navigate(keywordAnchor.BuildRoute(q, nextNonce));
                return;
            }

            // 3. 关键词命中页面
            var keywordPage = PageSearchEntries.FirstOrDefault(e => MatchesEntry(e, q));
            if (keywordPage is not null)
            {
                setSearchText(string.Empty);
                ResetToTopLevel(keywordPage.BuildRoute(q, nextNonce));
                return;
            }

            // 4. 精确命中已知应用则直达应用详情，否则跳转屏幕使用页筛选
            var exactApp = knownApps.FirstOrDefault(a =>
                a.Name.Equals(q, StringComparison.OrdinalIgnoreCase)
                || a.ExeName.Equals(q, StringComparison.OrdinalIgnoreCase));

            if (exactApp is not null)
            {
                setSearchText(string.Empty);
                nav.Navigate(new AppRoute.AppDetail(
                    exactApp.AppId,
                    Mode: "day",
                    Anchor: null,
                    SourceLabel: currentRoute.DisplayTitle));
                return;
            }

            setSearchText(q);
            nav.Navigate(new AppRoute.Screen(Mode: "day", Anchor: null, SearchQuery: q));
        }

        // ── 顶部 48px Tall TitleBar（胶囊搜索宽度自适应且上限 480px，窄窗下不重叠且保留拖动区） ──
        var searchWidth = isWideTitle ? 460.0 : (isMediumTitle ? 300.0 : 196.0);

        var searchBox = (AutoSuggestBox(
            text: searchText,
            onTextChanged: setSearchText,
            onQuerySubmitted: HandleSearchSubmit) with
        {
            Suggestions = suggestions
        })
        .PlaceholderText("搜索应用、页面或设置...")
        .QueryIcon(FluentSystemIcons.IconData(FluentSystemIcons.Search, size: 16))
        .SuggestionChosen(HandleSearchSubmit)
        .CornerRadius(16)
        .Width(searchWidth)
        .MaxWidth(480)
        .HAlign(HorizontalAlignment.Center)
        .VAlign(VerticalAlignment.Center)
        .AutomationName("搜索应用、页面或设置")
        .Set(a =>
        {
            searchBoxRef.Current = a;
            AutoSuggestBoxHelper.SetKeepInteriorCornersSquare(a, false);
        });

        var daemonBadge = BuildDaemonStatusFlyoutButton(
            daemonStatus,
            daemonBusy,
            showDaemonDetails,
            setShowDaemonDetails,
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

        var titleBar = (TitleBar("FluentTime") with
        {
            Subtitle = AppDataPaths.IsIsolated && isMediumTitle ? "预览模式" : null,
            Content = searchBox,
            RightHeader = daemonBadge
        })
        .Tall()
        .AutoRefreshDragRegions(true)
        .PreferredTheme(titleBarTheme)
        .BackButtonVisible(nav.CanGoBack)
        .BackButtonEnabled(nav.CanGoBack)
        .BackRequested(() => nav.GoBack())
        .PaneToggleButtonVisible(true)
        .PaneToggleRequested(() => setPaneOpen(!paneOpen))
        .Flex(shrink: 0);

        if (!string.IsNullOrEmpty(TitleBarLogoUri))
        {
            titleBar = titleBar.Icon(TitleBarLogoUri);
        }

        // ── 统一强类型路由宿主 ──
        var pageHost = (NavigationHost(nav, route => route switch
        {
            AppRoute.Home => Component<HomePage, HomePageProps>(
                new HomePageProps(
                    DataVersion: dataVersion,
                    IsDark: isDark,
                    OnOpenScreen: (mode, day) => nav.Navigate(new AppRoute.Screen(mode ?? "day", day)),
                    OnOpenAppDetail: (appId, day) => nav.Navigate(new AppRoute.AppDetail(appId, "day", day, "主页")),
                    OnOpenKeyboard: () => NavigateIfChanged(new AppRoute.Keyboard()),
                    OnOpenReports: () => NavigateIfChanged(new AppRoute.Reports("week")),
                    OnOpenNotifications: () => NavigateIfChanged(new AppRoute.Notifications()),
                    OnOpenSettings: () => NavigateIfChanged(new AppRoute.Settings()),
                    OnDataMutated: NotifyDataMutated)),

            AppRoute.Screen s => Component<ScreenTimePage, ScreenTimePageProps>(
                new ScreenTimePageProps(
                    DataVersion: dataVersion,
                    IsDark: isDark,
                    Mode: s.Mode,
                    Anchor: s.Anchor,
                    SearchQuery: s.SearchQuery,
                    OnRouteStateChanged: (nextMode, nextAnchor, nextQuery) =>
                        nav.Replace(new AppRoute.Screen(nextMode, nextAnchor, nextQuery)),
                    OnOpenAppDetail: (appId, mode, anchor) =>
                        nav.Navigate(new AppRoute.AppDetail(appId, mode, anchor, "屏幕使用")),
                    OnOpenReports: (kind, anchor) =>
                        nav.Navigate(new AppRoute.Reports(kind, anchor)))),

            AppRoute.AppDetail d => Component<AppDetailPage, AppDetailPageProps>(
                new AppDetailPageProps(
                    DataVersion: dataVersion,
                    IsDark: isDark,
                    AppId: d.AppId,
                    Mode: d.Mode,
                    Anchor: d.Anchor,
                    SourceLabel: d.SourceLabel,
                    OnGoBack: () =>
                    {
                        if (nav.CanGoBack) nav.GoBack();
                        else nav.Reset(new AppRoute.Screen(d.Mode, d.Anchor));
                    },
                    OnRouteStateChanged: (nextMode, nextAnchor) =>
                        nav.Replace(d with { Mode = nextMode, Anchor = nextAnchor }),
                    OnJumpToDay: dayKey => nav.Navigate(new AppRoute.Screen("day", dayKey)),
                    OnDataMutated: NotifyDataMutated)),

            AppRoute.Keyboard kb => Component<KeyboardPage, KeyboardPageProps>(
                new KeyboardPageProps(
                    DataVersion: dataVersion,
                    IsDark: isDark,
                    Mode: kb.Mode,
                    Anchor: kb.Anchor,
                    OnRouteStateChanged: (nextMode, nextAnchor) =>
                        nav.Replace(new AppRoute.Keyboard(nextMode, nextAnchor)),
                    OnOpenAppDetail: (appId, mode, anchor) =>
                        nav.Navigate(new AppRoute.AppDetail(appId, mode, anchor, "键盘与鼠标")))),

            AppRoute.Reports rep => Component<ReportsPage, ReportsPageProps>(
                new ReportsPageProps(
                    DataVersion: dataVersion,
                    IsDark: isDark,
                    Kind: rep.Kind,
                    Anchor: rep.Anchor,
                    OnRouteStateChanged: (nextKind, nextAnchor) =>
                        nav.Replace(new AppRoute.Reports(nextKind, nextAnchor)),
                    OnOpenAppDetail: (appId, mode, anchor) =>
                        nav.Navigate(new AppRoute.AppDetail(appId, mode, anchor, "周期报告")),
                    OnOpenDay: dayKey => nav.Navigate(new AppRoute.Screen("day", dayKey)))),

            AppRoute.Achievements => Component<AchievementsPage, AchievementsPageProps>(
                new AchievementsPageProps(
                    DataVersion: dataVersion,
                    IsDark: isDark,
                    OnCelebrationsCleared: () => setPendingCelebrations(Array.Empty<AchievementItemDto>()))),

            AppRoute.Notifications notif => Component<NotificationsPage, NotificationsPageProps>(
                new NotificationsPageProps(
                    DataVersion: dataVersion,
                    IsDark: isDark,
                    OnDataMutated: NotifyDataMutated,
                    OnOpenSettings: () => NavigateIfChanged(new AppRoute.Settings()),
                    OnOpenAppDetail: appId => nav.Navigate(new AppRoute.AppDetail(appId, "day", null, "提醒与通知")),
                    TargetSection: notif.TargetSection,
                    HighlightNonce: notif.HighlightNonce)),

            AppRoute.Settings st => Component<SettingsPage, SettingsPageProps>(
                new SettingsPageProps(
                    DataVersion: dataVersion,
                    OnDataMutated: NotifyDataMutated,
                    TargetSection: st.TargetSection,
                    HighlightNonce: st.HighlightNonce)),

            _ => Empty()
        }) with
        {
            CacheMode = NavigationCacheMode.Disabled,
            Transition = NavigationTransition.None
        })
        .Flex(grow: 1, basis: 0);

        Element contentInner;
        if (pendingCelebrations.Count > 0 && currentRoute is not AppRoute.Achievements)
        {
            var first = pendingCelebrations[0];
            var msg = pendingCelebrations.Count == 1
                ? $"{first.Name} — {first.Description}"
                : $"已新达成「{first.Name}」等 {pendingCelebrations.Count} 项里程碑";

            var banner = (InfoBar("新达成里程碑", msg) with
            {
                IsOpen = true,
                IsClosable = true,
                Severity = InfoBarSeverity.Success,
                ActionButtonContent = "查看里程碑",
                OnActionButtonClick = () =>
                {
                    setPendingCelebrations(Array.Empty<AchievementItemDto>());
                    _ = CoreBridge.ClearAchievementCelebrationsAsync();
                    ResetToTopLevel(new AppRoute.Achievements());
                },
                OnClosed = () =>
                {
                    setPendingCelebrations(Array.Empty<AchievementItemDto>());
                    _ = CoreBridge.ClearAchievementCelebrationsAsync();
                }
            })
            .Margin(24, 12, 24, 0)
            .Flex(shrink: 0);

            contentInner = FlexColumn(banner, pageHost);
        }
        else
        {
            contentInner = pageHost;
        }

        var contentSurface = Border(contentInner)
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch);

        // ── 左侧 NavigationView（单色官方矢量图标 + 动态 InfoBadge + 原生设置齿轮） ──
        var navView = (NavigationView(navMenuItems, contentSurface) with
        {
            SelectedTag = currentRoute is AppRoute.Settings ? NavigationViewElement.SettingsTag : activeNavTag,
            IsSettingsVisible = true,
            IsPaneToggleButtonVisible = false,
            IsTitleBarAutoPaddingEnabled = false,
            PaneDisplayMode = NavigationViewPaneDisplayMode.Auto,
            CompactModeThresholdWidth = 641,
            ExpandedModeThresholdWidth = 1008,
            CompactPaneLength = 48,
            OpenPaneLength = 236
        })
        .Resources(r => r
            .Set("NavigationViewContentBackground", FluentThemeResources.NavContentBackground)
            .Set("NavigationViewContentGridBorderBrush", FluentThemeResources.NavContentBorder)
            .Set("NavigationViewContentGridBorderThickness", new Thickness(0))
            .Set("NavigationViewItemContentPresenterMargin", new Thickness(4, -2, 8, 0)))
        .BackButtonVisible(NavigationViewBackButtonVisible.Collapsed)
        .IsPaneOpen(paneOpen, setPaneOpen)
        .SelectedTagChanged(tag =>
        {
            if (string.IsNullOrEmpty(tag)) return;
            if (string.Equals(nav.CurrentRoute.ResolveNavTag(), tag, StringComparison.Ordinal)) return;
            nav.Reset(AppRoute.FromNavTag(tag));
        })
        .SettingsSelected(() =>
        {
            if (nav.CurrentRoute is not AppRoute.Settings)
            {
                nav.Reset(new AppRoute.Settings());
            }
        })
        .ItemInvoked(tag =>
        {
            if (string.IsNullOrEmpty(tag)) return;
            if (string.Equals(tag, NavigationViewElement.SettingsTag, StringComparison.Ordinal))
            {
                ResetToTopLevel(new AppRoute.Settings());
                return;
            }

            ResetToTopLevel(AppRoute.FromNavTag(tag));
        })
        .Set(nv => NavIconDecorator.Sync(
            nv,
            activeNavTag,
            isDark,
            isHighContrast,
            approachingLimitCount,
            pendingCelebrations.Count))
        .Flex(grow: 1, basis: 0);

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
                                ToastStore.Show($"操作失败：{ex.Message}", kind: ToastKind.Warning);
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

            toastOverlay = Border(
                HStack(10, pillItems.ToArray()).VAlign(VerticalAlignment.Center))
                .MinHeight(36)
                .Padding(16, 4, string.IsNullOrWhiteSpace(toast.ActionLabel) ? 16 : 8, 4)
                .CornerRadius(18)
                .Background(Theme.Ref("SolidBackgroundFillColorQuarternaryBrush"))
                .BorderBrush(Theme.Ref("SurfaceStrokeColorFlyoutBrush"))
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
                    if (reducedMotion)
                    {
                        b.Transitions = null;
                    }
                })
                .WithKey($"toast-{toast.Id}");
        }

        _ = appearanceVersion;
        var resolvedBackdrop = isHighContrast
            ? BackdropKind.None
            : BackdropPolicy.ResolveMode(backdropMode);
        var rootBackground = resolvedBackdrop == BackdropKind.None
            ? FluentThemeResources.SolidBackground
            : FluentThemeResources.SubtleTransparent;

        return Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Star()],
                FlexColumn(titleBar, navView),
                toastOverlay,
                Border(announce.Region).IsHitTestVisible(false))
            .Background(rootBackground)
            .Backdrop(resolvedBackdrop)
            .RequestedTheme(requestedTheme);
    }

    private static bool MatchesEntry(SearchEntry entry, string query)
    {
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
            label = "检测中";
            headline = "正在检测后台记录";
            summaryLine = "等待后台响应…";
        }
        else if (!status.Running)
        {
            dotColor = Theme.SystemNeutral;
            label = "未记录";
            headline = "后台记录未运行";
            summaryLine = "启动后台记录后自动统计本机活跃时长";
        }
        else if (status.Paused)
        {
            dotColor = Theme.SystemCaution;
            label = "已暂停";
            headline = "后台记录已暂停";
            summaryLine = string.IsNullOrWhiteSpace(status.PauseStatusText)
                ? "暂停期间不记录活跃时长与提醒"
                : status.PauseStatusText;
            var flushText = string.IsNullOrWhiteSpace(status.LastFlushLabel) ? "刚刚" : status.LastFlushLabel;
            techDetail = $"PID {status.Pid} · 上次落盘：{flushText}";
        }
        else
        {
            dotColor = Theme.SystemSuccess;
            label = "记录中";
            headline = "后台记录运行中";
            summaryLine = "仅计数与时长，数据保存在本机";
            var flushText = string.IsNullOrWhiteSpace(status.LastFlushLabel) ? "刚刚" : status.LastFlushLabel;
            techDetail = $"PID {status.Pid} · 上次落盘：{flushText}";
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
                    Button(
                        HStack(4,
                            Caption(showDetails ? "收起详情" : "查看详情").Foreground(Theme.SecondaryText),
                            FluentSystemIcons.Glyph(
                                showDetails ? FluentSystemIcons.ChevronUp : FluentSystemIcons.ChevronDown,
                                size: 12,
                                foreground: Theme.TertiaryText)),
                        () => setShowDetails(!showDetails))
                        .SubtleButton()
                        .Padding(6, 2, 6, 2)
                        .HAlign(HorizontalAlignment.Left)
                        .AutomationName(showDetails ? "收起后台记录详情" : "查看后台记录详情"),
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
                Button(
                    HStack(8,
                        FluentSystemIcons.Glyph(FluentSystemIcons.Play, size: 14),
                        Body(busy ? "正在启动…" : "立即启动后台记录")),
                    onLaunch)
                .AccentButton()
                .IsEnabled(!busy)
                .HAlign(HorizontalAlignment.Stretch)
                .HorizontalContentAlignment(HorizontalAlignment.Center)
                .AutomationName("立即启动后台记录")
                .WithKey("fly-launch"));
        }
        else if (status.Paused)
        {
            flyoutItems.Add(
                Button(
                    HStack(8,
                        FluentSystemIcons.Glyph(FluentSystemIcons.Play, size: 14),
                        Body(busy ? "正在恢复…" : "立即恢复记录")),
                    onResume)
                .AccentButton()
                .IsEnabled(!busy)
                .HAlign(HorizontalAlignment.Stretch)
                .HorizontalContentAlignment(HorizontalAlignment.Center)
                .AutomationName("立即恢复后台记录")
                .WithKey("fly-resume"));
        }
        else
        {
            flyoutItems.Add(
                Caption("快速暂停记录")
                    .Foreground(Theme.SecondaryText)
                    .WithKey("fly-pause-lbl"));

            flyoutItems.Add(
                (Grid(
                    columns: [GridSize.Star(), GridSize.Star(), GridSize.Star()],
                    rows: [GridSize.Auto],
                    Button("30 分钟", () => onPauseMinutes(30))
                        .IsEnabled(!busy)
                        .HAlign(HorizontalAlignment.Stretch)
                        .AutomationName("暂停后台记录 30 分钟")
                        .Grid(column: 0),
                    Button("1 小时", () => onPauseMinutes(60))
                        .IsEnabled(!busy)
                        .HAlign(HorizontalAlignment.Stretch)
                        .AutomationName("暂停后台记录 1 小时")
                        .Grid(column: 1),
                    Button("至明天", onPauseUntilTomorrow)
                        .IsEnabled(!busy)
                        .HAlign(HorizontalAlignment.Stretch)
                        .AutomationName("暂停后台记录至明天")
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
                Grid(
                    columns: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                    rows: [GridSize.Auto],
                    FluentSystemIcons.Glyph(FluentSystemIcons.Settings, size: 16, foreground: Theme.SecondaryText)
                        .Margin(0, 0, 8, 0)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(column: 0),
                    Body("管理后台记录与隐私设置")
                        .Foreground(Theme.PrimaryText)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(column: 1),
                    FluentSystemIcons.Glyph(FluentSystemIcons.ChevronRight, size: 12, foreground: Theme.TertiaryText)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(column: 2)),
                onOpenSettings)
            .SubtleButton()
            .HAlign(HorizontalAlignment.Stretch)
            .HorizontalContentAlignment(HorizontalAlignment.Stretch)
            .Padding(8, 6, 8, 6)
            .AutomationName("管理后台记录与隐私设置")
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

        return DropDownButton(
                badgeContent,
                ContentFlyout(flyoutBody, FlyoutPlacementMode.BottomEdgeAlignedRight))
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
            .ToolTip($"{headline} · 点击展开快捷控制")
            .AutomationName($"后台记录状态：{label}");
    }
}
