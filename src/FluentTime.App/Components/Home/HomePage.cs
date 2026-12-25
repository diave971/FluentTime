using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using FluentTime.App.Components.Charts;
using FluentTime.App.Interop;
using FluentTime.App.Styling;
using static Microsoft.UI.Reactor.Factories;

namespace FluentTime.App.Components.Home;

internal sealed record HomePageProps(
    int DataVersion,
    bool IsDark,
    Action<string?, string?> OnOpenScreen,
    Action<long, string?> OnOpenAppDetail,
    Action OnOpenKeyboard,
    Action OnOpenReports,
    Action OnOpenNotifications,
    Action OnOpenSettings,
    Action OnDataMutated);

internal sealed class HomePage : Component<HomePageProps>
{
    private static readonly TimeSpan AutoRefreshInterval = TimeSpan.FromSeconds(10);

    public override Element Render()
    {
        // 所有 Hooks 严格位于顶部无条件调用
        var (summary, setSummary) = UseState<HomeSummaryDto?>(null, threadSafe: true);
        var (loading, setLoading) = UseState(true, threadSafe: true);
        var (refreshing, setRefreshing) = UseState(false, threadSafe: true);
        var (errorText, setErrorText) = UseState<string?>(null, threadSafe: true);
        var (daemonBusy, setDaemonBusy) = UseState(false, threadSafe: true);
        var (daemonNotice, setDaemonNotice) = UseState<string?>(null, threadSafe: true);
        var (introDismissedLocal, setIntroDismissedLocal) = UseState(false, threadSafe: true);
        var (introSaving, setIntroSaving) = UseState(false, threadSafe: true);
        var (refreshTick, setRefreshTick) = UseState(0, threadSafe: true);
        var mountedRef = UseRef(true);

        var isWide = UseBreakpoint(960);
        var isMedium = UseBreakpoint(640);

        UseEffect(() =>
        {
            mountedRef.Current = true;
            return () => { mountedRef.Current = false; };
        });

        // 首次加载 + 响应 DataVersion/手动刷新 + 10 秒后台静默刷新
        UseEffect(() =>
        {
            var cts = new CancellationTokenSource();
            var disposed = false;
            var inFlight = 0;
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

            async Task LoadAsync(bool silent)
            {
                if (disposed || cts.IsCancellationRequested) return;
                if (Interlocked.Exchange(ref inFlight, 1) != 0) return;

                if (!silent)
                {
                    Dispatch(() => setRefreshing(true));
                }

                try
                {
                    var res = await CoreBridge.GetHomeSummaryAsync(null, cts.Token).ConfigureAwait(false);
                    if (disposed || cts.IsCancellationRequested) return;

                    Dispatch(() =>
                    {
                        if (res.IsOk && res.Data is not null)
                        {
                            setSummary(res.Data);
                            setErrorText(null);
                        }
                        else if (!silent)
                        {
                            setErrorText(res.ErrorMessage ?? "无法加载今日统计数据");
                        }
                        setLoading(false);
                        setRefreshing(false);
                    });
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    if (!disposed && !cts.IsCancellationRequested && !silent)
                    {
                        Dispatch(() =>
                        {
                            setErrorText(ex.Message);
                            setLoading(false);
                            setRefreshing(false);
                        });
                    }
                }
                finally
                {
                    Interlocked.Exchange(ref inFlight, 0);
                }
            }

            _ = LoadAsync(silent: false);

            DispatcherQueueTimer? dqTimer = null;
            Timer? bgTimer = null;

            if (dispatcher is not null)
            {
                dqTimer = dispatcher.CreateTimer();
                dqTimer.Interval = AutoRefreshInterval;
                dqTimer.IsRepeating = true;
                dqTimer.Tick += (_, _) => _ = LoadAsync(silent: true);
                dqTimer.Start();
            }
            else
            {
                bgTimer = new Timer(_ => _ = LoadAsync(silent: true), null, AutoRefreshInterval, AutoRefreshInterval);
            }

            return () =>
            {
                disposed = true;
                dqTimer?.Stop();
                bgTimer?.Dispose();
                try { cts.Cancel(); } catch { }
                cts.Dispose();
            };
        }, Props.DataVersion, refreshTick);

        void TriggerRefresh() => setRefreshTick(refreshTick + 1);

        void DismissIntro()
        {
            if (introSaving) return;
            var dispatcher = DispatcherQueue.GetForCurrentThread();
            var nextTick = refreshTick + 1;
            setIntroSaving(true);
            setIntroDismissedLocal(true);
            _ = Task.Run(async () =>
            {
                var res = await CoreBridge.SetHomeIntroDismissedAsync(true).ConfigureAwait(false);
                if (!mountedRef.Current) return;
                void Apply()
                {
                    if (!mountedRef.Current) return;
                    setIntroSaving(false);
                    if (!res.IsOk)
                    {
                        setIntroDismissedLocal(false);
                        setErrorText(res.ErrorMessage ?? "无法保存说明卡关闭状态。");
                    }
                    else
                    {
                        setRefreshTick(nextTick);
                    }
                }

                if (dispatcher is not null && !dispatcher.HasThreadAccess) dispatcher.TryEnqueue(Apply);
                else Apply();
            });
        }

        void LaunchDaemon()
        {
            if (daemonBusy) return;
            var dispatcher = DispatcherQueue.GetForCurrentThread();
            var nextTick = refreshTick + 1;
            setDaemonBusy(true);
            setDaemonNotice(null);
            _ = Task.Run(async () =>
            {
                var res = await CoreBridge.LaunchDaemonAsync().ConfigureAwait(false);
                if (!mountedRef.Current) return;
                void Apply()
                {
                    if (!mountedRef.Current) return;
                    setDaemonNotice(res.IsOk && res.Data is not null
                        ? (res.Data.Running ? "后台记录已启动。" : "已发送启动指令，后台记录正在初始化。")
                        : (res.ErrorMessage ?? "启动后台记录失败，请检查 FluentTimeDaemon.exe 是否存在。"));
                    setDaemonBusy(false);
                    setRefreshTick(nextTick);
                    Props.OnDataMutated();
                }

                if (dispatcher is not null && !dispatcher.HasThreadAccess) dispatcher.TryEnqueue(Apply);
                else Apply();
            });
        }

        void ResumeDaemon()
        {
            if (daemonBusy) return;
            var dispatcher = DispatcherQueue.GetForCurrentThread();
            var nextTick = refreshTick + 1;
            setDaemonBusy(true);
            setDaemonNotice(null);
            _ = Task.Run(async () =>
            {
                var res = await CoreBridge.ResumeDaemonAsync().ConfigureAwait(false);
                if (!mountedRef.Current) return;
                void Apply()
                {
                    if (!mountedRef.Current) return;
                    setDaemonNotice(res.IsOk ? "已恢复后台记录。" : (res.ErrorMessage ?? "恢复后台记录失败。"));
                    setDaemonBusy(false);
                    setRefreshTick(nextTick);
                    Props.OnDataMutated();
                }

                if (dispatcher is not null && !dispatcher.HasThreadAccess) dispatcher.TryEnqueue(Apply);
                else Apply();
            });
        }

        // 严格 8px 瑞士网格页边距：宽 32px / 中 24px / 窄 16px
        var pageInset = isWide ? 32.0 : (isMedium ? 24.0 : 16.0);

        if (loading && summary is null)
        {
            return ScrollViewer(
                VStack(12,
                    ProgressRing().Size(36, 36).HAlign(HorizontalAlignment.Center),
                    Body("正在读取今日屏幕使用数据…")
                        .Foreground(Theme.SecondaryText)
                        .HAlign(HorizontalAlignment.Center)
                )
                .HAlign(HorizontalAlignment.Center)
                .VAlign(VerticalAlignment.Center)
                .Margin(0, 120, 0, 0)
            )
            .Set(ConfigureVerticalScroll);
        }

        var data = summary ?? new HomeSummaryDto
        {
            DateLabel = DateTime.Now.ToString("M 月 d 日"),
            ScreenDurationText = "0 分钟",
            DaysRecorded = 1
        };

        var isEmptyData = data.ScreenSecs <= 0
            && data.TopApps.Count == 0
            && data.WeekDays.All(d => d.Secs <= 0);

        var bodyChildren = new List<Element>
        {
            // 1. 页头（日期、记录天数、周报链接、刷新）
            RenderHeader(data, isWide, refreshing, TriggerRefresh).WithKey("home-header")
        };

        // 2. 首次说明卡（后台未运行时不得声称已开始，关闭后持久化至 Rust meta）
        if (data.Daemon.Running && !data.IntroDismissed && !introDismissedLocal)
        {
            bodyChildren.Add(
                (InfoBar(
                    "后台记录已开始",
                    "只记次数和时长，不记按键内容与窗口标题；数据只存在本机；托盘图标可随时暂停。") with
                {
                    IsOpen = true,
                    IsClosable = false,
                    Severity = InfoBarSeverity.Informational,
                    ActionButtonContent = "知道了",
                    OnActionButtonClick = DismissIntro
                })
                .WithKey("home-intro"));
        }

        // 3. 需处理项：未运行、暂停、限额达 80% / 100%。没有就不占位。
        var attentionItems = BuildAttentionBanners(
            data,
            isEmptyData,
            errorText,
            daemonNotice,
            daemonBusy,
            () => setErrorText(null),
            () => setDaemonNotice(null),
            TriggerRefresh,
            LaunchDaemon,
            ResumeDaemon);
        if (attentionItems.Count > 0)
        {
            bodyChildren.Add(VStack(8, attentionItems.ToArray()).WithKey("home-attention"));
        }

        if (isEmptyData)
        {
            bodyChildren.Add(
                RenderEmptyGuideCard(data.Daemon.Running, daemonBusy, LaunchDaemon, TriggerRefresh)
                    .WithKey("home-empty"));
        }
        else
        {
            // 4. 今日时长、中性环比标签、24h 时间轴与图例
            bodyChildren.Add(RenderScreenTimeHeroBlock(data).WithKey("home-screen-hero"));

            // 5. 前 5 应用、本周趋势（两栏，窄窗单栏）
            var topAppsCard = RenderTopAppsCard(data).WithKey("home-top-apps");
            var weekTrendCard = RenderWeekTrendCard(data).WithKey("home-week-trend");

            if (isWide)
            {
                bodyChildren.Add(
                    (Grid(
                        columns: [GridSize.Star(1.25), GridSize.Star(1)],
                        rows: [GridSize.Auto],
                        topAppsCard.Grid(column: 0),
                        weekTrendCard.Grid(column: 1)) with
                    {
                        ColumnSpacing = 16
                    })
                    .WithKey("home-bento-wide"));
            }
            else
            {
                bodyChildren.Add(VStack(16, topAppsCard, weekTrendCard).WithKey("home-bento-stack"));
            }

            // 6. 键鼠一行摘要（按键、点击、鼠标里程，点击进键盘与鼠标页）
            bodyChildren.Add(RenderInputSummaryCard(data).WithKey("home-input-summary"));

            // 7. 往日回响（有记录时展示）
            if (data.LastWeekSameDay is { } echo)
            {
                bodyChildren.Add(RenderEchoBackCard(echo).WithKey("home-echo-back"));
            }
        }

        return ScrollViewer(
            (FlexColumn(bodyChildren.ToArray()) with { RowGap = 16 })
                .FlexPadding(pageInset, 24, pageInset, 32)
        )
        .Landmark(AutomationLandmarkType.Main)
        .Set(ConfigureVerticalScroll);
    }

    /// <summary>
    /// 主页页头：左侧标题与日期/累计记录天数；右侧周报链接与刷新图标按钮。
    /// </summary>
    private Element RenderHeader(HomeSummaryDto data, bool isWide, bool refreshing, Action onRefresh)
    {
        var dateLabel = string.IsNullOrWhiteSpace(data.DateLabel) ? "今天" : data.DateLabel;
        var daysRecorded = Math.Max(1, data.DaysRecorded);

        var leftTitle = VStack(2,
            Heading("主页")
                .Foreground(Theme.PrimaryText)
                .HeadingLevel(AutomationHeadingLevel.Level1),
            Caption($"{dateLabel} · 已累计记录第 {daysRecorded} 天 · 仅统计本机前台活跃时间")
                .FontSize(12)
                .Foreground(Theme.SecondaryText)
                .TextTrimming(TextTrimming.CharacterEllipsis)
        );

        var reportText = data.WeeklyReportAvailable ? "上周周报已生成" : "查看周期报告";
        var reportTip = data.WeeklyReportAvailable && !string.IsNullOrWhiteSpace(data.WeeklyReportLabel)
            ? $"{data.WeeklyReportLabel} · 点击查看周期报告"
            : "打开周期报告";

        var reportLink = HyperlinkButton(reportText, onClick: Props.OnOpenReports)
            .Padding(8, 6, 8, 6)
            .VAlign(VerticalAlignment.Center)
            .ToolTip(reportTip)
            .AutomationName(reportText);

        var refreshBtn = Button(
            FluentSystemIcons.Glyph(FluentSystemIcons.ArrowSync, size: 16, foreground: Theme.PrimaryText),
            onRefresh)
            .SubtleButton()
            .IsEnabled(!refreshing)
            .Size(32, 32)
            .Padding(0)
            .HorizontalContentAlignment(HorizontalAlignment.Center)
            .VerticalContentAlignment(VerticalAlignment.Center)
            .ToolTip("立即刷新今日统计（每 10 秒自动静默同步）")
            .AutomationName("刷新今日统计");

        var rightActions = HStack(4, reportLink, refreshBtn).VAlign(VerticalAlignment.Center);

        if (isWide)
        {
            return (Grid(
                columns: [GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto],
                leftTitle.Grid(column: 0).VAlign(VerticalAlignment.Bottom),
                rightActions.Grid(column: 1).HAlign(HorizontalAlignment.Right).VAlign(VerticalAlignment.Bottom)) with
            {
                ColumnSpacing = 16
            });
        }

        return VStack(8, leftTitle, rightActions);
    }

    /// <summary>
    /// 需处理项：异常提示、后台未运行、后台已暂停、今日应用限额达 80% / 100%。无项时不占位。
    /// </summary>
    private List<Element> BuildAttentionBanners(
        HomeSummaryDto data,
        bool isEmptyData,
        string? errorText,
        string? daemonNotice,
        bool daemonBusy,
        Action dismissError,
        Action dismissNotice,
        Action onRetry,
        Action onLaunchDaemon,
        Action onResumeDaemon)
    {
        var banners = new List<Element>();

        if (!string.IsNullOrWhiteSpace(errorText))
        {
            banners.Add(
                (InfoBar("同步数据时遇到问题", errorText) with
                {
                    IsOpen = true,
                    IsClosable = true,
                    Severity = InfoBarSeverity.Warning,
                    ActionButtonContent = "重试",
                    OnActionButtonClick = onRetry,
                    OnClosed = dismissError
                })
                .WithKey("home-err-banner"));
        }

        if (!data.Daemon.Running)
        {
            var actionRow = HStack(8,
                Button(
                    HStack(6,
                        FluentSystemIcons.Glyph(FluentSystemIcons.Play, size: 14),
                        TextBlock(daemonBusy ? "正在启动…" : "启动后台服务")),
                    onLaunchDaemon)
                    .AccentButton()
                    .IsEnabled(!daemonBusy)
                    .AutomationName("启动后台记录服务"),
                Button("前往设置", Props.OnOpenSettings)
                    .AutomationName("打开设置页")
            ).Margin(0, 0, 0, 12);

            banners.Add(
                (InfoBar("后台记录服务未运行", "启动 FluentTimeDaemon 后可自动统计屏幕活跃时长与键鼠输入次数。") with
                {
                    IsOpen = true,
                    IsClosable = false,
                    Severity = InfoBarSeverity.Informational,
                    Content = actionRow
                })
                .WithKey("home-daemon-off"));
        }
        else if (data.Daemon.Paused)
        {
            var resumeRow = HStack(8,
                Button(
                    HStack(6,
                        FluentSystemIcons.Glyph(FluentSystemIcons.Play, size: 14),
                        TextBlock(daemonBusy ? "处理中…" : "立即恢复记录")),
                    onResumeDaemon)
                    .AccentButton()
                    .IsEnabled(!daemonBusy)
                    .AutomationName("恢复后台记录"),
                Button("管理规则", Props.OnOpenSettings)
                    .AutomationName("管理后台记录规则")
            ).Margin(0, 0, 0, 12);

            banners.Add(
                (InfoBar("后台记录已暂停", data.Daemon.PauseStatusText) with
                {
                    IsOpen = true,
                    IsClosable = false,
                    Severity = InfoBarSeverity.Informational,
                    Content = resumeRow
                })
                .WithKey("home-daemon-paused"));
        }

        if (!isEmptyData)
        {
            var dueLimits = data.AppLimits
                .Where(l => l.Enabled && !l.ExcludedByFilter && l.MinutesPerDay > 0 && (l.Reached100 || l.Reached80))
                .OrderByDescending(l => l.Reached100)
                .ThenByDescending(l => l.Ratio);

            foreach (var lim in dueLimits)
            {
                var capturedAppId = lim.AppId;
                var title = lim.Reached100
                    ? $"{lim.DisplayName} 已达每日限额"
                    : $"{lim.DisplayName} 接近每日限额";
                var limitLabel = string.IsNullOrWhiteSpace(lim.LimitText)
                    ? $"{lim.MinutesPerDay} 分钟"
                    : lim.LimitText;
                var message = $"今日已使用 {lim.UsedText} / {limitLabel}";

                banners.Add(
                    (InfoBar(title, message) with
                    {
                        IsOpen = true,
                        IsClosable = false,
                        Severity = InfoBarSeverity.Warning,
                        ActionButtonContent = "查看",
                        OnActionButtonClick = () =>
                        {
                            if (capturedAppId is long aid && aid > 0) Props.OnOpenAppDetail(aid, data.Day);
                            else Props.OnOpenNotifications();
                        }
                    })
                    .WithKey($"home-limit-{lim.ExeName}"));
            }
        }

        if (!string.IsNullOrWhiteSpace(daemonNotice))
        {
            banners.Add(
                (InfoBar("提示", daemonNotice) with
                {
                    IsOpen = true,
                    IsClosable = true,
                    Severity = InfoBarSeverity.Informational,
                    OnClosed = dismissNotice
                })
                .WithKey("home-daemon-notice"));
        }

        return banners;
    }

    /// <summary>
    /// 「今日屏幕时间」主卡：大号时长 + 中性环比标签 + 24h 可悬停时间轴 + 图例行。
    /// </summary>
    private Element RenderScreenTimeHeroBlock(HomeSummaryDto data)
    {
        var durationText = string.IsNullOrWhiteSpace(data.ScreenDurationText) ? "0 分钟" : data.ScreenDurationText;

        var leftHeaderItems = new List<Element>
        {
            BodyStrong("今日屏幕时间")
                .FontSize(14)
                .Foreground(Theme.PrimaryText)
                .HeadingLevel(AutomationHeadingLevel.Level2)
                .Margin(0, 0, 0, 6),
            TitleLarge(durationText)
                .FontSize(36)
                .SemiBold()
                .Foreground(Theme.PrimaryText)
                .Set(SetTabularNumerals)
        };
        if (UsageCharts.NeutralDeltaBadge(data.DeltaText) is { } deltaBadge)
        {
            leftHeaderItems.Add(deltaBadge.Margin(0, 0, 0, 5));
        }

        var leftHeader = FlexRow(leftHeaderItems.ToArray()) with
        {
            Wrap = FlexWrap.Wrap,
            ColumnGap = 12,
            RowGap = 4,
            AlignItems = FlexAlign.FlexEnd
        };

        var detailLink = HyperlinkButton("查看屏幕使用详情 →", onClick: () => Props.OnOpenScreen("day", data.Day))
            .Padding(8, 4, 0, 4)
            .Margin(0, 0, 0, 3)
            .HAlign(HorizontalAlignment.Right)
            .VAlign(VerticalAlignment.Bottom)
            .AutomationName("查看屏幕使用详情");

        var headerRow = (Grid(
            columns: [GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            leftHeader.Grid(column: 0),
            detailLink.Grid(column: 1)) with
        {
            ColumnSpacing = 12
        });

        var headerDivider = Border(Empty())
            .Height(1)
            .Background(UsageCharts.CardStroke)
            .Margin(0, 12, 0, 14);

        var ribbon = UsageCharts.TimelineRibbon(
            data.Timeline,
            data.DayStartHour,
            data.DayStartMinute,
            Props.IsDark,
            barHeight: 30,
            onSelectApp: appId => Props.OnOpenAppDetail(appId, data.Day));

        var items = new List<Element> { headerRow, headerDivider, ribbon };

        if (data.TopApps.Count > 0)
        {
            var legendItems = data.TopApps
                .Take(6)
                .Select(app =>
                {
                    var capturedId = app.AppId;
                    return Button(
                        HStack(6,
                            Border(Empty())
                                .Size(8, 8)
                                .CornerRadius(4)
                                .Background(new SolidColorBrush(DataVizPalette.ColorAt(app.ColorIndex)))
                                .VAlign(VerticalAlignment.Center),
                            Caption(app.Name)
                                .Foreground(Theme.PrimaryText)
                                .TextTrimming(TextTrimming.CharacterEllipsis)
                                .MaxWidth(132),
                            Caption(app.DurationText)
                                .Foreground(Theme.SecondaryText)
                                .Set(SetTabularNumerals)
                        ).VAlign(VerticalAlignment.Center),
                        () => Props.OnOpenAppDetail(capturedId, data.Day))
                    .SubtleButton()
                    .BorderThickness(0)
                    .Padding(6, 3, 6, 3)
                    .CornerRadius(4)
                    .AutomationName($"查看 {app.Name} 详情，{app.DurationText}")
                    .WithKey($"legend-{app.AppId}");
                })
                .ToArray();

            items.Add((FlexRow(legendItems) with
            {
                Wrap = FlexWrap.Wrap,
                ColumnGap = 8,
                RowGap = 4
            }).Margin(-6, 8, -6, 0));
        }

        return UsageCharts.SwissCard(VStack(0, items.ToArray()));
    }

    /// <summary>
    /// 最常用应用卡片：展示前 5 名应用，点击任一行查看应用详情与限额。
    /// </summary>
    private Element RenderTopAppsCard(HomeSummaryDto data)
    {
        var visibleApps = data.TopApps.Take(5).ToList();

        var header = UsageCharts.SwissSectionHeader(
            title: "最常用应用",
            subtitle: "前 5 名 · 点击任一行查看详情与限额",
            trailing: HyperlinkButton("查看全部", onClick: () => Props.OnOpenScreen("day", data.Day))
                .Padding(6, 4, 0, 4)
                .VAlign(VerticalAlignment.Center)
                .AutomationName("查看全部屏幕使用应用"));

        if (visibleApps.Count == 0)
        {
            return UsageCharts.SwissCard(
                VStack(12,
                    header,
                    Body("今日尚无应用活跃记录。")
                        .Foreground(Theme.SecondaryText)
                        .Margin(0, 8, 0, 8)));
        }

        var rows = new List<Element>(visibleApps.Count);
        foreach (var app in visibleApps)
        {
            var capturedAppId = app.AppId;
            var pctText = $"{Math.Round(app.Share * 100)}%";
            var shareClamped = Math.Clamp(app.Share, 0.02, 1.0);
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

            var titleAndCategory = FlexRow(
                BodyStrong(app.Name)
                    .Foreground(Theme.PrimaryText)
                    .MaxLines(1)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .ToolTip($"{app.Name} ({app.ExeName})")
                    .Flex(shrink: 1, minWidth: 0),
                UsageCharts.CategoryPill(app.Category)
                    .Flex(shrink: 0)
            ) with
            {
                ColumnGap = 8,
                AlignItems = FlexAlign.Center
            };

            var rowContent = (Grid(
                columns: [GridSize.Px(28), GridSize.Star(), GridSize.Px(42), GridSize.Px(76), GridSize.Px(14)],
                rows: [GridSize.Auto],
                UsageCharts.AppIcon(app.IconPath, app.ColorIndex, 28)
                    .Grid(column: 0)
                    .VAlign(VerticalAlignment.Center),
                VStack(5, titleAndCategory, progressTrack)
                    .Grid(column: 1)
                    .VAlign(VerticalAlignment.Center),
                Caption(pctText)
                    .FontSize(12)
                    .Foreground(Theme.SecondaryText)
                    .Set(SetTabularNumerals)
                    .HAlign(HorizontalAlignment.Right)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 2),
                Body(app.DurationText)
                    .FontSize(13)
                    .SemiBold()
                    .Foreground(Theme.PrimaryText)
                    .Set(SetTabularNumerals)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .ToolTip(app.DurationText)
                    .HAlign(HorizontalAlignment.Right)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 3),
                FluentSystemIcons.Glyph(FluentSystemIcons.ChevronRight, size: 12, foreground: Theme.TertiaryText)
                    .HAlign(HorizontalAlignment.Right)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 4)) with
            {
                ColumnSpacing = 12
            });

            rows.Add(
                Button(rowContent, () => Props.OnOpenAppDetail(capturedAppId, data.Day))
                    .SubtleButton()
                    .BorderThickness(0)
                    .Padding(8, 8, 8, 8)
                    .Margin(-8, 0, -8, 0)
                    .CornerRadius(6)
                    .HAlign(HorizontalAlignment.Stretch)
                    .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                    .AutomationName($"{app.Name}，{app.DurationText}，占比 {pctText}")
                    .WithKey($"top-app-{app.AppId}"));
        }

        return UsageCharts.SwissCard(VStack(0, header.Margin(0, 0, 0, 12), VStack(2, rows.ToArray())));
    }

    /// <summary>
    /// 「本周 7 天趋势」卡：总计徽标 + 柱图 + 3 列紧凑摘要条（活跃日均 / 本周峰值 / 较昨同时段）。
    /// </summary>
    private Element RenderWeekTrendCard(HomeSummaryDto data)
    {
        var activeDays = data.WeekDays.Where(d => d.Secs > 0).ToList();
        var weekTotalSecs = activeDays.Sum(d => d.Secs);
        var avgSecs = activeDays.Count > 0 ? weekTotalSecs / activeDays.Count : 0L;
        var peakDay = activeDays.OrderByDescending(d => d.Secs).FirstOrDefault();

        var totalBadge = weekTotalSecs > 0
            ? Border(
                Caption($"累计 {FormatCompactDuration(weekTotalSecs)}")
                    .FontSize(12)
                    .Foreground(Theme.SecondaryText)
                    .Set(SetTabularNumerals)
            )
            .Background(Theme.SubtleFill)
            .WithBorder(UsageCharts.CardStroke, 1)
            .CornerRadius(4)
            .Padding(8, 3, 8, 3)
            .VAlign(VerticalAlignment.Center)
            : null;

        var trailingChildren = new List<Element>(2);
        if (totalBadge is not null) trailingChildren.Add(totalBadge);
        trailingChildren.Add(
            HyperlinkButton("周视图", onClick: () => Props.OnOpenScreen("week", data.Day))
                .Padding(6, 4, 0, 4)
                .VAlign(VerticalAlignment.Center)
                .AutomationName("打开本周趋势周视图"));

        var header = UsageCharts.SwissSectionHeader(
            title: "本周 7 天趋势",
            subtitle: "点击柱条切换查看对应日期",
            trailing: HStack(8, trailingChildren.ToArray()).VAlign(VerticalAlignment.Center));

        var chart = UsageCharts.WeekBarChart(
            data.WeekDays,
            maxBarHeight: 112,
            onSelectDay: day => Props.OnOpenScreen("day", day));

        var avgText = avgSecs > 0 ? FormatCompactDuration(avgSecs) : "0m";
        var peakText = peakDay is not null ? $"{peakDay.Label} {FormatCompactDuration(peakDay.Secs)}" : "—";

        string thirdLabel;
        string thirdValue;
        if (data.DeltaSecs is long delta)
        {
            thirdLabel = "较昨同时段";
            thirdValue = delta == 0
                ? "持平"
                : delta > 0
                    ? $"多 {FormatCompactDuration(delta)}"
                    : $"少 {FormatCompactDuration(-delta)}";
        }
        else
        {
            thirdLabel = "活跃天数";
            thirdValue = $"{activeDays.Count} / {Math.Max(1, data.WeekDays.Count)} 天";
        }

        Element SummaryCell(string label, string val, int col) =>
            VStack(2,
                Caption(label)
                    .FontSize(12)
                    .Foreground(Theme.SecondaryText),
                BodyStrong(val)
                    .FontSize(13)
                    .Foreground(Theme.PrimaryText)
                    .MaxLines(1)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .ToolTip(val)
                    .Set(SetTabularNumerals)
            ).Grid(column: col);

        var summaryStrip = Border(
            Grid(
                columns: [GridSize.Star(), GridSize.Star(), GridSize.Star()],
                rows: [GridSize.Auto],
                SummaryCell("活跃日均", avgText, 0),
                SummaryCell("本周峰值", peakText, 1),
                SummaryCell(thirdLabel, thirdValue, 2)) with
            {
                ColumnSpacing = 12
            }
        )
        .Background(Theme.SubtleFill)
        .WithBorder(UsageCharts.CardStroke, 1)
        .CornerRadius(6)
        .Padding(12, 10, 12, 10)
        .HAlign(HorizontalAlignment.Stretch);

        return UsageCharts.SwissCard(VStack(12, header, chart, summaryStrip));
    }

    /// <summary>
    /// 键鼠一行摘要卡：展示按键、点击、鼠标里程，点击进入键盘与鼠标页。
    /// </summary>
    private Element RenderInputSummaryCard(HomeSummaryDto data)
    {
        var summaryLine = $"按键 {data.Input.KeysText} · 点击 {data.Input.ClicksText} · 鼠标里程 {data.Input.MouseDistanceText}";
        var content = (Grid(
            columns: [GridSize.Px(32), GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            Border(
                FluentSystemIcons.Glyph(FluentSystemIcons.Keyboard, size: 16, foreground: Theme.AccentText)
            )
            .Size(32, 32)
            .CornerRadius(6)
            .Background(Theme.SubtleFill)
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 0),
            VStack(2,
                BodyStrong(summaryLine)
                    .Foreground(Theme.PrimaryText)
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Set(SetTabularNumerals),
                Caption("仅计数，不记录内容")
                    .Foreground(Theme.SecondaryText)
            ).VAlign(VerticalAlignment.Center).Grid(column: 1),
            FluentSystemIcons.Glyph(FluentSystemIcons.ChevronRight, size: 12, foreground: Theme.TertiaryText)
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 2)) with
        {
            ColumnSpacing = 12
        });

        return ApplySwissCardButtonStyle(
            Button(content, Props.OnOpenKeyboard)
                .Padding(20, 14, 20, 14)
                .CornerRadius(8)
                .HAlign(HorizontalAlignment.Stretch)
                .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                .AutomationName($"{summaryLine}，点击打开键盘与鼠标页"));
    }

    /// <summary>
    /// 「往日回响」对比卡（仅当上周同日存在记录时展示）。
    /// </summary>
    private Element RenderEchoBackCard(HomeEchoBackDto echo)
    {
        var topAppHint = string.IsNullOrWhiteSpace(echo.TopAppName) ? "" : $" · 首位应用 {echo.TopAppName}";
        var content = (Grid(
            columns: [GridSize.Px(32), GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            Border(
                FluentSystemIcons.Glyph(FluentSystemIcons.History, size: 16, foreground: Theme.AccentText)
            )
            .Size(32, 32)
            .CornerRadius(6)
            .Background(Theme.SubtleFill)
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 0),
            VStack(2,
                HStack(6,
                    BodyStrong("往日回响").Foreground(Theme.PrimaryText),
                    Caption($"上周同日（{echo.DateLabel}）").Foreground(Theme.SecondaryText)
                ),
                Caption($"屏幕活跃 {echo.DurationText}{topAppHint}")
                    .Foreground(Theme.SecondaryText)
                    .MaxLines(1)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .ToolTip($"屏幕活跃 {echo.DurationText}{topAppHint}")
            ).VAlign(VerticalAlignment.Center).Grid(column: 1),
            HStack(4,
                Caption("查看那天").Foreground(Theme.AccentText).SemiBold(),
                FluentSystemIcons.Glyph(FluentSystemIcons.ChevronRight, size: 12, foreground: Theme.AccentText)
            ).VAlign(VerticalAlignment.Center).Grid(column: 2)) with
        {
            ColumnSpacing = 12
        });

        return ApplySwissCardButtonStyle(
            Button(content, () => Props.OnOpenScreen("day", echo.Day))
                .Padding(20, 14, 20, 14)
                .CornerRadius(8)
                .HAlign(HorizontalAlignment.Stretch)
                .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                .AutomationName($"回顾上周同日 {echo.DateLabel}，屏幕活跃 {echo.DurationText}"));
    }

    private Element RenderEmptyGuideCard(bool daemonRunning, bool daemonBusy, Action onLaunchDaemon, Action onRefresh)
    {
        var primaryBtn = daemonRunning
            ? Button(
                HStack(6, FluentSystemIcons.Glyph(FluentSystemIcons.ArrowSync, size: 14), TextBlock("刷新数据")),
                onRefresh)
                .AccentButton()
                .AutomationName("刷新今日屏幕使用数据")
            : Button(
                HStack(6, FluentSystemIcons.Glyph(FluentSystemIcons.Play, size: 14), TextBlock(daemonBusy ? "正在启动…" : "启动后台服务")),
                onLaunchDaemon)
                .AccentButton()
                .IsEnabled(!daemonBusy)
                .AutomationName("启动后台记录服务");

        return UsageCharts.SwissCard(
            VStack(12,
                FluentSystemIcons.Glyph(FluentSystemIcons.Clock, size: 32, foreground: Theme.AccentText)
                    .HAlign(HorizontalAlignment.Left),
                Subtitle("今日尚无屏幕使用记录"),
                Body("保持后台记录开启，正常使用应用 1–2 分钟后即可看到今日时间轴、键鼠统计与趋势图。所有数据仅保存在本机。")
                    .Foreground(Theme.SecondaryText)
                    .TextWrapping(TextWrapping.WrapWholeWords),
                HStack(8,
                    primaryBtn,
                    Button("打开设置", Props.OnOpenSettings).AutomationName("打开设置页")
                ).Margin(0, 4, 0, 0)
            )
        );
    }

    private static ButtonElement ApplySwissCardButtonStyle(ButtonElement btn) =>
        btn.BorderThickness(1)
           .Resources(r => r
               .Set("ButtonBackground", UsageCharts.CardBackground)
               .Set("ButtonBackgroundPointerOver", UsageCharts.CardHover)
               .Set("ButtonBackgroundPressed", UsageCharts.CardPressed)
               .Set("ButtonBackgroundDisabled", UsageCharts.CardBackground)
               .Set("ButtonBorderBrush", UsageCharts.CardStroke)
               .Set("ButtonBorderBrushPointerOver", UsageCharts.CardStroke)
               .Set("ButtonBorderBrushPressed", UsageCharts.CardStroke)
               .Set("ButtonBorderBrushDisabled", UsageCharts.CardStroke));

    private static void ConfigureVerticalScroll(ScrollViewer sv)
    {
        sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        sv.HorizontalScrollMode = ScrollMode.Disabled;
    }

    private static void SetTabularNumerals(TextBlock tb) =>
        Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);

    private static string FormatCompactDuration(long secs)
    {
        if (secs <= 0) return "0m";
        var mins = Math.Max(1L, secs / 60);
        var h = mins / 60;
        var m = mins % 60;
        if (h == 0) return $"{m}m";
        return m == 0 ? $"{h}h" : $"{h}h {m}m";
    }
}
