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
using FluentTime.App.Interop;
using FluentTime.App.Styling;
using static Microsoft.UI.Reactor.Factories;

namespace FluentTime.App.Components.Achievements;

internal sealed record AchievementsPageProps(
    int DataVersion,
    bool IsDark,
    Action? OnCelebrationsCleared = null);

internal sealed class AchievementsPage : Component<AchievementsPageProps>
{
    private sealed record StatusOption(string Key, string Label);

    private static readonly string[] CategoryKeys = ["all", "cumulative", "habit", "moment", "hidden"];
    private static readonly string[] CategoryNames = ["全部", "累计", "习惯", "时刻", "隐藏"];

    private static readonly StatusOption[] StatusOptions =
    [
        new("all", "全部"),
        new("unlocked", "已达成"),
        new("locked", "进行中"),
    ];

    private static readonly string[] StatusLabels =
        StatusOptions.Select(o => o.Label).ToArray();

    public override Element Render()
    {
        // 所有 Hooks 严格位于顶部无条件调用
        var (overview, setOverview) = UseState<AchievementsOverviewDto?>(null, threadSafe: true);
        var (loadError, setLoadError) = UseState<string?>(null, threadSafe: true);
        var (reloadTick, setReloadTick) = UseState(0);
        var (categoryIndex, setCategoryIndex) = UseState(0);
        var (statusFilter, setStatusFilter) = UseState("all");
        var mountedRef = UseRef(true);

        var isWide = UseBreakpoint(880);
        var isTwoCol = UseBreakpoint(720);
        var isMedium = UseBreakpoint(640);

        UseEffect(() =>
        {
            mountedRef.Current = true;
            return () => { mountedRef.Current = false; };
        });

        UseEffect(() =>
        {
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
                        setOverview(res.Data);
                        setLoadError(null);
                        if (res.Data.PendingCelebrations.Count > 0)
                        {
                            _ = CoreBridge.ClearAchievementCelebrationsAsync();
                            Props.OnCelebrationsCleared?.Invoke();
                        }
                    }
                    else
                    {
                        setLoadError(res.ErrorMessage ?? "无法读取里程碑与成就进度");
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    if (!ct.IsCancellationRequested && mountedRef.Current)
                    {
                        setLoadError($"加载里程碑时发生异常：{ex.Message}");
                    }
                }
            }

            _ = LoadAsync();

            return () =>
            {
                cts.Cancel();
                cts.Dispose();
            };
        }, Props.DataVersion, reloadTick);

        var pageInset = isWide ? 32.0 : (isMedium ? 24.0 : 16.0);

        var headerRow = (Grid(
            columns: [GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            VStack(4,
                Title("里程碑")
                    .FontSize(28)
                    .Bold()
                    .HeadingLevel(AutomationHeadingLevel.Level1),
                Caption("记录本机屏幕使用、键鼠输入与长期习惯的自然节点")
                    .Foreground(Theme.SecondaryText)
            ).Grid(column: 0),
            Button(
                FluentSystemIcons.Glyph(FluentSystemIcons.ArrowSync, size: 15, foreground: Theme.PrimaryText),
                () => setReloadTick(reloadTick + 1))
                .SubtleButton()
                .Size(32, 32)
                .Padding(0)
                .VAlign(VerticalAlignment.Center)
                .ToolTip("刷新里程碑进度")
                .AutomationName("刷新里程碑进度")
                .Grid(column: 1)
        ) with
        {
            ColumnSpacing = 16
        })
        .HAlign(HorizontalAlignment.Stretch);

        var pageItems = new List<Element> { headerRow.WithKey("ach-header") };

        if (overview is null)
        {
            if (!string.IsNullOrWhiteSpace(loadError))
            {
                pageItems.Add(
                    (InfoBar("无法加载里程碑", loadError) with
                    {
                        IsOpen = true,
                        Severity = InfoBarSeverity.Error,
                        IsClosable = false,
                        ActionButtonContent = "重试"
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
                    HStack(12,
                        ProgressRing().IsActive(true).Size(20, 20),
                        Body("正在读取里程碑进度...").Foreground(Theme.SecondaryText)
                    )
                    .VAlign(VerticalAlignment.Center)
                    .Padding(0, 12, 0, 12)
                    .WithKey("ach-loading"));
            }
        }
        else
        {
            // 1. 顶部 4 列瑞士总览卡（统一 20px 内边距，与下方双栏里程碑卡左缘对齐）
            pageItems.Add(BuildSummaryStrip(overview, isWide)
                .WithKey("ach-kpi"));

            // 2. 双组零闪烁 SegmentedSwitch（分类 + 状态筛选）
            var catLabels = new string[CategoryKeys.Length];
            for (var i = 0; i < CategoryKeys.Length; i++)
            {
                var key = CategoryKeys[i];
                var count = key == "all"
                    ? overview.Items.Count
                    : overview.Items.Count(a => a.Kind.Equals(key, StringComparison.Ordinal));
                catLabels[i] = $"{CategoryNames[i]}（{count}）";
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
                StatusOptions,
                o => statusFilter.Equals(o.Key, StringComparison.Ordinal)));

            var statusSwitch = UsageCharts.SegmentedSwitch(
                StatusLabels,
                statusIdx,
                idx =>
                {
                    if (idx >= 0 && idx < StatusOptions.Length)
                    {
                        setStatusFilter(StatusOptions[idx].Key);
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
                : (FlexRow(categorySwitch, statusSwitch) with
                {
                    Wrap = FlexWrap.Wrap,
                    ColumnGap = 12,
                    RowGap = 8,
                    AlignItems = FlexAlign.Center
                });

            pageItems.Add(filterToolbar
                .HAlign(HorizontalAlignment.Stretch)
                .WithKey("ach-toolbar"));

            // 3. 过滤与排序（已达成按时间倒序在前，未达成按进度降序在后，隐藏未达成置底）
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
                .ThenBy(a => a.Masked)
                .ThenByDescending(a => a.Fraction)
                .ToList();

            if (filtered.Count == 0)
            {
                pageItems.Add(
                    UsageCharts.SwissCard(
                        VStack(8,
                            FluentSystemIcons.Glyph(FluentSystemIcons.Sparkle, size: 28, foreground: Theme.TertiaryText)
                                .HAlign(HorizontalAlignment.Center),
                            BodyStrong("当前筛选下暂无里程碑")
                                .FontSize(16)
                                .SemiBold()
                                .Foreground(Theme.PrimaryText)
                                .HAlign(HorizontalAlignment.Center),
                            Caption("可切换上方分类或状态筛选查看全部记录节点。")
                                .Foreground(Theme.SecondaryText)
                                .HAlign(HorizontalAlignment.Center)
                        )
                        .HAlign(HorizontalAlignment.Center)
                        .Padding(0, 20, 0, 20))
                    .WithKey("ach-empty"));
            }
            else if (isTwoCol)
            {
                var rowCount = (filtered.Count + 1) / 2;
                var gridRows = new Element[rowCount];
                for (var r = 0; r < rowCount; r++)
                {
                    var left = BuildMilestoneCard(filtered[r * 2])
                        .VAlign(VerticalAlignment.Stretch)
                        .Grid(column: 0);
                    var rightIdx = r * 2 + 1;
                    var right = rightIdx < filtered.Count
                        ? BuildMilestoneCard(filtered[rightIdx])
                            .VAlign(VerticalAlignment.Stretch)
                            .Grid(column: 1)
                        : Empty().Grid(column: 1);

                    gridRows[r] = (Grid(
                        columns: [GridSize.Star(), GridSize.Star()],
                        rows: [GridSize.Auto],
                        left,
                        right
                    ) with
                    {
                        ColumnSpacing = 16
                    })
                    .HAlign(HorizontalAlignment.Stretch)
                    .WithKey($"ach-row-{r}-{filtered[r * 2].Id}");
                }

                pageItems.Add(VStack(16, gridRows)
                    .HAlign(HorizontalAlignment.Stretch)
                    .WithKey("ach-grid-2col"));
            }
            else
            {
                var cards = filtered
                    .Select(a => BuildMilestoneCard(a))
                    .ToArray();
                pageItems.Add(VStack(12, cards)
                    .HAlign(HorizontalAlignment.Stretch)
                    .WithKey("ach-grid-1col"));
            }
        }

        var contentColumn = (FlexColumn(pageItems.ToArray()) with { RowGap = 16 })
            .FlexPadding(pageInset, 24, pageInset, 36)
            .HAlign(HorizontalAlignment.Stretch);

        return ScrollViewer(contentColumn)
            .HorizontalScrollMode(ScrollMode.Disabled)
            .Landmark(AutomationLandmarkType.Main)
            .Set(sv =>
            {
                sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
                sv.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            });
    }

    // ── 4 列瑞士状态总览（20px 内边距，等高对齐，等宽数字） ──

    private static Element BuildSummaryStrip(AchievementsOverviewDto overview, bool isWide)
    {
        var overallPct = overview.TotalCount > 0
            ? (int)Math.Round(overview.UnlockedCount * 100.0 / overview.TotalCount)
            : 0;

        var latest = overview.Items
            .Where(a => a.Unlocked)
            .OrderByDescending(a => a.UnlockedAt ?? 0L)
            .FirstOrDefault();

        var closest = overview.Items
            .Where(a => !a.Unlocked && !a.Masked && a.Target > 1)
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
                        Border(FluentSystemIcons.Glyph(iconGlyph, filled: filledIcon, size: 15, foreground: iconColor))
                            .Size(28, 28)
                            .CornerRadius(6)
                            .Background(Theme.SubtleFill)
                            .HAlign(HorizontalAlignment.Center)
                            .VAlign(VerticalAlignment.Center),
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
                ))
                .VAlign(VerticalAlignment.Stretch)
                .WithKey(key);
        }

        var c1 = BuildKpiCard(
            FluentSystemIcons.Sparkle,
            filledIcon: true,
            Theme.AccentText,
            "已达成里程碑",
            $"{overview.UnlockedCount} / {overview.TotalCount}",
            $"总体完成度 {overallPct}%",
            "ach-kpi-unlocked");

        var c2 = BuildKpiCard(
            FluentSystemIcons.CheckmarkCircle,
            filledIcon: false,
            latest is not null ? Theme.SystemSuccess : Theme.SecondaryText,
            "最近达成",
            latest?.Name ?? "暂未达成",
            latest?.UnlockedDateLabel ?? "持续使用后自动记录",
            "ach-kpi-latest");

        var c3 = BuildKpiCard(
            FluentSystemIcons.DataUsage,
            filledIcon: false,
            Theme.PrimaryText,
            "即将达成",
            closest?.Name ?? (overview.UnlockedCount == overview.TotalCount ? "全部达成" : "暂无多步项"),
            closest is not null
                ? $"{closest.ProgressText} / {closest.TargetText}（{closest.Percent}%）"
                : "继续保持当前记录节奏",
            "ach-kpi-closest");

        var c4 = BuildKpiCard(
            FluentSystemIcons.Calendar,
            filledIcon: false,
            Theme.PrimaryText,
            "累计记录天数",
            $"{overview.DaysRecorded} 天",
            $"隐藏里程碑 {overview.HiddenUnlocked} / {overview.HiddenTotal}",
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

    // ── 单个里程碑瑞士卡片（20px 内边距 + 16px SemiBold 标题 + 等宽进度数字） ──

    private static Element BuildMilestoneCard(AchievementItemDto item)
    {
        var glyph = IconGlyphFor(item.Id, item.Masked, filled: item.Unlocked);

        var iconTile = Border(
            FluentSystemIcons.Glyph(
                glyph,
                filled: item.Unlocked,
                size: 18,
                foreground: item.Unlocked ? UsageCharts.TextOnAccent : Theme.TertiaryText)
        )
        .Size(36, 36)
        .CornerRadius(6)
        .Background(item.Unlocked ? Theme.Accent : Theme.SubtleFill)
        .HAlign(HorizontalAlignment.Center)
        .VAlign(VerticalAlignment.Top)
        .Grid(column: 0);

        Element statusBadge = item.Unlocked
            ? Border(
                HStack(4,
                    FluentSystemIcons.Glyph(FluentSystemIcons.CheckmarkCircle, size: 12, foreground: Theme.AccentText),
                    Caption("已达成").Foreground(Theme.AccentText)
                ).VAlign(VerticalAlignment.Center)
            )
            .Background(Theme.SubtleFill)
            .CornerRadius(4)
            .Padding(8, 2, 8, 2)
            .VAlign(VerticalAlignment.Center)
            : Border(
                Caption(item.KindLabel).Foreground(Theme.SecondaryText)
            )
            .Background(Theme.SubtleFill)
            .CornerRadius(4)
            .Padding(8, 2, 8, 2)
            .VAlign(VerticalAlignment.Center);

        var titleRow = (Grid(
            columns: [GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            BodyStrong(item.Name)
                .FontSize(16)
                .SemiBold()
                .TextTrimming(TextTrimming.CharacterEllipsis)
                .Foreground(item.Unlocked ? Theme.PrimaryText : Theme.SecondaryText)
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 0),
            statusBadge
                .HAlign(HorizontalAlignment.Right)
                .Grid(column: 1)
        ) with
        {
            ColumnSpacing = 8
        })
        .HAlign(HorizontalAlignment.Stretch);

        var descText = Caption(item.Description)
            .TextWrapping(TextWrapping.WrapWholeWords)
            .Foreground(Theme.SecondaryText);

        Element footerBlock;
        if (item.Unlocked)
        {
            var dateStr = string.IsNullOrWhiteSpace(item.UnlockedDateLabel)
                ? "已达成"
                : $"达成于 {item.UnlockedDateLabel}";
            footerBlock = (Grid(
                columns: [GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto],
                Caption(dateStr).Set(SetTabularNumerals).Foreground(Theme.TertiaryText).Grid(column: 0),
                Caption(item.KindLabel).Foreground(Theme.TertiaryText).Grid(column: 1)
            ) with
            {
                ColumnSpacing = 8
            })
            .Margin(0, 6, 0, 0)
            .HAlign(HorizontalAlignment.Stretch);
        }
        else if (item.Masked)
        {
            footerBlock = Caption("满足特定条件后自动揭晓")
                .Foreground(Theme.TertiaryText)
                .Margin(0, 6, 0, 0);
        }
        else if (item.Target > 1)
        {
            footerBlock = VStack(6,
                BuildProgressBar(item.Fraction),
                (Grid(
                    columns: [GridSize.Star(), GridSize.Auto],
                    rows: [GridSize.Auto],
                    Caption($"{item.ProgressText} / {item.TargetText}")
                        .Set(SetTabularNumerals)
                        .Foreground(Theme.SecondaryText)
                        .Grid(column: 0),
                    Caption($"{item.Percent}%")
                        .Set(SetTabularNumerals)
                        .Foreground(Theme.TertiaryText)
                        .Grid(column: 1)
                ) with
                {
                    ColumnSpacing = 8
                })
            )
            .Margin(0, 6, 0, 0)
            .HAlign(HorizontalAlignment.Stretch);
        }
        else
        {
            footerBlock = Caption("尚未达成")
                .Foreground(Theme.TertiaryText)
                .Margin(0, 6, 0, 0);
        }

        var contentCol = Grid(
            columns: [GridSize.Star()],
            rows: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
            titleRow.Grid(row: 0),
            descText.Margin(0, 4, 0, 0).VAlign(VerticalAlignment.Top).Grid(row: 1),
            footerBlock.Grid(row: 2))
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch)
            .Grid(column: 1);

        var cardGrid = (Grid(
            columns: [GridSize.Px(36), GridSize.Star()],
            rows: [GridSize.Star()],
            iconTile,
            contentCol
        ) with
        {
            ColumnSpacing = 14
        })
        .MinHeight(84)
        .HAlign(HorizontalAlignment.Stretch);

        return UsageCharts.SwissCard(cardGrid, padding: 20)
            .Opacity(item.Unlocked ? 1.0 : 0.88)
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
            fillView = Grid(
                columns: [GridSize.Star(fillStar), GridSize.Star(restStar)],
                rows: [GridSize.Auto],
                Border(Empty())
                    .Height(4)
                    .CornerRadius(2)
                    .Background(Theme.Accent)
                    .HAlign(HorizontalAlignment.Stretch)
                    .Grid(column: 0),
                Border(Empty())
                    .Height(4)
                    .Grid(column: 1)
            ).HAlign(HorizontalAlignment.Stretch);
        }

        return Border(fillView)
            .Height(4)
            .CornerRadius(2)
            .Background(Theme.SubtleFill)
            .HAlign(HorizontalAlignment.Stretch);
    }

    private static void SetTabularNumerals(TextBlock tb) =>
        Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);

    /// <summary>
    /// 按成就 ID 映射语义 Fluent System Icons 字形（同时供全局解锁弹窗复用）。
    /// </summary>
    internal static string IconGlyphFor(string achievementId, bool masked = false, bool filled = false)
    {
        if (masked)
        {
            return FluentSystemIcons.Info;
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
            _ => filled ? FluentSystemIcons.SparkleFilled : FluentSystemIcons.Sparkle,
        };
    }

    /// <summary>
    /// 渲染主窗口「达成里程碑」原生 Fluent 2 ContentDialog 内容体（单条聚焦展示 / 多条清单展示）。
    /// </summary>
    internal static Element BuildCelebrationDialogContent(IReadOnlyList<AchievementItemDto> items)
    {
        if (items.Count == 1)
        {
            var item = items[0];
            var badge = Border(
                FluentSystemIcons.Glyph(
                    IconGlyphFor(item.Id, masked: false, filled: true),
                    filled: true,
                    size: 28,
                    foreground: UsageCharts.TextOnAccent)
            )
            .Size(56, 56)
            .CornerRadius(12)
            .Background(Theme.Accent)
            .HAlign(HorizontalAlignment.Center);

            var metaText = string.IsNullOrWhiteSpace(item.UnlockedDateLabel)
                ? $"{item.KindLabel}里程碑"
                : $"{item.KindLabel}里程碑 · {item.UnlockedDateLabel}";

            return VStack(10,
                badge.Margin(0, 8, 0, 4),
                Caption("已达成里程碑")
                    .SemiBold()
                    .Foreground(Theme.AccentText)
                    .HAlign(HorizontalAlignment.Center),
                Subtitle(item.Name)
                    .Foreground(Theme.PrimaryText)
                    .HAlign(HorizontalAlignment.Center),
                Body(item.Description)
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(Theme.SecondaryText)
                    .HAlign(HorizontalAlignment.Center),
                Border(
                    Caption(metaText).Set(SetTabularNumerals).Foreground(Theme.SecondaryText)
                )
                .Background(Theme.SubtleFill)
                .CornerRadius(4)
                .Padding(10, 4, 10, 4)
                .HAlign(HorizontalAlignment.Center)
                .Margin(0, 4, 0, 4)
            )
            .MinWidth(320)
            .HAlign(HorizontalAlignment.Stretch);
        }

        var rows = new Element[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var iconBadge = Border(
                FluentSystemIcons.Glyph(
                    IconGlyphFor(item.Id, masked: false, filled: true),
                    filled: true,
                    size: 18,
                    foreground: UsageCharts.TextOnAccent)
            )
            .Size(36, 36)
            .CornerRadius(8)
            .Background(Theme.Accent)
            .HAlign(HorizontalAlignment.Center)
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 0);

            var textCol = VStack(2,
                HStack(8,
                    BodyStrong(item.Name).Foreground(Theme.PrimaryText),
                    Border(Caption(item.KindLabel).Foreground(Theme.SecondaryText))
                        .Background(Theme.SubtleFill)
                        .CornerRadius(4)
                        .Padding(6, 1, 6, 1)
                ).VAlign(VerticalAlignment.Center),
                Caption(item.Description)
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(Theme.SecondaryText)
            )
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 1);

            rows[i] = Border(
                (Grid(
                    columns: [GridSize.Px(36), GridSize.Star()],
                    rows: [GridSize.Auto],
                    iconBadge,
                    textCol
                ) with
                {
                    ColumnSpacing = 12
                })
            )
            .Padding(12, 10, 12, 10)
            .CornerRadius(8)
            .Background(UsageCharts.CardBackground)
            .WithBorder(UsageCharts.CardStroke, 1)
            .HAlign(HorizontalAlignment.Stretch)
            .Set(b => b.BackgroundSizing = BackgroundSizing.InnerBorderEdge)
            .WithKey($"cel-{item.Id}");
        }

        return VStack(12,
            Caption($"近期共新达成 {items.Count} 项里程碑，均已记录在本机。")
                .Foreground(Theme.SecondaryText),
            ScrollViewer(VStack(8, rows))
                .MaxHeight(300)
                .HorizontalScrollMode(ScrollMode.Disabled)
                .Set(sv =>
                {
                    sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                    sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
                })
        )
        .MinWidth(360)
        .HAlign(HorizontalAlignment.Stretch);
    }
}
