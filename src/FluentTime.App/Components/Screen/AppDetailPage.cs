using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using FluentTime.App.Components.Charts;
using FluentTime.App.Components.Common;
using FluentTime.App.Interop;
using FluentTime.App.Localization;
using FluentTime.App.State;
using FluentTime.App.Styling;
using static Microsoft.UI.Reactor.Factories;

namespace FluentTime.App.Components.Screen;

internal sealed record AppDetailPageProps(
    int DataVersion,
    bool IsDark,
    long AppId,
    string Mode,
    string? Anchor,
    string SourceLabel,
    Action OnGoBack,
    Action<string, string, string?> OnJumpToDay,
    Action OnDataMutated,
    int RefreshEpoch = 0);

internal sealed class AppDetailPage : ResponsiveComponent<AppDetailPageProps>
{
    private readonly record struct DetailRouteKey(long AppId, string Mode, string Anchor);
    private readonly record struct SavedDetailState(string Mode, string? Anchor);

    private static readonly Dictionary<DetailRouteKey, SavedDetailState> ReturnSnapshotCache = new();

    internal static void ClearReturnSnapshots() => ReturnSnapshotCache.Clear();

    private static void SaveReturnSnapshot(DetailRouteKey key, SavedDetailState state)
    {
        if (ReturnSnapshotCache.Count >= 16 && !ReturnSnapshotCache.ContainsKey(key))
        {
            ReturnSnapshotCache.Clear();
        }
        ReturnSnapshotCache[key] = state;
    }

    private static bool TryConsumeReturnSnapshot(DetailRouteKey key, out SavedDetailState state)
    {
        if (ReturnSnapshotCache.TryGetValue(key, out state))
        {
            ReturnSnapshotCache.Remove(key);
            return true;
        }
        return false;
    }
    private static readonly string[] CategoryOptions =
    [
        "开发", "浏览", "沟通", "效率", "设计", "媒体", "游戏", "系统", "其他"
    ];

    private static readonly uint[] LimitMinutePresets = [15, 30, 45, 60, 90, 120, 180, 240, 360];

    public override Element Render()
    {
        var routeKey = new DetailRouteKey(Props.AppId, NormalizeMode(Props.Mode), Props.Anchor ?? string.Empty);
        var restoredStateRef = UseRef<SavedDetailState?>(null);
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

        var cachedDetail = PageDataCache.TryGetAppDetail(Props.AppId, initialMode, initialAnchor);
        var appPreview = cachedDetail is null ? PageDataCache.TryGetAppPreview(Props.AppId) : null;

        // 所有 Hooks 严格位于顶部无条件调用
        var (mode, setMode) = UseState(initialMode);
        var (anchor, setAnchor) = UseState(initialAnchor);
        var (detail, setDetail) = UseState<AppDetailDto?>(cachedDetail, threadSafe: true);
        var (loading, setLoading) = UseState(cachedDetail is null, threadSafe: true);
        var (errorText, setErrorText) = UseState<string?>(null, threadSafe: true);
        var (actionBusy, setActionBusy) = UseState(false, threadSafe: true);
        var (actionError, setActionError) = UseState<string?>(null, threadSafe: true);
        var (refreshTick, setRefreshTick) = UseState(0);

        var lastPropModeRef = UseRef(Props.Mode);
        var lastPropAnchorRef = UseRef(Props.Anchor);
        var loadedRequestRef = UseRef<(long AppId, string Mode, string? Anchor)?>(
            cachedDetail is not null ? (Props.AppId, initialMode, initialAnchor) : null);
        var backendTodayRef = UseRef<DateOnly?>(null);
        var manageGateRef = UseRef(new SemaphoreSlim(1, 1));
        var mountedRef = UseRef(true);

        var isWide = UseBreakpoint(PageChrome.WideBreakpoint);
        var isMedium = UseBreakpoint(PageChrome.MediumBreakpoint);

        UseEffect(() =>
        {
            mountedRef.Current = true;
            return () => { mountedRef.Current = false; };
        });

        // 外部路由变化时同步本地 mode / anchor，避免多余重绘抖动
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

            if (detail is null || detail.AppId != Props.AppId)
            {
                setLoading(true);
            }

            var reqAppId = Props.AppId;
            var reqMode = mode;
            var reqAnchor = anchor;

            _ = Task.Run(async () =>
            {
                try
                {
                    var res = await CoreBridge.GetAppDetailAsync(reqAppId, reqMode, reqAnchor, cts.Token).ConfigureAwait(false);
                    if (disposed || cts.IsCancellationRequested) return;

                    Dispatch(() =>
                    {
                        if (res.IsOk && res.Data is not null)
                        {
                            PageDataCache.SetAppDetail(reqAppId, reqMode, reqAnchor, res.Data);
                            loadedRequestRef.Current = (reqAppId, reqMode, reqAnchor);
                            setDetail(res.Data);
                            setErrorText(null);
                        }
                        else
                        {
                            setErrorText(res.ErrorMessage ?? L10n.T("无法读取应用详情数据"));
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
        }, Props.AppId, mode, anchor ?? string.Empty, Props.DataVersion, Props.RefreshEpoch, refreshTick);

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

        var detailMatchesCurrent = detail is not null
            && loadedRequestRef.Current is { } loadedReq
            && loadedReq.AppId == Props.AppId
            && string.Equals(loadedReq.Mode, mode, StringComparison.Ordinal)
            && string.Equals(loadedReq.Anchor, anchor, StringComparison.Ordinal);

        if (detailMatchesCurrent && string.IsNullOrWhiteSpace(anchor) && TryParseDayKey(detail?.Anchor) is { } exactBackendToday)
        {
            backendTodayRef.Current = exactBackendToday;
        }
        else if (TryParseDayKey(detail?.Daily.FirstOrDefault(d => d.IsToday)?.Day) is { } dailyToday)
        {
            backendTodayRef.Current = dailyToday;
        }

        var logicalToday = backendTodayRef.Current
            ?? PageChrome.ResolveLogicalToday(
                anchor,
                detailMatchesCurrent ? detail?.Anchor : null,
                detail?.DayStartHour,
                detail?.DayStartMinute);
        var selectedDate = TryParseDayKey(
            detailMatchesCurrent && !string.IsNullOrWhiteSpace(detail?.Anchor)
                ? detail!.Anchor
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

        void JumpToDay(string dayKey)
        {
            SaveReturnSnapshot(routeKey, new SavedDetailState(mode, anchor));
            Props.OnJumpToDay(dayKey, mode, anchor);
        }

        void RefreshNow() => setRefreshTick(refreshTick + 1);

        var hasBackendRange = detailMatchesCurrent && !string.IsNullOrWhiteSpace(detail!.RangeLabel);
        var rangeLabel = hasBackendRange
            ? detail!.RangeLabel
            : PageChrome.FormatPeriodRangeLabel(mode, anchor);
        var canGoNext = hasBackendRange
            ? detail!.CanGoNext
            : !string.IsNullOrWhiteSpace(anchor);

        void RunManageAction(
            Action<AppDetailDto> applyOptimistic,
            Func<Task<CoreResult<SettingsSaveResultDto>>> action,
            string successMsg,
            string? undoLabel = null,
            Func<Task>? onUndo = null)
        {
            if (detail is null) return;
            var previous = CloneDetail(detail);
            var optimistic = CloneDetail(detail);
            applyOptimistic(optimistic);

            var dispatcher = DispatcherQueue.GetForCurrentThread();
            var nextTick = refreshTick + 1;
            setDetail(optimistic);
            PageDataCache.SetAppDetail(Props.AppId, mode, anchor, optimistic);
            setActionError(null);

            _ = Task.Run(async () =>
            {
                await manageGateRef.Current.WaitAsync().ConfigureAwait(false);
                try
                {
                    var res = await action().ConfigureAwait(false);
                    if (!mountedRef.Current) return;
                    void Apply()
                    {
                        if (!mountedRef.Current) return;
                        if (res.IsOk && res.Data?.Saved == true)
                        {
                            setActionError(null);
                            ToastStore.Show(successMsg, undoLabel, onUndo);
                            setRefreshTick(nextTick);
                            Props.OnDataMutated();
                        }
                        else
                        {
                            setDetail(previous);
                            PageDataCache.SetAppDetail(Props.AppId, mode, anchor, previous);
                            setActionError(res.ErrorMessage ?? L10n.T("保存应用规则失败"));
                        }
                    }
                    if (dispatcher is not null && !dispatcher.HasThreadAccess) dispatcher.TryEnqueue(Apply);
                    else Apply();
                }
                finally
                {
                    manageGateRef.Current.Release();
                }
            });
        }

        // 顶部 2 层实体页头（纯依靠 TitleBar 原生 ← 返回键）+ 全站统一 PeriodToolbar
        var headerBadges = new List<Element>();
        if (detail is not null)
        {
            headerBadges.Add(
                UsageCharts.CategoryPill(L10n.T(L10n.Category(detail.Category)))
                    .WithKey("detail-hdr-cat"));

            if (detail.Excluded)
            {
                headerBadges.Add(
                    Border(Caption(L10n.T("已排除统计")).Foreground(Theme.SecondaryText))
                        .Background(Theme.SubtleFill)
                        .WithBorder(UsageCharts.CardStroke, 1)
                        .CornerRadius(4)
                        .Padding(8, 2, 8, 2)
                        .WithKey("detail-hdr-excluded"));
            }

            if (detail.LimitEnabled)
            {
                headerBadges.Add(
                    Border(Caption(L10n.F("每日限额 {0} 分钟", detail.LimitMinutes)).Foreground(Theme.AccentText))
                        .Background(Theme.SubtleFill)
                        .WithBorder(UsageCharts.CardStroke, 1)
                        .CornerRadius(4)
                        .Padding(8, 2, 8, 2)
                        .WithKey("detail-hdr-limit"));
            }
        }
        else if (appPreview is { } previewBadge)
        {
            headerBadges.Add(
                UsageCharts.CategoryPill(L10n.T(L10n.Category(previewBadge.Category)))
                    .WithKey("detail-hdr-cat"));
        }

        var exeMetaSubtitle = detail is null
            ? appPreview?.ExeName
            : string.IsNullOrWhiteSpace(detail.ExePath)
                ? detail.ExeName
                : $"{detail.ExeName} · {detail.ExePath}";

        var headerTitle = detail?.Name ?? appPreview?.Name ?? L10n.T("应用详情");
        var headerIcon = detail is not null
            ? UsageCharts.AppIcon(detail.IconPath, detail.ColorIndex, 32)
            : appPreview is { } previewIcon
                ? UsageCharts.AppIcon(previewIcon.IconPath, previewIcon.ColorIndex, 32)
                : null;

        var navRow = PageChrome.EntityPageHeader(
            headerTitle,
            leadingIcon: headerIcon,
            badges: headerBadges.Count > 0 ? headerBadges : null,
            subtitle: exeMetaSubtitle,
            subtitleToolTip: detail?.ExePath,
            trailing: PageChrome.PeriodToolbar(
                mode,
                modeIndex,
                rangeLabel,
                canGoNext,
                SwitchMode,
                StepPeriod,
                GoToday,
                RefreshNow,
                keyPrefix: "detail-mode",
                selectedDate: selectedDate,
                maxDate: logicalToday,
                onSelectDate: SelectDate),
            isWide: isWide);

        var children = new List<Element>();

        if (!string.IsNullOrWhiteSpace(errorText))
        {
            children.Add(
                (InfoBar(L10n.T("读取应用详情失败"), errorText) with
                {
                    IsOpen = true,
                    IsClosable = true,
                    Severity = InfoBarSeverity.Warning,
                    ActionButtonContent = L10n.T("重试"),
                    OnActionButtonClick = RefreshNow,
                    OnClosed = () => setErrorText(null)
                })
                .WithKey("detail-err"));
        }

        if (!string.IsNullOrWhiteSpace(actionError))
        {
            children.Add(
                (InfoBar(L10n.T("应用配置提示"), actionError) with
                {
                    IsOpen = true,
                    IsClosable = true,
                    Severity = InfoBarSeverity.Warning,
                    OnClosed = () => setActionError(null)
                })
                .WithKey("detail-notice"));
        }

        if (loading && detail is null)
        {
            children.Add(
                PageChrome.PageLoadingState(L10n.T("正在加载应用详情…"))
                    .WithKey("detail-loading"));
        }
        else if (detail is not null)
        {
            if (detail.Excluded)
            {
                children.Add(
                    (InfoBar(
                        L10n.T("已排除此应用"),
                        L10n.T("已停止记录此应用并从全局统计中隐藏；以下为保留的历史只读记录，取消排除后恢复参与汇总")) with
                    {
                        IsOpen = true,
                        IsClosable = false,
                        Severity = InfoBarSeverity.Informational
                    })
                    .WithKey("detail-excluded-banner"));
            }

            // 1. 4 列无框瑞士数值条（总时长 | 占比 | 首次记录 | 最长连续专注，严格左缘 x=0，28px SemiBold 等宽数字）
            var pctText = detail.Excluded ? "—" : $"{Math.Round(detail.PeriodShare * 100, 1):0.#}%";
            var shareSub = detail.Excluded
                ? L10n.T("已排除，不计入全局汇总")
                : L10n.T("占这段时间的屏幕时间");
            var focusSub = !string.IsNullOrWhiteSpace(detail.LongestFocusAtLabel)
                ? detail.LongestFocusAtLabel
                : L10n.T("单次连续前台活跃");

            Element MetricColumn(string label, string value, string sub, string key) =>
                VStack(4,
                    Caption(label).Foreground(Theme.SecondaryText),
                    Subtitle(value)
                        .FontSize(28)
                        .SemiBold()
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .Set(PageChrome.SetTabularNumerals)
                        .Foreground(Theme.PrimaryText),
                    Caption(sub)
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .Foreground(Theme.TertiaryText)
                        .ToolTip(sub)
                )
                .Padding(0, 4, 0, 4)
                .WithKey(key);

            var m0 = MetricColumn(L10n.T("总时长"), detail.TotalDurationText, rangeLabel, "m-total");
            var m1 = MetricColumn(L10n.T("占比"), pctText, shareSub, "m-share");
            var m2 = MetricColumn(L10n.T("首次记录"), detail.FirstSeenLabel ?? L10n.T("今天"), L10n.T("本机首次记录"), "m-first");
            var m3 = MetricColumn(L10n.T("最长连续专注"), detail.LongestFocusText, focusSub, "m-focus");

            Element VerticalRule(string key) =>
                Border(Empty())
                    .Width(1)
                    .Background(UsageCharts.CardStroke)
                    .Margin(0, 6, 0, 6)
                    .VAlign(VerticalAlignment.Stretch)
                    .WithKey(key);

            Element metricStrip = isWide
                ? (Grid(
                    columns:
                    [
                        GridSize.Star(), GridSize.Px(1),
                        GridSize.Star(), GridSize.Px(1),
                        GridSize.Star(), GridSize.Px(1),
                        GridSize.Star()
                    ],
                    rows: [GridSize.Auto],
                    m0.Grid(column: 0),
                    VerticalRule("m-div-0").Grid(column: 1),
                    m1.Grid(column: 2),
                    VerticalRule("m-div-1").Grid(column: 3),
                    m2.Grid(column: 4),
                    VerticalRule("m-div-2").Grid(column: 5),
                    m3.Grid(column: 6)) with
                {
                    ColumnSpacing = 16
                })
                : (Grid(
                    columns: [GridSize.Star(), GridSize.Star()],
                    rows: [GridSize.Auto, GridSize.Auto],
                    m0.Grid(row: 0, column: 0),
                    m1.Grid(row: 0, column: 1),
                    m2.Grid(row: 1, column: 0),
                    m3.Grid(row: 1, column: 1)) with
                {
                    ColumnSpacing = 16,
                    RowSpacing = 12
                });

            // 紧凑键鼠输入摘要行（严格左缘 x=0 对齐）
            var inputLine = HStack(16,
                HStack(6,
                    FluentSystemIcons.Glyph(FluentSystemIcons.Keyboard, size: 13, foreground: Theme.SecondaryText),
                    Caption(L10n.F("按键 {0}", detail.Input.KeysText)).Set(PageChrome.SetTabularNumerals).Foreground(Theme.SecondaryText)
                ).VAlign(VerticalAlignment.Center),
                HStack(6,
                    FluentSystemIcons.Glyph(FluentSystemIcons.CursorClick, size: 13, foreground: Theme.SecondaryText),
                    Caption(L10n.F("点击 {0}", detail.Input.ClicksText)).Set(PageChrome.SetTabularNumerals).Foreground(Theme.SecondaryText)
                ).VAlign(VerticalAlignment.Center),
                HStack(6,
                    FluentSystemIcons.Glyph(FluentSystemIcons.Cursor, size: 13, foreground: Theme.SecondaryText),
                    Caption(L10n.F("鼠标里程 {0}", detail.Input.MouseDistanceText)).Set(PageChrome.SetTabularNumerals).Foreground(Theme.SecondaryText)
                ).VAlign(VerticalAlignment.Center)
            );

            children.Add(VStack(8, metricStrip, inputLine).WithKey("detail-metrics-strip"));

            // 3. 左右 1:1 并排核心图表（严格等高对齐、统一 20px SwissCard + 16px SemiBold 标题）
            var dailyTitle = mode == "month" ? L10n.T("本月每天") : L10n.T("这一周每天");
            var dailyCard = UsageCharts.SwissCard(
                Grid(
                    columns: [GridSize.Star()],
                    rows: [GridSize.Auto, GridSize.Star()],
                    UsageCharts.SwissSectionHeader(dailyTitle, L10n.T("点击任意日期柱条切换到当日时间轴"))
                        .Margin(0, 0, 0, 16)
                        .Grid(row: 0),
                    UsageCharts.WeekBarChart(detail.Daily, maxBarHeight: 140, onSelectDay: JumpToDay)
                        .VAlign(VerticalAlignment.Bottom)
                        .Grid(row: 1)))
                .VAlign(VerticalAlignment.Stretch);

            var hourlyCard = UsageCharts.SwissCard(
                Grid(
                    columns: [GridSize.Star()],
                    rows: [GridSize.Auto, GridSize.Star()],
                    UsageCharts.SwissSectionHeader(L10n.T("24 小时分布"), L10n.T("按逻辑日起点对齐展示活跃时段"))
                        .Margin(0, 0, 0, 16)
                        .Grid(row: 0),
                    UsageCharts.HourlyBarChart(detail.HourlySecs, detail.ColorIndex, maxHeight: 140, dayStartHour: detail.DayStartHour)
                        .VAlign(VerticalAlignment.Bottom)
                        .Grid(row: 1)))
                .VAlign(VerticalAlignment.Stretch);

            if (isWide)
            {
                children.Add(
                    (Grid(
                        columns: [GridSize.Star(), GridSize.Star()],
                        rows: [GridSize.Auto],
                        dailyCard.Grid(column: 0),
                        hourlyCard.Grid(column: 1)) with
                    {
                        ColumnSpacing = 16
                    })
                    .WithKey("detail-charts-pair"));
            }
            else
            {
                children.Add(VStack(16, dailyCard, hourlyCard).WithKey("detail-charts-stack"));
            }

            // 4. 就地管理栏（Fluent 2 SettingsCard 风格）
            children.Add(RenderInPlaceManagementCard(detail, actionBusy, RunManageAction, Props.OnDataMutated).WithKey("detail-manage"));
        }

        return PageChrome.VerticalScroll(
            PageChrome.PageLayout(
                pageInset,
                navRow,
                isReady: detail is not null || !string.IsNullOrWhiteSpace(errorText),
                children)
        );
    }

    private static AppDetailDto CloneDetail(AppDetailDto src) => new()
    {
        AppId = src.AppId,
        Anchor = src.Anchor,
        RangeLabel = src.RangeLabel,
        CanGoNext = src.CanGoNext,
        DayStartHour = src.DayStartHour,
        DayStartMinute = src.DayStartMinute,
        Name = src.Name,
        ExeName = src.ExeName,
        ExePath = src.ExePath,
        Category = src.Category,
        IconPath = src.IconPath,
        ColorIndex = src.ColorIndex,
        Excluded = src.Excluded,
        AllowlistEnabled = src.AllowlistEnabled,
        LimitEnabled = src.LimitEnabled,
        LimitMinutes = src.LimitMinutes,
        FirstSeenLabel = src.FirstSeenLabel,
        TotalSecs = src.TotalSecs,
        TotalDurationText = src.TotalDurationText,
        PeriodShare = src.PeriodShare,
        LongestFocusSecs = src.LongestFocusSecs,
        LongestFocusText = src.LongestFocusText,
        LongestFocusAtLabel = src.LongestFocusAtLabel,
        Input = src.Input,
        Daily = src.Daily,
        HourlySecs = src.HourlySecs,
    };

    private static Element RenderInPlaceManagementCard(
        AppDetailDto detail,
        bool busy,
        Action<Action<AppDetailDto>, Func<Task<CoreResult<SettingsSaveResultDto>>>, string, string?, Func<Task>?> runAction,
        Action onDataMutated)
    {
        var catIndex = Array.FindIndex(CategoryOptions, c => string.Equals(c, detail.Category, StringComparison.Ordinal));
        if (catIndex < 0) catIndex = CategoryOptions.Length - 1;

        var limIdx = Array.FindIndex(LimitMinutePresets, m => m == detail.LimitMinutes);
        if (limIdx < 0) limIdx = 3; // 默认 60 分钟

        string[] categoryLabels =
        [
            L10n.Category("开发"), L10n.Category("浏览"), L10n.Category("沟通"), L10n.Category("效率"),
            L10n.T("设计"), L10n.Category("媒体"), L10n.T("游戏"), L10n.T("系统"), L10n.Category("其他")
        ];

        string[] limitMinuteLabels =
        [
            L10n.T("15 分钟"), L10n.T("30 分钟"), L10n.T("45 分钟"), L10n.T("1 小时"),
            L10n.T("1.5 小时"), L10n.T("2 小时"), L10n.T("3 小时"), L10n.T("4 小时"), L10n.T("6 小时")
        ];

        var catRow = BuildManageRow(
            iconGlyph: FluentSystemIcons.Apps,
            title: L10n.T("应用分类"),
            description: L10n.T("用于主页与屏幕使用页「按分类」汇总展示"),
            trailing: ComboBox(
                items: categoryLabels,
                selectedIndex: catIndex,
                onSelectedIndexChanged: idx =>
                {
                    if (idx < 0 || idx >= CategoryOptions.Length) return;
                    var nextCat = CategoryOptions[idx];
                    if (string.Equals(nextCat, detail.Category, StringComparison.Ordinal)) return;
                    runAction(
                        d => d.Category = nextCat,
                        () => CoreBridge.SetAppCategoryAsync(detail.ExeName, nextCat),
                        L10n.F("已将 {0} 归类为「{1}」", detail.Name, categoryLabels[idx]),
                        null,
                        null);
                })
                .IsEnabled(!busy)
                .Width(124)
                .HAlign(HorizontalAlignment.Right)
                .AutomationName(L10n.T("选择应用分类")));

        var limitControls = HStack(12,
            ComboBox(
                items: limitMinuteLabels,
                selectedIndex: limIdx,
                onSelectedIndexChanged: idx =>
                {
                    if (idx < 0 || idx >= LimitMinutePresets.Length) return;
                    var mins = LimitMinutePresets[idx];
                    if (mins == detail.LimitMinutes && detail.LimitEnabled) return;
                    runAction(
                        d =>
                        {
                            d.LimitEnabled = true;
                            d.LimitMinutes = mins;
                        },
                        () => CoreBridge.SetAppLimitAsync(detail.ExeName, true, mins),
                        L10n.F("已将 {0} 每日上限设为 {1}", detail.Name, limitMinuteLabels[idx]),
                        null,
                        null);
                })
                .IsEnabled(!busy && detail.LimitEnabled)
                .Width(124)
                .AutomationName(L10n.T("每日限额时长")),
            ToggleSwitch(detail.LimitEnabled, next =>
                {
                    var targetMins = detail.LimitMinutes > 0 ? detail.LimitMinutes : 60u;
                    runAction(
                        d =>
                        {
                            d.LimitEnabled = next;
                            d.LimitMinutes = targetMins;
                        },
                        () => CoreBridge.SetAppLimitAsync(detail.ExeName, next, targetMins),
                        next ? L10n.F("已开启 {0} 每日限额", detail.Name) : L10n.F("已关闭 {0} 每日限额", detail.Name),
                        null,
                        null);
                },
                onContent: "",
                offContent: "")
                .IsEnabled(!busy)
                .MinWidth(0)
                .Width(42)
                .VAlign(VerticalAlignment.Center)
                .AutomationName(L10n.T("开启应用每日限额"))
        ).HAlign(HorizontalAlignment.Right).VAlign(VerticalAlignment.Center);

        var limitRow = BuildManageRow(
            iconGlyph: FluentSystemIcons.Timer,
            title: L10n.T("每日使用限额"),
            description: L10n.T("当日达到 80% 与 100% 时发送带此应用图标的系统通知"),
            trailing: limitControls);

        var excludeDesc = detail.AllowlistEnabled
            ? L10n.T("当前处于白名单模式，开启后移出白名单：停止记录该应用，并从应用统计中隐藏它的历史；取消后恢复显示。")
            : L10n.T("停止记录该应用，并从应用统计中隐藏它的历史；取消排除后恢复显示。");

        var capturedExe = detail.ExeName;
        var capturedName = detail.Name;

        var excludeRow = BuildManageRow(
            iconGlyph: FluentSystemIcons.Filter,
            title: L10n.T("不统计此应用"),
            description: excludeDesc,
            trailing: ToggleSwitch(detail.Excluded, next =>
                runAction(
                    d => d.Excluded = next,
                    () => CoreBridge.ToggleAppRuleAsync(capturedExe, next),
                    next ? L10n.F("已排除 {0}", capturedName) : L10n.F("已恢复统计 {0}", capturedName),
                    next ? L10n.T("撤销") : null,
                    next
                        ? async () =>
                        {
                            var undoRes = await CoreBridge.ToggleAppRuleAsync(capturedExe, false).ConfigureAwait(false);
                            if (undoRes.IsOk && undoRes.Data?.Saved == true)
                            {
                                onDataMutated();
                                ToastStore.Show(L10n.F("已恢复统计 {0}", capturedName));
                            }
                            else
                            {
                                ToastStore.Show(
                                    L10n.F("撤销排除失败：{0}", undoRes.ErrorMessage ?? L10n.T("无法写回最新配置")),
                                    kind: ToastKind.Warning);
                            }
                        }
                        : null),
                onContent: "",
                offContent: "")
                .IsEnabled(!busy)
                .MinWidth(0)
                .Width(42)
                .HAlign(HorizontalAlignment.Right)
                .VAlign(VerticalAlignment.Center)
                .AutomationName(L10n.T("不统计此应用")));

        return VStack(8,
            UsageCharts.SwissSectionHeader(L10n.T("应用管理"), L10n.T("就地调整分类、每日限额与统计规则，修改实时生效")),
            VStack(4, catRow, limitRow, excludeRow));
    }

    private static Element BuildManageRow(string iconGlyph, string title, string description, Element trailing)
    {
        var iconView = FluentSystemIcons.Glyph(iconGlyph, size: 20, foreground: Theme.PrimaryText)
            .HAlign(HorizontalAlignment.Center)
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 0);

        var rowGrid = (Grid(
            columns: [GridSize.Px(24), GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            iconView,
            VStack(2,
                BodyStrong(title)
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(Theme.PrimaryText),
                Caption(description)
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(Theme.SecondaryText)
            ).VAlign(VerticalAlignment.Center).Grid(column: 1),
            trailing
                .HAlign(HorizontalAlignment.Right)
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 2)
        ) with
        {
            ColumnSpacing = 16
        })
        .HAlign(HorizontalAlignment.Stretch);

        return Border(rowGrid)
            .MinHeight(68)
            .Padding(16, 14, 16, 14)
            .CornerRadius(8)
            .Background(UsageCharts.CardBackground)
            .WithBorder(UsageCharts.CardStroke, 1)
            .HAlign(HorizontalAlignment.Stretch)
            .Set(b => b.BackgroundSizing = BackgroundSizing.InnerBorderEdge);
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
}
