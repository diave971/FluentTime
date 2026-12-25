using System;
using System.Collections.Generic;
using System.IO;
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
using Windows.System;
using FluentTime.App.Components.Charts;
using FluentTime.App.Interop;
using FluentTime.App.State;
using FluentTime.App.Styling;
using static Microsoft.UI.Reactor.Factories;

namespace FluentTime.App.Components.Notifications;

internal sealed record NotificationsPageProps(
    int DataVersion,
    bool IsDark,
    Action OnDataMutated,
    Action OnOpenSettings,
    Action<long> OnOpenAppDetail,
    string? TargetSection = null,
    int HighlightNonce = 0);

internal sealed class NotificationsPage : Component<NotificationsPageProps>
{
    private sealed record NoticeBanner(
        InfoBarSeverity Severity,
        string Title,
        string Message);

    private sealed record MinutesOption(uint Minutes, string Label);
    private sealed record TimeOption(string Value, string Label);
    private sealed record CategoryFilter(string Key, string Label);

    private static readonly uint[] PresetSedentaryMinutes = [30, 45, 50, 60, 90, 120];
    private static readonly uint[] PresetBreakMinutes = [3, 5, 10, 15, 20];
    private static readonly uint[] PresetEyeMinutes = [15, 20, 30, 45, 60];
    private static readonly uint[] PresetMaxDeferMinutes = [10, 15, 30, 45, 60, 120];
    private static readonly uint[] PresetAppLimitMinutes = [15, 30, 45, 60, 90, 120, 180, 240, 360];

    private static readonly string[] PresetLateNightTimes =
    [
        "22:00", "22:30", "23:00", "23:30",
        "00:00", "00:30", "01:00", "01:30", "02:00", "02:30", "03:00"
    ];

    private static readonly string[] PresetWrapUpTimes =
    [
        "17:00", "17:30", "18:00", "18:30", "19:00", "19:30",
        "20:00", "20:30", "21:00", "21:30", "22:00", "22:30", "23:00"
    ];

    private static readonly CategoryFilter[] HistoryFilters =
    [
        new("all", "全部"),
        new("health", "健康"),
        new("app_limit", "限额"),
        new("ritual", "汇总"),
        new("milestone", "里程碑"),
    ];

    private static readonly string[] HistoryFilterLabels =
        HistoryFilters.Select(f => f.Label).ToArray();

    private static readonly IReadOnlySet<string> EmptyExpandedRules =
        new HashSet<string>(StringComparer.Ordinal);

    private static readonly HashSet<string> ExpandableRuleKeys = new(
        new[] { "sedentary", "eye", "late", "morning", "wrap", "quiet" },
        StringComparer.Ordinal);

    private const int HistoryPageSize = 15;
    private const double RuleComboWidth = 156.0;

    public override Element Render()
    {
        // 所有 Hooks 严格位于顶部无条件调用
        var (overview, setOverview) = UseState<NotificationsOverviewDto?>(null, threadSafe: true);
        var (loadError, setLoadError) = UseState<string?>(null, threadSafe: true);
        var (reloadTick, setReloadTick) = UseState(0);
        var (isBusy, setIsBusy) = UseState(false, threadSafe: true);
        var (isTesting, setIsTesting) = UseState(false, threadSafe: true);
        var (notice, setNotice) = UseState<NoticeBanner?>(null, threadSafe: true);
        var (expandedRules, setExpandedRules) = UseState(EmptyExpandedRules);
        var (newLimitExe, setNewLimitExe) = UseState(string.Empty);
        var (addLimitError, setAddLimitError) = UseState<string?>(null);
        var (newLimitMinutes, setNewLimitMinutes) = UseState(60u);
        var (showAddLimitForm, setShowAddLimitForm) = UseState(false);
        var (historyFilter, setHistoryFilter) = UseState("all");
        var (visibleHistoryCount, setVisibleHistoryCount) = UseState(HistoryPageSize);
        var (confirmClearHistory, setConfirmClearHistory) = UseState(false, threadSafe: true);
        var (highlightedSection, setHighlightedSection) = UseState<string?>(null);
        var sectionRefs = UseRef(new Dictionary<string, FrameworkElement>(StringComparer.Ordinal));
        var mountedRef = UseRef(true);

        var isTwoCol = UseBreakpoint(980);
        var isWide = UseBreakpoint(880);
        var isMedium = UseBreakpoint(640);
        var reducedMotion = UseReducedMotion();

        UseEffect(() =>
        {
            var target = Props.TargetSection;
            if (string.IsNullOrWhiteSpace(target) || overview is null) return () => { };
            if (ExpandableRuleKeys.Contains(target) && !expandedRules.Contains(target))
            {
                var nextExpanded = new HashSet<string>(expandedRules, StringComparer.Ordinal) { target };
                setExpandedRules(nextExpanded);
            }
            setHighlightedSection(target);
            var cts = new CancellationTokenSource();
            var ct = cts.Token;
            var dq = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            dq?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (ct.IsCancellationRequested) return;
                if (sectionRefs.Current.TryGetValue(target, out var el))
                {
                    try
                    {
                        el.StartBringIntoView(new BringIntoViewOptions
                        {
                            VerticalAlignmentRatio = 0.35,
                            AnimationDesired = !reducedMotion
                        });
                    }
                    catch { }
                }
            });
            _ = Task.Delay(1600, ct).ContinueWith(_ =>
            {
                if (!ct.IsCancellationRequested && mountedRef.Current)
                {
                    dq?.TryEnqueue(() => setHighlightedSection(null));
                }
            }, TaskScheduler.Default);
            return () => { cts.Cancel(); cts.Dispose(); };
        }, Props.TargetSection ?? string.Empty, Props.HighlightNonce, overview is not null);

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
                    var res = await CoreBridge.GetNotificationsAsync(ct).ConfigureAwait(false);
                    if (ct.IsCancellationRequested || !mountedRef.Current) return;

                    if (res.IsOk && res.Data is not null)
                    {
                        setOverview(CloneOverview(res.Data));
                        setLoadError(null);
                    }
                    else
                    {
                        setLoadError(res.ErrorMessage ?? "无法读取提醒与通知配置");
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    if (!ct.IsCancellationRequested && mountedRef.Current)
                    {
                        setLoadError($"加载提醒配置时发生异常：{ex.Message}");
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

        // ── 异步操作（严格不可变快照 + 失败回滚） ──

        async Task SaveWithRollbackAsync(
            NotificationsOverviewDto previous,
            NotificationsOverviewDto updated,
            string successTitle,
            bool reloadAfter = false,
            string? toastActionLabel = null,
            Func<Task>? toastOnAction = null)
        {
            if (isBusy) return;
            setIsBusy(true);
            setOverview(updated);

            try
            {
                var req = BuildSaveRequest(updated);
                var res = await CoreBridge.SaveNotificationsAsync(req);
                if (!mountedRef.Current) return;

                if (!res.IsOk || res.Data is null || !res.Data.Saved)
                {
                    setOverview(previous);
                    setNotice(new NoticeBanner(
                        InfoBarSeverity.Error,
                        "保存提醒规则失败，已恢复原配置",
                        res.ErrorMessage ?? "写入配置文件失败，请检查配置权限或格式。"));
                    return;
                }

                if (!string.IsNullOrWhiteSpace(res.Data.Warning))
                {
                    setNotice(new NoticeBanner(InfoBarSeverity.Warning, successTitle, res.Data.Warning));
                }
                else
                {
                    setNotice(null);
                }

                ToastStore.Show(successTitle, toastActionLabel, toastOnAction);

                if (reloadAfter)
                {
                    setReloadTick(reloadTick + 1);
                }
                Props.OnDataMutated();
            }
            catch (Exception ex)
            {
                if (!mountedRef.Current) return;
                setOverview(previous);
                setNotice(new NoticeBanner(InfoBarSeverity.Error, "保存提醒规则失败，已恢复原配置", ex.Message));
            }
            finally
            {
                if (mountedRef.Current)
                {
                    setIsBusy(false);
                }
            }
        }

        async Task SendTestNotificationAsync()
        {
            if (isBusy || isTesting) return;
            setIsTesting(true);
            try
            {
                var res = await CoreBridge.SendTestNotificationAsync();
                if (!mountedRef.Current) return;

                if (res.IsOk && res.Data is not null && res.Data.Sent)
                {
                    setNotice(null);
                    ToastStore.Show("系统测试通知已发送");
                    setReloadTick(reloadTick + 1);
                }
                else
                {
                    setNotice(new NoticeBanner(
                        InfoBarSeverity.Warning,
                        "未能发送测试通知",
                        res.ErrorMessage ?? "请确认后台记录服务正在运行并允许系统通知。"));
                }
            }
            catch (Exception ex)
            {
                if (mountedRef.Current)
                {
                    setNotice(new NoticeBanner(InfoBarSeverity.Error, "发送测试通知失败", ex.Message));
                }
            }
            finally
            {
                if (mountedRef.Current)
                {
                    setIsTesting(false);
                }
            }
        }

        async Task ClearHistoryAsync()
        {
            if (isBusy) return;
            setIsBusy(true);
            try
            {
                var res = await CoreBridge.ClearNotificationHistoryAsync();
                if (!mountedRef.Current) return;

                setConfirmClearHistory(false);
                if (!res.IsOk || res.Data is null)
                {
                    setNotice(new NoticeBanner(InfoBarSeverity.Error, "清空通知历史失败", res.ErrorMessage ?? "无法清空本地通知日志。"));
                    return;
                }

                setNotice(null);
                ToastStore.Show($"已清空 {res.Data.ClearedCount} 条通知历史");
                setVisibleHistoryCount(HistoryPageSize);
                setReloadTick(reloadTick + 1);
            }
            catch (Exception ex)
            {
                if (!mountedRef.Current) return;
                setConfirmClearHistory(false);
                setNotice(new NoticeBanner(InfoBarSeverity.Error, "清空通知历史失败", ex.Message));
            }
            finally
            {
                if (mountedRef.Current)
                {
                    setIsBusy(false);
                }
            }
        }

        async Task AddAppLimitAsync(NotificationsOverviewDto current)
        {
            if (isBusy) return;
            var normalized = NormalizeExeInput(newLimitExe);
            if (string.IsNullOrEmpty(normalized))
            {
                setAddLimitError("请输入进程名（如 msedge.exe）或从上方列表选择应用");
                return;
            }

            if (current.AppLimits.Any(l => l.ExeName.Equals(normalized, StringComparison.OrdinalIgnoreCase)))
            {
                setAddLimitError($"{normalized} 已在限额列表中，可直接调整时长或开关");
                return;
            }

            var prev = CloneOverview(current);
            var next = CloneOverview(current);
            var known = current.KnownApps.FirstOrDefault(a =>
                a.ExeName.Equals(normalized, StringComparison.OrdinalIgnoreCase));

            next.AppLimits.Add(new AppLimitItemDto
            {
                ExeName = normalized,
                DisplayName = known?.Name ?? StripExeSuffix(normalized),
                AppId = known?.AppId,
                IconPath = known?.IconPath,
                ColorIndex = known is not null ? (int)((known.AppId % 8 + 8) % 8) : 0,
                MinutesPerDay = newLimitMinutes,
                LimitText = FormatMinutesDuration(newLimitMinutes),
                Enabled = true,
                ExcludedByFilter = known?.Excluded ?? false,
                UsedSecs = 0,
                UsedText = "0 分钟",
                Ratio = 0,
                Percent = 0,
            });

            setAddLimitError(null);
            setNewLimitExe(string.Empty);
            setShowAddLimitForm(false);
            await SaveWithRollbackAsync(
                prev,
                next,
                $"已为 {known?.Name ?? normalized} 设置每日 {FormatMinutesDuration(newLimitMinutes)} 限额",
                reloadAfter: true);
        }

        async Task DeleteAppLimitAsync(NotificationsOverviewDto current, AppLimitItemDto item)
        {
            if (isBusy) return;
            var deletedExe = item.ExeName;
            var deletedDisplayName = item.DisplayName;
            var deletedMinutes = item.MinutesPerDay;
            var deletedEnabled = item.Enabled;
            var onDataMutated = Props.OnDataMutated;

            var prev = CloneOverview(current);
            var next = CloneOverview(current);
            var removed = next.AppLimits.RemoveAll(x =>
                x.ExeName.Equals(deletedExe, StringComparison.OrdinalIgnoreCase));
            if (removed <= 0) return;

            await SaveWithRollbackAsync(
                prev,
                next,
                $"已移除 {deletedDisplayName} 限额",
                reloadAfter: false,
                toastActionLabel: "撤销",
                toastOnAction: async () =>
                {
                    var latestRes = await CoreBridge.GetNotificationsAsync().ConfigureAwait(false);
                    if (!latestRes.IsOk || latestRes.Data is null)
                    {
                        ToastStore.Show(
                            $"撤销删除限额失败：{latestRes.ErrorMessage ?? "无法读取最新配置"}",
                            kind: ToastKind.Warning);
                        return;
                    }

                    var latest = CloneOverview(latestRes.Data);
                    var existing = latest.AppLimits.FirstOrDefault(x =>
                        x.ExeName.Equals(deletedExe, StringComparison.OrdinalIgnoreCase));
                    if (existing is not null)
                    {
                        existing.MinutesPerDay = deletedMinutes;
                        existing.Enabled = deletedEnabled;
                    }
                    else
                    {
                        latest.AppLimits.Add(new AppLimitItemDto
                        {
                            ExeName = deletedExe,
                            DisplayName = deletedDisplayName,
                            MinutesPerDay = deletedMinutes,
                            Enabled = deletedEnabled,
                        });
                    }

                    var saveRes = await CoreBridge.SaveNotificationsAsync(BuildSaveRequest(latest)).ConfigureAwait(false);
                    if (saveRes.IsOk && saveRes.Data?.Saved == true)
                    {
                        onDataMutated();
                        ToastStore.Show($"已恢复 {deletedDisplayName} 每日限额");
                    }
                    else
                    {
                        ToastStore.Show(
                            $"撤销删除限额失败：{saveRes.ErrorMessage ?? "无法写回最新配置"}",
                            kind: ToastKind.Warning);
                    }
                });
        }

        static async Task OpenWindowsNotificationSettingsAsync()
        {
            try
            {
                await Launcher.LaunchUriAsync(new Uri("ms-settings:notifications"));
            }
            catch { }
        }

        var pageInset = isWide ? 32.0 : (isMedium ? 24.0 : 16.0);
        var daemonRunning = overview?.Daemon.Running ?? false;

        // Fluent 2 页头：28px SemiBold 标题 + 状态徽标与刷新按钮垂直居中对齐
        var dndPill = overview is not null ? BuildHeaderDndBadge(overview) : Empty();
        var headerRow = (Grid(
            columns: [GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            VStack(4,
                Title("提醒与通知")
                    .FontSize(28)
                    .SemiBold()
                    .HeadingLevel(AutomationHeadingLevel.Level1),
                Caption("管理健康提醒、每日汇总、免打扰策略与应用限额，全部基于 Windows 11 原生通知")
                    .Foreground(Theme.SecondaryText)
            ).Grid(column: 0),
            HStack(8,
                dndPill,
                Button(
                    FluentSystemIcons.Glyph(FluentSystemIcons.ArrowSync, size: 16, foreground: Theme.PrimaryText),
                    () => setReloadTick(reloadTick + 1))
                    .SubtleButton()
                    .Size(32, 32)
                    .Padding(0)
                    .IsEnabled(!isBusy)
                    .ToolTip("刷新限额进度与通知历史")
                    .AutomationName("刷新提醒与通知")
            ).VAlign(VerticalAlignment.Center).Grid(column: 1)
        ) with
        {
            ColumnSpacing = 16
        })
        .Margin(0, 0, 0, 16)
        .HAlign(HorizontalAlignment.Stretch);

        var pageItems = new List<Element> { headerRow.WithKey("notif-header") };

        if (notice is not null)
        {
            pageItems.Add(
                (InfoBar(notice.Title, notice.Message) with
                {
                    IsOpen = true,
                    Severity = notice.Severity,
                    IsClosable = true
                })
                .Closed(() => setNotice(null))
                .Margin(0, 0, 0, 16)
                .WithKey("notif-banner"));
        }

        if (overview is null)
        {
            if (!string.IsNullOrWhiteSpace(loadError))
            {
                pageItems.Add(
                    (InfoBar("无法加载提醒与通知配置", loadError) with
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
                    .WithKey("notif-load-err"));
            }
            else
            {
                pageItems.Add(
                    HStack(12,
                        ProgressRing().IsActive(true).Size(20, 20),
                        Body("正在读取提醒规则与通知记录…").Foreground(Theme.SecondaryText)
                    )
                    .VAlign(VerticalAlignment.Center)
                    .Padding(0, 12, 0, 12)
                    .WithKey("notif-loading"));
            }
        }
        else
        {
            var current = overview;

            Element WrapAnchor(string id, Element card)
            {
                var isHi = string.Equals(highlightedSection, id, StringComparison.Ordinal);
                return Border(card)
                    .CornerRadius(9)
                    .WithBorder(isHi ? Theme.Accent : FluentThemeResources.SubtleTransparent, isHi ? 2 : 0)
                    .HAlign(HorizontalAlignment.Stretch)
                    .Set(b => sectionRefs.Current[id] = b);
            }

            if (!current.Daemon.Running)
            {
                pageItems.Add(
                    (InfoBar(
                        "后台记录未运行",
                        "桌面通知依赖后台记录触发；你仍可先编辑并保存规则，启动后立即生效。") with
                    {
                        IsOpen = true,
                        Severity = InfoBarSeverity.Informational,
                        IsClosable = false,
                        ActionButtonContent = "前往设置"
                    })
                    .ActionButtonClick(Props.OnOpenSettings)
                    .Margin(0, 0, 0, 16)
                    .WithKey("notif-daemon-off"));
            }
            else if (current.Daemon.Paused)
            {
                pageItems.Add(
                    (InfoBar(
                        "后台记录已暂停",
                        $"{current.Daemon.PauseStatusText} · 暂停期间不会弹出任何提醒通知。") with
                    {
                        IsOpen = true,
                        Severity = InfoBarSeverity.Warning,
                        IsClosable = false,
                        ActionButtonContent = "管理状态"
                    })
                    .ActionButtonClick(Props.OnOpenSettings)
                    .Margin(0, 0, 0, 16)
                    .WithKey("notif-daemon-paused"));
            }

            void SetRuleExpanded(string key, bool expanded)
            {
                if (expandedRules.Contains(key) == expanded) return;
                var next = new HashSet<string>(expandedRules, StringComparer.Ordinal);
                if (expanded) next.Add(key);
                else next.Remove(key);
                setExpandedRules(next);
            }

            // ── 双栏布局：左规则（原生 Expander）、右限额与历史，首行 GroupTitle 基线严格齐平 ──
            var leftColumn = VStack(0,
                BuildLeftRulesColumn(
                    current,
                    isBusy,
                    expandedRules,
                    SetRuleExpanded,
                    WrapAnchor,
                    onSave: (prev, next, title) =>
                        _ = SaveWithRollbackAsync(prev, next, title)),
                BuildTroubleshootingFooter(
                    daemonRunning,
                    isBusy,
                    isTesting,
                    onTest: () => _ = SendTestNotificationAsync(),
                    onOpenSystemSettings: () => _ = OpenWindowsNotificationSettingsAsync())
                    .Margin(0, 16, 0, 0))
                .VAlign(VerticalAlignment.Top);

            var rightColumn = VStack(0,
                GroupTitle("限额与近期动态", firstGroup: true),
                VStack(16,
                    WrapAnchor("limits", BuildAppLimitsCard(
                        current,
                        newLimitExe,
                        addLimitError,
                        v =>
                        {
                            setNewLimitExe(v);
                            if (addLimitError is not null) setAddLimitError(null);
                        },
                        newLimitMinutes,
                        setNewLimitMinutes,
                        showAddLimitForm,
                        open =>
                        {
                            setShowAddLimitForm(open);
                            if (!open && addLimitError is not null) setAddLimitError(null);
                        },
                        isBusy,
                        onAdd: () => _ = AddAppLimitAsync(current),
                        onSave: (prev, next, title, reload) =>
                            _ = SaveWithRollbackAsync(prev, next, title, reloadAfter: reload),
                        onDeleteLimit: item => _ = DeleteAppLimitAsync(current, item),
                        onOpenAppDetail: Props.OnOpenAppDetail)),
                    BuildRecentHistoryCard(
                        current,
                        historyFilter,
                        nextFilter =>
                        {
                            setHistoryFilter(nextFilter);
                            setVisibleHistoryCount(HistoryPageSize);
                        },
                        visibleHistoryCount,
                        () => setVisibleHistoryCount(visibleHistoryCount + HistoryPageSize),
                        confirmClearHistory,
                        setConfirmClearHistory,
                        isBusy,
                        onConfirmClear: () => _ = ClearHistoryAsync())))
                .VAlign(VerticalAlignment.Top);

            if (isTwoCol)
            {
                pageItems.Add(
                    (Grid(
                        columns: [GridSize.Star(1.2), GridSize.Star(1)],
                        rows: [GridSize.Auto],
                        leftColumn.Grid(column: 0),
                        rightColumn.Grid(column: 1)) with
                    {
                        ColumnSpacing = 16
                    })
                    .HAlign(HorizontalAlignment.Stretch)
                    .WithKey("notif-two-col"));
            }
            else
            {
                pageItems.Add(VStack(20, leftColumn, rightColumn).WithKey("notif-one-col"));
            }
        }

        var contentColumn = FlexColumn(pageItems.ToArray())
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

    private static Element BuildHeaderDndBadge(NotificationsOverviewDto current)
    {
        ThemeRef dot;
        string text;
        if (!current.Daemon.Running)
        {
            dot = Theme.SystemNeutral;
            text = "后台未连接";
        }
        else if (current.Daemon.Paused)
        {
            dot = Theme.SystemCaution;
            text = "记录已暂停";
        }
        else if (current.InQuietHours)
        {
            dot = Theme.SystemCaution;
            text = $"安静时段 {current.Dnd.QuietStart}–{current.Dnd.QuietEnd}";
        }
        else
        {
            dot = Theme.SystemSuccess;
            text = current.Dnd.WhenFullscreen ? "正常推送 · 全屏推迟" : "正常推送";
        }

        return Border(
            HStack(8,
                Border(Empty()).Size(8, 8).CornerRadius(4).Background(dot).VAlign(VerticalAlignment.Center),
                Caption(text).Foreground(Theme.SecondaryText).VAlign(VerticalAlignment.Center)
            )
        )
        .Height(32)
        .Background(UsageCharts.CardBackground)
        .WithBorder(UsageCharts.CardStroke, 1)
        .CornerRadius(16)
        .Padding(12, 0, 12, 0)
        .VAlign(VerticalAlignment.Center);
    }

    // ── 左栏：健康提醒 + 每日汇总与里程碑 + 免打扰策略（有子参数规则采用原生 Expander，展开态跨刷新保持） ──

    private static Element BuildLeftRulesColumn(
        NotificationsOverviewDto current,
        bool isBusy,
        IReadOnlySet<string> expandedRules,
        Action<string, bool> setRuleExpanded,
        Func<string, Element, Element> wrapAnchor,
        Action<NotificationsOverviewDto, NotificationsOverviewDto, string> onSave)
    {
        // 1. 久坐提醒
        var sedMinutesOpts = BuildMinutesOptions(PresetSedentaryMinutes, current.Sedentary.Minutes, 50);
        var sedMinutesIdx = Math.Max(0, sedMinutesOpts.FindIndex(o => o.Minutes == current.Sedentary.Minutes));
        var breakOpts = BuildMinutesOptions(PresetBreakMinutes, current.Sedentary.BreakMinutes, 5);
        var breakIdx = Math.Max(0, breakOpts.FindIndex(o => o.Minutes == current.Sedentary.BreakMinutes));

        var sedentaryCard = BuildExpandableRuleCard(
            ruleKey: "sedentary",
            iconGlyph: FluentSystemIcons.Timer,
            title: "久坐提醒",
            description: $"连续活跃 {current.Sedentary.Minutes} 分钟且无超过 {current.Sedentary.BreakMinutes} 分钟离开时提醒",
            isOn: current.Sedentary.Enabled,
            isExpanded: expandedRules.Contains("sedentary"),
            onExpandedChanged: open => setRuleExpanded("sedentary", open),
            isBusy: isBusy,
            onToggle: enabled =>
            {
                var prev = CloneOverview(current);
                var next = CloneOverview(current);
                next.Sedentary.Enabled = enabled;
                onSave(prev, next, enabled ? "已开启久坐提醒" : "已关闭久坐提醒");
            },
            subRows:
            [
                SubSettingRow(
                    "连续活跃时长阈值",
                    "达到此时长后弹出起身活动提醒",
                    ComboBox(
                        sedMinutesOpts.Select(o => o.Label).ToArray(),
                        selectedIndex: sedMinutesIdx,
                        onSelectedIndexChanged: idx =>
                        {
                            if (idx < 0 || idx >= sedMinutesOpts.Count || idx == sedMinutesIdx || isBusy) return;
                            var prev = CloneOverview(current);
                            var next = CloneOverview(current);
                            next.Sedentary.Minutes = sedMinutesOpts[idx].Minutes;
                            onSave(prev, next, $"久坐提醒阈值已调整为 {sedMinutesOpts[idx].Label}");
                        })
                        .Width(RuleComboWidth).IsEnabled(!isBusy).AutomationName("久坐提醒时长阈值")),
                SubSettingRow(
                    "判定休息的离开时长",
                    "无操作达到此时长后重置连续计时",
                    ComboBox(
                        breakOpts.Select(o => o.Label).ToArray(),
                        selectedIndex: breakIdx,
                        onSelectedIndexChanged: idx =>
                        {
                            if (idx < 0 || idx >= breakOpts.Count || idx == breakIdx || isBusy) return;
                            var prev = CloneOverview(current);
                            var next = CloneOverview(current);
                            next.Sedentary.BreakMinutes = breakOpts[idx].Minutes;
                            onSave(prev, next, $"休息重置阈值已调整为 {breakOpts[idx].Label}");
                        })
                        .Width(RuleComboWidth).IsEnabled(!isBusy).AutomationName("休息重置阈值"))
            ]);

        // 2. 护眼 20-20-20
        var eyeOpts = BuildMinutesOptions(PresetEyeMinutes, current.Eye.IntervalMinutes, 20);
        var eyeIdx = Math.Max(0, eyeOpts.FindIndex(o => o.Minutes == current.Eye.IntervalMinutes));

        var eyeCard = BuildExpandableRuleCard(
            ruleKey: "eye",
            iconGlyph: FluentSystemIcons.Eye,
            title: "护眼 20-20-20",
            description: $"每 {current.Eye.IntervalMinutes} 分钟提醒远眺 6 米外景物 20 秒",
            isOn: current.Eye.Enabled,
            isExpanded: expandedRules.Contains("eye"),
            onExpandedChanged: open => setRuleExpanded("eye", open),
            isBusy: isBusy,
            onToggle: enabled =>
            {
                var prev = CloneOverview(current);
                var next = CloneOverview(current);
                next.Eye.Enabled = enabled;
                onSave(prev, next, enabled ? "已开启护眼提醒" : "已关闭护眼提醒");
            },
            subRows:
            [
                SubSettingRow(
                    "提醒间隔",
                    "持续活跃时每隔设定时长提醒一次",
                    ComboBox(
                        eyeOpts.Select(o => o.Label).ToArray(),
                        selectedIndex: eyeIdx,
                        onSelectedIndexChanged: idx =>
                        {
                            if (idx < 0 || idx >= eyeOpts.Count || idx == eyeIdx || isBusy) return;
                            var prev = CloneOverview(current);
                            var next = CloneOverview(current);
                            next.Eye.IntervalMinutes = eyeOpts[idx].Minutes;
                            onSave(prev, next, $"护眼间隔已调整为 {eyeOpts[idx].Label}");
                        })
                        .Width(RuleComboWidth).IsEnabled(!isBusy).AutomationName("护眼提醒间隔"))
            ]);

        // 3. 深夜提醒
        var lateOpts = BuildTimeOptions(PresetLateNightTimes, current.LateNight.After, "00:30");
        var lateIdx = Math.Max(0, lateOpts.FindIndex(o => o.Value.Equals(current.LateNight.After, StringComparison.Ordinal)));

        var lateNightCard = BuildExpandableRuleCard(
            ruleKey: "late",
            iconGlyph: FluentSystemIcons.WeatherMoon,
            title: "深夜使用提醒",
            description: $"过了 {current.LateNight.After} 至逻辑日切换（{current.DayStartLabel}）间仍在使用时提醒",
            isOn: current.LateNight.Enabled,
            isExpanded: expandedRules.Contains("late"),
            onExpandedChanged: open => setRuleExpanded("late", open),
            isBusy: isBusy,
            onToggle: enabled =>
            {
                var prev = CloneOverview(current);
                var next = CloneOverview(current);
                next.LateNight.Enabled = enabled;
                onSave(prev, next, enabled ? "已开启深夜提醒" : "已关闭深夜提醒");
            },
            subRows:
            [
                SubSettingRow(
                    "触发时刻",
                    "过了该时刻仍在操作即发出当晚提醒",
                    ComboBox(
                        lateOpts.Select(o => o.Label).ToArray(),
                        selectedIndex: lateIdx,
                        onSelectedIndexChanged: idx =>
                        {
                            if (idx < 0 || idx >= lateOpts.Count || idx == lateIdx || isBusy) return;
                            var prev = CloneOverview(current);
                            var next = CloneOverview(current);
                            next.LateNight.After = lateOpts[idx].Value;
                            onSave(prev, next, $"深夜提醒时刻已调整为 {lateOpts[idx].Value}");
                        })
                        .Width(RuleComboWidth).IsEnabled(!isBusy).AutomationName("深夜提醒时刻"))
            ]);

        // 4. 早安概览
        var morningCard = BuildExpandableRuleCard(
            ruleKey: "morning",
            iconGlyph: FluentSystemIcons.WeatherSunny,
            title: "早安概览",
            description: "每天首次开机或解锁时推送起始摘要",
            isOn: current.Rituals.Morning,
            isExpanded: expandedRules.Contains("morning"),
            onExpandedChanged: open => setRuleExpanded("morning", open),
            isBusy: isBusy,
            onToggle: enabled =>
            {
                var prev = CloneOverview(current);
                var next = CloneOverview(current);
                next.Rituals.Morning = enabled;
                onSave(prev, next, enabled ? "已开启早安概览" : "已关闭早安概览");
            },
            subRows:
            [
                SubSettingRow(
                    "周一附带周期报告",
                    "每周一早安概览中附带上周周报入口",
                    ToggleSwitch(
                        isOn: current.Rituals.WeeklyReport,
                        onIsOnChanged: enabled =>
                        {
                            if (enabled == current.Rituals.WeeklyReport || isBusy) return;
                            var prev = CloneOverview(current);
                            var next = CloneOverview(current);
                            next.Rituals.WeeklyReport = enabled;
                            onSave(prev, next, enabled ? "已开启周一周期报告提示" : "已关闭周一周期报告提示");
                        },
                        onContent: "",
                        offContent: "")
                        .MinWidth(0).Width(42).IsEnabled(!isBusy).AutomationName("周一附带周期报告")),
                SubSettingRow(
                    "补发未触发的昨日回顾",
                    "前日未触发收工总结时在次日早安中附带",
                    ToggleSwitch(
                        isOn: current.Rituals.RecapMissedWrapUp,
                        onIsOnChanged: enabled =>
                        {
                            if (enabled == current.Rituals.RecapMissedWrapUp || isBusy) return;
                            var prev = CloneOverview(current);
                            var next = CloneOverview(current);
                            next.Rituals.RecapMissedWrapUp = enabled;
                            onSave(prev, next, enabled ? "已开启补发昨日回顾" : "已关闭补发昨日回顾");
                        },
                        onContent: "",
                        offContent: "")
                        .MinWidth(0).Width(42).IsEnabled(!isBusy).AutomationName("补发昨日回顾"))
            ]);

        // 5. 收工总结
        var wrapOpts = BuildTimeOptions(PresetWrapUpTimes, current.Rituals.WrapUpAfter, "18:00");
        var wrapIdx = Math.Max(0, wrapOpts.FindIndex(o => o.Value.Equals(current.Rituals.WrapUpAfter, StringComparison.Ordinal)));

        var wrapUpCard = BuildExpandableRuleCard(
            ruleKey: "wrap",
            iconGlyph: FluentSystemIcons.DrinkCoffee,
            title: "收工总结",
            description: $"晚于 {current.Rituals.WrapUpAfter} 首次锁屏时回顾当日使用情况",
            isOn: current.Rituals.WrapUp,
            isExpanded: expandedRules.Contains("wrap"),
            onExpandedChanged: open => setRuleExpanded("wrap", open),
            isBusy: isBusy,
            onToggle: enabled =>
            {
                var prev = CloneOverview(current);
                var next = CloneOverview(current);
                next.Rituals.WrapUp = enabled;
                onSave(prev, next, enabled ? "已开启收工总结" : "已关闭收工总结");
            },
            subRows:
            [
                SubSettingRow(
                    "起始触发时刻",
                    "晚于该时刻首次锁屏才推送当日小结",
                    ComboBox(
                        wrapOpts.Select(o => o.Label).ToArray(),
                        selectedIndex: wrapIdx,
                        onSelectedIndexChanged: idx =>
                        {
                            if (idx < 0 || idx >= wrapOpts.Count || idx == wrapIdx || isBusy) return;
                            var prev = CloneOverview(current);
                            var next = CloneOverview(current);
                            next.Rituals.WrapUpAfter = wrapOpts[idx].Value;
                            onSave(prev, next, $"收工总结时刻已调整为 {wrapOpts[idx].Value}");
                        })
                        .Width(RuleComboWidth).IsEnabled(!isBusy).AutomationName("收工总结起始时刻"))
            ]);

        // 6. 里程碑达成
        var milestonesCard = BuildRuleCard(
            FluentSystemIcons.Trophy,
            "里程碑达成通知",
            "达成长期累计天数或关键使用节点时发出通知",
            isOn: current.Rituals.Milestones,
            isBusy: isBusy,
            onToggle: enabled =>
            {
                var prev = CloneOverview(current);
                var next = CloneOverview(current);
                next.Rituals.Milestones = enabled;
                onSave(prev, next, enabled ? "已开启里程碑通知" : "已关闭里程碑通知");
            });

        // 7. 免打扰策略
        var fullscreenDndCard = BuildRuleCard(
            FluentSystemIcons.FullScreenMaximize,
            "全屏与演示时自动推迟",
            "全屏播放、游戏或投影期间暂缓弹窗，退出后未过期再补发",
            isOn: current.Dnd.WhenFullscreen,
            isBusy: isBusy,
            onToggle: enabled =>
            {
                var prev = CloneOverview(current);
                var next = CloneOverview(current);
                next.Dnd.WhenFullscreen = enabled;
                onSave(prev, next, enabled ? "已开启全屏推迟" : "已关闭全屏推迟");
            });

        var focusAssistCard = BuildRuleCard(
            FluentSystemIcons.Prohibited,
            "遵从 Windows 专注状态",
            "系统处于勿扰模式时自动暂缓主动弹出提醒",
            isOn: current.Dnd.FollowFocusAssist,
            isBusy: isBusy,
            onToggle: enabled =>
            {
                var prev = CloneOverview(current);
                var next = CloneOverview(current);
                next.Dnd.FollowFocusAssist = enabled;
                onSave(prev, next, enabled ? "已开启遵从专注状态" : "已关闭遵从专注状态");
            });

        var allDayTimes = BuildHalfHourDayTimes();
        var quietStartOpts = BuildTimeOptions(allDayTimes, current.Dnd.QuietStart, "22:00");
        var quietStartIdx = Math.Max(0, quietStartOpts.FindIndex(o => o.Value.Equals(current.Dnd.QuietStart, StringComparison.Ordinal)));
        var quietEndOpts = BuildTimeOptions(allDayTimes, current.Dnd.QuietEnd, "08:00");
        var quietEndIdx = Math.Max(0, quietEndOpts.FindIndex(o => o.Value.Equals(current.Dnd.QuietEnd, StringComparison.Ordinal)));

        var quietHoursCard = BuildExpandableRuleCard(
            ruleKey: "quiet",
            iconGlyph: FluentSystemIcons.Sleep,
            title: "固定安静时段",
            description: current.Dnd.QuietHours
                ? $"每日 {current.Dnd.QuietStart} – {current.Dnd.QuietEnd} 暂停推送（支持跨午夜）"
                : "设定固定免打扰时段，期间暂停所有健康与限额通知",
            isOn: current.Dnd.QuietHours,
            isExpanded: expandedRules.Contains("quiet"),
            onExpandedChanged: open => setRuleExpanded("quiet", open),
            isBusy: isBusy,
            onToggle: enabled =>
            {
                var prev = CloneOverview(current);
                var next = CloneOverview(current);
                next.Dnd.QuietHours = enabled;
                onSave(prev, next, enabled ? "已开启固定安静时段" : "已关闭固定安静时段");
            },
            subRows:
            [
                SubSettingRow(
                    "开始时间",
                    "进入免打扰的时刻",
                    ComboBox(
                        quietStartOpts.Select(o => o.Label).ToArray(),
                        selectedIndex: quietStartIdx,
                        onSelectedIndexChanged: idx =>
                        {
                            if (idx < 0 || idx >= quietStartOpts.Count || idx == quietStartIdx || isBusy) return;
                            var prev = CloneOverview(current);
                            var next = CloneOverview(current);
                            next.Dnd.QuietStart = quietStartOpts[idx].Value;
                            onSave(prev, next, $"安静时段已更新为 {next.Dnd.QuietStart} – {next.Dnd.QuietEnd}");
                        })
                        .Width(RuleComboWidth).IsEnabled(!isBusy).AutomationName("安静时段开始")),
                SubSettingRow(
                    "结束时间",
                    "早于开始时间自动按跨午夜处理",
                    ComboBox(
                        quietEndOpts.Select(o => o.Label).ToArray(),
                        selectedIndex: quietEndIdx,
                        onSelectedIndexChanged: idx =>
                        {
                            if (idx < 0 || idx >= quietEndOpts.Count || idx == quietEndIdx || isBusy) return;
                            var prev = CloneOverview(current);
                            var next = CloneOverview(current);
                            next.Dnd.QuietEnd = quietEndOpts[idx].Value;
                            onSave(prev, next, $"安静时段已更新为 {next.Dnd.QuietStart} – {next.Dnd.QuietEnd}");
                        })
                        .Width(RuleComboWidth).IsEnabled(!isBusy).AutomationName("安静时段结束"))
            ]);

        var deferOpts = BuildMinutesOptions(PresetMaxDeferMinutes, current.Dnd.MaxDeferMinutes, 30);
        var deferIdx = Math.Max(0, deferOpts.FindIndex(o => o.Minutes == current.Dnd.MaxDeferMinutes));

        var maxDeferCard = BuildControlRuleCard(
            FluentSystemIcons.History,
            "推迟提醒有效期",
            "免打扰积压超过此时长后自动作废，避免弹出过时提醒",
            trailing: ComboBox(
                deferOpts.Select(o => o.Label).ToArray(),
                selectedIndex: deferIdx,
                onSelectedIndexChanged: idx =>
                {
                    if (idx < 0 || idx >= deferOpts.Count || idx == deferIdx || isBusy) return;
                    var prev = CloneOverview(current);
                    var next = CloneOverview(current);
                    next.Dnd.MaxDeferMinutes = deferOpts[idx].Minutes;
                    onSave(prev, next, $"推迟有效期已更新为 {deferOpts[idx].Label}");
                })
                .Width(RuleComboWidth)
                .IsEnabled(!isBusy)
                .AutomationName("推迟提醒有效期"));

        return VStack(0,
            GroupTitle("健康提醒", firstGroup: true),
            VStack(4, wrapAnchor("sedentary", sedentaryCard), wrapAnchor("eye", eyeCard), wrapAnchor("late", lateNightCard)),
            GroupTitle("每日汇总与里程碑"),
            VStack(4, wrapAnchor("morning", morningCard), wrapAnchor("wrap", wrapUpCard), wrapAnchor("milestone", milestonesCard)),
            GroupTitle("免打扰策略"),
            VStack(4, fullscreenDndCard, focusAssistCard, wrapAnchor("quiet", quietHoursCard), maxDeferCard)
        ).HAlign(HorizontalAlignment.Stretch);
    }

    /// <summary>
    /// 底部克制排障区：收不到提醒时一键发送测试通知或直达 Windows 通知系统设置。
    /// </summary>
    private static Element BuildTroubleshootingFooter(
        bool daemonRunning,
        bool isBusy,
        bool isTesting,
        Action onTest,
        Action onOpenSystemSettings)
    {
        return Border(
            (FlexRow(
                HStack(6,
                    FluentSystemIcons.Glyph(FluentSystemIcons.Info, size: 14, foreground: Theme.SecondaryText),
                    Caption("收不到桌面提醒？")
                        .Foreground(Theme.SecondaryText)
                        .VAlign(VerticalAlignment.Center)),
                Button(isTesting ? "正在发送…" : "测试系统通知", onTest)
                    .SubtleButton()
                    .Padding(10, 4, 10, 4)
                    .IsEnabled(daemonRunning && !isBusy && !isTesting)
                    .ToolTip(daemonRunning ? "发送一条原生 Windows 通知以检查系统通道" : "请先启动后台记录服务")
                    .AutomationName("发送测试系统通知"),
                HyperlinkButton("打开 Windows 通知设置", onClick: onOpenSystemSettings)
                    .AutomationName("打开 Windows 通知设置")
            ) with
            {
                Wrap = FlexWrap.Wrap,
                ColumnGap = 8,
                RowGap = 6,
                AlignItems = FlexAlign.Center
            })
        )
        .Background(Theme.SubtleFill)
        .CornerRadius(8)
        .Padding(20, 12, 20, 12)
        .HAlign(HorizontalAlignment.Stretch);
    }

    // ── 右栏上卡：今日应用限额进度与快速配置（SwissCard 20px 内边距 + 16px SemiBold 标题） ──

    private static Element BuildAppLimitsCard(
        NotificationsOverviewDto current,
        string newLimitExe,
        string? addLimitError,
        Action<string> setNewLimitExe,
        uint newLimitMinutes,
        Action<uint> setNewLimitMinutes,
        bool showAddForm,
        Action<bool> setShowAddForm,
        bool isBusy,
        Action onAdd,
        Action<NotificationsOverviewDto, NotificationsOverviewDto, string, bool> onSave,
        Action<AppLimitItemDto> onDeleteLimit,
        Action<long> onOpenAppDetail)
    {
        var enabledCount = current.AppLimits.Count(l => l.Enabled);
        var header = UsageCharts.SwissSectionHeader(
            title: enabledCount > 0 ? $"应用每日限额（{enabledCount}）" : "应用每日限额",
            subtitle: "达 80% / 100% 时推送带该应用图标的原生系统通知",
            trailing: Button(
                HStack(5,
                    FluentSystemIcons.Glyph(showAddForm ? FluentSystemIcons.Dismiss : FluentSystemIcons.Add, size: 12),
                    Caption(showAddForm ? "收起" : "添加限额")),
                () => setShowAddForm(!showAddForm))
                .SubtleButton()
                .Height(28)
                .Padding(10, 0, 10, 0)
                .AutomationName(showAddForm ? "收起添加应用限额表单" : "添加应用每日限额"));

        var items = new List<Element> { header };

        if (showAddForm)
        {
            var availableKnown = current.KnownApps
                .Where(a => !string.IsNullOrWhiteSpace(a.ExeName)
                            && !current.AppLimits.Any(l => l.ExeName.Equals(a.ExeName, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            var knownLabels = new List<string>(availableKnown.Count + 1)
            {
                availableKnown.Count > 0 ? "从已知应用快速选择…" : "暂无未配置限额的已知应用"
            };
            foreach (var app in availableKnown)
            {
                knownLabels.Add(string.Equals(app.Name, app.ExeName, StringComparison.OrdinalIgnoreCase)
                    ? app.ExeName
                    : $"{app.Name} ({app.ExeName})");
            }

            var addLimitOpts = BuildAppLimitDurationOptions(newLimitMinutes);
            var addLimitIdx = Math.Max(0, addLimitOpts.FindIndex(o => o.Minutes == newLimitMinutes));

            var addFormItems = new List<Element>
            {
                ComboBox(
                    knownLabels.ToArray(),
                    selectedIndex: 0,
                    onSelectedIndexChanged: idx =>
                    {
                        if (idx <= 0 || idx > availableKnown.Count || isBusy) return;
                        setNewLimitExe(availableKnown[idx - 1].ExeName);
                    })
                    .HAlign(HorizontalAlignment.Stretch)
                    .IsEnabled(!isBusy && availableKnown.Count > 0)
                    .AutomationName("从已知应用选择目标应用"),
                (Grid(
                    columns: [GridSize.Star(), GridSize.Auto, GridSize.Auto],
                    rows: [GridSize.Auto],
                    TextBox(newLimitExe, setNewLimitExe, placeholderText: "或输入进程名如 msedge.exe")
                        .IsEnabled(!isBusy)
                        .AutomationName("输入目标应用进程名")
                        .OnKeyDown((_, e) =>
                        {
                            if (e.Key == VirtualKey.Enter) { e.Handled = true; onAdd(); }
                        })
                        .Grid(column: 0),
                    ComboBox(
                        addLimitOpts.Select(o => o.Label).ToArray(),
                        selectedIndex: addLimitIdx,
                        onSelectedIndexChanged: idx =>
                        {
                            if (idx >= 0 && idx < addLimitOpts.Count) setNewLimitMinutes(addLimitOpts[idx].Minutes);
                        })
                        .Width(104)
                        .IsEnabled(!isBusy)
                        .AutomationName("选择新增每日限额时长")
                        .Grid(column: 1),
                    Button("保存", onAdd)
                        .AccentButton()
                        .IsEnabled(!isBusy)
                        .AutomationName("保存应用每日限额")
                        .Grid(column: 2)) with
                {
                    ColumnSpacing = 6
                })
            };

            if (!string.IsNullOrEmpty(addLimitError))
            {
                addFormItems.Add(
                    Caption(addLimitError)
                        .Foreground(UsageCharts.SystemCritical)
                        .TextWrapping(TextWrapping.WrapWholeWords)
                        .LiveRegion());
            }

            var addForm = Border(VStack(8, addFormItems.ToArray()))
            .Background(Theme.SubtleFill)
            .CornerRadius(4)
            .Padding(12)
            .WithKey("limit-add-form");

            items.Add(addForm);
        }

        if (current.AppLimits.Count == 0)
        {
            items.Add(
                Caption("尚未配置应用限额。点击右上角「添加限额」，或在任意应用详情页就地开启。")
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(Theme.SecondaryText)
                    .Margin(0, 4, 0, 4));
        }
        else
        {
            var limitRows = new List<Element>(current.AppLimits.Count * 2);
            for (var i = 0; i < current.AppLimits.Count; i++)
            {
                if (i > 0)
                {
                    limitRows.Add(Border(Empty())
                        .Height(1)
                        .Background(Theme.DividerStroke)
                        .WithKey($"lim-sep-{i}"));
                }

                var item = current.AppLimits[i];
                var exeName = item.ExeName;
                var limitOpts = BuildAppLimitDurationOptions(item.MinutesPerDay);
                var limitIdx = Math.Max(0, limitOpts.FindIndex(o => o.Minutes == item.MinutesPerDay));
                var progressBar = BuildLimitProgressBar(item);
                var usageDesc = item.UsedSecs > 0
                    ? $"今日 {item.UsedText} / {item.LimitText}（{item.Percent}%）"
                    : $"今日尚未使用 · 上限 {item.LimitText}";

                Element iconPart = UsageCharts.AppIcon(item.IconPath, item.ColorIndex, size: 28);
                Element namePart;
                if (item.AppId.HasValue)
                {
                    var appId = item.AppId.Value;
                    iconPart = Button(iconPart, () => onOpenAppDetail(appId))
                        .SubtleButton()
                        .Padding(2)
                        .CornerRadius(4)
                        .ToolTip($"查看 {item.DisplayName} 详情")
                        .AutomationName($"查看 {item.DisplayName} 应用详情");
                    namePart = Button(
                        BodyStrong(item.DisplayName)
                            .TextTrimming(TextTrimming.CharacterEllipsis)
                            .Foreground(Theme.PrimaryText),
                        () => onOpenAppDetail(appId))
                        .SubtleButton()
                        .Padding(4, 0, 4, 0)
                        .MinHeight(24)
                        .ToolTip($"查看 {item.DisplayName} 详情")
                        .AutomationName($"查看 {item.DisplayName} 应用详情");
                }
                else
                {
                    namePart = BodyStrong(item.DisplayName)
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .Foreground(Theme.PrimaryText)
                        .VAlign(VerticalAlignment.Center);
                }

                var controlBar = (Grid(
                    columns: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                    rows: [GridSize.Auto],
                    ComboBox(
                        limitOpts.Select(o => o.Label).ToArray(),
                        selectedIndex: limitIdx,
                        onSelectedIndexChanged: idx =>
                        {
                            if (idx < 0 || idx >= limitOpts.Count || idx == limitIdx || isBusy) return;
                            var newMins = limitOpts[idx].Minutes;
                            var prev = CloneOverview(current);
                            var next = CloneOverview(current);
                            var target = next.AppLimits.FirstOrDefault(x =>
                                x.ExeName.Equals(exeName, StringComparison.OrdinalIgnoreCase));
                            if (target is null) return;
                            target.MinutesPerDay = newMins;
                            target.LimitText = FormatMinutesDuration(newMins);
                            onSave(prev, next, $"已调整 {item.DisplayName} 每日限额", true);
                        })
                        .Width(112)
                        .IsEnabled(!isBusy)
                        .AutomationName($"调整 {item.DisplayName} 每日限额时长")
                        .Grid(column: 0),
                    Empty().Grid(column: 1),
                    HStack(8,
                        ToggleSwitch(item.Enabled, enabled =>
                            {
                                if (enabled == item.Enabled || isBusy) return;
                                var prev = CloneOverview(current);
                                var next = CloneOverview(current);
                                var target = next.AppLimits.FirstOrDefault(x =>
                                    x.ExeName.Equals(exeName, StringComparison.OrdinalIgnoreCase));
                                if (target is null) return;
                                target.Enabled = enabled;
                                onSave(prev, next, enabled ? $"已启用 {item.DisplayName} 限额" : $"已暂停 {item.DisplayName} 限额", false);
                            },
                            onContent: "",
                            offContent: "")
                            .MinWidth(0)
                            .Width(42)
                            .VAlign(VerticalAlignment.Center)
                            .IsEnabled(!isBusy)
                            .AutomationName($"启停 {item.DisplayName} 每日限额"),
                        Button(
                            FluentSystemIcons.Glyph(FluentSystemIcons.Delete, size: 16, foreground: Theme.SecondaryText),
                            () => onDeleteLimit(item))
                            .SubtleButton()
                            .Size(32, 32)
                            .Padding(0)
                            .IsEnabled(!isBusy)
                            .ToolTip("删除限额")
                            .AutomationName($"删除 {item.DisplayName} 限额")
                    ).VAlign(VerticalAlignment.Center).Grid(column: 2)) with
                {
                    ColumnSpacing = 8
                });

                var rowBody = (Grid(
                    columns: [GridSize.Px(34), GridSize.Star()],
                    rows: [GridSize.Auto],
                    iconPart.VAlign(VerticalAlignment.Top).Margin(0, 2, 0, 0).Grid(column: 0),
                    VStack(6,
                        HStack(8,
                            namePart,
                            BuildLimitStatusBadge(item)
                        ).VAlign(VerticalAlignment.Center),
                        Caption(usageDesc)
                            .Set(SetTabularNumerals)
                            .Foreground(Theme.SecondaryText),
                        progressBar,
                        controlBar.Margin(0, 2, 0, 0)
                    ).Grid(column: 1)) with
                {
                    ColumnSpacing = 12
                })
                .Padding(0, 10, 0, 10)
                .Opacity(item.Enabled ? 1.0 : 0.68)
                .WithKey($"lim-row-{exeName.ToLowerInvariant()}");

                limitRows.Add(rowBody);
            }

            items.Add(VStack(0, limitRows.ToArray()));
        }

        return UsageCharts.SwissCard(VStack(12, items.ToArray()))
            .HAlign(HorizontalAlignment.Stretch);
    }

    // ── 右栏下卡：待送达提醒 + 最近的提醒时间线（改用 SegmentedSwitch 彻底消除残色 bug） ──

    private static Element BuildRecentHistoryCard(
        NotificationsOverviewDto current,
        string activeFilter,
        Action<string> onSelectFilter,
        int visibleCount,
        Action onLoadMore,
        bool confirmClear,
        Action<bool> setConfirmClear,
        bool isBusy,
        Action onConfirmClear)
    {
        var items = new List<Element>();

        var clearAction = confirmClear
            ? Button("取消", () => setConfirmClear(false))
                .SubtleButton()
                .Height(28)
                .Padding(10, 0, 10, 0)
                .AutomationName("取消清空通知历史")
                .WithKey("hist-clear-cancel")
            : Button("清空", () => setConfirmClear(true))
                .SubtleButton()
                .Height(28)
                .Padding(10, 0, 10, 0)
                .IsEnabled(!isBusy && current.TotalNotificationCount > 0)
                .ToolTip("清空本地通知历史")
                .AutomationName("清空本地通知历史")
                .WithKey("hist-clear-open");

        items.Add(UsageCharts.SwissSectionHeader(
            title: "最近的提醒",
            subtitle: current.TotalNotificationCount > 0
                ? $"今日 {current.TodayNotificationCount} 条 · 仅存本机"
                : "仅存本机，最多保留最近 500 条",
            trailing: clearAction));

        // 正在推迟或稍后提醒的队列提示
        if (current.Queued.Count > 0)
        {
            var qItems = current.Queued.Select(q =>
                HStack(8,
                    FluentSystemIcons.Glyph(IconForNotificationKind(q.Kind), size: 13, foreground: Theme.SystemCaution),
                    Caption($"{q.Label} · {(q.State == "snoozed" ? "稍后提醒" : "免打扰推迟")}")
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .Foreground(Theme.PrimaryText)
                ).WithKey($"q-{q.State}-{q.Kind}-{q.DueTs}")).ToArray();

            items.Add(
                Border(VStack(4, qItems))
                    .Background(Theme.SystemCautionBackground)
                    .CornerRadius(4)
                    .Padding(12, 8, 12, 8));
        }

        if (confirmClear)
        {
            items.Add(BuildClearHistoryConfirmPanel(
                current.TotalNotificationCount,
                isBusy,
                onCancel: () => setConfirmClear(false),
                onConfirm: onConfirmClear));
        }

        // 零闪烁、零颜色残留分段切换器（彻底根除 AccentButton / SubtleButton 动态切态残色 bug）
        var activeFilterIdx = Math.Max(0, Array.FindIndex(
            HistoryFilters,
            f => activeFilter.Equals(f.Key, StringComparison.Ordinal)));

        items.Add(
            UsageCharts.SegmentedSwitch(
                HistoryFilterLabels,
                activeFilterIdx,
                idx =>
                {
                    if (idx >= 0 && idx < HistoryFilters.Length)
                    {
                        onSelectFilter(HistoryFilters[idx].Key);
                    }
                },
                keyPrefix: "notif-hf")
                .HAlign(HorizontalAlignment.Left));

        var filtered = activeFilter == "all"
            ? current.History
            : current.History.Where(h => h.Category.Equals(activeFilter, StringComparison.Ordinal)).ToList();

        if (filtered.Count == 0)
        {
            items.Add(
                Caption(current.History.Count == 0
                    ? "暂无通知记录。提醒触发后将按时间倒序展示在这里。"
                    : "该分类下暂无记录，可切换为「全部」查看。")
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(Theme.SecondaryText)
                    .Margin(0, 8, 0, 8));
        }
        else
        {
            var take = Math.Min(visibleCount, filtered.Count);
            var rows = new List<Element>(take * 2);

            for (var i = 0; i < take; i++)
            {
                if (i > 0)
                {
                    rows.Add(Border(Empty()).Height(1).Background(Theme.DividerStroke).WithKey($"hd-{i}"));
                }

                var entry = filtered[i];
                var bodyClean = string.Join(" · ",
                    entry.Body.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

                var iconBadge = Border(
                    FluentSystemIcons.Glyph(
                        IconForNotificationKind(entry.Kind),
                        size: 16,
                        foreground: IconColorForCategory(entry.Category))
                )
                .Size(32, 32)
                .CornerRadius(4)
                .Background(Theme.SubtleFill)
                .VAlign(VerticalAlignment.Top)
                .Margin(0, 2, 0, 0)
                .Grid(column: 0);

                var row = (Grid(
                    columns: [GridSize.Px(32), GridSize.Star(), GridSize.Auto],
                    rows: [GridSize.Auto],
                    iconBadge,
                    VStack(2,
                        BodyStrong(entry.Title)
                            .TextTrimming(TextTrimming.CharacterEllipsis)
                            .Foreground(Theme.PrimaryText),
                        !string.IsNullOrWhiteSpace(bodyClean)
                            ? Caption(bodyClean)
                                .TextWrapping(TextWrapping.WrapWholeWords)
                                .Foreground(Theme.SecondaryText)
                            : Empty()
                    ).Grid(column: 1),
                    Caption(entry.TimeLabel)
                        .Set(SetTabularNumerals)
                        .Foreground(Theme.TertiaryText)
                        .VAlign(VerticalAlignment.Top)
                        .Margin(0, 2, 0, 0)
                        .Grid(column: 2)) with
                {
                    ColumnSpacing = 12
                })
                .Padding(0, 10, 0, 10)
                .WithKey($"hrow-{entry.Ts}-{entry.Kind}-{i}");

                rows.Add(row);
            }

            items.Add(VStack(0, rows.ToArray()));

            var remaining = filtered.Count - take;
            if (remaining > 0)
            {
                items.Add(
                    Button($"展开更多（还有 {remaining} 条）", onLoadMore)
                        .SubtleButton()
                        .HAlign(HorizontalAlignment.Center)
                        .AutomationName($"展开更多通知记录，还有 {remaining} 条"));
            }
        }

        return UsageCharts.SwissCard(VStack(12, items.ToArray()))
            .HAlign(HorizontalAlignment.Stretch);
    }

    // ── 通用 Fluent 2 规则卡片（原生 Expander 与单行 SettingsCard，20px 单色图标 + 4px 间距网格） ──

    private static Element GroupTitle(string title, bool firstGroup = false) =>
        BodyStrong(title)
            .SemiBold()
            .Foreground(Theme.PrimaryText)
            .HeadingLevel(AutomationHeadingLevel.Level2)
            .Margin(0, firstGroup ? 0 : 20, 0, 8);

    private static Element BuildExpandableRuleCard(
        string ruleKey,
        string iconGlyph,
        string title,
        string description,
        bool isOn,
        bool isExpanded,
        Action<bool> onExpandedChanged,
        bool isBusy,
        Action<bool> onToggle,
        Element[] subRows)
    {
        var iconView = FluentSystemIcons.Glyph(
                iconGlyph,
                filled: isOn,
                size: 20,
                foreground: isOn ? Theme.AccentText : Theme.SecondaryText)
            .HAlign(HorizontalAlignment.Center)
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 0);

        var headerContent = (Grid(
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
            )
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 1),
            ToggleSwitch(
                isOn: isOn,
                onIsOnChanged: next =>
                {
                    if (next != isOn && !isBusy) onToggle(next);
                },
                onContent: "",
                offContent: "")
                .MinWidth(0)
                .Width(42)
                .IsEnabled(!isBusy)
                .AutomationName(title)
                .Margin(0, 0, 4, 0)
                .HAlign(HorizontalAlignment.Right)
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 2)
        ) with
        {
            ColumnSpacing = 16
        })
        .Padding(0, 12, 0, 12)
        .HAlign(HorizontalAlignment.Stretch);

        var parts = new List<Element>(subRows.Length * 2);
        for (var i = 0; i < subRows.Length; i++)
        {
            if (i > 0)
            {
                parts.Add(Border(Empty()).Height(1).Background(Theme.DividerStroke));
            }
            parts.Add(subRows[i]);
        }

        return Expander(
                string.Empty,
                VStack(0, parts.ToArray()).HAlign(HorizontalAlignment.Stretch),
                isExpanded: isExpanded,
                onIsExpandedChanged: onExpandedChanged)
            .HeaderContent(headerContent)
            .HorizontalContentAlignment(HorizontalAlignment.Stretch)
            .HAlign(HorizontalAlignment.Stretch)
            .Padding(0)
            .CornerRadius(8)
            .WithKey($"rule-exp-{ruleKey}");
    }

    private static Element BuildRuleCard(
        string iconGlyph,
        string title,
        string description,
        bool isOn,
        bool isBusy,
        Action<bool> onToggle)
    {
        var iconView = FluentSystemIcons.Glyph(
                iconGlyph,
                filled: isOn,
                size: 20,
                foreground: isOn ? Theme.AccentText : Theme.SecondaryText)
            .HAlign(HorizontalAlignment.Center)
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 0);

        var headerRow = (Grid(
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
            )
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 1),
            ToggleSwitch(
                isOn: isOn,
                onIsOnChanged: next =>
                {
                    if (next != isOn && !isBusy) onToggle(next);
                },
                onContent: "",
                offContent: "")
                .MinWidth(0)
                .Width(42)
                .IsEnabled(!isBusy)
                .AutomationName(title)
                .HAlign(HorizontalAlignment.Right)
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 2)
        ) with
        {
            ColumnSpacing = 16
        })
        .MinHeight(64)
        .Padding(16, 12, 16, 12)
        .HAlign(HorizontalAlignment.Stretch);

        return Border(headerRow)
            .CornerRadius(8)
            .Background(UsageCharts.CardBackground)
            .WithBorder(UsageCharts.CardStroke, 1)
            .HAlign(HorizontalAlignment.Stretch)
            .Set(b => b.BackgroundSizing = BackgroundSizing.InnerBorderEdge);
    }

    private static Element BuildControlRuleCard(
        string iconGlyph,
        string title,
        string description,
        Element trailing)
    {
        var iconView = FluentSystemIcons.Glyph(
                iconGlyph,
                filled: false,
                size: 20,
                foreground: Theme.SecondaryText)
            .HAlign(HorizontalAlignment.Center)
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 0);

        var row = (Grid(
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
            )
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 1),
            trailing
                .HAlign(HorizontalAlignment.Right)
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 2)
        ) with
        {
            ColumnSpacing = 16
        })
        .MinHeight(64)
        .Padding(16, 12, 16, 12)
        .HAlign(HorizontalAlignment.Stretch);

        return Border(row)
            .CornerRadius(8)
            .Background(UsageCharts.CardBackground)
            .WithBorder(UsageCharts.CardStroke, 1)
            .HAlign(HorizontalAlignment.Stretch)
            .Set(b => b.BackgroundSizing = BackgroundSizing.InnerBorderEdge);
    }

    private static Element SubSettingRow(string title, string description, Element trailing) =>
        (Grid(
            columns: [GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            VStack(2,
                Body(title).Foreground(Theme.PrimaryText),
                Caption(description)
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(Theme.SecondaryText)
            )
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 0),
            trailing
                .HAlign(HorizontalAlignment.Right)
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 1)
        ) with
        {
            ColumnSpacing = 12
        })
        .Padding(56, 12, 16, 12)
        .HAlign(HorizontalAlignment.Stretch);

    private static Element BuildLimitStatusBadge(AppLimitItemDto item)
    {
        if (!item.Enabled) return PillTag("已停用", Theme.SecondaryText, Theme.SubtleFill);
        if (item.ExcludedByFilter) return PillTag("已排除", Theme.SystemCaution, Theme.SystemCautionBackground);
        if (item.Reached100) return PillTag("已达上限", UsageCharts.SystemCritical, Theme.SystemCriticalBackground);
        if (item.Reached80) return PillTag("接近上限", Theme.SystemCaution, Theme.SystemCautionBackground);
        return PillTag("监控中", Theme.SecondaryText, Theme.SubtleFill);
    }

    private static Element BuildLimitProgressBar(AppLimitItemDto item)
    {
        var clamped = Math.Clamp(item.Ratio, 0.0, 1.0);
        var fillBrush = !item.Enabled
            ? Theme.TertiaryText
            : item.Reached100
                ? UsageCharts.SystemCritical
                : item.Reached80
                    ? Theme.SystemCaution
                    : Theme.Accent;

        Element trackContent = clamped <= 0.001
            ? Empty()
            : clamped >= 0.999
                ? Border(Empty()).Height(4).CornerRadius(2).Background(fillBrush).HAlign(HorizontalAlignment.Stretch)
                : Grid(
                    columns: [GridSize.Star(Math.Max(0.02, clamped)), GridSize.Star(Math.Max(0.001, 1.0 - Math.Max(0.02, clamped)))],
                    rows: [GridSize.Auto],
                    Border(Empty()).Height(4).CornerRadius(2).Background(fillBrush).HAlign(HorizontalAlignment.Stretch).Grid(column: 0),
                    Empty().Grid(column: 1));

        return Border(trackContent)
            .Height(4)
            .CornerRadius(2)
            .Background(UsageCharts.CardStroke)
            .HAlign(HorizontalAlignment.Stretch);
    }

    private static Element PillTag(string text, ThemeRef fg, ThemeRef bg) =>
        Border(Caption(text).FontSize(12).Foreground(fg))
            .Background(bg)
            .CornerRadius(4)
            .Padding(6, 1, 6, 1)
            .VAlign(VerticalAlignment.Center);

    private static Element BuildClearHistoryConfirmPanel(
        int totalCount,
        bool isBusy,
        Action onCancel,
        Action onConfirm)
    {
        return Border(
            VStack(8,
                Caption($"确认清空全部 {totalCount} 条通知历史？仅清理通知日志，不影响屏幕使用数据与提醒规则。")
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(Theme.PrimaryText),
                HStack(8,
                    Button("取消", onCancel).IsEnabled(!isBusy).AutomationName("取消清空通知历史"),
                    Button("确认清空", onConfirm).AccentButton().IsEnabled(!isBusy).AutomationName("确认清空全部通知历史")
                ).HAlign(HorizontalAlignment.Right)
            )
        )
        .Padding(12)
        .CornerRadius(4)
        .Background(Theme.SystemCautionBackground)
        .WithBorder(UsageCharts.CardStroke, 1);
    }

    private static string IconForNotificationKind(string kind) => kind switch
    {
        "sedentary" => FluentSystemIcons.DrinkCoffee,
        "eye" => FluentSystemIcons.Eye,
        "late_night" => FluentSystemIcons.WeatherMoon,
        "app_limit" => FluentSystemIcons.Apps,
        "morning" => FluentSystemIcons.WeatherSunny,
        "wrapup" => FluentSystemIcons.LockClosed,
        "welcome" => FluentSystemIcons.Calendar,
        "achievement" or "milestone" => FluentSystemIcons.Trophy,
        _ => FluentSystemIcons.Alert
    };

    private static ThemeRef IconColorForCategory(string category) => category switch
    {
        "health" => Theme.AccentText,
        "app_limit" => Theme.SystemCaution,
        "milestone" => Theme.AccentText,
        _ => Theme.SecondaryText
    };

    private static void SetTabularNumerals(TextBlock tb) =>
        Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);

    private static List<MinutesOption> BuildMinutesOptions(uint[] presets, uint current, uint defaultMinutes)
    {
        var list = new List<MinutesOption>(presets.Length + 1);
        foreach (var m in presets)
        {
            list.Add(new MinutesOption(m, m == defaultMinutes ? $"{m} 分钟（默认）" : $"{m} 分钟"));
        }
        if (current > 0 && !list.Any(o => o.Minutes == current))
        {
            list.Add(new MinutesOption(current, $"{current} 分钟"));
            list.Sort((a, b) => a.Minutes.CompareTo(b.Minutes));
        }
        return list;
    }

    private static List<MinutesOption> BuildAppLimitDurationOptions(uint current)
    {
        var list = new List<MinutesOption>(PresetAppLimitMinutes.Length + 1);
        foreach (var m in PresetAppLimitMinutes)
        {
            list.Add(new MinutesOption(m, FormatMinutesDuration(m)));
        }
        if (current > 0 && !list.Any(o => o.Minutes == current))
        {
            list.Add(new MinutesOption(current, FormatMinutesDuration(current)));
            list.Sort((a, b) => a.Minutes.CompareTo(b.Minutes));
        }
        return list;
    }

    private static string[] BuildHalfHourDayTimes()
    {
        var arr = new string[48];
        for (var i = 0; i < 48; i++)
        {
            arr[i] = $"{i / 2:D2}:{(i % 2) * 30:D2}";
        }
        return arr;
    }

    private static List<TimeOption> BuildTimeOptions(string[] presets, string current, string defaultTime)
    {
        var list = new List<TimeOption>(presets.Length + 1);
        foreach (var t in presets)
        {
            list.Add(new TimeOption(t, t.Equals(defaultTime, StringComparison.Ordinal) ? $"{t}（默认）" : t));
        }
        if (!string.IsNullOrWhiteSpace(current)
            && !list.Any(o => o.Value.Equals(current, StringComparison.Ordinal)))
        {
            list.Add(new TimeOption(current, current));
        }
        return list;
    }

    private static string FormatMinutesDuration(uint minutes)
    {
        if (minutes < 60) return $"{minutes} 分钟";
        var h = minutes / 60;
        var m = minutes % 60;
        return m == 0 ? $"{h} 小时" : $"{h} 小时 {m} 分";
    }

    private static string NormalizeExeInput(string raw)
    {
        var trimmed = (raw ?? string.Empty).Trim().Trim('"');
        if (string.IsNullOrEmpty(trimmed)) return string.Empty;
        if (trimmed.Contains('\\') || trimmed.Contains('/'))
        {
            trimmed = Path.GetFileName(trimmed).Trim();
        }
        return trimmed;
    }

    private static string StripExeSuffix(string exe) =>
        exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe[..^4] : exe;

    private static NotificationsSaveRequestDto BuildSaveRequest(NotificationsOverviewDto dto) =>
        new()
        {
            Sedentary = new SedentaryConfigDto
            {
                Enabled = dto.Sedentary.Enabled,
                Minutes = dto.Sedentary.Minutes,
                BreakMinutes = dto.Sedentary.BreakMinutes,
            },
            Eye = new EyeCareConfigDto
            {
                Enabled = dto.Eye.Enabled,
                IntervalMinutes = dto.Eye.IntervalMinutes,
                LookAwaySecs = dto.Eye.LookAwaySecs,
            },
            LateNight = new LateNightConfigDto
            {
                Enabled = dto.LateNight.Enabled,
                After = dto.LateNight.After,
            },
            AppLimits = dto.AppLimits
                .Select(l => new AppLimitConfigInputDto
                {
                    ExeName = l.ExeName,
                    MinutesPerDay = l.MinutesPerDay,
                    Enabled = l.Enabled,
                })
                .ToList(),
            Dnd = new DndConfigDto
            {
                WhenFullscreen = dto.Dnd.WhenFullscreen,
                FollowFocusAssist = dto.Dnd.FollowFocusAssist,
                QuietHours = dto.Dnd.QuietHours,
                QuietStart = dto.Dnd.QuietStart,
                QuietEnd = dto.Dnd.QuietEnd,
                MaxDeferMinutes = dto.Dnd.MaxDeferMinutes,
            },
            Rituals = new RitualsConfigDto
            {
                Morning = dto.Rituals.Morning,
                WrapUp = dto.Rituals.WrapUp,
                WrapUpAfter = dto.Rituals.WrapUpAfter,
                WeeklyReport = dto.Rituals.WeeklyReport,
                Milestones = dto.Rituals.Milestones,
                RecapMissedWrapUp = dto.Rituals.RecapMissedWrapUp,
            },
        };

    private static NotificationsOverviewDto CloneOverview(NotificationsOverviewDto src) =>
        new()
        {
            Sedentary = new SedentaryConfigDto
            {
                Enabled = src.Sedentary.Enabled,
                Minutes = src.Sedentary.Minutes,
                BreakMinutes = src.Sedentary.BreakMinutes,
            },
            Eye = new EyeCareConfigDto
            {
                Enabled = src.Eye.Enabled,
                IntervalMinutes = src.Eye.IntervalMinutes,
                LookAwaySecs = src.Eye.LookAwaySecs,
            },
            LateNight = new LateNightConfigDto
            {
                Enabled = src.LateNight.Enabled,
                After = src.LateNight.After,
            },
            AppLimits = src.AppLimits
                .Select(l => new AppLimitItemDto
                {
                    ExeName = l.ExeName,
                    DisplayName = l.DisplayName,
                    AppId = l.AppId,
                    IconPath = l.IconPath,
                    ColorIndex = l.ColorIndex,
                    MinutesPerDay = l.MinutesPerDay,
                    LimitText = l.LimitText,
                    Enabled = l.Enabled,
                    ExcludedByFilter = l.ExcludedByFilter,
                    UsedSecs = l.UsedSecs,
                    UsedText = l.UsedText,
                    Ratio = l.Ratio,
                    Percent = l.Percent,
                    Reached80 = l.Reached80,
                    Reached100 = l.Reached100,
                })
                .ToList(),
            Dnd = new DndConfigDto
            {
                WhenFullscreen = src.Dnd.WhenFullscreen,
                FollowFocusAssist = src.Dnd.FollowFocusAssist,
                QuietHours = src.Dnd.QuietHours,
                QuietStart = src.Dnd.QuietStart,
                QuietEnd = src.Dnd.QuietEnd,
                MaxDeferMinutes = src.Dnd.MaxDeferMinutes,
            },
            Rituals = new RitualsConfigDto
            {
                Morning = src.Rituals.Morning,
                WrapUp = src.Rituals.WrapUp,
                WrapUpAfter = src.Rituals.WrapUpAfter,
                WeeklyReport = src.Rituals.WeeklyReport,
                Milestones = src.Rituals.Milestones,
                RecapMissedWrapUp = src.Rituals.RecapMissedWrapUp,
            },
            InQuietHours = src.InQuietHours,
            DayStartLabel = src.DayStartLabel,
            TodayNotificationCount = src.TodayNotificationCount,
            TotalNotificationCount = src.TotalNotificationCount,
            Queued = src.Queued
                .Select(q => new QueuedReminderDto
                {
                    State = q.State,
                    Kind = q.Kind,
                    Label = q.Label,
                    Detail = q.Detail,
                    DueTs = q.DueTs,
                })
                .ToList(),
            History = src.History
                .Select(h => new NotificationLogItemDto
                {
                    Ts = h.Ts,
                    Kind = h.Kind,
                    Category = h.Category,
                    KindLabel = h.KindLabel,
                    Title = h.Title,
                    Body = h.Body,
                    TimeLabel = h.TimeLabel,
                    IsToday = h.IsToday,
                })
                .ToList(),
            KnownApps = src.KnownApps
                .Select(k => new KnownAppDto
                {
                    AppId = k.AppId,
                    Name = k.Name,
                    ExeName = k.ExeName,
                    Category = k.Category,
                    IconPath = k.IconPath,
                    Excluded = k.Excluded,
                })
                .ToList(),
            Daemon = new DaemonStatusDto
            {
                Running = src.Daemon.Running,
                Pid = src.Daemon.Pid,
                Paused = src.Daemon.Paused,
                PausedUntil = src.Daemon.PausedUntil,
                PauseStatusText = src.Daemon.PauseStatusText,
                LastFlush = src.Daemon.LastFlush,
                LastFlushLabel = src.Daemon.LastFlushLabel,
                Version = src.Daemon.Version,
            },
        };
}
