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
using Microsoft.UI.Xaml.Media;
using FluentTime.App.Components.Charts;
using FluentTime.App.Components.Common;
using FluentTime.App.Interop;
using FluentTime.App.Localization;
using FluentTime.App.Navigation;
using FluentTime.App.Styling;
using static Microsoft.UI.Reactor.Factories;

namespace FluentTime.App.Components.Screen;

internal sealed record ScreenTimePageProps(
    int DataVersion,
    bool IsDark,
    string Mode,
    string? Anchor,
    string? SearchQuery,
    Action<long, string, string?> OnOpenAppDetail,
    Action<string, string?> OnOpenReports,
    bool IsActive = true,
    int RouteNonce = 0,
    int RefreshEpoch = 0,
    bool GroupByCategory = false,
    Action<AppRoute.Screen>? OnLiveStateChanged = null,
    Action<Action?>? OnRegisterScrollSaver = null,
    Action? OnDataMutated = null);

internal sealed class ScreenTimePage : ResponsiveComponent<ScreenTimePageProps>
{
    private (int DataVersion, bool IsDark, string Mode, string? Anchor, string? SearchQuery, bool GroupByCategory, int RouteNonce, int RefreshEpoch, AppLocale Locale) _lastRendered;
    private volatile bool _isActive = true;

    protected override bool ShouldUpdate(ScreenTimePageProps? oldProps, ScreenTimePageProps? newProps)
    {
        _isActive = newProps?.IsActive ?? false;
        if (newProps is null || !newProps.IsActive) return false;
        return _lastRendered != (newProps.DataVersion, newProps.IsDark, newProps.Mode, newProps.Anchor, newProps.SearchQuery, newProps.GroupByCategory, newProps.RouteNonce, newProps.RefreshEpoch, L10n.Locale);
    }
    private readonly record struct ScreenViewCacheKey(string Mode, string Anchor, string SearchQuery);
    private readonly record struct SavedViewState(string Mode, string? Anchor, string SearchQuery);

    private static readonly Dictionary<ScreenViewCacheKey, double> ScrollOffsetCache = new();
    private static readonly Dictionary<ScreenViewCacheKey, bool> GroupModeCache = new();
    private static readonly Dictionary<ScreenViewCacheKey, SavedViewState> ReturnSnapshotCache = new();

    internal static void ClearReturnSnapshots()
    {
        ReturnSnapshotCache.Clear();
        ScrollOffsetCache.Clear();
    }

    private static ScreenViewCacheKey MakeCacheKey(string mode, string? anchor, string? search) =>
        new(mode, anchor ?? string.Empty, (search ?? string.Empty).Trim());

    private static void SaveReturnSnapshot(ScreenViewCacheKey routeKey, SavedViewState state)
    {
        if (ReturnSnapshotCache.Count >= 16 && !ReturnSnapshotCache.ContainsKey(routeKey))
        {
            ReturnSnapshotCache.Clear();
        }
        ReturnSnapshotCache[routeKey] = state;
    }

    private static bool TryConsumeReturnSnapshot(ScreenViewCacheKey routeKey, out SavedViewState state)
    {
        if (ReturnSnapshotCache.TryGetValue(routeKey, out state))
        {
            ReturnSnapshotCache.Remove(routeKey);
            return true;
        }
        return false;
    }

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
        _isActive = Props.IsActive;
        _lastRendered = (Props.DataVersion, Props.IsDark, Props.Mode, Props.Anchor, Props.SearchQuery, Props.GroupByCategory, Props.RouteNonce, Props.RefreshEpoch, L10n.Locale);

        var routeKey = MakeCacheKey(NormalizeMode(Props.Mode), Props.Anchor, Props.SearchQuery);
        var restoredStateRef = UseRef<SavedViewState?>(null);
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
        var initialSearch = restoredStateRef.Current?.SearchQuery ?? (Props.SearchQuery ?? string.Empty);
        var initialKey = MakeCacheKey(initialMode, initialAnchor, initialSearch);
        var initialGroupByCategory = restoredStateRef.Current is not null
            ? (GroupModeCache.TryGetValue(initialKey, out var restoredGroup) && restoredGroup)
            : (Props.GroupByCategory || (GroupModeCache.TryGetValue(initialKey, out var cachedGroup) && cachedGroup));

        // 所有 Hooks 严格位于顶部无条件调用
        var (mode, setMode) = UseState(initialMode);
        var (anchor, setAnchor) = UseState(initialAnchor);
        var (searchText, setSearchText) = UseState(initialSearch);
        var (groupByCategory, setGroupByCategory) = UseState(initialGroupByCategory);
        var cachedPeriod = PageDataCache.TryGetScreenPeriod(initialMode, initialAnchor, out var cacheFresh);
        var (period, setPeriod) = UseState<ScreenPeriodDto?>(cachedPeriod, threadSafe: true);
        var (periodLoading, setPeriodLoading) = UseState(cachedPeriod is null, threadSafe: true);
        var (periodError, setPeriodError) = UseState<string?>(null, threadSafe: true);
        var (refreshTick, setRefreshTick) = UseState(0);
        var (scrollRestoreSeq, setScrollRestoreSeq) = UseState(0);

        var lastPropModeRef = UseRef(Props.Mode);
        var lastPropAnchorRef = UseRef(Props.Anchor);
        var lastExternalSearch = UseRef(Props.SearchQuery);
        var lastGroupByCatRef = UseRef(Props.GroupByCategory);
        var lastRouteNonceRef = UseRef(Props.RouteNonce);
        var hasLoadedOnceRef = UseRef(false);
        var initialCacheFreshRef = UseRef(cachedPeriod is not null && cacheFresh);
        var loadedRequestRef = UseRef<(string Mode, string? Anchor)?>(
            cachedPeriod is not null ? (initialMode, initialAnchor) : null);
        var loadedDataVersionRef = UseRef(Props.DataVersion);
        var scrollViewerRef = UseRef<ScrollViewer?>(null);
        var currentViewKeyRef = UseRef(initialKey);
        var pendingRestoreRef = UseRef<(ScreenViewCacheKey Key, double Offset)?>(
            ScrollOffsetCache.TryGetValue(initialKey, out var cachedOffset) && cachedOffset > 0.5
                ? (initialKey, cachedOffset)
                : null);
        var dataLoadedRef = UseRef(false);
        var periodReadyRef = UseRef(false);
        var isWide = UseBreakpoint(PageChrome.WideBreakpoint);
        var isMedium = UseBreakpoint(PageChrome.MediumBreakpoint);

        var normalizedLiveSearch = string.IsNullOrWhiteSpace(searchText) ? null : searchText.Trim();
        currentViewKeyRef.Current = MakeCacheKey(mode, anchor, normalizedLiveSearch);
        dataLoadedRef.Current = period is not null;
        if (Props.IsActive)
        {
            Props.OnLiveStateChanged?.Invoke(new AppRoute.Screen(mode, anchor, normalizedLiveSearch, groupByCategory));
        }

        // 注册离页前即时滚动偏移保存回调，供 MainShell 任何导航路径（搜索/深链/返回/钻取）统一调用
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

        // 外部路由状态同步到本地 state（支持保活页二次返回时精确还原筛选与滚动偏移）
        UseEffect(() =>
        {
            var routeForced = Props.RouteNonce != lastRouteNonceRef.Current;
            if (routeForced)
            {
                lastRouteNonceRef.Current = Props.RouteNonce;
            }

            var nextMode = mode;
            var nextAnchor = anchor;
            var nextSearch = searchText;
            var nextGroup = groupByCategory;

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

            if (routeForced || !string.Equals(Props.SearchQuery, lastExternalSearch.Current, StringComparison.Ordinal))
            {
                lastExternalSearch.Current = Props.SearchQuery;
                nextSearch = Props.SearchQuery ?? string.Empty;
                if (!string.Equals(nextSearch, searchText, StringComparison.Ordinal))
                {
                    setSearchText(nextSearch);
                }
            }

            if (routeForced || Props.GroupByCategory != lastGroupByCatRef.Current)
            {
                lastGroupByCatRef.Current = Props.GroupByCategory;
                nextGroup = Props.GroupByCategory;
                if (nextGroup != groupByCategory)
                {
                    setGroupByCategory(nextGroup);
                    SaveGroupMode(MakeCacheKey(nextMode, nextAnchor, nextSearch), nextGroup);
                }
            }

            if (routeForced)
            {
                if (loadedRequestRef.Current is not { } loaded
                    || !string.Equals(loaded.Mode, nextMode, StringComparison.Ordinal)
                    || !string.Equals(loaded.Anchor, nextAnchor, StringComparison.Ordinal))
                {
                    var cachedTarget = PageDataCache.TryGetScreenPeriod(nextMode, nextAnchor);
                    if (cachedTarget is not null)
                    {
                        loadedRequestRef.Current = (nextMode, nextAnchor);
                        setPeriod(cachedTarget);
                        setPeriodLoading(false);
                    }
                }

                var targetKey = MakeCacheKey(nextMode, nextAnchor, nextSearch);
                var targetOffset = ScrollOffsetCache.TryGetValue(targetKey, out var savedOffset) ? savedOffset : 0.0;
                pendingRestoreRef.Current = (targetKey, targetOffset);
                setScrollRestoreSeq(scrollRestoreSeq + 1);
            }
        }, Props.Mode, Props.Anchor ?? string.Empty, Props.SearchQuery ?? string.Empty, Props.GroupByCategory, Props.RouteNonce);

        // 拉取屏幕使用周期数据（日/周/月）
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
                setPeriodLoading(true);
            }

            var reqMode = mode;
            var reqAnchor = anchor;
            var reqDataVersion = Props.DataVersion;

            _ = Task.Run(async () =>
            {
                try
                {
                    var res = await CoreBridge.GetScreenPeriodAsync(reqMode, reqAnchor, cts.Token).ConfigureAwait(false);
                    if (disposed || cts.IsCancellationRequested) return;

                    Dispatch(() =>
                    {
                        if (res.IsOk && res.Data is not null)
                        {
                            PageDataCache.SetScreenPeriod(reqMode, reqAnchor, res.Data);
                            loadedRequestRef.Current = (reqMode, reqAnchor);
                            loadedDataVersionRef.Current = reqDataVersion;
                            setPeriod(res.Data);
                            setPeriodError(null);
                        }
                        else
                        {
                            loadedDataVersionRef.Current = reqDataVersion;
                            setPeriodError(res.ErrorMessage ?? L10n.T("无法读取屏幕使用统计数据"));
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
                            loadedDataVersionRef.Current = reqDataVersion;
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
        }, mode, anchor ?? string.Empty, Props.DataVersion, Props.RefreshEpoch, refreshTick);

        var routeSynced = Props.RouteNonce == lastRouteNonceRef.Current;
        var periodMatchesCurrent = period is not null
            && loadedRequestRef.Current is { } loadedReq
            && string.Equals(loadedReq.Mode, mode, StringComparison.Ordinal)
            && string.Equals(loadedReq.Anchor, anchor, StringComparison.Ordinal);
        var periodReadyForScroll = routeSynced && periodMatchesCurrent && loadedDataVersionRef.Current == Props.DataVersion;
        periodReadyRef.Current = periodReadyForScroll;

        // 数据与视图参数就绪后，从缓存恢复返回时的垂直滚动位置（如从应用详情页或跳转日视图后退）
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

                if (dispatcher is not null)
                {
                    dispatcher.TryEnqueue(DispatcherQueuePriority.Low, ApplyScroll);
                }
                else
                {
                    ApplyScroll();
                }
            }

            return () => { cancelled = true; };
        }, Props.IsActive, periodReadyForScroll, scrollRestoreSeq, mode, anchor ?? string.Empty, searchText, groupByCategory);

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
                    a.Category.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                    L10n.T(L10n.Category(a.Category)).Contains(q, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }, (object?)period ?? string.Empty, searchText, (int)L10n.Locale);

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
            periodMatchesCurrent ? period?.Anchor : null,
            period?.DayStartHour,
            period?.DayStartMinute);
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

        void JumpToDay(string dayKey)
        {
            setMode("day");
            setAnchor(dayKey);
        }

        void GoToday()
        {
            setAnchor(null);
        }

        void PersistCurrentViewBeforeNavigate()
        {
            var normalizedQuery = string.IsNullOrWhiteSpace(searchText) ? string.Empty : searchText.Trim();
            var key = MakeCacheKey(mode, anchor, normalizedQuery);
            if (scrollViewerRef.Current is { } sv)
            {
                SaveScrollOffset(key, sv.VerticalOffset);
            }
            SaveGroupMode(key, groupByCategory);
            SaveReturnSnapshot(routeKey, new SavedViewState(mode, anchor, normalizedQuery));
        }

        void OpenAppDetail(long appId)
        {
            PersistCurrentViewBeforeNavigate();
            Props.OnOpenAppDetail(appId, mode, anchor);
        }

        void SwitchGroupMode(bool byCategory)
        {
            setGroupByCategory(byCategory);
            SaveGroupMode(MakeCacheKey(mode, anchor, searchText), byCategory);
        }

        void RefreshNow() => setRefreshTick(refreshTick + 1);

        var rangeLabel = periodMatchesCurrent && !string.IsNullOrWhiteSpace(period!.RangeLabel)
            ? period.RangeLabel
            : PageChrome.FormatPeriodRangeLabel(mode, anchor);
        var canGoNext = periodMatchesCurrent
            ? period!.CanGoNext
            : !string.IsNullOrWhiteSpace(anchor);

        var headerBar = PageChrome.PageHeader(
            L10n.T("屏幕使用"),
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
                keyPrefix: "scr-mode",
                selectedDate: selectedDate,
                maxDate: logicalToday,
                onSelectDate: SelectDate),
            isWide: isWide);

        var bodyChildren = new List<Element>();

        if (!string.IsNullOrWhiteSpace(periodError))
        {
            bodyChildren.Add(
                (InfoBar(L10n.T("加载屏幕使用数据失败"), periodError) with
                {
                    IsOpen = true,
                    IsClosable = true,
                    Severity = InfoBarSeverity.Warning,
                    ActionButtonContent = L10n.T("重试"),
                    OnActionButtonClick = RefreshNow,
                    OnClosed = () => setPeriodError(null)
                })
                .WithKey("screen-err"));
        }

        if (periodLoading && period is null)
        {
            bodyChildren.Add(
                PageChrome.PageLoadingState(L10n.T("正在统计屏幕使用数据…"))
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

        return PageChrome.VerticalScroll(
            PageChrome.PageLayout(
                pageInset,
                headerBar,
                isReady: period is not null || !string.IsNullOrWhiteSpace(periodError),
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

    private static Element RenderPeriodSummaryCards(ScreenPeriodDto period, bool isMedium)
    {
        var totalSub = period.Mode == "day"
            ? L10n.F("当日活跃应用 {0} 个", period.Apps.Count)
            : L10n.F("{0} 至 {1}", period.FirstDay, period.LastDay);

        var avgTitle = period.Mode == "day" ? L10n.T("当日活跃应用") : L10n.T("日均时长");
        var avgValue = period.Mode == "day"
            ? L10n.F("{0} 个", period.Apps.Count)
            : period.DailyAvgText;
        var avgSub = period.Mode == "day"
            ? (period.Apps.Count > 0 ? L10n.F("首位：{0}", period.Apps[0].Name) : L10n.T("尚无活跃应用"))
            : L10n.T("区间内已过天数平均");

        var deltaValue = !string.IsNullOrWhiteSpace(period.DeltaText)
            ? period.DeltaText
            : L10n.T("暂无对比基准");
        var prevDurationText = !string.IsNullOrWhiteSpace(period.PrevDurationText)
            ? period.PrevDurationText
            : FormatDurationZh(period.PrevSecs);
        var deltaSub = period.PrevSecs > 0
            ? L10n.F("上一周期：{0}", prevDurationText)
            : L10n.T("上一周期无记录");
        var deltaTag = period.Mode == "day" ? L10n.T("日环比") : period.Mode == "week" ? L10n.T("周环比") : L10n.T("月环比");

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
                            .Set(PageChrome.SetTabularNumerals)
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
                L10n.T("区间总时长"),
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
                L10n.T("周期对比"),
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
                L10n.T("本周每日应用堆叠"),
                L10n.T("按前 5 名常用应用与其他构成展示，点击任意一天查看当日明细"));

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
                    .Flex(shrink: 0, minWidth: 0)
                    .AutomationName(L10n.F("查看 {0} 详情", app.Name))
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
                        Caption(L10n.T("其他应用")).Foreground(Theme.SecondaryText)
                    )
                    .Padding(6, 4, 6, 4)
                    .Flex(shrink: 0, minWidth: 0)
                    .WithKey("wk-leg-other"));
            }

            var wkItems = new List<Element> { header.Margin(0, 0, 0, 16), chart };
            if (legendNodes.Count > 0)
            {
                wkItems.Add((FlexRow(legendNodes.ToArray()) with { Wrap = FlexWrap.Wrap, ColumnGap = 8, RowGap = 4 })
                    .HAlign(HorizontalAlignment.Stretch)
                    .Margin(0, 12, 0, 0));
            }

            return UsageCharts.SwissCard(VStack(0, wkItems.ToArray()));
        }

        if (period.Mode == "month")
        {
            var baseTileBg = DataVizPalette.HeatCardBaseColor(Props.IsDark);
            var legend0 = new SolidColorBrush(DataVizPalette.HeatLevelColor(0, Props.IsDark));
            var legend1 = new SolidColorBrush(DataVizPalette.HeatLevelCompositedColor(1, Props.IsDark, baseTileBg));
            var legend2 = new SolidColorBrush(DataVizPalette.HeatLevelCompositedColor(2, Props.IsDark, baseTileBg));
            var legend3 = new SolidColorBrush(DataVizPalette.HeatLevelCompositedColor(3, Props.IsDark, baseTileBg));
            var legend4 = new SolidColorBrush(DataVizPalette.HeatLevelCompositedColor(4, Props.IsDark, baseTileBg));
            var heatLegend = HStack(4,
                Caption(L10n.T("少")).Foreground(Theme.TertiaryText).Margin(0, 0, 4, 0).VAlign(VerticalAlignment.Center),
                Border(Empty()).Size(12, 12).CornerRadius(2).Background(legend0),
                Border(Empty()).Size(12, 12).CornerRadius(2).Background(legend1),
                Border(Empty()).Size(12, 12).CornerRadius(2).Background(legend2),
                Border(Empty()).Size(12, 12).CornerRadius(2).Background(legend3),
                Border(Empty()).Size(12, 12).CornerRadius(2).Background(legend4),
                Caption(L10n.T("多")).Foreground(Theme.TertiaryText).Margin(4, 0, 0, 0).VAlign(VerticalAlignment.Center)
            ).VAlign(VerticalAlignment.Center);

            var header = UsageCharts.SwissSectionHeader(
                L10n.T("本月每日活跃热力图"),
                L10n.T("颜色深浅随每日活跃时长分级，点击任意一天查看当日时间轴"),
                trailing: heatLegend);

            var heatmap = UsageCharts.MonthHeatmapChart(
                period.MonthHeatmap,
                Props.IsDark,
                onSelectDay: onSelectDay);

            return UsageCharts.SwissCard(VStack(0, header.Margin(0, 0, 0, 16), heatmap));
        }

        // 日视图可悬停可点击 24 小时时间色带
        var dayHeader = UsageCharts.SwissSectionHeader(
            L10n.T("24 小时活跃时间轴"),
            L10n.F("逻辑日起点 {0:D2}:{1:D2} · 共 {2} 段连续活跃区间", period.DayStartHour, period.DayStartMinute, period.DayTimeline.Count));

        var ribbon = UsageCharts.TimelineRibbon(
            period.DayTimeline,
            period.DayStartHour,
            period.DayStartMinute,
            Props.IsDark,
            barHeight: 44,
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
                            .Set(PageChrome.SetTabularNumerals)
                            .Foreground(Theme.SecondaryText)
                    ),
                    () => onSelectApp(app.AppId))
                .SubtleButton()
                .Padding(6, 4, 6, 4)
                .Flex(shrink: 0, minWidth: 0)
                .AutomationName(L10n.F("查看 {0} 详情", app.Name))
                .WithKey($"day-leg-{app.AppId}"))
            .ToArray();

        var dayItems = new List<Element> { dayHeader.Margin(0, 0, 0, 16), ribbon };
        if (dayLegendItems.Length > 0)
        {
            dayItems.Add((FlexRow(dayLegendItems) with { Wrap = FlexWrap.Wrap, ColumnGap = 8, RowGap = 4 })
                .HAlign(HorizontalAlignment.Stretch)
                .Margin(0, 12, 0, 0));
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
            ? L10n.F("共 {0} 个应用 · 点击任一行查看应用详情与就地管理", period.Apps.Count)
            : L10n.F("筛选匹配 {0} / {1} 个应用", filteredApps.Count, period.Apps.Count);

        var searchItems = new List<Element>
        {
            TextBox(searchText, setSearchText, placeholderText: L10n.T("筛选应用、进程或分类…"))
                .SearchInput()
                .CornerRadius(4)
                .MinWidth(isMedium ? 220 : 160)
                .MinHeight(32)
                .VAlign(VerticalAlignment.Center)
                .Flex(shrink: 0, minWidth: 0)
                .AutomationName(L10n.T("筛选应用、进程或分类"))
        };
        if (!string.IsNullOrWhiteSpace(searchText))
        {
            searchItems.Add(
                PageChrome.IconButton(
                    FluentSystemIcons.Dismiss,
                    () => setSearchText(string.Empty),
                    iconSize: 12)
                    .SubtleButton()
                    .Size(32, 32)
                    .Padding(0)
                    .Flex(shrink: 0, minWidth: 0)
                    .ToolTip(L10n.T("清除筛选"))
                    .AutomationName(L10n.T("清除应用筛选")));
        }
        string[] groupModeLabels = [L10n.T("按应用"), L10n.T("按分类")];
        searchItems.Add(
            UsageCharts.SegmentedSwitch(
                groupModeLabels,
                groupByCategory ? 1 : 0,
                idx => setGroupByCategory(idx == 1),
                keyPrefix: "scr-grp")
                .VAlign(VerticalAlignment.Center)
                .Flex(shrink: 0, minWidth: 0));

        var toolsRow = (FlexRow(searchItems.ToArray()) with
        {
            Wrap = FlexWrap.Wrap,
            ColumnGap = 8,
            RowGap = 8,
            AlignItems = FlexAlign.Center
        });

        var header = isWide
            ? UsageCharts.SwissSectionHeader(L10n.T("应用使用排行"), subtitle, trailing: toolsRow)
            : VStack(12, UsageCharts.SwissSectionHeader(L10n.T("应用使用排行"), subtitle), toolsRow);

        if (filteredApps.Count == 0)
        {
            var emptyMsg = period.Apps.Count == 0
                ? L10n.T("当前统计周期内暂无应用活跃记录。")
                : L10n.F("未找到与“{0}”匹配的应用。", searchText.Trim());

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
                            Caption($"{a.Name} · {a.DurationText}").Set(PageChrome.SetTabularNumerals).Foreground(Theme.SecondaryText)),
                        () => onSelectApp(aid))
                        .SubtleButton()
                        .Padding(8, 4, 8, 4)
                        .Flex(shrink: 0, minWidth: 0)
                        .WithContextFlyout(AppQuickActions.BuildContextMenu(
                            a,
                            onViewDetail: () => onSelectApp(aid),
                            onDataMutated: Props.OnDataMutated))
                        .AutomationName(L10n.F("查看 {0} 详情，{1}", a.Name, a.DurationText))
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
                                    BodyStrong(L10n.T(L10n.Category(g.Category))),
                                    Caption(L10n.F("{0} 个应用 · {1}", g.Apps.Count, pct)).Set(PageChrome.SetTabularNumerals).Foreground(Theme.SecondaryText)
                                ).Grid(column: 0),
                                BodyStrong(FormatDurationZh(g.Secs)).Set(PageChrome.SetTabularNumerals).Grid(column: 1)),
                            track,
                            (FlexRow(appChips) with { Wrap = FlexWrap.Wrap, ColumnGap = 6, RowGap = 4 })
                                .HAlign(HorizontalAlignment.Stretch)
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
                    Caption(L10n.T("应用与分类")).Foreground(Theme.TertiaryText).Grid(column: 2),
                    Caption(L10n.T("占比")).Foreground(Theme.TertiaryText).Grid(column: 3),
                    Caption(L10n.T("趋势")).Foreground(Theme.TertiaryText).HAlign(HorizontalAlignment.Center).Grid(column: 4),
                    Caption(L10n.T("使用时长")).Foreground(Theme.TertiaryText).HAlign(HorizontalAlignment.Right).Grid(column: 5),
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
                    Caption(L10n.T("应用与分类")).Foreground(Theme.TertiaryText).Grid(column: 2),
                    Caption(L10n.T("占比")).Foreground(Theme.TertiaryText).Grid(column: 3),
                    Caption(L10n.T("使用时长")).Foreground(Theme.TertiaryText).HAlign(HorizontalAlignment.Right).Grid(column: 4),
                    Empty().Grid(column: 5)) with
                {
                    ColumnSpacing = 12
                });

            tableChildren.Add(colHeader.Padding(8, 2, 8, 6).WithKey("scr-tbl-hdr"));
            tableChildren.Add(Border(Empty()).Height(1).Background(UsageCharts.CardStroke).Margin(8, 0, 8, 4).WithKey("scr-tbl-sep"));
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
                    UsageCharts.CategoryPill(L10n.T(L10n.Category(app.Category)))
                ),
                Caption(app.ExeName)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .Foreground(Theme.SecondaryText)
            ).VAlign(VerticalAlignment.Center);

            var shareCol = VStack(4,
                Caption(pctText)
                    .Set(PageChrome.SetTabularNumerals)
                    .Foreground(Theme.SecondaryText),
                shareBar
            ).VAlign(VerticalAlignment.Center);

            var durationCol = BodyStrong(app.DurationText)
                .Set(PageChrome.SetTabularNumerals)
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
                        .Set(PageChrome.SetTabularNumerals)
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
                        .Set(PageChrome.SetTabularNumerals)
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
                    .MinHeight(52)
                    .HAlign(HorizontalAlignment.Stretch)
                    .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                    .PositionInSet(i + 1, filteredApps.Count)
                    .WithContextFlyout(AppQuickActions.BuildContextMenu(
                        app,
                        onViewDetail: () => onSelectApp(capturedId),
                        onDataMutated: Props.OnDataMutated))
                    .AutomationName(L10n.F("第 {0} 名：{1}，{2}，占比 {3}，点击进入应用详情", i + 1, app.Name, app.DurationText, pctText))
                    .WithKey($"app-row-{app.AppId}"));
        }

        return UsageCharts.SwissCard(
            VStack(12, header.Margin(8, 0, 8, 0), VStack(2, tableChildren.ToArray())),
            new Thickness(12, 20, 12, 20));
    }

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
        if (secs <= 0) return L10n.T("0 分钟");
        var mins = secs / 60;
        if (mins < 1) return L10n.T("不到 1 分钟");
        if (mins < 60) return L10n.F("{0} 分钟", mins);
        var h = mins / 60;
        var m = mins % 60;
        return m == 0 ? L10n.F("{0} 小时", h) : L10n.F("{0} 小时 {1} 分", h, m);
    }
}
