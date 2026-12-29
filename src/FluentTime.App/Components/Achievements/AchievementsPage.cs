using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using FluentTime.App.Components.Charts;
using FluentTime.App.Components.Common;
using FluentTime.App.Interop;
using FluentTime.App.Localization;
using FluentTime.App.Styling;
using static Microsoft.UI.Reactor.Factories;

namespace FluentTime.App.Components.Achievements;

internal sealed record AchievementsPageProps(
    int DataVersion,
    bool IsDark,
    Action? OnCelebrationsCleared = null,
    bool IsActive = true,
    int PendingCelebrationCount = 0,
    int RefreshEpoch = 0);

internal sealed class AchievementsPage : ResponsiveComponent<AchievementsPageProps>
{
    private (int DataVersion, bool IsDark, int PendingCelebrationCount, int RefreshEpoch) _lastRendered;

    protected override bool ShouldUpdate(AchievementsPageProps? oldProps, AchievementsPageProps? newProps)
    {
        if (newProps is null || !newProps.IsActive) return false;
        return _lastRendered != (newProps.DataVersion, newProps.IsDark, newProps.PendingCelebrationCount, newProps.RefreshEpoch);
    }
    private static readonly string[] CategoryKeys = ["all", "cumulative", "habit", "moment", "hidden"];
    private static readonly string[] StatusKeys = ["all", "unlocked", "locked"];

    private static string[] GetCategoryNames() =>
        [L10n.T("全部"), L10n.T("累计"), L10n.T("习惯"), L10n.T("时刻"), L10n.T("隐藏")];

    private static string[] GetStatusLabels() =>
        [L10n.T("全部"), L10n.T("已达成"), L10n.T("进行中")];

    public override Element Render()
    {
        _lastRendered = (Props.DataVersion, Props.IsDark, Props.PendingCelebrationCount, Props.RefreshEpoch);

        // 所有 Hooks 严格位于顶部无条件调用
        var cachedOverview = PageDataCache.GetAchievements(out var cacheFresh);
        var (overview, setOverview) = UseState<AchievementsOverviewDto?>(cachedOverview, threadSafe: true);
        var (loadError, setLoadError) = UseState<string?>(null, threadSafe: true);
        var (reloadTick, setReloadTick) = UseState(0);
        var (categoryIndex, setCategoryIndex) = UseState(0);
        var (statusFilter, setStatusFilter) = UseState("all");
        var hasLoadedOnceRef = UseRef(false);
        var initialCacheFreshRef = UseRef(cachedOverview is not null && cacheFresh);
        var mountedRef = UseRef(true);

        var isThreeCol = UseBreakpoint(1100);
        var isWide = UseBreakpoint(PageChrome.WideBreakpoint);
        var isTwoCol = UseBreakpoint(720);
        var isMedium = UseBreakpoint(PageChrome.MediumBreakpoint);

        UseEffect(() =>
        {
            mountedRef.Current = true;
            return () => { mountedRef.Current = false; };
        });

        UseEffect(() =>
        {
            var isFirstEffect = !hasLoadedOnceRef.Current;
            hasLoadedOnceRef.Current = true;
            if (isFirstEffect
                && initialCacheFreshRef.Current
                && overview is not null
                && overview.PendingCelebrations.Count == 0
                && Props.PendingCelebrationCount == 0)
            {
                return () => { };
            }

            var cts = new CancellationTokenSource();
            var ct = cts.Token;

            async Task LoadAsync()
            {
                try
                {
                    var res = await CoreBridge.GetAchievementsAsync(ct).ConfigureAwait(false);
                    if (ct.IsCancellationRequested || !mountedRef.Current) return;

                    if (res.IsOk && res.Data is not null)
                    {
                        PageDataCache.SetAchievements(res.Data);
                        setOverview(res.Data);
                        setLoadError(null);
                        if (res.Data.PendingCelebrations.Count > 0)
                        {
                            PageDataCache.ClearAchievementCelebrations();
                            _ = CoreBridge.ClearAchievementCelebrationsAsync();
                            Props.OnCelebrationsCleared?.Invoke();
                        }
                    }
                    else
                    {
                        setLoadError(res.ErrorMessage ?? L10n.T("无法读取里程碑与成就进度"));
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    if (!ct.IsCancellationRequested && mountedRef.Current)
                    {
                        setLoadError(L10n.F("加载里程碑时发生异常：{0}", ex.Message));
                    }
                }
            }

            _ = LoadAsync();

            return () =>
            {
                cts.Cancel();
                cts.Dispose();
            };
        }, Props.DataVersion, Props.PendingCelebrationCount, Props.RefreshEpoch, reloadTick);

        var pageInset = PageChrome.PageInset(isWide, isMedium);

        var headerRow = PageChrome.PageHeader(
            L10n.T("里程碑"),
            L10n.T("记录本机屏幕使用、键鼠输入与长期习惯的自然节点"),
            trailing: PageChrome.RefreshButton(
                () => setReloadTick(reloadTick + 1),
                tooltip: L10n.T("刷新里程碑进度"),
                automationName: L10n.T("刷新里程碑进度")),
            isWide: isWide);

        var pageItems = new List<Element>();

        if (overview is null)
        {
            if (!string.IsNullOrWhiteSpace(loadError))
            {
                pageItems.Add(
                    (InfoBar(L10n.T("无法加载里程碑"), loadError) with
                    {
                        IsOpen = true,
                        Severity = InfoBarSeverity.Error,
                        IsClosable = false,
                        ActionButtonContent = L10n.T("重试")
                    })
                    .ActionButtonClick(() =>
                    {
                        setLoadError(null);
                        setReloadTick(reloadTick + 1);
                    })
                    .WithKey("ach-err"));
            }
            else
            {
                pageItems.Add(
                    PageChrome.PageLoadingState(L10n.T("正在读取里程碑进度…"))
                        .WithKey("ach-loading"));
            }
        }
        else
        {
            // 1. 顶部 4 列概览卡（与下方 3 列里程碑网格左缘对齐）
            pageItems.Add(BuildSummaryStrip(overview, isWide)
                .WithKey("ach-kpi"));

            // 2. 双组原生 SelectorBar（分类 + 状态筛选）
            var categoryNames = GetCategoryNames();
            var catLabels = new string[CategoryKeys.Length];
            for (var i = 0; i < CategoryKeys.Length; i++)
            {
                var key = CategoryKeys[i];
                var count = key == "all"
                    ? overview.Items.Count
                    : overview.Items.Count(a => a.Kind.Equals(key, StringComparison.Ordinal));
                catLabels[i] = L10n.F("{0}（{1}）", categoryNames[i], count);
            }

            var categorySwitch = UsageCharts.SegmentedSwitch(
                catLabels,
                Math.Clamp(categoryIndex, 0, CategoryKeys.Length - 1),
                idx =>
                {
                    if (idx >= 0 && idx < CategoryKeys.Length && idx != categoryIndex)
                    {
                        setCategoryIndex(idx);
                    }
                },
                keyPrefix: "ach-cat")
                .HAlign(HorizontalAlignment.Left)
                .VAlign(VerticalAlignment.Center);

            var statusIdx = Math.Max(0, Array.FindIndex(
                StatusKeys,
                k => statusFilter.Equals(k, StringComparison.Ordinal)));

            var statusSwitch = UsageCharts.SegmentedSwitch(
                GetStatusLabels(),
                statusIdx,
                idx =>
                {
                    if (idx >= 0 && idx < StatusKeys.Length)
                    {
                        setStatusFilter(StatusKeys[idx]);
                    }
                },
                keyPrefix: "ach-status")
                .VAlign(VerticalAlignment.Center);

            Element filterToolbar = isWide
                ? (Grid(
                    columns: [GridSize.Star(), GridSize.Auto],
                    rows: [GridSize.Auto],
                    categorySwitch.Grid(column: 0),
                    statusSwitch.HAlign(HorizontalAlignment.Right).Grid(column: 1)
                ) with
                {
                    ColumnSpacing = 12
                })
                : (FlexRow(
                    categorySwitch.Flex(shrink: 0, minWidth: 0),
                    statusSwitch.Flex(shrink: 0, minWidth: 0)) with
                {
                    Wrap = FlexWrap.Wrap,
                    ColumnGap = 12,
                    RowGap = 8,
                    AlignItems = FlexAlign.Center
                });

            pageItems.Add(filterToolbar
                .HAlign(HorizontalAlignment.Stretch)
                .WithKey("ach-toolbar"));

            // 3. 过滤与排序（已达成按时间倒序在前，未达成按进度降序在后，隐藏未达成置底且不按隐藏进度排序）
            var activeCatKey = CategoryKeys[Math.Clamp(categoryIndex, 0, CategoryKeys.Length - 1)];
            var filtered = overview.Items
                .Where(a => activeCatKey == "all" || a.Kind.Equals(activeCatKey, StringComparison.Ordinal))
                .Where(a => statusFilter switch
                {
                    "unlocked" => a.Unlocked,
                    "locked" => !a.Unlocked,
                    _ => true
                })
                .OrderByDescending(a => a.Unlocked)
                .ThenByDescending(a => a.Unlocked ? (a.UnlockedAt ?? 0L) : 0L)
                .ThenBy(a => IsLockedHidden(a))
                .ThenByDescending(a => IsLockedHidden(a) ? 0.0 : a.Fraction)
                .ToList();

            if (filtered.Count == 0)
            {
                pageItems.Add(
                    UsageCharts.SwissCard(
                        VStack(8,
                            FluentSystemIcons.Glyph(FluentSystemIcons.Trophy, size: 28, foreground: Theme.TertiaryText)
                                .HAlign(HorizontalAlignment.Center),
                            BodyStrong(L10n.T("当前筛选下暂无里程碑"))
                                .FontSize(16)
                                .Foreground(Theme.PrimaryText)
                                .HAlign(HorizontalAlignment.Center),
                            Caption(L10n.T("可切换上方分类或状态筛选查看全部记录节点。"))
                                .Foreground(Theme.SecondaryText)
                                .HAlign(HorizontalAlignment.Center)
                        )
                        .HAlign(HorizontalAlignment.Center)
                        .Padding(0, 20, 0, 20))
                    .WithKey("ach-empty"));
            }
            else
            {
                var columns = isThreeCol ? 3 : (isTwoCol ? 2 : 1);
                pageItems.Add(BuildMilestoneGrid(filtered, columns));
            }
        }

        var contentColumn = PageChrome.PageLayout(
            pageInset,
            headerRow,
            isReady: overview is not null || !string.IsNullOrWhiteSpace(loadError),
            pageItems);

        return PageChrome.VerticalScroll(contentColumn);
    }

    private static bool IsLockedHidden(AchievementItemDto item) =>
        !item.Unlocked && (item.Masked || item.Kind.Equals("hidden", StringComparison.OrdinalIgnoreCase));

    private static Element BuildMilestoneGrid(IReadOnlyList<AchievementItemDto> items, int columns)
    {
        if (columns <= 1)
        {
            var cards = items
                .Select(BuildMilestoneCard)
                .ToArray();
            return VStack(12, cards)
                .HAlign(HorizontalAlignment.Stretch)
                .WithKey("ach-grid-1col");
        }

        var colDefs = Enumerable.Range(0, columns).Select(_ => GridSize.Star()).ToArray();
        var rowCount = (items.Count + columns - 1) / columns;
        var gridRows = new Element[rowCount];

        for (var r = 0; r < rowCount; r++)
        {
            var cells = new Element[columns];
            for (var c = 0; c < columns; c++)
            {
                var idx = r * columns + c;
                cells[c] = idx < items.Count
                    ? BuildMilestoneCard(items[idx])
                        .VAlign(VerticalAlignment.Stretch)
                        .Grid(column: c)
                    : Empty()
                        .Grid(column: c)
                        .WithKey($"ach-pad-{columns}-{r}-{c}");
            }

            gridRows[r] = (Grid(
                columns: colDefs,
                rows: [GridSize.Auto],
                cells
            ) with
            {
                ColumnSpacing = 16
            })
            .HAlign(HorizontalAlignment.Stretch)
            .WithKey($"ach-row-{columns}-{r}-{items[r * columns].Id}");
        }

        return VStack(16, gridRows)
            .HAlign(HorizontalAlignment.Stretch)
            .WithKey($"ach-grid-{columns}col");
    }

    // ── 4 列概览卡片（等高对齐，等宽数字） ──

    private static Element BuildSummaryStrip(AchievementsOverviewDto overview, bool isWide)
    {
        var overallPct = overview.TotalCount > 0
            ? (int)Math.Round(overview.UnlockedCount * 100.0 / overview.TotalCount)
            : 0;

        var latest = overview.Items
            .Where(a => a.Unlocked)
            .OrderByDescending(a => a.UnlockedAt ?? 0L)
            .FirstOrDefault();

        // 绝不将未解锁的隐藏里程碑暴露在「即将达成」概览中
        var closest = overview.Items
            .Where(a => !a.Unlocked && !IsLockedHidden(a) && a.Target > 1)
            .OrderByDescending(a => a.Fraction)
            .FirstOrDefault();

        Element BuildKpiCard(
            string iconGlyph,
            bool filledIcon,
            ThemeRef iconColor,
            string label,
            string value,
            string subtext,
            string key)
        {
            return UsageCharts.SwissCard(
                VStack(8,
                    HStack(8,
                        Border(FluentSystemIcons.Glyph(iconGlyph, filled: filledIcon, size: 16, foreground: iconColor))
                            .Size(28, 28)
                            .CornerRadius(4)
                            .Background(Theme.SubtleFill)
                            .HAlign(HorizontalAlignment.Center)
                            .VAlign(VerticalAlignment.Center)
                            .IsHitTestVisible(false),
                        Caption(label)
                            .SemiBold()
                            .Foreground(Theme.SecondaryText)
                            .VAlign(VerticalAlignment.Center)
                    ).VAlign(VerticalAlignment.Center),
                    Subtitle(value)
                        .FontSize(22)
                        .SemiBold()
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .Set(SetTabularNumerals)
                        .Foreground(Theme.PrimaryText)
                        .ToolTip(value),
                    Caption(subtext)
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .Set(SetTabularNumerals)
                        .Foreground(Theme.TertiaryText)
                        .ToolTip(subtext)
                ),
                padding: 16)
                .VAlign(VerticalAlignment.Stretch)
                .WithKey(key);
        }

        var c1 = BuildKpiCard(
            FluentSystemIcons.TrophyFilled,
            filledIcon: true,
            Theme.AccentText,
            L10n.T("已达成里程碑"),
            $"{overview.UnlockedCount} / {overview.TotalCount}",
            L10n.F("总体完成度 {0}%", overallPct),
            "ach-kpi-unlocked");

        var c2 = BuildKpiCard(
            FluentSystemIcons.CheckmarkCircle,
            filledIcon: false,
            latest is not null ? Theme.SystemSuccess : Theme.SecondaryText,
            L10n.T("最近达成"),
            latest?.Name ?? L10n.T("暂未达成"),
            latest?.UnlockedDateLabel ?? L10n.T("持续使用后自动记录"),
            "ach-kpi-latest");

        var c3 = BuildKpiCard(
            FluentSystemIcons.DataUsage,
            filledIcon: false,
            Theme.PrimaryText,
            L10n.T("即将达成"),
            closest?.Name ?? (overview.UnlockedCount == overview.TotalCount ? L10n.T("全部达成") : L10n.T("暂无多步项")),
            closest is not null
                ? L10n.F("{0} / {1}（{2}%）", closest.ProgressText, closest.TargetText, closest.Percent)
                : L10n.T("继续保持当前记录节奏"),
            "ach-kpi-closest");

        var c4 = BuildKpiCard(
            FluentSystemIcons.Calendar,
            filledIcon: false,
            Theme.PrimaryText,
            L10n.T("累计记录天数"),
            L10n.F("{0} 天", overview.DaysRecorded),
            L10n.F("隐藏里程碑 {0} / {1}", overview.HiddenUnlocked, overview.HiddenTotal),
            "ach-kpi-days");

        if (isWide)
        {
            return (Grid(
                columns: [GridSize.Star(), GridSize.Star(), GridSize.Star(), GridSize.Star()],
                rows: [GridSize.Auto],
                c1.Grid(column: 0),
                c2.Grid(column: 1),
                c3.Grid(column: 2),
                c4.Grid(column: 3)
            ) with
            {
                ColumnSpacing = 16
            })
            .HAlign(HorizontalAlignment.Stretch);
        }

        return (Grid(
            columns: [GridSize.Star(), GridSize.Star()],
            rows: [GridSize.Auto, GridSize.Auto],
            c1.Grid(row: 0, column: 0),
            c2.Grid(row: 0, column: 1),
            c3.Grid(row: 1, column: 0),
            c4.Grid(row: 1, column: 1)
        ) with
        {
            ColumnSpacing = 16,
            RowSpacing = 16
        })
        .HAlign(HorizontalAlignment.Stretch);
    }

    // ── 单个里程碑卡片（适配 3 列 / 2 列 / 1 列响应式网格；未解锁隐藏项严格脱敏） ──

    private static Element BuildMilestoneCard(AchievementItemDto item)
    {
        var isSecret = IsLockedHidden(item);
        var displayName = isSecret ? L10n.T("隐藏里程碑") : item.Name;
        var displayDesc = isSecret ? L10n.T("达成后显示详情") : item.Description;
        var glyph = IconGlyphFor(item.Id, isSecret, filled: item.Unlocked);

        var iconTile = Border(
            FluentSystemIcons.Glyph(
                glyph,
                filled: item.Unlocked,
                size: 16,
                foreground: item.Unlocked ? UsageCharts.TextOnAccent : Theme.TertiaryText)
        )
        .Size(32, 32)
        .CornerRadius(4)
        .Background(item.Unlocked ? Theme.Accent : Theme.SubtleFill)
        .HAlign(HorizontalAlignment.Left)
        .VAlign(VerticalAlignment.Center)
        .IsHitTestVisible(false);

        Element statusBadge = item.Unlocked
            ? Border(
                HStack(4,
                    FluentSystemIcons.Glyph(FluentSystemIcons.CheckmarkCircle, size: 12, foreground: Theme.AccentText),
                    Caption(L10n.T("已达成")).Foreground(Theme.AccentText)
                ).VAlign(VerticalAlignment.Center)
            )
            .Background(Theme.SubtleFill)
            .WithBorder(UsageCharts.CardStroke, 1)
            .CornerRadius(4)
            .Padding(8, 2, 8, 2)
            .HAlign(HorizontalAlignment.Right)
            .VAlign(VerticalAlignment.Center)
            .IsHitTestVisible(false)
            : Border(
                Caption(L10n.T(item.KindLabel)).Foreground(Theme.SecondaryText)
            )
            .Background(Theme.SubtleFill)
            .WithBorder(UsageCharts.CardStroke, 1)
            .CornerRadius(4)
            .Padding(8, 2, 8, 2)
            .HAlign(HorizontalAlignment.Right)
            .VAlign(VerticalAlignment.Center)
            .IsHitTestVisible(false);

        var textBlock = VStack(4,
            BodyStrong(displayName)
                .FontSize(15)
                .TextTrimming(TextTrimming.CharacterEllipsis)
                .Foreground(item.Unlocked ? Theme.PrimaryText : Theme.SecondaryText),
            Caption(displayDesc)
                .TextWrapping(TextWrapping.WrapWholeWords)
                .Foreground(Theme.SecondaryText)
        )
        .Margin(0, 12, 0, 0)
        .VAlign(VerticalAlignment.Top);

        Element cardBody;
        string stateA11y;
        if (item.Unlocked)
        {
            var dateStr = string.IsNullOrWhiteSpace(item.UnlockedDateLabel)
                ? L10n.T("已达成")
                : L10n.F("达成于 {0}", item.UnlockedDateLabel);
            stateA11y = dateStr;
            cardBody = (Grid(
                columns: [GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                iconTile.Grid(row: 0, column: 0, columnSpan: 2),
                statusBadge.Grid(row: 0, column: 0, columnSpan: 2),
                textBlock.Grid(row: 1, column: 0, columnSpan: 2),
                Caption(dateStr)
                    .Set(SetTabularNumerals)
                    .Foreground(Theme.TertiaryText)
                    .Margin(0, 12, 0, 0)
                    .Grid(row: 2, column: 0),
                Caption(L10n.T(item.KindLabel))
                    .Foreground(Theme.TertiaryText)
                    .HAlign(HorizontalAlignment.Right)
                    .Margin(0, 12, 0, 0)
                    .Grid(row: 2, column: 1)) with
            {
                ColumnSpacing = 8
            })
            .MinHeight(112)
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch);
        }
        else if (isSecret)
        {
            stateA11y = L10n.T("满足特定条件后自动揭晓");
            cardBody = Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                iconTile.Grid(row: 0, column: 0),
                statusBadge.Grid(row: 0, column: 0),
                textBlock.Grid(row: 1, column: 0),
                Caption(L10n.T("满足特定条件后自动揭晓"))
                    .Foreground(Theme.TertiaryText)
                    .Margin(0, 12, 0, 0)
                    .Grid(row: 2, column: 0))
            .MinHeight(112)
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch);
        }
        else if (item.Target > 1)
        {
            stateA11y = L10n.F("进度 {0} / {1}，{2}%", item.ProgressText, item.TargetText, item.Percent);
            cardBody = (Grid(
                columns: [GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto, GridSize.Star(), GridSize.Auto, GridSize.Auto],
                iconTile.Grid(row: 0, column: 0, columnSpan: 2),
                statusBadge.Grid(row: 0, column: 0, columnSpan: 2),
                textBlock.Grid(row: 1, column: 0, columnSpan: 2),
                BuildProgressBar(item.Fraction)
                    .Margin(0, 12, 0, 6)
                    .Grid(row: 2, column: 0, columnSpan: 2),
                Caption($"{item.ProgressText} / {item.TargetText}")
                    .Set(SetTabularNumerals)
                    .Foreground(Theme.SecondaryText)
                    .Grid(row: 3, column: 0),
                Caption($"{item.Percent}%")
                    .Set(SetTabularNumerals)
                    .Foreground(Theme.TertiaryText)
                    .HAlign(HorizontalAlignment.Right)
                    .Grid(row: 3, column: 1)) with
            {
                ColumnSpacing = 8
            })
            .MinHeight(112)
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch);
        }
        else
        {
            stateA11y = L10n.T("尚未达成");
            cardBody = Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                iconTile.Grid(row: 0, column: 0),
                statusBadge.Grid(row: 0, column: 0),
                textBlock.Grid(row: 1, column: 0),
                Caption(L10n.T("尚未达成"))
                    .Foreground(Theme.TertiaryText)
                    .Margin(0, 12, 0, 0)
                    .Grid(row: 2, column: 0))
            .MinHeight(112)
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch);
        }

        return UsageCharts.SwissCard(cardBody, padding: 16)
            .AutomationName(L10n.F("{0}，{1}，{2}", displayName, displayDesc, stateA11y))
            .WithKey($"ach-card-{item.Id}");
    }

    private static Element BuildProgressBar(double fraction)
    {
        var clamped = Math.Clamp(fraction, 0.0, 1.0);
        Element fillView;
        if (clamped <= 0.001)
        {
            fillView = Empty();
        }
        else if (clamped >= 0.999)
        {
            fillView = Border(Empty())
                .Height(4)
                .CornerRadius(2)
                .Background(Theme.Accent)
                .HAlign(HorizontalAlignment.Stretch);
        }
        else
        {
            var fillStar = Math.Max(0.02, clamped);
            var restStar = Math.Max(0.001, 1.0 - fillStar);
#pragma warning disable REACTOR_GRID_001 // 第 2 列仅作 Star 比例占位轨，无需额外挂载空 Border 节点
            fillView = Grid(
                columns: [GridSize.Star(fillStar), GridSize.Star(restStar)],
                rows: [GridSize.Auto],
                Border(Empty())
                    .Height(4)
                    .CornerRadius(2)
                    .Background(Theme.Accent)
                    .HAlign(HorizontalAlignment.Stretch)
                    .Grid(column: 0)
            ).HAlign(HorizontalAlignment.Stretch);
#pragma warning restore REACTOR_GRID_001
        }

        return Border(fillView)
            .Height(4)
            .CornerRadius(2)
            .Background(Theme.SubtleFill)
            .HAlign(HorizontalAlignment.Stretch)
            .IsHitTestVisible(false);
    }

    private static void SetTabularNumerals(TextBlock tb) =>
        Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);

    /// <summary>
    /// 按成就 ID 映射语义 Fluent System Icons 字形（未解锁隐藏项固定展示 LockClosed，绝不泄露类型线索）。
    /// </summary>
    internal static string IconGlyphFor(string achievementId, bool masked = false, bool filled = false)
    {
        if (masked)
        {
            return FluentSystemIcons.LockClosed;
        }

        return achievementId switch
        {
            "keys_1m" or "keys_10k" or "undo_master" or "copy_paste" or "save_often" or "time_travel"
                => filled ? FluentSystemIcons.KeyboardFilled : FluentSystemIcons.Keyboard,
            "marathon" or "first_lap"
                => filled ? FluentSystemIcons.CursorFilled : FluentSystemIcons.Cursor,
            "clicks_100k" or "scroll_100k"
                => filled ? FluentSystemIcons.CursorClickFilled : FluentSystemIcons.CursorClick,
            "night_owl"
                => filled ? FluentSystemIcons.DarkThemeFilled : FluentSystemIcons.DarkTheme,
            "early_bird" or "flow"
                => filled ? FluentSystemIcons.TimerFilled : FluentSystemIcons.Timer,
            "digital_detox" or "week_streak" or "hundred_days" or "old_friend" or "programmer_day" or "new_year"
                => filled ? FluentSystemIcons.CalendarFilled : FluentSystemIcons.Calendar,
            _ => filled ? FluentSystemIcons.TrophyFilled : FluentSystemIcons.Trophy,
        };
    }
}
