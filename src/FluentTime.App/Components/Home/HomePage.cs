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
using Windows.UI;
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
    private static readonly string[] TopAppsViewLabels = ["按应用", "按分类"];

    public override Element Render()
    {
        // 所有 Hooks 严格位于顶部无条件调用
        var (summary, setSummary) = UseState<HomeSummaryDto?>(null, threadSafe: true);
        var (loading, setLoading) = UseState(true, threadSafe: true);
        var (refreshing, setRefreshing) = UseState(false, threadSafe: true);
        var (errorText, setErrorText) = UseState<string?>(null, threadSafe: true);
        var (daemonBusy, setDaemonBusy) = UseState(false, threadSafe: true);
        var (quickToggleBusy, setQuickToggleBusy) = UseState(false, threadSafe: true);
        var (daemonNotice, setDaemonNotice) = UseState<string?>(null, threadSafe: true);
        var (groupByCategory, setGroupByCategory) = UseState(false);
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
                        ? (res.Data.Running ? $"后台服务已启动（PID {res.Data.Pid}）。" : "已发送启动指令，后台服务正在初始化。")
                        : (res.ErrorMessage ?? "启动后台服务失败，请检查 FluentTimeDaemon.exe 是否存在。"));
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

        void ToggleQuickReminder(string kind, bool nextEnabled)
        {
            if (quickToggleBusy || summary is null) return;
            var dispatcher = DispatcherQueue.GetForCurrentThread();
            var nextTick = refreshTick + 1;
            setQuickToggleBusy(true);
            _ = Task.Run(async () =>
            {
                var res = await CoreBridge.QuickToggleReminderAsync(kind, nextEnabled).ConfigureAwait(false);
                if (!mountedRef.Current) return;
                void Apply()
                {
                    if (!mountedRef.Current) return;
                    setQuickToggleBusy(false);
                    if (res.IsOk)
                    {
                        setRefreshTick(nextTick);
                        Props.OnDataMutated();
                    }
                    else
                    {
                        setDaemonNotice(res.ErrorMessage ?? "切换提醒开关失败。");
                    }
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
            RenderSwissHeader(data, isWide, refreshing, TriggerRefresh).WithKey("home-header")
        };

        // 异常与后台状态提示横幅
        var banners = BuildStatusBanners(
            data,
            errorText,
            daemonNotice,
            daemonBusy,
            () => setErrorText(null),
            () => setDaemonNotice(null),
            TriggerRefresh,
            LaunchDaemon,
            ResumeDaemon);
        if (banners.Count > 0)
        {
            bodyChildren.Add(VStack(8, banners.ToArray()).WithKey("home-banners"));
        }

        if (isEmptyData)
        {
            bodyChildren.Add(RenderEmptyGuideCard(data.Daemon.Running, daemonBusy, LaunchDaemon, TriggerRefresh).WithKey("home-empty"));
        }
        else
        {
            // 1. 「今日屏幕时间」单卡头部行 + 像素对齐 24h 可悬停时间轴 + 齐左图例行
            bodyChildren.Add(RenderScreenTimeHeroBlock(data).WithKey("home-screen-hero"));

            // 2. 三列一体「键鼠输入与客观换算」瑞士网格卡片（严格 20px 左轴对齐，无双重嵌套缩进）
            bodyChildren.Add(RenderUnifiedInputCard(data, isMedium).WithKey("home-input-strip"));

            // 3. 非对称 Bento 双栏（1.32* : 1*，16px 间距）
            var leftColItems = new List<Element>
            {
                RenderTopAppsCard(data, groupByCategory, setGroupByCategory).WithKey("home-top-apps")
            };
            if (data.LastWeekSameDay is { } echo)
            {
                leftColItems.Add(RenderEchoBackCard(echo).WithKey("home-echo-back"));
            }
            var leftCol = VStack(16, leftColItems.ToArray());

            var rightCol = VStack(16,
                RenderWeekTrendCard(data).WithKey("home-week-trend"),
                RenderFocusGuardCard(data, quickToggleBusy, ToggleQuickReminder).WithKey("home-focus-guard"));

            if (isWide)
            {
                bodyChildren.Add(
                    (Grid(
                        columns: [GridSize.Star(1.32), GridSize.Star(1)],
                        rows: [GridSize.Auto],
                        leftCol.Grid(column: 0),
                        rightCol.Grid(column: 1)) with
                    {
                        ColumnSpacing = 16
                    })
                    .WithKey("home-bento-wide"));
            }
            else
            {
                bodyChildren.Add(VStack(16, leftCol, rightCol).WithKey("home-bento-stack"));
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
    /// 瑞士国际排版页头：左侧 28px Bold「主页」+ 12px 日期与记录天数副标题；
    /// 右侧等高 36px 状态胶囊条（应用限额状态 + 周报快捷入口 + 刷新图标），严格与页头块底部对齐，零悬停闪烁。
    /// </summary>
    private Element RenderSwissHeader(HomeSummaryDto data, bool isWide, bool refreshing, Action onRefresh)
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

        var approachingCount = data.AppLimits.Count(l =>
            l.Enabled && l.MinutesPerDay > 0 && l.UsedSecs >= l.MinutesPerDay * 60.0 * 0.8);
        var enabledLimitCount = data.AppLimits.Count(l => l.Enabled);

        ThemeRef limitDot = approachingCount > 0
            ? Theme.SystemCaution
            : enabledLimitCount > 0
                ? Theme.SystemSuccess
                : Theme.SystemNeutral;
        var limitText = approachingCount > 0
            ? $"{approachingCount} 项限额接近上限"
            : enabledLimitCount > 0
                ? $"今日限额正常（{enabledLimitCount}）"
                : "配置提醒与限额";

        var limitPill = ApplySwissCardButtonStyle(
            Button(
                HStack(8,
                    Border(Empty())
                        .Size(8, 8)
                        .CornerRadius(4)
                        .Background(limitDot)
                        .VAlign(VerticalAlignment.Center),
                    Caption(limitText)
                        .FontSize(12)
                        .Foreground(Theme.PrimaryText)
                        .VAlign(VerticalAlignment.Center)
                ).VAlign(VerticalAlignment.Center),
                Props.OnOpenNotifications)
            .MinHeight(36)
            .Padding(12, 0, 12, 0)
            .CornerRadius(6)
            .VerticalContentAlignment(VerticalAlignment.Center)
            .ToolTip("打开提醒与限额管理")
            .AutomationName(limitText));

        var reportText = data.WeeklyReportAvailable ? "上周周报已生成" : "查看周期报告";
        var reportTip = data.WeeklyReportAvailable && !string.IsNullOrWhiteSpace(data.WeeklyReportLabel)
            ? $"{data.WeeklyReportLabel} · 点击查看周期报告"
            : "打开周期报告";

        var reportPill = ApplySwissCardButtonStyle(
            Button(
                HStack(8,
                    FluentSystemIcons.Glyph(FluentSystemIcons.DataBarVertical, size: 14, foreground: Theme.AccentText),
                    Caption(reportText)
                        .FontSize(12)
                        .Foreground(Theme.PrimaryText)
                        .VAlign(VerticalAlignment.Center)
                ).VAlign(VerticalAlignment.Center),
                Props.OnOpenReports)
            .MinHeight(36)
            .Padding(12, 0, 12, 0)
            .CornerRadius(6)
            .VerticalContentAlignment(VerticalAlignment.Center)
            .ToolTip(reportTip)
            .AutomationName(reportText));

        var refreshBtn = ApplySwissCardButtonStyle(
            Button(
                FluentSystemIcons.Glyph(FluentSystemIcons.ArrowSync, size: 14, foreground: Theme.SecondaryText),
                onRefresh)
            .IsEnabled(!refreshing)
            .MinWidth(36)
            .MinHeight(36)
            .Padding(0)
            .CornerRadius(6)
            .HorizontalContentAlignment(HorizontalAlignment.Center)
            .VerticalContentAlignment(VerticalAlignment.Center)
            .ToolTip("立即刷新今日统计（每 10 秒自动静默同步）")
            .AutomationName("刷新今日统计"));

        var rightPills = (FlexRow(limitPill, reportPill, refreshBtn) with
        {
            Wrap = FlexWrap.Wrap,
            ColumnGap = 8,
            RowGap = 8,
            AlignItems = FlexAlign.Center
        });

        if (isWide)
        {
            return (Grid(
                columns: [GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto],
                leftTitle.Grid(column: 0).VAlign(VerticalAlignment.Bottom),
                rightPills.Grid(column: 1).HAlign(HorizontalAlignment.Right).VAlign(VerticalAlignment.Bottom)) with
            {
                ColumnSpacing = 16
            });
        }

        return VStack(12, leftTitle, rightPills);
    }

    private List<Element> BuildStatusBanners(
        HomeSummaryDto data,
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
    /// 「今日屏幕时间」瑞士网格主卡：无多余嵌套的简洁头部行（标题 + 36px 等宽大数字 + 中性环比胶囊 | 右侧详情链接精确基线对齐）
    /// + 像素对齐 24h 可悬停时间轴 + 与左缘笔直对齐的图例行。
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

            // 负水平边距抵消按钮 6px 内边距，使首枚图例色点与时间轴左缘精准成一条垂直线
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
    /// 三列一体「按键 / 点击 / 鼠标里程」客观换算瑞士卡片：
    /// 外层单卡片严格 20px 内边距，3 个同构等宽列严格从 20px 垂直轴起排，消除双重嵌套缩进错位。
    /// </summary>
    private Element RenderUnifiedInputCard(HomeSummaryDto data, bool isMedium)
    {
        var keysSub = !string.IsNullOrWhiteSpace(data.KeysConvertText)
            ? data.KeysConvertText
            : "今日累计按键次数（仅计数）";

        var clicksSub = !string.IsNullOrWhiteSpace(data.ClicksConvertText)
            ? data.ClicksConvertText
            : $"左键 {FormatCompactNumber(data.Input.Lclick)} · 右键 {FormatCompactNumber(data.Input.Rclick)}";

        var mouseSub = !string.IsNullOrWhiteSpace(data.MouseConvertText)
            ? data.MouseConvertText
            : $"滚轮累计滚动 {FormatCompactNumber(data.Input.Scroll)} 次";

        var accentBlue = Props.IsDark ? Color.FromArgb(255, 0x60, 0xCD, 0xFF) : Color.FromArgb(255, 0x00, 0x67, 0xC0);
        var accentTeal = Props.IsDark ? Color.FromArgb(255, 0x4C, 0xC2, 0xB8) : Color.FromArgb(255, 0x00, 0x82, 0x72);
        var accentAmber = Props.IsDark ? Color.FromArgb(255, 0xF5, 0xB9, 0x51) : Color.FromArgb(255, 0xC1, 0x74, 0x00);

        Element BuildMetricCell(string iconGlyph, Color iconColor, string title, string value, string subtext, string key)
        {
            var tintBg = Color.FromArgb(Props.IsDark ? (byte)36 : (byte)24, iconColor.R, iconColor.G, iconColor.B);
            var cellBody = VStack(8,
                HStack(8,
                    Border(
                        FluentSystemIcons.Glyph(iconGlyph, size: 15, foreground: new SolidColorBrush(iconColor))
                    )
                    .Size(28, 28)
                    .CornerRadius(6)
                    .Background(new SolidColorBrush(tintBg)),
                    Caption(title)
                        .FontSize(12)
                        .Foreground(Theme.SecondaryText)
                        .SemiBold()
                        .VAlign(VerticalAlignment.Center)
                ),
                Subtitle(value)
                    .FontSize(26)
                    .SemiBold()
                    .Foreground(Theme.PrimaryText)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .Set(SetTabularNumerals),
                Caption(subtext)
                    .FontSize(12)
                    .Foreground(Theme.SecondaryText)
                    .MaxLines(2)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .ToolTip(subtext)
            );

            // 负边距与内部 Padding 对称抵消：内容左缘严格锁定在 20px 瑞士对齐轴，悬停柔色底板不压边不闪烁
            return Button(cellBody, Props.OnOpenKeyboard)
                .SubtleButton()
                .BorderThickness(0)
                .Padding(10, 8, 10, 8)
                .Margin(-10, -8, -10, -8)
                .CornerRadius(6)
                .HAlign(HorizontalAlignment.Stretch)
                .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                .VerticalContentAlignment(VerticalAlignment.Top)
                .AutomationName($"{title} {value}，{subtext}")
                .WithKey(key);
        }

        var c0 = BuildMetricCell(FluentSystemIcons.Keyboard, accentBlue, "键盘按键", data.Input.KeysText, keysSub, "in-keys");
        var c1 = BuildMetricCell(FluentSystemIcons.CursorClick, accentTeal, "鼠标点击", data.Input.ClicksText, clicksSub, "in-clicks");
        var c2 = BuildMetricCell(FluentSystemIcons.Cursor, accentAmber, "鼠标里程", data.Input.MouseDistanceText, mouseSub, "in-mouse");

        if (isMedium)
        {
            var vDivider1 = Border(Empty())
                .Width(1)
                .Background(UsageCharts.CardStroke)
                .VAlign(VerticalAlignment.Stretch);
            var vDivider2 = Border(Empty())
                .Width(1)
                .Background(UsageCharts.CardStroke)
                .VAlign(VerticalAlignment.Stretch);

            return UsageCharts.SwissCard(
                Grid(
                    columns: [GridSize.Star(), GridSize.Px(1), GridSize.Star(), GridSize.Px(1), GridSize.Star()],
                    rows: [GridSize.Auto],
                    c0.Grid(column: 0),
                    vDivider1.Grid(column: 1),
                    c1.Grid(column: 2),
                    vDivider2.Grid(column: 3),
                    c2.Grid(column: 4)) with
                {
                    ColumnSpacing = 20
                });
        }

        return UsageCharts.SwissCard(
            VStack(16,
                c0,
                Border(Empty()).Height(1).Background(UsageCharts.CardStroke),
                c1,
                Border(Empty()).Height(1).Background(UsageCharts.CardStroke),
                c2));
    }

    /// <summary>
    /// 最常用应用卡片：右上角采用零闪烁 UsageCharts.SegmentedSwitch(["按应用", "按分类"]) + 对齐「查看全部」链接；
    /// 每一行采用瑞士表格式定宽列网格（28px 图标 | 弹性名+齐高分类标签+进度条 | 42px 占比% | 76px 时长 | 14px 箭头）。
    /// </summary>
    private Element RenderTopAppsCard(
        HomeSummaryDto data,
        bool groupByCategory,
        Action<bool> setGroupByCategory)
    {
        var trailing = HStack(8,
            UsageCharts.SegmentedSwitch(
                TopAppsViewLabels,
                groupByCategory ? 1 : 0,
                idx => setGroupByCategory(idx == 1),
                keyPrefix: "home-top-apps-mode"),
            HyperlinkButton("查看全部", onClick: () => Props.OnOpenScreen("day", data.Day))
                .Padding(6, 4, 0, 4)
                .VAlign(VerticalAlignment.Center)
                .AutomationName("查看全部屏幕使用应用")
        ).VAlign(VerticalAlignment.Center);

        var header = UsageCharts.SwissSectionHeader(
            title: groupByCategory ? "今日分类分布" : "最常用应用",
            subtitle: groupByCategory
                ? "按应用分类自动归组"
                : $"活跃 {data.TopApps.Count} 个应用 · 点击任一行查看详情与限额",
            trailing: trailing);

        if (data.TopApps.Count == 0)
        {
            return UsageCharts.SwissCard(
                VStack(12,
                    header,
                    Body("今日尚无应用活跃记录。")
                        .Foreground(Theme.SecondaryText)
                        .Margin(0, 8, 0, 8)));
        }

        if (groupByCategory)
        {
            var totalSecs = Math.Max(1L, data.TopApps.Sum(a => a.Secs));
            var groups = data.TopApps
                .GroupBy(a => string.IsNullOrWhiteSpace(a.Category) ? "其他" : a.Category)
                .Select(g => new
                {
                    Category = g.Key,
                    Secs = g.Sum(x => x.Secs),
                    Count = g.Count(),
                    TopNames = string.Join("、", g.Take(3).Select(x => x.Name)),
                    ColorIndex = g.First().ColorIndex
                })
                .OrderByDescending(g => g.Secs)
                .ToList();

            var catRows = new List<Element>(groups.Count);
            foreach (var grp in groups)
            {
                var share = Math.Clamp((double)grp.Secs / totalSecs, 0.02, 1.0);
                var pctText = $"{Math.Round((double)grp.Secs / totalSecs * 100)}%";
                var catColor = DataVizPalette.ColorAt(grp.ColorIndex);
                var badgeTint = Color.FromArgb(Props.IsDark ? (byte)42 : (byte)28, catColor.R, catColor.G, catColor.B);
                var initial = grp.Category.Length > 0 ? grp.Category[..1] : "其";
                var durText = FormatDurationZh(grp.Secs);

                var track = Border(
                    Grid(
                        columns: [GridSize.Star(share), GridSize.Star(Math.Max(0.001, 1.0 - share))],
                        rows: [GridSize.Px(4)],
                        Border(Empty())
                            .CornerRadius(2)
                            .Background(new SolidColorBrush(catColor))
                            .Grid(column: 0),
                        Empty().Grid(column: 1)
                    )
                )
                .Height(4)
                .CornerRadius(2)
                .Background(Theme.SubtleFill);

                var catBadge = Border(
                    Caption(initial)
                        .FontSize(12)
                        .SemiBold()
                        .Foreground(new SolidColorBrush(catColor))
                        .HAlign(HorizontalAlignment.Center)
                        .VAlign(VerticalAlignment.Center)
                )
                .Size(28, 28)
                .CornerRadius(6)
                .Background(new SolidColorBrush(badgeTint))
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 0);

                var nameRow = (FlexRow(
                    BodyStrong(grp.Category)
                        .Foreground(Theme.PrimaryText)
                        .MaxLines(1)
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .Flex(shrink: 1, minWidth: 0),
                    Caption($"· {grp.Count} 个应用")
                        .FontSize(12)
                        .Foreground(Theme.SecondaryText)
                        .Flex(shrink: 0)
                ) with
                {
                    ColumnGap = 6,
                    AlignItems = FlexAlign.Center
                });

                var rowGrid = (Grid(
                    columns: [GridSize.Px(28), GridSize.Star(), GridSize.Px(42), GridSize.Px(76), GridSize.Px(14)],
                    rows: [GridSize.Auto],
                    catBadge,
                    VStack(5,
                        nameRow,
                        track,
                        Caption(grp.TopNames)
                            .FontSize(12)
                            .Foreground(Theme.TertiaryText)
                            .MaxLines(1)
                            .TextTrimming(TextTrimming.CharacterEllipsis)
                            .ToolTip(grp.TopNames)
                    ).VAlign(VerticalAlignment.Center).Grid(column: 1),
                    Caption(pctText)
                        .FontSize(12)
                        .Foreground(Theme.SecondaryText)
                        .Set(SetTabularNumerals)
                        .HAlign(HorizontalAlignment.Right)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(column: 2),
                    Body(durText)
                        .FontSize(13)
                        .SemiBold()
                        .Foreground(Theme.PrimaryText)
                        .Set(SetTabularNumerals)
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .ToolTip(durText)
                        .HAlign(HorizontalAlignment.Right)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(column: 3),
                    Empty().Grid(column: 4)) with
                {
                    ColumnSpacing = 12
                })
                .Padding(0, 8, 0, 8)
                .WithKey($"cat-{grp.Category}");

                catRows.Add(rowGrid);
            }

            return UsageCharts.SwissCard(VStack(0, header.Margin(0, 0, 0, 12), VStack(2, catRows.ToArray())));
        }

        var rows = new List<Element>(data.TopApps.Count);
        foreach (var app in data.TopApps)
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

            // 严格瑞士时刻表定宽列：28px 图标 | 弹性应用名+分类+进度条 | 42px 占比% | 76px 时长 | 14px 箭头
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

            // 负水平边距抵消按钮 8px 内边距：图标左缘与箭头右缘严格对齐 20px 瑞士卡片基准线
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
    /// 「往日回响」轻量化对比卡（仅当上周同一天存在记录时展示，20px 左右内边距严格对齐全页瑞士垂直轴）。
    /// </summary>
    private Element RenderEchoBackCard(HomeEchoBackDto echo)
    {
        var topAppHint = string.IsNullOrWhiteSpace(echo.TopAppName) ? "" : $" · 首位应用 {echo.TopAppName}";
        var content = (Grid(
            columns: [GridSize.Px(32), GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            Border(
                FluentSystemIcons.Glyph(FluentSystemIcons.Calendar, size: 16, foreground: Theme.AccentText)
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

    /// <summary>
    /// 「本周 7 天趋势」卡：右上角中性总计徽标 + 柱图 + 3 列紧凑摘要条（活跃日均 / 本周峰值 / 今日较昨）。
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
    /// 「专注守护与限额」内联控制卡：久坐 / 护眼开关与今日限额进度严格左右齐平于 20px 瑞士基准线。
    /// </summary>
    private Element RenderFocusGuardCard(
        HomeSummaryDto data,
        bool busy,
        Action<string, bool> onToggleQuick)
    {
        var header = UsageCharts.SwissSectionHeader(
            title: "专注守护与限额",
            subtitle: "快捷切换本机提醒规则",
            trailing: HyperlinkButton("全部规则", onClick: Props.OnOpenNotifications)
                .Padding(6, 4, 0, 4)
                .VAlign(VerticalAlignment.Center)
                .AutomationName("管理全部提醒与限额规则"));

        Element QuickRuleRow(string iconGlyph, string title, string desc, bool isOn, string kind)
        {
            return (Grid(
                columns: [GridSize.Px(28), GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto],
                Border(
                    FluentSystemIcons.Glyph(iconGlyph, size: 15, foreground: isOn ? Theme.AccentText : Theme.SecondaryText)
                )
                .Size(28, 28)
                .CornerRadius(6)
                .Background(Theme.SubtleFill)
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 0),
                VStack(2,
                    Body(title).Foreground(Theme.PrimaryText),
                    Caption(desc)
                        .FontSize(12)
                        .Foreground(Theme.SecondaryText)
                        .MaxLines(1)
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                ).VAlign(VerticalAlignment.Center).Grid(column: 1),
                ToggleSwitch(isOn, next => onToggleQuick(kind, next), onContent: "", offContent: "")
                    .IsEnabled(!busy)
                    .MinWidth(0)
                    .Padding(0)
                    .HAlign(HorizontalAlignment.Right)
                    .HorizontalContentAlignment(HorizontalAlignment.Right)
                    .VAlign(VerticalAlignment.Center)
                    .AutomationName(title)
                    .Grid(column: 2)) with
            {
                ColumnSpacing = 12
            }).Padding(0, 6, 0, 6);
        }

        var items = new List<Element>
        {
            header,
            QuickRuleRow(
                FluentSystemIcons.DrinkCoffee,
                "久坐提醒",
                $"连续活跃 {data.SedentaryMinutes} 分钟后提醒起身活动",
                data.SedentaryEnabled,
                "sedentary"),
            Border(Empty()).Height(1).Background(UsageCharts.CardStroke),
            QuickRuleRow(
                FluentSystemIcons.Eye,
                "护眼 20-20-20",
                $"每 {data.EyeMinutes} 分钟提醒远眺 20 秒",
                data.EyeEnabled,
                "eye")
        };

        var enabledLimits = data.AppLimits.Where(l => l.Enabled).Take(3).ToList();
        if (enabledLimits.Count > 0)
        {
            items.Add(Border(Empty())
                .Height(1)
                .Background(UsageCharts.CardStroke)
                .Margin(0, 4, 0, 4));

            items.Add(Caption("今日应用限额进度")
                .FontSize(12)
                .Foreground(Theme.SecondaryText)
                .SemiBold()
                .Margin(0, 0, 0, 2));

            foreach (var lim in enabledLimits)
            {
                var limitSecs = Math.Max(60L, lim.MinutesPerDay * 60L);
                var ratio = Math.Clamp((double)lim.UsedSecs / limitSecs, 0.0, 1.0);
                var barToken = ratio >= 1.0
                    ? UsageCharts.SystemCritical
                    : ratio >= 0.8
                        ? Theme.SystemCaution
                        : Theme.Accent;

                var progress = Border(
                    Grid(
                        columns: [GridSize.Star(Math.Max(0.02, ratio)), GridSize.Star(Math.Max(0.001, 1.0 - Math.Max(0.02, ratio)))],
                        rows: [GridSize.Px(5)],
                        Border(Empty())
                            .CornerRadius(2.5)
                            .Background(barToken)
                            .Grid(column: 0),
                        Empty().Grid(column: 1)
                    )
                )
                .Height(5)
                .CornerRadius(2.5)
                .Background(Theme.SubtleFill);

                var rowBody = VStack(6,
                    Grid(
                        columns: [GridSize.Px(20), GridSize.Star(), GridSize.Auto],
                        rows: [GridSize.Auto],
                        UsageCharts.AppIcon(lim.IconPath, lim.ColorIndex, 20)
                            .VAlign(VerticalAlignment.Center)
                            .Grid(column: 0),
                        Body(lim.DisplayName)
                            .Foreground(Theme.PrimaryText)
                            .MaxLines(1)
                            .TextTrimming(TextTrimming.CharacterEllipsis)
                            .VAlign(VerticalAlignment.Center)
                            .Grid(column: 1),
                        Caption($"{lim.UsedText} / {lim.MinutesPerDay} 分钟")
                            .FontSize(12)
                            .Foreground(ratio >= 0.8 ? barToken : Theme.SecondaryText)
                            .Set(SetTabularNumerals)
                            .HAlign(HorizontalAlignment.Right)
                            .VAlign(VerticalAlignment.Center)
                            .Grid(column: 2)) with
                    {
                        ColumnSpacing = 8
                    },
                    progress
                );

                var capturedAppId = lim.AppId;
                items.Add(
                    Button(rowBody, () =>
                    {
                        if (capturedAppId is long aid && aid > 0) Props.OnOpenAppDetail(aid, data.Day);
                        else Props.OnOpenNotifications();
                    })
                    .SubtleButton()
                    .BorderThickness(0)
                    .Padding(8, 6, 8, 6)
                    .Margin(-8, 0, -8, 0)
                    .CornerRadius(6)
                    .HAlign(HorizontalAlignment.Stretch)
                    .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                    .AutomationName($"{lim.DisplayName}，今日已使用 {lim.UsedText}，限额 {lim.MinutesPerDay} 分钟")
                    .WithKey($"home-lim-{lim.ExeName}"));
            }
        }

        return UsageCharts.SwissCard(VStack(6, items.ToArray()));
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
                HStack(6, FluentSystemIcons.Glyph(FluentSystemIcons.Play, size: 14), TextBlock(daemonBusy ? "正在启动…" : "启动后台采集服务")),
                onLaunchDaemon)
                .AccentButton()
                .IsEnabled(!daemonBusy)
                .AutomationName("启动后台采集服务");

        return UsageCharts.SwissCard(
            VStack(12,
                FluentSystemIcons.Glyph(FluentSystemIcons.Clock, size: 32, foreground: Theme.AccentText)
                    .HAlign(HorizontalAlignment.Left),
                Subtitle("今日尚无屏幕使用记录"),
                Body("保持 FluentTimeDaemon 在后台运行后，您正常切换与使用应用 1–2 分钟即可看到今日时间轴、键鼠统计与趋势图。所有数据仅保存在本机 SQLite 数据库中。")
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

    private static string FormatCompactNumber(long n) =>
        n >= 10000 ? $"{n / 10000.0:0.0} 万" : n.ToString("N0");

    private static string FormatCompactDuration(long secs)
    {
        if (secs <= 0) return "0m";
        var mins = Math.Max(1L, secs / 60);
        var h = mins / 60;
        var m = mins % 60;
        if (h == 0) return $"{m}m";
        return m == 0 ? $"{h}h" : $"{h}h {m}m";
    }

    private static string FormatDurationZh(long secs)
    {
        var mins = secs / 60;
        if (mins <= 0) return secs > 0 ? "不到 1 分钟" : "0 分钟";
        if (mins < 60) return $"{mins} 分钟";
        var h = mins / 60;
        var m = mins % 60;
        return m == 0 ? $"{h} 小时" : $"{h} 小时 {m} 分";
    }
}
