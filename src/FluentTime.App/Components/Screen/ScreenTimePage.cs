using System;
using System.Collections.Generic;
using System.Globalization;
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

namespace FluentTime.App.Components.Screen;

internal sealed record ScreenTimePageProps(
    int DataVersion,
    bool IsDark,
    string Mode,
    string? Anchor,
    string? SearchQuery,
    Action<string, string?, string?> OnRouteStateChanged,
    Action<long, string, string?> OnOpenAppDetail,
    Action<string, string?> OnOpenReports);

internal sealed class ScreenTimePage : Component<ScreenTimePageProps>
{
    private readonly record struct ScreenViewCacheKey(string Mode, string Anchor, string SearchQuery);

    private static readonly string[] PeriodModeLabels = ["日", "周", "月"];
    private static readonly string[] GroupModeLabels = ["按应用", "按分类"];
    private static readonly Dictionary<ScreenViewCacheKey, double> ScrollOffsetCache = new();
    private static readonly Dictionary<ScreenViewCacheKey, bool> GroupModeCache = new();

    private static ScreenViewCacheKey MakeCacheKey(string mode, string? anchor, string? search) =>
        new(mode, anchor ?? string.Empty, (search ?? string.Empty).Trim());

    private static void SaveScrollOffset(ScreenViewCacheKey key, double offset)
    {
        if (ScrollOffsetCache.Count >= 32 && !ScrollOffsetCache.ContainsKey(key))
        {
            ScrollOffsetCache.Clear();
        }
        ScrollOffsetCache[key] = Math.Max(0.0, offset);
    }

    private static void SaveGroupMode(ScreenViewCacheKey key, bool byCategory)
    {
        if (GroupModeCache.Count >= 32 && !GroupModeCache.ContainsKey(key))
        {
            GroupModeCache.Clear();
        }
        GroupModeCache[key] = byCategory;
    }

    public override Element Render()
    {
        var initialMode = NormalizeMode(Props.Mode);
        var initialSearch = Props.SearchQuery ?? string.Empty;
        var initialKey = MakeCacheKey(initialMode, Props.Anchor, initialSearch);

        // 所有 Hooks 严格位于顶部无条件调用
        var (mode, setMode) = UseState(initialMode);
        var (anchor, setAnchor) = UseState(Props.Anchor);
        var (searchText, setSearchText) = UseState(initialSearch);
        var (groupByCategory, setGroupByCategory) = UseState(
            GroupModeCache.TryGetValue(initialKey, out var cachedGroup) && cachedGroup);
        var (period, setPeriod) = UseState<ScreenPeriodDto?>(null, threadSafe: true);
        var (periodLoading, setPeriodLoading) = UseState(true, threadSafe: true);
        var (periodError, setPeriodError) = UseState<string?>(null, threadSafe: true);
        var (refreshTick, setRefreshTick) = UseState(0);

        var lastPropModeRef = UseRef(Props.Mode);
        var lastPropAnchorRef = UseRef(Props.Anchor);
        var lastExternalSearch = UseRef(Props.SearchQuery);
        var scrollViewerRef = UseRef<ScrollViewer?>(null);
        var currentViewKeyRef = UseRef(initialKey);
        var pendingRestoreOffsetRef = UseRef<double?>(
            ScrollOffsetCache.TryGetValue(initialKey, out var cachedOffset) && cachedOffset > 0.5
                ? cachedOffset
                : null);
        var dataLoadedRef = UseRef(false);
        var isWide = UseBreakpoint(880);
        var isMedium = UseBreakpoint(640);

        currentViewKeyRef.Current = MakeCacheKey(mode, anchor, searchText);
        dataLoadedRef.Current = period is not null;

        // 外部路由状态同步到本地 state
        UseEffect(() =>
        {
            if (!string.Equals(Props.Mode, lastPropModeRef.Current, StringComparison.Ordinal))
            {
                lastPropModeRef.Current = Props.Mode;
                var normalized = NormalizeMode(Props.Mode);
                if (!string.Equals(normalized, mode, StringComparison.Ordinal))
                {
                    setMode(normalized);
                }
            }

            if (!string.Equals(Props.Anchor, lastPropAnchorRef.Current, StringComparison.Ordinal))
            {
                lastPropAnchorRef.Current = Props.Anchor;
                if (!string.Equals(Props.Anchor, anchor, StringComparison.Ordinal))
                {
                    setAnchor(Props.Anchor);
                }
            }
        }, Props.Mode, Props.Anchor ?? string.Empty);

        UseEffect(() =>
        {
            if (!string.Equals(Props.SearchQuery, lastExternalSearch.Current, StringComparison.Ordinal))
            {
                lastExternalSearch.Current = Props.SearchQuery;
                setSearchText(Props.SearchQuery ?? string.Empty);
            }
        }, Props.SearchQuery ?? string.Empty);

        // 拉取屏幕使用周期数据（日/周/月）
        UseEffect(() =>
        {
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
                setPeriodLoading(true);
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    var res = await CoreBridge.GetScreenPeriodAsync(mode, anchor, cts.Token).ConfigureAwait(false);
                    if (disposed || cts.IsCancellationRequested) return;

                    Dispatch(() =>
                    {
                        if (res.IsOk && res.Data is not null)
                        {
                            setPeriod(res.Data);
                            setPeriodError(null);
                        }
                        else
                        {
                            setPeriodError(res.ErrorMessage ?? "无法读取屏幕使用统计数据");
                        }
                        setPeriodLoading(false);
                    });
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    if (!disposed && !cts.IsCancellationRequested)
                    {
                        Dispatch(() =>
                        {
                            setPeriodError(ex.Message);
                            setPeriodLoading(false);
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
        }, mode, anchor ?? string.Empty, Props.DataVersion, refreshTick);

        // 数据加载完成后，从缓存恢复返回时的垂直滚动位置（如从应用详情页后退）
        UseEffect(() =>
        {
            var cancelled = false;

            if (period is not null)
            {
                if (pendingRestoreOffsetRef.Current is double targetOffset && targetOffset > 0.5)
                {
                    var dispatcher = DispatcherQueue.GetForCurrentThread();

                    void ApplyScroll()
                    {
                        if (cancelled) return;
                        if (scrollViewerRef.Current is { } sv)
                        {
                            sv.UpdateLayout();
                            sv.ChangeView(null, targetOffset, null, disableAnimation: true);
                        }
                        pendingRestoreOffsetRef.Current = null;
                    }

                    if (dispatcher is not null)
                    {
                        dispatcher.TryEnqueue(DispatcherQueuePriority.Low, ApplyScroll);
                    }
                    else
                    {
                        ApplyScroll();
                    }
                }
                else
                {
                    pendingRestoreOffsetRef.Current = null;
                }
            }

            return () => { cancelled = true; };
        }, period is not null);

        var filteredApps = UseMemo<IReadOnlyList<AppUsageRowDto>>(() =>
        {
            var list = period?.Apps;
            if (list is null || list.Count == 0) return [];
            var q = searchText.Trim();
            if (string.IsNullOrEmpty(q)) return list;
            return list
                .Where(a =>
                    a.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    a.ExeName.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    a.Category.Contains(q, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }, (object?)period ?? string.Empty, searchText);

        var pageInset = isWide ? 32.0 : (isMedium ? 24.0 : 16.0);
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
                Props.OnRouteStateChanged(next, anchor, string.IsNullOrWhiteSpace(searchText) ? null : searchText);
            }
        }

        void StepPeriod(int direction)
        {
            var baseKey = !string.IsNullOrWhiteSpace(period?.Anchor) ? period.Anchor : anchor;
            var current = TryParseDayKey(baseKey) ?? DateOnly.FromDateTime(DateTime.Today);
            var nextDate = mode switch
            {
                "week" => current.AddDays(direction * 7),
                "month" => current.AddMonths(direction),
                _ => current.AddDays(direction)
            };
            var today = DateOnly.FromDateTime(DateTime.Today);
            var nextAnchor = direction > 0 && nextDate >= today
                ? null
                : nextDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            setAnchor(nextAnchor);
            Props.OnRouteStateChanged(mode, nextAnchor, string.IsNullOrWhiteSpace(searchText) ? null : searchText);
        }

        void JumpToDay(string dayKey)
        {
            setMode("day");
            setAnchor(dayKey);
            Props.OnRouteStateChanged("day", dayKey, string.IsNullOrWhiteSpace(searchText) ? null : searchText);
        }

        void GoToday()
        {
            setAnchor(null);
            Props.OnRouteStateChanged(mode, null, string.IsNullOrWhiteSpace(searchText) ? null : searchText);
        }

        void PersistCurrentViewBeforeNavigate()
        {
            var normalizedQuery = string.IsNullOrWhiteSpace(searchText) ? null : searchText.Trim();
            var key = MakeCacheKey(mode, anchor, normalizedQuery);
            if (scrollViewerRef.Current is { } sv)
            {
                SaveScrollOffset(key, sv.VerticalOffset);
            }
            SaveGroupMode(key, groupByCategory);

            if (!string.Equals(normalizedQuery, Props.SearchQuery, StringComparison.Ordinal))
            {
                lastExternalSearch.Current = normalizedQuery;
                Props.OnRouteStateChanged(mode, anchor, normalizedQuery);
            }
        }

        void OpenAppDetail(long appId)
        {
            PersistCurrentViewBeforeNavigate();
            Props.OnOpenAppDetail(appId, mode, anchor);
        }

        void OpenReports()
        {
            PersistCurrentViewBeforeNavigate();
            Props.OnOpenReports(mode == "month" ? "month" : "week", anchor);
        }

        void SwitchGroupMode(bool byCategory)
        {
            setGroupByCategory(byCategory);
            SaveGroupMode(MakeCacheKey(mode, anchor, searchText), byCategory);
        }

        void RefreshNow() => setRefreshTick(refreshTick + 1);

        var rangeLabel = period?.RangeLabel ?? (string.IsNullOrWhiteSpace(anchor) ? "今天" : anchor);
        var canGoNext = period?.CanGoNext ?? !string.IsNullOrWhiteSpace(anchor);

        var headerBar = RenderPeriodHeader(
            mode,
            modeIndex,
            rangeLabel,
            canGoNext,
            isWide,
            SwitchMode,
            StepPeriod,
            GoToday,
            RefreshNow,
            OpenReports);

        var bodyChildren = new List<Element> { headerBar.WithKey("screen-header") };

        if (!string.IsNullOrWhiteSpace(periodError))
        {
            bodyChildren.Add(
                (InfoBar("加载屏幕使用数据失败", periodError) with
                {
                    IsOpen = true,
                    IsClosable = true,
                    Severity = InfoBarSeverity.Warning,
                    ActionButtonContent = "重试",
                    OnActionButtonClick = RefreshNow,
                    OnClosed = () => setPeriodError(null)
                })
                .WithKey("screen-err"));
        }

        if (periodLoading && period is null)
        {
            bodyChildren.Add(
                VStack(12,
                    ProgressRing().Size(32, 32).HAlign(HorizontalAlignment.Center),
                    Body("正在统计屏幕使用数据…").Foreground(Theme.SecondaryText).HAlign(HorizontalAlignment.Center)
                )
                .HAlign(HorizontalAlignment.Center)
                .Margin(0, 72, 0, 0)
                .WithKey("screen-loading"));
        }
        else if (period is not null)
        {
            // 1. 3 列核心汇总卡
            bodyChildren.Add(RenderPeriodSummaryCards(period, isMedium).WithKey("screen-summary-cards"));

            // 2. 视图主图表卡（可悬停/可点击日时间色带 / 周堆叠柱 / 月热力图）
            bodyChildren.Add(RenderPrimaryChartCard(
                period,
                JumpToDay,
                OpenAppDetail)
                .WithKey($"screen-chart-{period.Mode}"));

            // 3. 应用使用排行卡片（表格式定宽列 + 原生 SelectorBar 按应用/按分类 + 搜索联动）
            bodyChildren.Add(RenderAppRankingCard(
                period,
                filteredApps,
                searchText,
                setSearchText,
                groupByCategory,
                SwitchGroupMode,
                isWide,
                isMedium,
                OpenAppDetail)
                .WithKey("screen-app-ranking"));
        }

        return ScrollViewer(
            (FlexColumn(bodyChildren.ToArray()) with { RowGap = 16 })
                .FlexPadding(pageInset, 24, pageInset, 36)
        )
        .Landmark(AutomationLandmarkType.Main)
        .ViewChanged(_ =>
        {
            if (!dataLoadedRef.Current || pendingRestoreOffsetRef.Current is not null) return;
            if (scrollViewerRef.Current is { } sv)
            {
                SaveScrollOffset(currentViewKeyRef.Current, sv.VerticalOffset);
            }
        })
        .Set(sv =>
        {
            scrollViewerRef.Current = sv;
            ConfigureVerticalScroll(sv);
        });
    }

    private static Element RenderPeriodHeader(
        string mode,
        int modeIndex,
        string rangeLabel,
        bool canGoNext,
        bool isWide,
        Action<int> onModeChanged,
        Action<int> onStep,
        Action onToday,
        Action onRefresh,
        Action onOpenReport)
    {
        var reportLabel = mode == "month" ? "查看月报" : "查看周报";
        var titleBlock = VStack(4,
            Title("屏幕使用")
                .HeadingLevel(AutomationHeadingLevel.Level1),
            Caption(rangeLabel)
                .Set(SetTabularNumerals)
                .Foreground(Theme.SecondaryText));

        var modeSwitch = UsageCharts.SegmentedSwitch(
            PeriodModeLabels,
            modeIndex,
            onModeChanged,
            keyPrefix: "scr-mode");

        var periodTools = HStack(8,
            HStack(4,
                Button(
                    FluentSystemIcons.Glyph(FluentSystemIcons.ChevronLeft, size: 14),
                    () => onStep(-1))
                    .SubtleButton()
                    .Size(32, 32)
                    .Padding(0)
                    .ToolTip("上一周期")
                    .AutomationName("上一周期"),
                Button(
                    FluentSystemIcons.Glyph(FluentSystemIcons.ChevronRight, size: 14),
                    () => onStep(1))
                    .SubtleButton()
                    .Size(32, 32)
                    .Padding(0)
                    .IsEnabled(canGoNext)
                    .ToolTip("下一周期")
                    .AutomationName("下一周期"),
                Button("今天", onToday)
                    .MinHeight(32)
                    .Padding(12, 4, 12, 4)
                    .IsEnabled(canGoNext)
                    .AutomationName("回到今天")
            ).VAlign(VerticalAlignment.Center),
            Button(
                FluentSystemIcons.Glyph(FluentSystemIcons.ArrowSync, size: 14),
                onRefresh)
                .SubtleButton()
                .Size(32, 32)
                .Padding(0)
                .ToolTip("刷新当前视图")
                .AutomationName("刷新当前视图"),
            Button(
                HStack(6,
                    FluentSystemIcons.Glyph(FluentSystemIcons.DataBarVertical, size: 14, foreground: Theme.AccentText),
                    Body(reportLabel).Foreground(Theme.PrimaryText).VAlign(VerticalAlignment.Center)),
                onOpenReport)
                .MinHeight(32)
                .Padding(12, 4, 12, 4)
                .VAlign(VerticalAlignment.Center)
                .AutomationName(reportLabel)
        ).VAlign(VerticalAlignment.Center);

        var rightTools = (FlexRow(modeSwitch, periodTools) with
        {
            Wrap = FlexWrap.Wrap,
            ColumnGap = 12,
            RowGap = 8,
            AlignItems = FlexAlign.Center
        });

        if (isWide)
        {
            return (Grid(
                columns: [GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto],
                titleBlock.Grid(column: 0).VAlign(VerticalAlignment.Bottom),
                rightTools.Grid(column: 1).HAlign(HorizontalAlignment.Right).VAlign(VerticalAlignment.Bottom)) with
            {
                ColumnSpacing = 16
            });
        }

        return VStack(12, titleBlock, rightTools);
    }

    private static Element RenderPeriodSummaryCards(ScreenPeriodDto period, bool isMedium)
    {
        var totalSub = period.Mode == "day"
            ? $"当日活跃应用 {period.Apps.Count} 个"
            : $"{period.FirstDay} 至 {period.LastDay}";

        var avgTitle = period.Mode == "day" ? "当日活跃应用" : "日均时长";
        var avgValue = period.Mode == "day"
            ? $"{period.Apps.Count} 个"
            : period.DailyAvgText;
        var avgSub = period.Mode == "day"
            ? (period.Apps.Count > 0 ? $"首位：{period.Apps[0].Name}" : "尚无活跃应用")
            : "区间内已过天数平均";

        var deltaValue = !string.IsNullOrWhiteSpace(period.DeltaText)
            ? period.DeltaText
            : "暂无对比基准";
        var deltaSub = period.PrevSecs > 0
            ? $"上一周期：{FormatDurationZh(period.PrevSecs)}"
            : "上一周期无记录";
        var deltaTag = period.Mode == "day" ? "日环比" : period.Mode == "week" ? "周环比" : "月环比";

        Element BuildSwissSummaryTile(
            string iconGlyph,
            bool filledIcon,
            ThemeRef iconColor,
            string label,
            string value,
            string subtext,
            string key,
            Element? badge = null)
        {
            var labelGroup = HStack(8,
                Border(FluentSystemIcons.Glyph(iconGlyph, filled: filledIcon, size: 16, foreground: iconColor))
                    .Size(28, 28)
                    .CornerRadius(4)
                    .Background(Theme.SubtleFill)
                    .HAlign(HorizontalAlignment.Center)
                    .VAlign(VerticalAlignment.Center),
                Caption(label)
                    .SemiBold()
                    .Foreground(Theme.SecondaryText)
                    .VAlign(VerticalAlignment.Center)
            ).VAlign(VerticalAlignment.Center);

            Element topRow = badge is not null
                ? Grid(
                    columns: [GridSize.Star(), GridSize.Auto],
                    rows: [GridSize.Auto],
                    labelGroup.Grid(column: 0),
                    badge.HAlign(HorizontalAlignment.Right).VAlign(VerticalAlignment.Center).Grid(column: 1))
                : labelGroup;

            var valueFontSize = ComputeSummaryValueFontSize(value);

            return UsageCharts.SwissCard(
                VStack(8,
                    topRow,
                    Border(
                        Subtitle(value)
                            .FontSize(valueFontSize)
                            .SemiBold()
                            .TextTrimming(TextTrimming.CharacterEllipsis)
                            .Set(SetTabularNumerals)
                            .Foreground(Theme.PrimaryText)
                            .VAlign(VerticalAlignment.Center)
                            .ToolTip(value)
                    )
                    .MinHeight(34),
                    Caption(subtext)
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .Foreground(Theme.TertiaryText)
                        .ToolTip(subtext)
                ))
                .VAlign(VerticalAlignment.Stretch)
                .WithKey(key);
        }

        var cards = new[]
        {
            BuildSwissSummaryTile(
                FluentSystemIcons.ClockFilled,
                filledIcon: true,
                Theme.AccentText,
                "区间总时长",
                period.TotalDurationText,
                totalSub,
                "metric-total"),
            BuildSwissSummaryTile(
                FluentSystemIcons.Calendar,
                filledIcon: false,
                Theme.PrimaryText,
                avgTitle,
                avgValue,
                avgSub,
                "metric-avg"),
            BuildSwissSummaryTile(
                FluentSystemIcons.DataUsage,
                filledIcon: false,
                Theme.PrimaryText,
                "周期对比",
                deltaValue,
                deltaSub,
                "metric-delta",
                badge: UsageCharts.NeutralDeltaBadge(deltaTag)),
        };

        if (isMedium)
        {
            return (Grid(
                columns: [GridSize.Star(), GridSize.Star(), GridSize.Star()],
                rows: [GridSize.Auto],
                cards[0].Grid(column: 0),
                cards[1].Grid(column: 1),
                cards[2].Grid(column: 2)) with
            {
                ColumnSpacing = 16
            });
        }

        return VStack(12, cards);
    }

    private Element RenderPrimaryChartCard(
        ScreenPeriodDto period,
        Action<string> onSelectDay,
        Action<long> onSelectApp)
    {
        if (period.Mode == "week")
        {
            var header = UsageCharts.SwissSectionHeader(
                "本周每日应用堆叠",
                "按前 5 名常用应用与其他构成展示，点击任意一天查看当日明细");

            var chart = UsageCharts.StackedWeekChart(
                period.StackedDays,
                maxBarHeight: 176,
                onSelectDay: onSelectDay);

            var legendApps = period.Apps.Take(5).ToList();
            var legendNodes = new List<Element>();
            foreach (var app in legendApps)
            {
                var capturedId = app.AppId;
                legendNodes.Add(
                    Button(
                        HStack(6,
                            Border(Empty())
                                .Size(8, 8)
                                .CornerRadius(4)
                                .Background(new SolidColorBrush(DataVizPalette.ColorAt(app.ColorIndex)))
                                .VAlign(VerticalAlignment.Center),
                            Caption(app.Name)
                                .TextTrimming(TextTrimming.CharacterEllipsis)
                                .Foreground(Theme.PrimaryText)
                                .MaxWidth(120)
                        ),
                        () => onSelectApp(capturedId))
                    .SubtleButton()
                    .Padding(6, 4, 6, 4)
                    .AutomationName($"查看 {app.Name} 详情")
                    .WithKey($"wk-leg-{app.AppId}"));
            }

            if (period.Apps.Count > 5)
            {
                legendNodes.Add(
                    HStack(6,
                        Border(Empty())
                            .Size(8, 8)
                            .CornerRadius(4)
                            .Background(new SolidColorBrush(DataVizPalette.OtherColor))
                            .VAlign(VerticalAlignment.Center),
                        Caption("其他应用").Foreground(Theme.SecondaryText)
                    )
                    .Padding(6, 4, 6, 4)
                    .WithKey("wk-leg-other"));
            }

            var wkItems = new List<Element> { header.Margin(0, 0, 0, 16), chart };
            if (legendNodes.Count > 0)
            {
                wkItems.Add((FlexRow(legendNodes.ToArray()) with { Wrap = FlexWrap.Wrap, ColumnGap = 8, RowGap = 4 }).Margin(0, 12, 0, 0));
            }

            return UsageCharts.SwissCard(VStack(0, wkItems.ToArray()));
        }

        if (period.Mode == "month")
        {
            var heatLegend = HStack(4,
                Caption("少").Foreground(Theme.TertiaryText).Margin(0, 0, 4, 0).VAlign(VerticalAlignment.Center),
                Border(Empty()).Size(12, 12).CornerRadius(2).Background(new SolidColorBrush(DataVizPalette.HeatLevelColor(0, Props.IsDark))),
                Border(Empty()).Size(12, 12).CornerRadius(2).Background(new SolidColorBrush(DataVizPalette.HeatLevelColor(1, Props.IsDark))),
                Border(Empty()).Size(12, 12).CornerRadius(2).Background(new SolidColorBrush(DataVizPalette.HeatLevelColor(2, Props.IsDark))),
                Border(Empty()).Size(12, 12).CornerRadius(2).Background(new SolidColorBrush(DataVizPalette.HeatLevelColor(3, Props.IsDark))),
                Border(Empty()).Size(12, 12).CornerRadius(2).Background(new SolidColorBrush(DataVizPalette.HeatLevelColor(4, Props.IsDark))),
                Caption("多").Foreground(Theme.TertiaryText).Margin(4, 0, 0, 0).VAlign(VerticalAlignment.Center)
            ).VAlign(VerticalAlignment.Center);

            var header = UsageCharts.SwissSectionHeader(
                "本月每日活跃热力图",
                "颜色深浅随每日活跃时长分级，点击任意一天查看当日时间轴",
                trailing: heatLegend);

            var heatmap = UsageCharts.MonthHeatmapChart(
                period.MonthHeatmap,
                Props.IsDark,
                onSelectDay: onSelectDay);

            return UsageCharts.SwissCard(VStack(0, header.Margin(0, 0, 0, 16), heatmap));
        }

        // 日视图可悬停可点击 24 小时时间色带
        var dayHeader = UsageCharts.SwissSectionHeader(
            "24 小时活跃时间轴",
            $"逻辑日起点 {period.DayStartHour:D2}:{period.DayStartMinute:D2} · 共 {period.DayTimeline.Count} 段连续活跃区间");

        var ribbon = UsageCharts.TimelineRibbon(
            period.DayTimeline,
            period.DayStartHour,
            period.DayStartMinute,
            Props.IsDark,
            barHeight: 34,
            onSelectApp: onSelectApp);

        var dayLegendItems = period.Apps
            .Take(6)
            .Select(app =>
                Button(
                    HStack(6,
                        Border(Empty())
                            .Size(8, 8)
                            .CornerRadius(4)
                            .Background(new SolidColorBrush(DataVizPalette.ColorAt(app.ColorIndex)))
                            .VAlign(VerticalAlignment.Center),
                        Caption(app.Name)
                            .TextTrimming(TextTrimming.CharacterEllipsis)
                            .Foreground(Theme.PrimaryText)
                            .MaxWidth(120),
                        Caption(app.DurationText)
                            .Set(SetTabularNumerals)
                            .Foreground(Theme.SecondaryText)
                    ),
                    () => onSelectApp(app.AppId))
                .SubtleButton()
                .Padding(6, 4, 6, 4)
                .AutomationName($"查看 {app.Name} 详情")
                .WithKey($"day-leg-{app.AppId}"))
            .ToArray();

        var dayItems = new List<Element> { dayHeader.Margin(0, 0, 0, 16), ribbon };
        if (dayLegendItems.Length > 0)
        {
            dayItems.Add((FlexRow(dayLegendItems) with { Wrap = FlexWrap.Wrap, ColumnGap = 8, RowGap = 4 }).Margin(0, 12, 0, 0));
        }

        return UsageCharts.SwissCard(VStack(0, dayItems.ToArray()));
    }

    private Element RenderAppRankingCard(
        ScreenPeriodDto period,
        IReadOnlyList<AppUsageRowDto> filteredApps,
        string searchText,
        Action<string> setSearchText,
        bool groupByCategory,
        Action<bool> setGroupByCategory,
        bool isWide,
        bool isMedium,
        Action<long> onSelectApp)
    {
        var subtitle = string.IsNullOrWhiteSpace(searchText)
            ? $"共 {period.Apps.Count} 个应用 · 点击任一行查看应用详情与就地管理"
            : $"筛选匹配 {filteredApps.Count} / {period.Apps.Count} 个应用";

        var searchItems = new List<Element>
        {
            TextBox(searchText, setSearchText, placeholderText: "筛选应用、进程或分类…")
                .SearchInput()
                .CornerRadius(4)
                .MinWidth(isMedium ? 220 : 160)
                .MinHeight(32)
                .VAlign(VerticalAlignment.Center)
                .AutomationName("筛选应用、进程或分类")
        };
        if (!string.IsNullOrWhiteSpace(searchText))
        {
            searchItems.Add(
                Button(
                    FluentSystemIcons.Glyph(FluentSystemIcons.Dismiss, size: 12),
                    () => setSearchText(string.Empty))
                    .SubtleButton()
                    .Size(32, 32)
                    .Padding(0)
                    .ToolTip("清除筛选")
                    .AutomationName("清除应用筛选"));
        }
        searchItems.Add(
            UsageCharts.SegmentedSwitch(
                GroupModeLabels,
                groupByCategory ? 1 : 0,
                idx => setGroupByCategory(idx == 1),
                keyPrefix: "scr-grp")
                .VAlign(VerticalAlignment.Center));

        var toolsRow = (FlexRow(searchItems.ToArray()) with
        {
            Wrap = FlexWrap.Wrap,
            ColumnGap = 8,
            RowGap = 8,
            AlignItems = FlexAlign.Center
        });

        var header = isWide
            ? UsageCharts.SwissSectionHeader("应用使用排行", subtitle, trailing: toolsRow)
            : VStack(12, UsageCharts.SwissSectionHeader("应用使用排行", subtitle), toolsRow);

        if (filteredApps.Count == 0)
        {
            var emptyMsg = period.Apps.Count == 0
                ? "当前统计周期内暂无应用活跃记录。"
                : $"未找到与“{searchText.Trim()}”匹配的应用。";

            return UsageCharts.SwissCard(
                VStack(12,
                    header,
                    Body(emptyMsg).Foreground(Theme.SecondaryText).Margin(0, 8, 0, 8)));
        }

        if (groupByCategory)
        {
            var totalSecs = Math.Max(1L, filteredApps.Sum(a => a.Secs));
            var groups = filteredApps
                .GroupBy(a => string.IsNullOrWhiteSpace(a.Category) ? "其他" : a.Category)
                .Select(g => new
                {
                    Category = g.Key,
                    Secs = g.Sum(x => x.Secs),
                    Apps = g.ToList(),
                    ColorIndex = g.First().ColorIndex
                })
                .OrderByDescending(g => g.Secs)
                .ToList();

            var catRows = new List<Element>(groups.Count);
            foreach (var g in groups)
            {
                var share = Math.Clamp((double)g.Secs / totalSecs, 0.02, 1.0);
                var pct = $"{Math.Round((double)g.Secs / totalSecs * 100, 1):0.#}%";
                var color = DataVizPalette.ColorAt(g.ColorIndex);

                var track = Border(
                    Grid(
                        columns: [GridSize.Star(share), GridSize.Star(Math.Max(0.001, 1.0 - share))],
                        rows: [GridSize.Px(6)],
                        Border(Empty()).CornerRadius(3).Background(new SolidColorBrush(color)).Grid(column: 0),
                        Empty().Grid(column: 1)
                    )
                ).Height(6).CornerRadius(3).Background(Theme.SubtleFill);

                var appChips = g.Apps.Take(5).Select(a =>
                {
                    var aid = a.AppId;
                    return Button(
                        HStack(6,
                            UsageCharts.AppIcon(a.IconPath, a.ColorIndex, 16),
                            Caption($"{a.Name} · {a.DurationText}").Set(SetTabularNumerals).Foreground(Theme.SecondaryText)),
                        () => onSelectApp(aid))
                        .SubtleButton()
                        .Padding(8, 4, 8, 4)
                        .AutomationName($"查看 {a.Name} 详情，{a.DurationText}")
                        .WithKey($"cat-chip-{a.AppId}");
                }).ToArray();

                catRows.Add(
                    Border(
                        VStack(8,
                            Grid(
                                columns: [GridSize.Star(), GridSize.Auto],
                                rows: [GridSize.Auto],
                                HStack(8,
                                    Border(Empty()).Size(10, 10).CornerRadius(5).Background(new SolidColorBrush(color)).VAlign(VerticalAlignment.Center),
                                    BodyStrong(g.Category),
                                    Caption($"{g.Apps.Count} 个应用 · {pct}").Set(SetTabularNumerals).Foreground(Theme.SecondaryText)
                                ).Grid(column: 0),
                                BodyStrong(FormatDurationZh(g.Secs)).Set(SetTabularNumerals).Grid(column: 1)),
                            track,
                            (FlexRow(appChips) with { Wrap = FlexWrap.Wrap, ColumnGap = 6, RowGap = 4 })
                        )
                    )
                    .Background(Theme.SubtleFill)
                    .WithBorder(UsageCharts.CardStroke, 1)
                    .CornerRadius(4)
                    .Padding(12)
                    .WithKey($"scr-cat-{g.Category}"));
            }

            return UsageCharts.SwissCard(VStack(12, header, VStack(8, catRows.ToArray())));
        }

        // 瑞士表格式定宽列（序号 / 图标 / 应用名+分类 / 进度条 / 迷你折线 / 右对齐等宽时长 / 箭头）
        var showSparkline = isWide && period.Mode != "day";
        var tableChildren = new List<Element>(filteredApps.Count + 2);

        if (isMedium)
        {
            Element colHeader = showSparkline
                ? (Grid(
                    columns:
                    [
                        GridSize.Px(24),
                        GridSize.Px(32),
                        GridSize.Star(1.4),
                        GridSize.Star(1.0),
                        GridSize.Px(76),
                        GridSize.Px(96),
                        GridSize.Px(16)
                    ],
                    rows: [GridSize.Auto],
                    Caption("#").Foreground(Theme.TertiaryText).HAlign(HorizontalAlignment.Right).Grid(column: 0),
                    Empty().Grid(column: 1),
                    Caption("应用与分类").Foreground(Theme.TertiaryText).Grid(column: 2),
                    Caption("占比").Foreground(Theme.TertiaryText).Grid(column: 3),
                    Caption("趋势").Foreground(Theme.TertiaryText).HAlign(HorizontalAlignment.Center).Grid(column: 4),
                    Caption("使用时长").Foreground(Theme.TertiaryText).HAlign(HorizontalAlignment.Right).Grid(column: 5),
                    Empty().Grid(column: 6)) with
                {
                    ColumnSpacing = 12
                })
                : (Grid(
                    columns:
                    [
                        GridSize.Px(24),
                        GridSize.Px(32),
                        GridSize.Star(1.4),
                        GridSize.Star(1.0),
                        GridSize.Px(96),
                        GridSize.Px(16)
                    ],
                    rows: [GridSize.Auto],
                    Caption("#").Foreground(Theme.TertiaryText).HAlign(HorizontalAlignment.Right).Grid(column: 0),
                    Empty().Grid(column: 1),
                    Caption("应用与分类").Foreground(Theme.TertiaryText).Grid(column: 2),
                    Caption("占比").Foreground(Theme.TertiaryText).Grid(column: 3),
                    Caption("使用时长").Foreground(Theme.TertiaryText).HAlign(HorizontalAlignment.Right).Grid(column: 4),
                    Empty().Grid(column: 5)) with
                {
                    ColumnSpacing = 12
                });

            tableChildren.Add(colHeader.Padding(0, 2, 0, 6).WithKey("scr-tbl-hdr"));
            tableChildren.Add(Border(Empty()).Height(1).Background(UsageCharts.CardStroke).Margin(0, 0, 0, 4).WithKey("scr-tbl-sep"));
        }

        for (var i = 0; i < filteredApps.Count; i++)
        {
            var app = filteredApps[i];
            var capturedId = app.AppId;
            var pctText = $"{Math.Round(app.Share * 100, 1):0.#}%";
            var shareClamped = Math.Clamp(app.Share, 0.015, 1.0);
            var appColor = DataVizPalette.ColorAt(app.ColorIndex);

            var shareBar = Border(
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

            var appIdentity = VStack(2,
                HStack(6,
                    BodyStrong(app.Name)
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .ToolTip($"{app.Name} ({app.ExeName})"),
                    UsageCharts.CategoryPill(app.Category)
                ),
                Caption(app.ExeName)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .Foreground(Theme.SecondaryText)
            ).VAlign(VerticalAlignment.Center);

            var shareCol = VStack(4,
                Caption(pctText)
                    .Set(SetTabularNumerals)
                    .Foreground(Theme.SecondaryText),
                shareBar
            ).VAlign(VerticalAlignment.Center);

            var durationCol = BodyStrong(app.DurationText)
                .Set(SetTabularNumerals)
                .HAlign(HorizontalAlignment.Right)
                .VAlign(VerticalAlignment.Center);

            var chevronCol = FluentSystemIcons.Glyph(
                FluentSystemIcons.ChevronRight,
                size: 12,
                foreground: Theme.TertiaryText)
                .HAlign(HorizontalAlignment.Right)
                .VAlign(VerticalAlignment.Center);

            Element rowGrid;
            if (showSparkline)
            {
                rowGrid = (Grid(
                    columns:
                    [
                        GridSize.Px(24),
                        GridSize.Px(32),
                        GridSize.Star(1.4),
                        GridSize.Star(1.0),
                        GridSize.Px(76),
                        GridSize.Px(96),
                        GridSize.Px(16)
                    ],
                    rows: [GridSize.Auto],
                    Caption($"{i + 1}")
                        .Set(SetTabularNumerals)
                        .Foreground(Theme.TertiaryText)
                        .HAlign(HorizontalAlignment.Right)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(column: 0),
                    UsageCharts.AppIcon(app.IconPath, app.ColorIndex, 28)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(column: 1),
                    appIdentity.Grid(column: 2),
                    shareCol.Grid(column: 3),
                    UsageCharts.MiniSparkline(app.TrendSecs, app.ColorIndex, Props.IsDark, width: 68, height: 22)
                        .HAlign(HorizontalAlignment.Center)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(column: 4),
                    durationCol.Grid(column: 5),
                    chevronCol.Grid(column: 6)) with
                {
                    ColumnSpacing = 12
                });
            }
            else if (isMedium)
            {
                rowGrid = (Grid(
                    columns:
                    [
                        GridSize.Px(24),
                        GridSize.Px(32),
                        GridSize.Star(1.4),
                        GridSize.Star(1.0),
                        GridSize.Px(96),
                        GridSize.Px(16)
                    ],
                    rows: [GridSize.Auto],
                    Caption($"{i + 1}")
                        .Set(SetTabularNumerals)
                        .Foreground(Theme.TertiaryText)
                        .HAlign(HorizontalAlignment.Right)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(column: 0),
                    UsageCharts.AppIcon(app.IconPath, app.ColorIndex, 28)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(column: 1),
                    appIdentity.Grid(column: 2),
                    shareCol.Grid(column: 3),
                    durationCol.Grid(column: 4),
                    chevronCol.Grid(column: 5)) with
                {
                    ColumnSpacing = 12
                });
            }
            else
            {
                rowGrid = (Grid(
                    columns: [GridSize.Px(32), GridSize.Star(), GridSize.Auto, GridSize.Px(16)],
                    rows: [GridSize.Auto],
                    UsageCharts.AppIcon(app.IconPath, app.ColorIndex, 28)
                        .VAlign(VerticalAlignment.Center)
                        .Grid(column: 0),
                    VStack(4, appIdentity, shareBar).Grid(column: 1),
                    durationCol.Grid(column: 2),
                    chevronCol.Grid(column: 3)) with
                {
                    ColumnSpacing = 10
                });
            }

            tableChildren.Add(
                Button(rowGrid, () => onSelectApp(capturedId))
                    .SubtleButton()
                    .Padding(8, 8, 8, 8)
                    .Margin(-8, 0, -8, 0)
                    .MinHeight(52)
                    .HAlign(HorizontalAlignment.Stretch)
                    .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                    .PositionInSet(i + 1, filteredApps.Count)
                    .AutomationName($"第 {i + 1} 名：{app.Name}，{app.DurationText}，占比 {pctText}，点击进入应用详情")
                    .WithKey($"app-row-{app.AppId}"));
        }

        return UsageCharts.SwissCard(VStack(12, header, VStack(2, tableChildren.ToArray())));
    }

    private static void ConfigureVerticalScroll(ScrollViewer sv)
    {
        sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        sv.HorizontalScrollMode = ScrollMode.Disabled;
        sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        sv.HorizontalContentAlignment = HorizontalAlignment.Stretch;
    }

    private static void SetTabularNumerals(TextBlock tb) =>
        Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);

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

    private static double ComputeSummaryValueFontSize(string value)
    {
        if (string.IsNullOrEmpty(value)) return 26;
        var emUnits = 0.0;
        foreach (var ch in value)
        {
            emUnits += ch > 0x7F ? 1.0 : 0.58;
        }
        if (emUnits >= 11.0) return 17;
        if (emUnits >= 8.0) return 19;
        return 26;
    }

    private static string FormatDurationZh(long secs)
    {
        if (secs <= 0) return "0 分钟";
        var mins = secs / 60;
        if (mins < 1) return "不到 1 分钟";
        if (mins < 60) return $"{mins} 分钟";
        var h = mins / 60;
        var m = mins % 60;
        return m == 0 ? $"{h} 小时" : $"{h} 小时 {m} 分";
    }
}
