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
    private static readonly string[] PageSearchEntries =
    [
        "主页",
        "屏幕使用",
        "键盘与鼠标",
        "周期报告",
        "里程碑",
        "提醒与通知",
        "设置"
    ];

    private static readonly string[] SettingsKeywords =
    [
        "设置", "主题", "深色", "浅色", "外观", "自启", "开机", "时区",
        "空闲", "排除", "白名单", "过滤", "导出", "清除", "隐私", "关于",
        "settings", "theme", "export", "privacy", "about"
    ];

    private static readonly string[] NotificationKeywords =
    [
        "通知", "提醒", "久坐", "护眼", "深夜", "限额", "额度", "免打扰",
        "安静", "早安", "收工", "notifications", "reminder", "dnd"
    ];

    private static readonly string[] AchievementKeywords =
    [
        "里程碑", "成就", "徽章", "解锁", "achievements", "milestones"
    ];

    private static readonly string[] ReportKeywords =
    [
        "报告", "周期报告", "周报", "月报", "年报", "年度", "总结", "分享", "脱敏",
        "report", "weekly", "monthly", "yearly"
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

    public override Element Render()
    {
        // 所有 Hooks 严格位于顶部无条件调用
        var nav = UseNavigation<AppRoute>(new AppRoute.Home());
        var (themeMode, setThemeMode) = UseState(AppThemeStore.ThemeMode, threadSafe: true);
        var (dataVersion, setDataVersion) = UseState(0, threadSafe: true);
        var (paneOpen, setPaneOpen) = UseState(true);
        var (searchText, setSearchText) = UseState(string.Empty);
        var (knownApps, setKnownApps) = UseState<IReadOnlyList<KnownAppDto>>(Array.Empty<KnownAppDto>(), threadSafe: true);
        var (daemonStatus, setDaemonStatus) = UseState<DaemonStatusDto?>(null, threadSafe: true);
        var (daemonBusy, setDaemonBusy) = UseState(false, threadSafe: true);
        var (approachingLimitCount, setApproachingLimitCount) = UseState(0, threadSafe: true);
        var (pendingCelebrations, setPendingCelebrations) = UseState<IReadOnlyList<AchievementItemDto>>(Array.Empty<AchievementItemDto>(), threadSafe: true);

        var daemonBtnRef = UseRef<DropDownButton?>(null);
        var systemIsDark = UseIsDarkTheme();
        var isHighContrast = UseHighContrast();
        var reducedMotion = UseReducedMotion();

        var currentRoute = nav.CurrentRoute;
        var activeNavTag = currentRoute.ResolveNavTag();

        // 1. 绑定全局鼠标侧键（XButton1/XButton2）与 Alt+←/→ 返回/前进
        UseEffect(() =>
        {
            var binding = NavigationInputBridge.Register(
                goBack: () => nav.CanGoBack && nav.GoBack(),
                goForward: () => nav.CanGoForward && nav.GoForward());
            return () => binding.Dispose();
        });

        // 2. 订阅主题热切换
        UseEffect(() =>
        {
            void OnThemeChanged(string mode) => setThemeMode(mode);
            AppThemeStore.ThemeModeChanged += OnThemeChanged;
            return () => AppThemeStore.ThemeModeChanged -= OnThemeChanged;
        });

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
                        AppThemeStore.SetThemeMode(res.Data.Theme);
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
                    "reports" or "report" or "weekly" => new AppRoute.Reports(),
                    "achievements" or "milestones" => new AppRoute.Achievements(),
                    "notifications" => new AppRoute.Notifications(),
                    "settings" => new AppRoute.Settings(),
                    _ => new AppRoute.Home()
                };
                nav.Reset(target);
            });

            return () => SingleInstanceGuard.SetPageRouteHandler(null);
        });

        // 5. 静态侧边栏结构（保持引用恒定，图标与 InfoBadge 由 NavIconDecorator 托管以保留微动效）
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

        // 6. 顶部全局搜索框联想候选（页面快捷入口 + 已知应用名称）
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
                if (entry.Contains(q, StringComparison.OrdinalIgnoreCase))
                {
                    list.Add(entry);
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

        void NotifyDataMutated() => setDataVersion(dataVersion + 1);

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
                        setDataVersion(dataVersion + 1);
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
            setSearchText(q);
            if (string.IsNullOrEmpty(q)) return;

            if (SettingsKeywords.Any(k => q.Contains(k, StringComparison.OrdinalIgnoreCase)))
            {
                ResetToTopLevel(new AppRoute.Settings());
                return;
            }

            if (q.Contains("主页", StringComparison.OrdinalIgnoreCase)
                || q.Equals("home", StringComparison.OrdinalIgnoreCase))
            {
                ResetToTopLevel(new AppRoute.Home());
                return;
            }

            if (q.Contains("键盘", StringComparison.OrdinalIgnoreCase)
                || q.Contains("鼠标", StringComparison.OrdinalIgnoreCase)
                || q.Equals("keyboard", StringComparison.OrdinalIgnoreCase))
            {
                ResetToTopLevel(new AppRoute.Keyboard());
                return;
            }

            if (ReportKeywords.Any(k => q.Contains(k, StringComparison.OrdinalIgnoreCase)))
            {
                var kind = q.Contains("年", StringComparison.OrdinalIgnoreCase) ? "year"
                    : q.Contains("月", StringComparison.OrdinalIgnoreCase) ? "month"
                    : "week";
                ResetToTopLevel(new AppRoute.Reports(kind));
                return;
            }

            if (AchievementKeywords.Any(k => q.Contains(k, StringComparison.OrdinalIgnoreCase)))
            {
                ResetToTopLevel(new AppRoute.Achievements());
                return;
            }

            if (NotificationKeywords.Any(k => q.Contains(k, StringComparison.OrdinalIgnoreCase)))
            {
                ResetToTopLevel(new AppRoute.Notifications());
                return;
            }

            if (q.Equals("屏幕使用", StringComparison.OrdinalIgnoreCase)
                || q.Equals("screen", StringComparison.OrdinalIgnoreCase))
            {
                ResetToTopLevel(new AppRoute.Screen());
                return;
            }

            // 精确匹配到单个已知应用则直达独立应用详情路由，否则跳转屏幕使用页并按关键词筛选
            var exactApp = knownApps.FirstOrDefault(a =>
                a.Name.Equals(q, StringComparison.OrdinalIgnoreCase)
                || a.ExeName.Equals(q, StringComparison.OrdinalIgnoreCase));

            if (exactApp is not null)
            {
                nav.Navigate(new AppRoute.AppDetail(
                    exactApp.AppId,
                    Mode: "day",
                    Anchor: null,
                    SourceLabel: currentRoute.DisplayTitle));
                return;
            }

            nav.Navigate(new AppRoute.Screen(Mode: "day", Anchor: null, SearchQuery: q));
        }

        // ── 顶部 48px Tall TitleBar（左：真历史栈返回 + 侧栏折叠 + 图标标题，中：居中搜索，右：可交互后台状态 Flyout） ──
        var searchBox = (AutoSuggestBox(
            text: searchText,
            onTextChanged: setSearchText,
            onQuerySubmitted: HandleSearchSubmit) with
        {
            Suggestions = suggestions
        })
        .PlaceholderText("搜索应用、页面或设置...")
        .QueryIcon(FluentSystemIcons.IconData(FluentSystemIcons.Search, size: 14))
        .SuggestionChosen(HandleSearchSubmit)
        .Width(360)
        .HAlign(HorizontalAlignment.Center)
        .VAlign(VerticalAlignment.Center)
        .AutomationName("搜索应用、页面或设置");

        var daemonBadge = BuildDaemonStatusFlyoutButton(
            daemonStatus,
            daemonBusy,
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
            Subtitle = AppDataPaths.IsIsolated ? "预览模式" : null,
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

        // ── 统一强类型路由宿主（支持标准入场与详情下钻动画） ──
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

            AppRoute.Notifications => Component<NotificationsPage, NotificationsPageProps>(
                new NotificationsPageProps(
                    DataVersion: dataVersion,
                    IsDark: isDark,
                    OnDataMutated: NotifyDataMutated,
                    OnOpenSettings: () => NavigateIfChanged(new AppRoute.Settings()),
                    OnOpenAppDetail: appId => nav.Navigate(new AppRoute.AppDetail(appId, "day", null, "提醒与通知")))),

            AppRoute.Settings => Component<SettingsPage, SettingsPageProps>(
                new SettingsPageProps(
                    DataVersion: dataVersion,
                    OnDataMutated: NotifyDataMutated)),

            _ => Empty()
        }) with
        {
            CacheMode = NavigationCacheMode.Disabled,
            // 瞬时锐利切换（禁用 Scale/DrillIn 过渡，杜绝页面切换及 nav.Replace 时的残影、闪烁与文字发虚）
            Transition = NavigationTransition.None
        })
        .Flex(grow: 1, basis: 0);

        // 非侵入式里程碑达成提示横幅（替代强行打断的模态弹窗；侧栏亦有 InfoBadge 提示）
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

        // 透明主内容容器：让 Windows 11 原生 Mica 材质无接缝贯穿标题栏、侧边栏与主内容画布
        var contentSurface = Border(contentInner)
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch);

        // ── 左侧 NavigationView（官方矢量双色分层图标 + 克制 GPU 微动效 + 原生设置旋转齿轮） ──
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
            .Set("NavigationViewContentGridBorderThickness", new Thickness(0)))
        .BackButtonVisible(NavigationViewBackButtonVisible.Collapsed)
        .IsPaneOpen(paneOpen, setPaneOpen)
        .SelectedTagChanged(tag =>
        {
            if (string.IsNullOrEmpty(tag)) return;
            // 若新选中的 tag 与当前路由所属一级标签一致（例如编程同步 AppDetail 或下钻页对应的侧栏高亮），严禁误重置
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
            reducedMotion,
            approachingLimitCount,
            pendingCelebrations.Count))
        .Flex(grow: 1, basis: 0);

        return FlexColumn(titleBar, navView)
            .RequestedTheme(requestedTheme);
    }

    private static Element BuildDaemonStatusFlyoutButton(
        DaemonStatusDto? status,
        bool busy,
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
        string detailLine;

        if (status is null)
        {
            dotColor = Theme.SystemNeutral;
            label = "检测中";
            headline = "正在检测后台服务";
            detailLine = "等待守护进程响应…";
        }
        else if (!status.Running)
        {
            dotColor = Theme.SystemNeutral;
            label = "未记录";
            headline = "后台记录未运行";
            detailLine = "启动 FluentTimeDaemon 后自动统计本机活跃时长";
        }
        else if (status.Paused)
        {
            dotColor = Theme.SystemCaution;
            label = "已暂停";
            headline = "后台记录已暂停";
            detailLine = string.IsNullOrWhiteSpace(status.PauseStatusText)
                ? $"PID {status.Pid} · {status.LastFlushLabel}"
                : $"{status.PauseStatusText} · PID {status.Pid}";
        }
        else
        {
            dotColor = Theme.SystemSuccess;
            label = "记录中";
            headline = "后台记录运行中";
            var flushText = string.IsNullOrWhiteSpace(status.LastFlushLabel) ? "刚刚" : status.LastFlushLabel;
            detailLine = $"PID {status.Pid} · 上次落盘：{flushText}";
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
                    Caption(detailLine)
                        .Foreground(Theme.SecondaryText)
                        .TextWrapping(TextWrapping.WrapWholeWords)
                )
            ).WithKey("fly-hdr")
        };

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
                        Body(busy ? "正在启动…" : "立即启动后台服务")),
                    onLaunch)
                .AccentButton()
                .IsEnabled(!busy)
                .HAlign(HorizontalAlignment.Stretch)
                .HorizontalContentAlignment(HorizontalAlignment.Center)
                .AutomationName("立即启动后台服务")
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
                    FluentSystemIcons.Glyph(FluentSystemIcons.Settings, size: 14, foreground: Theme.SecondaryText)
                        .Margin(0, 0, 8, 0)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(column: 0),
                    Body("管理后台与隐私设置")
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
            .AutomationName("管理后台与隐私设置")
            .WithKey("fly-settings"));

        var flyoutBody = VStack(8, flyoutItems.ToArray())
            .Width(272)
            .Padding(4);

        var badgeContent = HStack(8,
            Border(Empty())
                .Size(8, 8)
                .CornerRadius(4)
                .Background(dotColor)
                .VAlign(VerticalAlignment.Center),
            Caption(label)
                .Foreground(Theme.PrimaryText)
                .VAlign(VerticalAlignment.Center)
        ).VAlign(VerticalAlignment.Center);

        // 保留 DefaultDropDownButtonStyle（内置 AnimatedChevronDownSmall 展开箭头），
        // 仅通过稳定的轻量级 Resources 覆写背景/描边，彻底消除 SubtleButtonStyle 吃掉箭头与 hover 闪烁的问题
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
            .Padding(10, 4, 10, 4)
            .CornerRadius(4)
            .Margin(0, 0, 8, 0)
            .VAlign(VerticalAlignment.Center)
            .ToolTip($"{headline} · 点击展开快捷控制")
            .AutomationName($"后台记录状态：{label}");
    }
}
