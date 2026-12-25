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
using Microsoft.UI.Xaml.Documents;
using FluentTime.App.Components.Charts;
using FluentTime.App.Interop;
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
    Action<string, string?> OnRouteStateChanged,
    Action<string> OnJumpToDay,
    Action OnDataMutated);

internal sealed class AppDetailPage : Component<AppDetailPageProps>
{
    private static readonly string[] PeriodModeLabels = ["日", "周", "月"];

    private static readonly string[] CategoryOptions =
    [
        "开发", "浏览", "沟通", "效率", "设计", "媒体", "游戏", "系统", "其他"
    ];

    private static readonly uint[] LimitMinutePresets = [15, 30, 45, 60, 90, 120, 180, 240, 360];
    private static readonly string[] LimitMinuteLabels =
    [
        "15 分钟", "30 分钟", "45 分钟", "1 小时", "1.5 小时", "2 小时", "3 小时", "4 小时", "6 小时"
    ];

    public override Element Render()
    {
        // 所有 Hooks 严格位于顶部无条件调用
        var (mode, setMode) = UseState(NormalizeMode(Props.Mode));
        var (anchor, setAnchor) = UseState(Props.Anchor);
        var (detail, setDetail) = UseState<AppDetailDto?>(null, threadSafe: true);
        var (loading, setLoading) = UseState(true, threadSafe: true);
        var (errorText, setErrorText) = UseState<string?>(null, threadSafe: true);
        var (actionBusy, setActionBusy) = UseState(false, threadSafe: true);
        var (actionError, setActionError) = UseState<string?>(null, threadSafe: true);
        var (refreshTick, setRefreshTick) = UseState(0);

        var lastPropModeRef = UseRef(Props.Mode);
        var lastPropAnchorRef = UseRef(Props.Anchor);
        var mountedRef = UseRef(true);

        var isWide = UseBreakpoint(880);
        var isMedium = UseBreakpoint(640);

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

            _ = Task.Run(async () =>
            {
                try
                {
                    var res = await CoreBridge.GetAppDetailAsync(Props.AppId, mode, anchor, cts.Token).ConfigureAwait(false);
                    if (disposed || cts.IsCancellationRequested) return;

                    Dispatch(() =>
                    {
                        if (res.IsOk && res.Data is not null)
                        {
                            setDetail(res.Data);
                            setErrorText(null);
                        }
                        else
                        {
                            setErrorText(res.ErrorMessage ?? "无法读取应用详情数据");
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
        }, Props.AppId, mode, anchor ?? string.Empty, Props.DataVersion, refreshTick);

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
                Props.OnRouteStateChanged(next, anchor);
            }
        }

        void StepPeriod(int direction)
        {
            var current = TryParseDayKey(anchor) ?? DateOnly.FromDateTime(DateTime.Today);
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
            Props.OnRouteStateChanged(mode, nextAnchor);
        }

        void GoToday()
        {
            setAnchor(null);
            Props.OnRouteStateChanged(mode, null);
        }

        void RefreshNow() => setRefreshTick(refreshTick + 1);

        var canGoNext = !string.IsNullOrWhiteSpace(anchor);
        var rangeLabel = FormatAnchorLabel(mode, anchor);

        void RunManageAction(
            Func<Task<CoreResult<SettingsSaveResultDto>>> action,
            string successMsg,
            string? undoLabel = null,
            Func<Task>? onUndo = null)
        {
            if (actionBusy) return;
            var dispatcher = DispatcherQueue.GetForCurrentThread();
            var nextTick = refreshTick + 1;
            setActionBusy(true);
            setActionError(null);
            _ = Task.Run(async () =>
            {
                var res = await action().ConfigureAwait(false);
                if (!mountedRef.Current) return;
                void Apply()
                {
                    if (!mountedRef.Current) return;
                    setActionBusy(false);
                    if (res.IsOk && res.Data?.Saved == true)
                    {
                        if (!string.IsNullOrWhiteSpace(res.Data.Warning))
                        {
                            setActionError(res.Data.Warning);
                        }
                        ToastStore.Show(successMsg, undoLabel, onUndo);
                        setRefreshTick(nextTick);
                        Props.OnDataMutated();
                    }
                    else
                    {
                        setActionError(res.ErrorMessage ?? "保存应用规则失败");
                    }
                }
                if (dispatcher is not null && !dispatcher.HasThreadAccess) dispatcher.TryEnqueue(Apply);
                else Apply();
            });
        }

        // 顶部面包屑导航 + 零闪烁分段切换器 + 统一高度日期步进条
        var breadcrumb = BreadcrumbBar(
            [
                Breadcrumb(string.IsNullOrWhiteSpace(Props.SourceLabel) ? "屏幕使用" : Props.SourceLabel, "parent"),
                Breadcrumb(detail?.Name ?? "应用详情", "current"),
            ],
            onItemClicked: item =>
            {
                if (Equals(item.Tag, "parent"))
                {
                    Props.OnGoBack();
                }
            })
            .VAlign(VerticalAlignment.Center);

        var periodControls = HStack(8,
            UsageCharts.SegmentedSwitch(PeriodModeLabels, modeIndex, SwitchMode, keyPrefix: "detail-mode")
                .VAlign(VerticalAlignment.Center),
            HStack(4,
                Button(FluentSystemIcons.Glyph(FluentSystemIcons.ChevronLeft, size: 14), () => StepPeriod(-1))
                    .SubtleButton()
                    .Size(32, 32)
                    .Padding(0)
                    .ToolTip("上一周期")
                    .AutomationName("上一周期"),
                Border(
                    Caption(rangeLabel)
                        .SemiBold()
                        .Foreground(Theme.PrimaryText)
                        .Set(SetTabularNumerals)
                        .HAlign(HorizontalAlignment.Center)
                        .VAlign(VerticalAlignment.Center)
                )
                .MinWidth(88)
                .MinHeight(32)
                .Padding(10, 4, 10, 4)
                .CornerRadius(4)
                .Background(Theme.SubtleFill)
                .VAlign(VerticalAlignment.Center),
                Button(FluentSystemIcons.Glyph(FluentSystemIcons.ChevronRight, size: 14), () => StepPeriod(1))
                    .SubtleButton()
                    .Size(32, 32)
                    .Padding(0)
                    .IsEnabled(canGoNext)
                    .ToolTip("下一周期")
                    .AutomationName("下一周期"),
                Button("今天", GoToday)
                    .MinHeight(32)
                    .Padding(12, 4, 12, 4)
                    .IsEnabled(canGoNext)
                    .AutomationName("回到今天")
            ).VAlign(VerticalAlignment.Center)
        ).VAlign(VerticalAlignment.Center);

        Element navRow = isWide
            ? (Grid(
                columns: [GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto],
                breadcrumb.Grid(column: 0).HAlign(HorizontalAlignment.Left).VAlign(VerticalAlignment.Center),
                periodControls.Grid(column: 1).HAlign(HorizontalAlignment.Right).VAlign(VerticalAlignment.Center)) with
            {
                ColumnSpacing = 16
            })
            : (FlexRow(breadcrumb, periodControls) with
            {
                Wrap = FlexWrap.Wrap,
                ColumnGap = 12,
                RowGap = 8,
                AlignItems = FlexAlign.Center
            });

        var children = new List<Element> { navRow.WithKey("detail-nav") };

        if (!string.IsNullOrWhiteSpace(errorText))
        {
            children.Add(
                (InfoBar("读取应用详情失败", errorText) with
                {
                    IsOpen = true,
                    IsClosable = true,
                    Severity = InfoBarSeverity.Warning,
                    ActionButtonContent = "重试",
                    OnActionButtonClick = RefreshNow,
                    OnClosed = () => setErrorText(null)
                })
                .WithKey("detail-err"));
        }

        if (!string.IsNullOrWhiteSpace(actionError))
        {
            children.Add(
                (InfoBar("应用配置提示", actionError) with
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
                VStack(12,
                    ProgressRing().Size(32, 32).HAlign(HorizontalAlignment.Center),
                    Body("正在加载应用详情…").Foreground(Theme.SecondaryText).HAlign(HorizontalAlignment.Center)
                )
                .HAlign(HorizontalAlignment.Center)
                .Margin(0, 72, 0, 0)
                .WithKey("detail-loading"));
        }
        else if (detail is not null)
        {
            // 1. 应用身份抬头（28px SemiBold，严格左缘 x=0 对齐）
            var titleItems = new List<Element>
            {
                Title(detail.Name)
                    .FontSize(28)
                    .SemiBold()
                    .HeadingLevel(AutomationHeadingLevel.Level1),
                UsageCharts.CategoryPill(detail.Category)
            };
            if (detail.Excluded)
            {
                titleItems.Add(
                    Border(Caption("已排除统计").Foreground(Theme.SecondaryText))
                        .Background(Theme.SubtleFill)
                        .WithBorder(UsageCharts.CardStroke, 1)
                        .CornerRadius(4)
                        .Padding(8, 2, 8, 2)
                        .VAlign(VerticalAlignment.Center));
            }
            if (detail.LimitEnabled)
            {
                titleItems.Add(
                    Border(Caption($"每日限额 {detail.LimitMinutes} 分钟").Foreground(Theme.AccentText))
                        .Background(Theme.SubtleFill)
                        .WithBorder(UsageCharts.CardStroke, 1)
                        .CornerRadius(4)
                        .Padding(8, 2, 8, 2)
                        .VAlign(VerticalAlignment.Center));
            }

            var identityHeader = (Grid(
                columns: [GridSize.Auto, GridSize.Star()],
                rows: [GridSize.Auto],
                UsageCharts.AppIcon(detail.IconPath, detail.ColorIndex, 44)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 0),
                VStack(4,
                    (FlexRow(titleItems.ToArray()) with
                    {
                        Wrap = FlexWrap.Wrap,
                        ColumnGap = 8,
                        RowGap = 4,
                        AlignItems = FlexAlign.Center
                    }),
                    Caption(string.IsNullOrWhiteSpace(detail.ExePath) ? detail.ExeName : $"{detail.ExeName} · {detail.ExePath}")
                        .Foreground(Theme.SecondaryText)
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .ToolTip(detail.ExePath)
                ).VAlign(VerticalAlignment.Center).Grid(column: 1)) with
            {
                ColumnSpacing = 14
            }).WithKey("detail-identity");

            children.Add(identityHeader);

            // 2. 4 列无框瑞士数值条（总时长 | 占比 | 首次记录 | 最长连续专注，严格左缘 x=0，28px SemiBold 等宽数字）
            var pctText = $"{Math.Round(detail.PeriodShare * 100, 1):0.#}%";
            var focusSub = !string.IsNullOrWhiteSpace(detail.LongestFocusAtLabel)
                ? detail.LongestFocusAtLabel
                : "单次连续前台活跃";

            Element MetricColumn(string label, string value, string sub, string key) =>
                VStack(4,
                    Caption(label).Foreground(Theme.SecondaryText),
                    Subtitle(value)
                        .FontSize(28)
                        .SemiBold()
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .Set(SetTabularNumerals)
                        .Foreground(Theme.PrimaryText),
                    Caption(sub)
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .Foreground(Theme.TertiaryText)
                        .ToolTip(sub)
                )
                .Padding(0, 4, 0, 4)
                .WithKey(key);

            var m0 = MetricColumn("总时长", detail.TotalDurationText, rangeLabel, "m-total");
            var m1 = MetricColumn("占比", pctText, "占这段时间的屏幕时间", "m-share");
            var m2 = MetricColumn("首次记录", detail.FirstSeenLabel ?? "今天", "本机首次记录", "m-first");
            var m3 = MetricColumn("最长连续专注", detail.LongestFocusText, focusSub, "m-focus");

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
                    Caption($"按键 {detail.Input.KeysText}").Set(SetTabularNumerals).Foreground(Theme.SecondaryText)
                ).VAlign(VerticalAlignment.Center),
                HStack(6,
                    FluentSystemIcons.Glyph(FluentSystemIcons.CursorClick, size: 13, foreground: Theme.SecondaryText),
                    Caption($"点击 {detail.Input.ClicksText}").Set(SetTabularNumerals).Foreground(Theme.SecondaryText)
                ).VAlign(VerticalAlignment.Center),
                HStack(6,
                    FluentSystemIcons.Glyph(FluentSystemIcons.Cursor, size: 13, foreground: Theme.SecondaryText),
                    Caption($"鼠标里程 {detail.Input.MouseDistanceText}").Set(SetTabularNumerals).Foreground(Theme.SecondaryText)
                ).VAlign(VerticalAlignment.Center)
            );

            children.Add(VStack(8, metricStrip, inputLine).WithKey("detail-metrics-strip"));

            // 3. 左右 1:1 并排核心图表（严格等高对齐、统一 20px SwissCard + 16px SemiBold 标题）
            var dailyTitle = mode == "month" ? "本月每天" : "这一周每天";
            var dailyCard = UsageCharts.SwissCard(
                Grid(
                    columns: [GridSize.Star()],
                    rows: [GridSize.Auto, GridSize.Star()],
                    UsageCharts.SwissSectionHeader(dailyTitle, "点击任意日期柱条切换到当日时间轴")
                        .Margin(0, 0, 0, 16)
                        .Grid(row: 0),
                    UsageCharts.WeekBarChart(detail.Daily, maxBarHeight: 140, onSelectDay: Props.OnJumpToDay)
                        .VAlign(VerticalAlignment.Bottom)
                        .Grid(row: 1)))
                .VAlign(VerticalAlignment.Stretch);

            var hourlyCard = UsageCharts.SwissCard(
                Grid(
                    columns: [GridSize.Star()],
                    rows: [GridSize.Auto, GridSize.Star()],
                    UsageCharts.SwissSectionHeader("24 小时分布", "按逻辑日起点对齐展示活跃时段")
                        .Margin(0, 0, 0, 16)
                        .Grid(row: 0),
                    UsageCharts.HourlyBarChart(detail.HourlySecs, detail.ColorIndex, maxHeight: 140, dayStartHour: 4)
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

            // 4. 就地管理栏（3 行控件统一 124px 控件宽 + 20px 内边距严格右缘对齐）
            children.Add(RenderInPlaceManagementCard(detail, actionBusy, RunManageAction, Props.OnDataMutated).WithKey("detail-manage"));
        }

        return ScrollViewer(
            (FlexColumn(children.ToArray()) with { RowGap = 16 })
                .FlexPadding(pageInset, 24, pageInset, 36)
        )
        .Landmark(AutomationLandmarkType.Main)
        .Set(ConfigureVerticalScroll);
    }

    private static Element RenderInPlaceManagementCard(
        AppDetailDto detail,
        bool busy,
        Action<Func<Task<CoreResult<SettingsSaveResultDto>>>, string, string?, Func<Task>?> runAction,
        Action onDataMutated)
    {
        var catIndex = Array.FindIndex(CategoryOptions, c => string.Equals(c, detail.Category, StringComparison.Ordinal));
        if (catIndex < 0) catIndex = CategoryOptions.Length - 1;

        var limIdx = Array.FindIndex(LimitMinutePresets, m => m == detail.LimitMinutes);
        if (limIdx < 0) limIdx = 3; // 默认 60 分钟

        var catRow = BuildManageRow(
            iconGlyph: FluentSystemIcons.Apps,
            title: "应用分类",
            description: "用于主页与屏幕使用页「按分类」汇总展示",
            trailing: ComboBox(
                items: CategoryOptions,
                selectedIndex: catIndex,
                onSelectedIndexChanged: idx =>
                {
                    if (idx < 0 || idx >= CategoryOptions.Length) return;
                    var nextCat = CategoryOptions[idx];
                    if (string.Equals(nextCat, detail.Category, StringComparison.Ordinal)) return;
                    runAction(
                        () => CoreBridge.SetAppCategoryAsync(detail.ExeName, nextCat),
                        $"已将 {detail.Name} 归类为「{nextCat}」",
                        null,
                        null);
                })
                .IsEnabled(!busy)
                .Width(124)
                .HAlign(HorizontalAlignment.Right)
                .AutomationName("选择应用分类"));

        var limitControls = HStack(12,
            ComboBox(
                items: LimitMinuteLabels,
                selectedIndex: limIdx,
                onSelectedIndexChanged: idx =>
                {
                    if (idx < 0 || idx >= LimitMinutePresets.Length) return;
                    var mins = LimitMinutePresets[idx];
                    if (mins == detail.LimitMinutes && detail.LimitEnabled) return;
                    runAction(
                        () => CoreBridge.SetAppLimitAsync(detail.ExeName, true, mins),
                        $"已将 {detail.Name} 每日上限设为 {LimitMinuteLabels[idx]}",
                        null,
                        null);
                })
                .IsEnabled(!busy && detail.LimitEnabled)
                .Width(124)
                .AutomationName("每日限额时长"),
            ToggleSwitch(detail.LimitEnabled, next =>
                runAction(
                    () => CoreBridge.SetAppLimitAsync(detail.ExeName, next, detail.LimitMinutes > 0 ? detail.LimitMinutes : 60),
                    next ? $"已开启 {detail.Name} 每日限额" : $"已关闭 {detail.Name} 每日限额",
                    null,
                    null),
                onContent: "",
                offContent: "")
                .IsEnabled(!busy)
                .MinWidth(0)
                .Width(42)
                .VAlign(VerticalAlignment.Center)
                .AutomationName("开启应用每日限额")
        ).HAlign(HorizontalAlignment.Right).VAlign(VerticalAlignment.Center);

        var limitRow = BuildManageRow(
            iconGlyph: FluentSystemIcons.Timer,
            title: "每日使用限额",
            description: "当日达到 80% 与 100% 时发送带此应用图标的系统通知",
            trailing: limitControls);

        var excludeDesc = detail.AllowlistEnabled
            ? "当前处于白名单模式，开启后移出白名单：停止记录该应用，并从应用统计中隐藏它的历史；取消后恢复显示。"
            : "停止记录该应用，并从应用统计中隐藏它的历史；取消排除后恢复显示。";

        var capturedExe = detail.ExeName;
        var capturedName = detail.Name;

        var excludeRow = BuildManageRow(
            iconGlyph: FluentSystemIcons.Filter,
            title: "不统计此应用",
            description: excludeDesc,
            trailing: ToggleSwitch(detail.Excluded, next =>
                runAction(
                    () => CoreBridge.ToggleAppRuleAsync(capturedExe, next),
                    next ? $"已排除 {capturedName}" : $"已恢复统计 {capturedName}",
                    next ? "撤销" : null,
                    next
                        ? async () =>
                        {
                            var undoRes = await CoreBridge.ToggleAppRuleAsync(capturedExe, false).ConfigureAwait(false);
                            if (undoRes.IsOk && undoRes.Data?.Saved == true)
                            {
                                onDataMutated();
                                ToastStore.Show($"已恢复统计 {capturedName}");
                            }
                            else
                            {
                                ToastStore.Show(
                                    $"撤销排除失败：{undoRes.ErrorMessage ?? "无法写回最新配置"}",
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
                .AutomationName("不统计此应用"));

        return VStack(8,
            UsageCharts.SwissSectionHeader("应用管理", "就地调整分类、每日限额与统计规则，修改实时生效"),
            catRow,
            limitRow,
            excludeRow);
    }

    private static Element BuildManageRow(string iconGlyph, string title, string description, Element trailing)
    {
        var iconTile = Border(
            FluentSystemIcons.Glyph(iconGlyph, size: 16, foreground: Theme.PrimaryText)
        )
        .Size(32, 32)
        .CornerRadius(6)
        .Background(Theme.SubtleFill)
        .HAlign(HorizontalAlignment.Center)
        .VAlign(VerticalAlignment.Center)
        .Grid(column: 0);

        var rowGrid = (Grid(
            columns: [GridSize.Px(32), GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            iconTile,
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
            ColumnSpacing = 14
        })
        .HAlign(HorizontalAlignment.Stretch);

        return Border(rowGrid)
            .MinHeight(68)
            .Padding(20, 14, 20, 14)
            .CornerRadius(8)
            .Background(UsageCharts.CardBackground)
            .WithBorder(UsageCharts.CardStroke, 1)
            .HAlign(HorizontalAlignment.Stretch)
            .Set(b => b.BackgroundSizing = BackgroundSizing.InnerBorderEdge);
    }

    private static void ConfigureVerticalScroll(ScrollViewer sv)
    {
        sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        sv.HorizontalScrollMode = ScrollMode.Disabled;
        sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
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

    private static string FormatAnchorLabel(string mode, string? anchor)
    {
        if (string.IsNullOrWhiteSpace(anchor))
        {
            return mode switch
            {
                "week" => "本周",
                "month" => "本月",
                _ => "今天"
            };
        }

        return TryParseDayKey(anchor) is { } d
            ? mode switch
            {
                "month" => $"{d.Year} 年 {d.Month} 月",
                _ => $"{d.Month} 月 {d.Day} 日"
            }
            : anchor;
    }
}
