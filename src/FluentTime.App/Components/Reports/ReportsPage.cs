using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices.WindowsRuntime;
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
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Pickers;
using FluentTime.App.Components.Charts;
using FluentTime.App.Components.Common;
using FluentTime.App.Interop;
using FluentTime.App.Localization;
using FluentTime.App.Navigation;
using FluentTime.App.Platform;
using FluentTime.App.Styling;
using static Microsoft.UI.Reactor.Factories;

namespace FluentTime.App.Components.Reports;

internal sealed record ReportsPageProps(
    int DataVersion,
    bool IsDark,
    string Kind,
    string? Anchor,
    Action<long, string, string?> OnOpenAppDetail,
    Action<string> OnOpenDay,
    bool IsActive = true,
    int RouteNonce = 0,
    int RefreshEpoch = 0,
    Action<AppRoute.Reports>? OnLiveStateChanged = null,
    Action<Action?>? OnRegisterScrollSaver = null);

internal sealed class ReportsPage : ResponsiveComponent<ReportsPageProps>
{
    private (int DataVersion, bool IsDark, string Kind, string? Anchor, int RouteNonce, int RefreshEpoch, AppLocale Locale) _lastRendered;
    private volatile bool _isActive = true;

    protected override bool ShouldUpdate(ReportsPageProps? oldProps, ReportsPageProps? newProps)
    {
        _isActive = newProps?.IsActive ?? false;
        if (newProps is null || !newProps.IsActive) return false;
        return _lastRendered != (newProps.DataVersion, newProps.IsDark, newProps.Kind, newProps.Anchor, newProps.RouteNonce, newProps.RefreshEpoch, L10n.Locale);
    }
    private readonly record struct ReportRouteKey(string Kind, string Anchor);
    private readonly record struct SavedReportState(string Kind, string? Anchor);

    private static readonly Dictionary<ReportRouteKey, double> ScrollOffsetCache = new();
    private static readonly Dictionary<ReportRouteKey, SavedReportState> ReturnSnapshotCache = new();

    private static string[] GetReportKindLabels() =>
        [L10n.T("周报"), L10n.T("月报"), L10n.T("年度总结")];

    internal static void ClearReturnSnapshots()
    {
        ReturnSnapshotCache.Clear();
        ScrollOffsetCache.Clear();
    }

    private static ReportRouteKey MakeCacheKey(string kind, string? anchor) =>
        new(kind, anchor ?? string.Empty);

    private static void SaveScrollOffset(ReportRouteKey key, double offset)
    {
        if (ScrollOffsetCache.Count >= 32 && !ScrollOffsetCache.ContainsKey(key))
        {
            ScrollOffsetCache.Clear();
        }
        ScrollOffsetCache[key] = Math.Max(0.0, offset);
    }

    private static void SaveReturnSnapshot(ReportRouteKey key, SavedReportState state)
    {
        if (ReturnSnapshotCache.Count >= 16 && !ReturnSnapshotCache.ContainsKey(key))
        {
            ReturnSnapshotCache.Clear();
        }
        ReturnSnapshotCache[key] = state;
    }

    private static bool TryConsumeReturnSnapshot(ReportRouteKey key, out SavedReportState state)
    {
        if (ReturnSnapshotCache.TryGetValue(key, out state))
        {
            ReturnSnapshotCache.Remove(key);
            return true;
        }
        return false;
    }

    public override Element Render()
    {
        _isActive = Props.IsActive;
        _lastRendered = (Props.DataVersion, Props.IsDark, Props.Kind, Props.Anchor, Props.RouteNonce, Props.RefreshEpoch, L10n.Locale);

        var routeKey = new ReportRouteKey(NormalizeKind(Props.Kind), Props.Anchor ?? string.Empty);
        var restoredStateRef = UseRef<SavedReportState?>(null);
        var restoredCheckedRef = UseRef(false);
        if (!restoredCheckedRef.Current)
        {
            restoredCheckedRef.Current = true;
            if (TryConsumeReturnSnapshot(routeKey, out var saved))
            {
                restoredStateRef.Current = saved;
            }
        }

        var initialKind = restoredStateRef.Current?.Kind ?? routeKey.Kind;
        var initialAnchor = restoredStateRef.Current is { } restored ? restored.Anchor : Props.Anchor;

        var cachedReport = PageDataCache.TryGetReport(initialKind, initialAnchor, out var cacheFresh);

        // 所有 Hooks 严格位于顶部无条件调用
        var (kind, setKind) = UseState(initialKind);
        var (anchor, setAnchor) = UseState(initialAnchor);
        var (report, setReport) = UseState<ReportOverviewDto?>(cachedReport, threadSafe: true);
        var (loading, setLoading) = UseState(cachedReport is null, threadSafe: true);
        var (errorText, setErrorText) = UseState<string?>(null, threadSafe: true);
        var (maskPrivacy, setMaskPrivacy) = UseState(false);
        var (exporting, setExporting) = UseState(false, threadSafe: true);
        var (exportNotice, setExportNotice) = UseState<string?>(null, threadSafe: true);
        var (refreshTick, setRefreshTick) = UseState(0);
        var (scrollRestoreSeq, setScrollRestoreSeq) = UseState(0);

        var lastPropKindRef = UseRef(Props.Kind);
        var lastPropAnchorRef = UseRef(Props.Anchor);
        var lastRouteNonceRef = UseRef(Props.RouteNonce);
        var hasLoadedOnceRef = UseRef(false);
        var initialCacheFreshRef = UseRef(cachedReport is not null && cacheFresh);
        var loadedRequestRef = UseRef<(string Kind, string? Anchor)?>(
            cachedReport is not null ? (initialKind, initialAnchor) : null);
        var loadedDataVersionRef = UseRef(Props.DataVersion);
        var scrollViewerRef = UseRef<ScrollViewer?>(null);
        var initialKey = MakeCacheKey(initialKind, initialAnchor);
        var currentViewKeyRef = UseRef(initialKey);
        var pendingRestoreRef = UseRef<(ReportRouteKey Key, double Offset)?>(
            ScrollOffsetCache.TryGetValue(initialKey, out var cachedOffset) && cachedOffset > 0.5
                ? (initialKey, cachedOffset)
                : null);
        var dataLoadedRef = UseRef(false);
        var reportReadyRef = UseRef(false);
        var cardRef = UseRef<Border?>(null);
        var cardActionsRef = UseRef<Border?>(null);
        var exportBusyRef = UseRef(false);
        var mountedRef = UseRef(true);

        var isWide = UseBreakpoint(PageChrome.WideBreakpoint);
        var isMedium = UseBreakpoint(PageChrome.MediumBreakpoint);

        currentViewKeyRef.Current = MakeCacheKey(kind, anchor);
        dataLoadedRef.Current = report is not null;
        if (Props.IsActive)
        {
            Props.OnLiveStateChanged?.Invoke(new AppRoute.Reports(kind, anchor));
        }

        UseEffect(() =>
        {
            mountedRef.Current = true;
            void SaveCurrentScroll()
            {
                if (scrollViewerRef.Current is { } sv)
                {
                    SaveScrollOffset(currentViewKeyRef.Current, sv.VerticalOffset);
                }
            }
            Props.OnRegisterScrollSaver?.Invoke(SaveCurrentScroll);
            return () =>
            {
                mountedRef.Current = false;
                Props.OnRegisterScrollSaver?.Invoke(null);
            };
        });

        // 外部路由状态变化时同步本地 kind / anchor（支持保活页二次返回恢复状态与滚动偏移）
        UseEffect(() =>
        {
            var routeForced = Props.RouteNonce != lastRouteNonceRef.Current;
            if (routeForced)
            {
                lastRouteNonceRef.Current = Props.RouteNonce;
            }

            var nextKind = kind;
            var nextAnchor = anchor;

            if (routeForced || !string.Equals(Props.Kind, lastPropKindRef.Current, StringComparison.Ordinal))
            {
                lastPropKindRef.Current = Props.Kind;
                nextKind = NormalizeKind(Props.Kind);
                if (!string.Equals(nextKind, kind, StringComparison.Ordinal))
                {
                    setKind(nextKind);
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

            if (routeForced)
            {
                if (loadedRequestRef.Current is not { } loaded
                    || !string.Equals(loaded.Kind, nextKind, StringComparison.Ordinal)
                    || !string.Equals(loaded.Anchor, nextAnchor, StringComparison.Ordinal))
                {
                    var cachedTarget = PageDataCache.TryGetReport(nextKind, nextAnchor);
                    if (cachedTarget is not null)
                    {
                        loadedRequestRef.Current = (nextKind, nextAnchor);
                        setReport(cachedTarget);
                        setLoading(false);
                    }
                }

                var targetKey = MakeCacheKey(nextKind, nextAnchor);
                var targetOffset = ScrollOffsetCache.TryGetValue(targetKey, out var savedOffset) ? savedOffset : 0.0;
                pendingRestoreRef.Current = (targetKey, targetOffset);
                setScrollRestoreSeq(scrollRestoreSeq + 1);
            }
        }, Props.Kind, Props.Anchor ?? string.Empty, Props.RouteNonce);

        UseEffect(() =>
        {
            var isFirstEffect = !hasLoadedOnceRef.Current;
            hasLoadedOnceRef.Current = true;
            if (isFirstEffect && initialCacheFreshRef.Current && report is not null)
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

            if (report is null)
            {
                setLoading(true);
            }

            var reqKind = kind;
            var reqAnchor = anchor;
            var reqDataVersion = Props.DataVersion;

            _ = Task.Run(async () =>
            {
                try
                {
                    var res = await CoreBridge.GetReportAsync(reqKind, reqAnchor, cts.Token).ConfigureAwait(false);
                    if (disposed || cts.IsCancellationRequested) return;

                    Dispatch(() =>
                    {
                        if (res.IsOk && res.Data is not null)
                        {
                            loadedRequestRef.Current = (reqKind, reqAnchor);
                            loadedDataVersionRef.Current = reqDataVersion;
                            PageDataCache.SetReport(reqKind, reqAnchor, res.Data);
                            setReport(res.Data);
                            setErrorText(null);
                        }
                        else
                        {
                            loadedDataVersionRef.Current = reqDataVersion;
                            setErrorText(res.ErrorMessage ?? L10n.T("无法生成周期报告"));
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
                            loadedDataVersionRef.Current = reqDataVersion;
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
        }, kind, anchor ?? string.Empty, Props.DataVersion, Props.RefreshEpoch, refreshTick);

        var routeSynced = Props.RouteNonce == lastRouteNonceRef.Current;
        var reportMatchesCurrent = report is not null
            && loadedRequestRef.Current is { } loadedCur
            && string.Equals(loadedCur.Kind, kind, StringComparison.Ordinal)
            && string.Equals(loadedCur.Anchor ?? string.Empty, anchor ?? string.Empty, StringComparison.Ordinal);
        var reportReadyForScroll = routeSynced && reportMatchesCurrent && loadedDataVersionRef.Current == Props.DataVersion;
        reportReadyRef.Current = reportReadyForScroll;

        UseEffect(() =>
        {
            var cancelled = false;
            if (Props.IsActive
                && reportReadyForScroll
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

                if (dispatcher is not null) dispatcher.TryEnqueue(DispatcherQueuePriority.Low, ApplyScroll);
                else ApplyScroll();
            }

            return () => { cancelled = true; };
        }, Props.IsActive, reportReadyForScroll, scrollRestoreSeq, kind, anchor ?? string.Empty);

        var pageInset = PageChrome.PageInset(isWide, isMedium);
        var kindIndex = kind switch
        {
            "month" => 1,
            "year" => 2,
            _ => 0
        };

        void SwitchKind(int idx)
        {
            var next = idx switch
            {
                1 => "month",
                2 => "year",
                _ => "week"
            };
            if (!string.Equals(next, kind, StringComparison.Ordinal))
            {
                setKind(next);
                setAnchor(null);
            }
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var fallbackLatestEnd = LatestReportEndDate(kind, today);
        var isCurrentReportMatch = report is not null
            && loadedRequestRef.Current is { } loaded
            && string.Equals(loaded.Kind, kind, StringComparison.Ordinal)
            && string.Equals(loaded.Anchor ?? string.Empty, anchor ?? string.Empty, StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(report.LastDay);
        var effectiveLatestEnd = string.IsNullOrWhiteSpace(anchor)
            && isCurrentReportMatch
            && TryParseDayKey(report!.LastDay) is { } repLast
            && repLast <= fallbackLatestEnd
            ? repLast
            : fallbackLatestEnd;
        var selectedReportDate = TryParseDayKey(isCurrentReportMatch ? report!.LastDay : anchor) ?? effectiveLatestEnd;

        void StepPeriod(int direction)
        {
            var nextDate = kind switch
            {
                "month" => selectedReportDate.AddMonths(direction),
                "year" => selectedReportDate.AddYears(direction),
                _ => selectedReportDate.AddDays(direction * 7)
            };
            var nextAnchor = direction > 0
                ? (string.Equals(kind, "year", StringComparison.Ordinal)
                    ? (nextDate >= effectiveLatestEnd ? null : nextDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))
                    : PageChrome.NormalizePeriodAnchor(kind, nextDate, effectiveLatestEnd))
                : nextDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            setAnchor(nextAnchor);
        }

        Action<DateOnly>? selectDateHandler = string.Equals(kind, "year", StringComparison.Ordinal)
            ? null
            : picked => setAnchor(PageChrome.NormalizePeriodAnchor(kind, picked, effectiveLatestEnd));

        void GoLatest()
        {
            setAnchor(null);
        }

        void OpenAppDetail(long appId, string detailMode, string? detailAnchor)
        {
            if (scrollViewerRef.Current is { } sv)
            {
                SaveScrollOffset(MakeCacheKey(kind, anchor), sv.VerticalOffset);
            }
            SaveReturnSnapshot(routeKey, new SavedReportState(kind, anchor));
            Props.OnOpenAppDetail(appId, detailMode, detailAnchor);
        }

        void OpenDay(string dayKey)
        {
            if (scrollViewerRef.Current is { } sv)
            {
                SaveScrollOffset(MakeCacheKey(kind, anchor), sv.VerticalOffset);
            }
            SaveReturnSnapshot(routeKey, new SavedReportState(kind, anchor));
            Props.OnOpenDay(dayKey);
        }

        void RefreshNow() => setRefreshTick(refreshTick + 1);

        async Task ExportCardPngAsync()
        {
            if (exporting || exportBusyRef.Current || cardRef.Current is not UIElement targetEl) return;
            exportBusyRef.Current = true;

            try
            {
                // 离屏抓取位图前瞬时将卡片右上角操作组置为透明（零布局重排抖动），抓取完毕立即还原
                var actionsEl = cardActionsRef.Current;
                var prevOpacity = actionsEl?.Opacity ?? 1.0;
                if (actionsEl is not null)
                {
                    actionsEl.Opacity = 0.0;
                }

                RenderTargetBitmap rtb;
                byte[] pixels;
                try
                {
                    rtb = new RenderTargetBitmap();
                    await rtb.RenderAsync(targetEl);
                    var pixelBuf = await rtb.GetPixelsAsync();
                    pixels = pixelBuf.ToArray();
                }
                finally
                {
                    if (actionsEl is not null)
                    {
                        actionsEl.Opacity = prevOpacity;
                    }
                }

                if (mountedRef.Current)
                {
                    setExporting(true);
                    setExportNotice(null);
                }

                var picker = new FileSavePicker
                {
                    SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                    SuggestedFileName = BuildExportFileName(kind, report, maskPrivacy)
                };
                picker.FileTypeChoices.Add(L10n.T("PNG 图片"), [".png"]);

                if (SingleInstanceGuard.TryGetPrimaryHwnd(out var hwnd))
                {
                    WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                }

                var file = await picker.PickSaveFileAsync();
                if (file is null)
                {
                    return;
                }

                using var stream = await file.OpenAsync(Windows.Storage.FileAccessMode.ReadWrite);
                var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
                encoder.SetPixelData(
                    BitmapPixelFormat.Bgra8,
                    BitmapAlphaMode.Premultiplied,
                    (uint)rtb.PixelWidth,
                    (uint)rtb.PixelHeight,
                    96,
                    96,
                    pixels);
                await encoder.FlushAsync();

                if (mountedRef.Current)
                {
                    setExportNotice(L10n.F("报告长图已导出至：{0}", file.Path));
                }
            }
            catch (Exception ex)
            {
                if (mountedRef.Current)
                {
                    setExportNotice(L10n.F("导出图片失败：{0}", ex.Message));
                }
            }
            finally
            {
                exportBusyRef.Current = false;
                if (mountedRef.Current)
                {
                    setExporting(false);
                }
            }
        }

        var canGoNext = !string.IsNullOrWhiteSpace(anchor);
        var rangeLabel = ResolveToolbarRangeLabel(kind, anchor, report, loadedRequestRef.Current);

        // 顶部页头：与全站统计与洞察页面统一的单行无框 PeriodToolbar
        var headerSection = PageChrome.PageHeader(
            L10n.T("周期报告"),
            L10n.T("本地汇总周报、月报与年度回顾，支持一键隐私脱敏后导出分享"),
            trailing: PageChrome.PeriodToolbar(
                kind,
                kindIndex,
                rangeLabel,
                canGoNext,
                SwitchKind,
                StepPeriod,
                GoLatest,
                RefreshNow,
                keyPrefix: "rep-kind",
                refreshTooltip: L10n.T("刷新报告"),
                refreshAutomationName: L10n.T("刷新报告"),
                modeLabels: GetReportKindLabels(),
                backTodayLabelOverride: L10n.T("最近一期"),
                selectedDate: selectedReportDate,
                maxDate: effectiveLatestEnd,
                onSelectDate: selectDateHandler),
            isWide: isWide);
        var bodyChildren = new List<Element>();

        if (!string.IsNullOrWhiteSpace(errorText))
        {
            bodyChildren.Add(
                (InfoBar(L10n.T("生成报告失败"), errorText) with
                {
                    IsOpen = true,
                    IsClosable = true,
                    Severity = InfoBarSeverity.Warning,
                    ActionButtonContent = L10n.T("重试"),
                    OnActionButtonClick = RefreshNow,
                    OnClosed = () => setErrorText(null)
                })
                .WithKey("rep-err"));
        }

        if (!string.IsNullOrWhiteSpace(exportNotice))
        {
            bodyChildren.Add(
                (InfoBar(L10n.T("报告导出"), exportNotice) with
                {
                    IsOpen = true,
                    IsClosable = true,
                    Severity = InfoBarSeverity.Informational,
                    OnClosed = () => setExportNotice(null)
                })
                .WithKey("rep-export-notice"));
        }

        if (loading && report is null)
        {
            bodyChildren.Add(
                PageChrome.PageLoadingState(L10n.T("正在整理周期报告…"))
                    .WithKey("rep-loading"));
        }
        else if (report is not null)
        {
            if (report.Kind == "year" && !report.YearOpen && !report.HasData)
            {
                bodyChildren.Add(
                    UsageCharts.SwissCard(
                        VStack(12,
                            FluentSystemIcons.Glyph(FluentSystemIcons.Calendar, size: 28, foreground: Theme.AccentText)
                                .HAlign(HorizontalAlignment.Left),
                            BodyStrong(L10n.T("年度总结将于年末开放")).FontSize(16).Foreground(Theme.PrimaryText),
                            Body(L10n.T("当前年度尚在记录中，你可先查看每周与每月的周期报告。"))
                                .TextWrapping(TextWrapping.WrapWholeWords)
                                .Foreground(Theme.SecondaryText)
                        ))
                    .WithKey("rep-year-closed"));
            }
            else if (!report.HasData)
            {
                bodyChildren.Add(
                    UsageCharts.SwissCard(
                        VStack(12,
                            FluentSystemIcons.Glyph(FluentSystemIcons.DataBarVertical, size: 28, foreground: Theme.SecondaryText)
                                .HAlign(HorizontalAlignment.Left),
                            BodyStrong(L10n.T("该周期暂无使用记录")).FontSize(16).Foreground(Theme.PrimaryText),
                            Body(L10n.F("{0} 至 {1} 期间尚未记录到活跃屏幕时间，请切换其他周期查看。", report.FirstDay, report.LastDay))
                                .TextWrapping(TextWrapping.WrapWholeWords)
                                .Foreground(Theme.SecondaryText)
                        ))
                    .WithKey("rep-empty"));
            }
            else
            {
                bodyChildren.Add(RenderExportableReportCard(
                        report,
                        maskPrivacy,
                        exporting,
                        isWide,
                        isMedium,
                        cardRef,
                        cardActionsRef,
                        () => setMaskPrivacy(!maskPrivacy),
                        () => _ = ExportCardPngAsync(),
                        OpenAppDetail,
                        OpenDay)
                    .WithKey("rep-canvas-card"));
            }
        }

        return PageChrome.VerticalScroll(
            PageChrome.PageLayout(
                pageInset,
                headerSection,
                isReady: report is not null || !string.IsNullOrWhiteSpace(errorText),
                bodyChildren,
                skipEntrance: pendingRestoreRef.Current is { Offset: > 0.5 })
        )
        .ViewChanged(_ =>
        {
            if (!_isActive || !dataLoadedRef.Current || !reportReadyRef.Current || pendingRestoreRef.Current is not null) return;
            if (scrollViewerRef.Current is { } sv)
            {
                SaveScrollOffset(currentViewKeyRef.Current, sv.VerticalOffset);
            }
        })
        .Set(sv => scrollViewerRef.Current = sv);
    }

    private Element RenderExportableReportCard(
        ReportOverviewDto rep,
        bool maskPrivacy,
        bool exporting,
        bool isWide,
        bool isMedium,
        Ref<Border?> cardRef,
        Ref<Border?> cardActionsRef,
        Action onToggleMask,
        Action onExportPng,
        Action<long, string, string?> onOpenAppDetail,
        Action<string> onOpenDay)
    {
        // 1. 报告头部抬头（左侧周期元信息 + 右上角卡片级操作：分享脱敏 & 导出 PNG）
        var headerBadges = new List<Element>
        {
            Border(Caption($"{rep.FirstDay} – {rep.LastDay}").Set(SetTabularNumerals).Foreground(Theme.SecondaryText))
                .Background(Theme.SubtleFill)
                .WithBorder(UsageCharts.CardStroke, 1)
                .CornerRadius(4)
                .Padding(8, 2, 8, 2)
                .Flex(shrink: 0, minWidth: 0)
        };
        if (maskPrivacy)
        {
            headerBadges.Add(
                Border(
                    HStack(4,
                        FluentSystemIcons.Glyph(FluentSystemIcons.Shield, size: 12, foreground: Theme.AccentText),
                        Caption(L10n.T("已脱敏隐藏应用信息")).Foreground(Theme.AccentText)))
                    .Background(Theme.SubtleFill)
                    .WithBorder(UsageCharts.CardStroke, 1)
                    .CornerRadius(4)
                    .Padding(8, 2, 8, 2)
                    .Flex(shrink: 0, minWidth: 0));
        }
        if (UsageCharts.NeutralDeltaBadge(rep.DeltaText) is { } deltaBadge)
        {
            headerBadges.Add(deltaBadge.Flex(shrink: 0, minWidth: 0));
        }

        var reportHeaderInfo = VStack(8,
            HStack(8,
                FluentSystemIcons.Glyph(FluentSystemIcons.DataBarVerticalFilled, size: 20, foreground: Theme.AccentText),
                Subtitle(rep.Title).Foreground(Theme.PrimaryText)
            ).VAlign(VerticalAlignment.Center),
            (FlexRow(headerBadges.ToArray()) with { Wrap = FlexWrap.Wrap, ColumnGap = 8, RowGap = 8 })
                .HAlign(HorizontalAlignment.Stretch),
            !string.IsNullOrWhiteSpace(rep.SummaryLine)
                ? Body(maskPrivacy ? SanitizeSummaryLine(rep) : rep.SummaryLine)
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(Theme.SecondaryText)
                : Empty()
        );

        var privacyButton = PageChrome.GlyphTextButton(
                maskPrivacy ? FluentSystemIcons.EyeOff : FluentSystemIcons.Eye,
                maskPrivacy ? L10n.T("已开启脱敏") : L10n.T("分享脱敏"),
                onToggleMask,
                iconSize: 14,
                fontSize: 14,
                spacing: 6,
                filled: maskPrivacy)
            .SubtleButton()
            .MinHeight(32)
            .Padding(10, 4, 10, 4)
            .CornerRadius(4)
            .Background(maskPrivacy ? Theme.SubtleFill : FluentThemeResources.SubtleTransparent)
            .Foreground(maskPrivacy ? Theme.AccentText : Theme.PrimaryText)
            .WithBorder(maskPrivacy ? Theme.Accent : FluentThemeResources.SubtleTransparent, 1)
            .VAlign(VerticalAlignment.Center)
            .ToolTip(L10n.T("开启后隐藏所有真实应用名称与图标，安全截图或导出分享"))
            .AutomationName(maskPrivacy ? L10n.T("已开启分享脱敏，点击关闭") : L10n.T("分享脱敏（隐藏应用名与图标）"))
            .WithKey("rep-card-mask");

        var exportButton = PageChrome.GlyphTextButton(
                FluentSystemIcons.Share,
                exporting ? L10n.T("正在导出…") : L10n.T("导出 PNG"),
                onExportPng,
                iconSize: 14,
                fontSize: 14,
                spacing: 6)
            .AccentButton()
            .MinHeight(32)
            .Padding(12, 4, 12, 4)
            .VAlign(VerticalAlignment.Center)
            .IsEnabled(!exporting)
            .ToolTip(L10n.T("将当前报告卡片导出为 PNG 图片"))
            .AutomationName(L10n.T("导出当前报告为 PNG 图片"))
            .WithKey("rep-card-export");

        var cardActions = Border(
                HStack(6, privacyButton, exportButton)
                    .VAlign(VerticalAlignment.Center))
            .Set(b => cardActionsRef.Current = b)
            .OnUnmount(_ => cardActionsRef.Current = null);

        Element reportHeader = isMedium
            ? (Grid(
                columns: [GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto],
                reportHeaderInfo.Grid(column: 0),
                cardActions
                    .HAlign(HorizontalAlignment.Right)
                    .VAlign(VerticalAlignment.Top)
                    .Grid(column: 1)) with
            {
                ColumnSpacing = 16
            })
            : VStack(12,
                reportHeaderInfo,
                cardActions.HAlign(HorizontalAlignment.Left));

        // 2. 4 列大数字（严格左缘 x=0，自适应字号避免长中文时长截断 + 垂直细分隔线）
        Element StatCol(string label, string val, string sub, string key)
        {
            var valSize = val.Length >= 11 ? 20.0 : val.Length >= 7 ? 22.0 : 26.0;
            return VStack(4,
                Caption(label).Foreground(Theme.SecondaryText),
                Border(
                    Title(val)
                        .FontSize(valSize)
                        .SemiBold()
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .Set(SetTabularNumerals)
                        .Foreground(Theme.PrimaryText)
                        .VAlign(VerticalAlignment.Center)
                        .ToolTip(val)
                )
                .MinHeight(34),
                Caption(sub)
                    .TextTrimming(TextTrimming.CharacterEllipsis)
                    .Foreground(Theme.TertiaryText)
            ).Padding(0, 4, 0, 4).WithKey(key);
        }

        var s0 = StatCol(L10n.T("屏幕总时长"), rep.TotalDurationText, L10n.F("活跃 {0} 天", rep.ActiveDays), "rs-0");
        var s1 = StatCol(L10n.T("日均活跃"), rep.DailyAvgText, L10n.T("周期内有记录天数均值"), "rs-1");
        var s2 = StatCol(
            L10n.T("键盘按键"),
            rep.Input.KeysText,
            rep.TopKeyLabel is not null ? L10n.F("最常按键：{0}", rep.TopKeyLabel) : L10n.T("仅计数，不记录内容"),
            "rs-2");
        var s3 = StatCol(
            L10n.T("鼠标交互"),
            L10n.F("{0} 点击", rep.Input.ClicksText),
            L10n.F("鼠标里程 {0}", rep.Input.MouseDistanceText),
            "rs-3");

        Element VerticalRule(string key) =>
            Border(Empty())
                .Width(1)
                .Background(UsageCharts.CardStroke)
                .Margin(0, 4, 0, 4)
                .VAlign(VerticalAlignment.Stretch)
                .WithKey(key);

        Element statGrid = isWide
            ? (Grid(
                columns:
                [
                    GridSize.Star(), GridSize.Px(1),
                    GridSize.Star(), GridSize.Px(1),
                    GridSize.Star(), GridSize.Px(1),
                    GridSize.Star()
                ],
                rows: [GridSize.Auto],
                s0.Grid(column: 0),
                VerticalRule("rs-div-0").Grid(column: 1),
                s1.Grid(column: 2),
                VerticalRule("rs-div-1").Grid(column: 3),
                s2.Grid(column: 4),
                VerticalRule("rs-div-2").Grid(column: 5),
                s3.Grid(column: 6)) with
            {
                ColumnSpacing = 16
            })
            : (Grid(
                columns: [GridSize.Star(), GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Auto],
                s0.Grid(row: 0, column: 0), s1.Grid(row: 0, column: 1),
                s2.Grid(row: 1, column: 0), s3.Grid(row: 1, column: 1)) with
            {
                ColumnSpacing = 16,
                RowSpacing = 12
            });

        // 3. 亮点洞察格（严格等高对齐 + 左缘 x=0）
        var highlights = new List<Element>();

        if (!string.IsNullOrWhiteSpace(rep.BusiestDayLabel))
        {
            highlights.Add(HighlightTile(
                FluentSystemIcons.Calendar,
                L10n.T("最活跃的一天"),
                rep.BusiestDayDuration ?? "—",
                rep.BusiestDayLabel!,
                "hl-busy"));
        }

        if (!string.IsNullOrWhiteSpace(rep.LongestFocusDuration))
        {
            var appLabel = maskPrivacy ? L10n.F("常用应用 {0}", 'A') : (rep.LongestFocusApp ?? L10n.T("单应用"));
            highlights.Add(HighlightTile(
                FluentSystemIcons.Timer,
                L10n.T("最长连续专注"),
                rep.LongestFocusDuration!,
                appLabel,
                "hl-focus"));
        }

        if (!string.IsNullOrWhiteSpace(rep.TopShortcutCombo))
        {
            highlights.Add(
                Border(
                    VStack(8,
                        HStack(6,
                            FluentSystemIcons.Glyph(FluentSystemIcons.Keyboard, size: 14, foreground: Theme.AccentText),
                            Caption(L10n.T("高频快捷键")).Foreground(Theme.SecondaryText)),
                        UsageCharts.ShortcutKeyCapCombo(rep.TopShortcutCombo!),
                        Caption(L10n.F("{0} 次", rep.TopShortcutCountText ?? ""))
                            .Set(SetTabularNumerals)
                            .Foreground(Theme.TertiaryText)
                    )
                )
                .Background(Theme.SubtleFill)
                .WithBorder(UsageCharts.CardStroke, 1)
                .CornerRadius(4)
                .Padding(12)
                .VAlign(VerticalAlignment.Stretch)
                .WithKey("hl-shortcut"));
        }

        if (!string.IsNullOrWhiteSpace(rep.LatestUseLabel))
        {
            highlights.Add(HighlightTile(
                FluentSystemIcons.WeatherMoon,
                L10n.T("最晚活跃时间"),
                rep.LatestUseLabel!,
                L10n.T("本周期最晚使用记录"),
                "hl-late"));
        }

        Element? highlightsBlock = null;
        if (highlights.Count > 0)
        {
            if (isMedium && highlights.Count >= 2)
            {
                var cols = Enumerable.Range(0, highlights.Count).Select(_ => GridSize.Star()).ToArray();
                var placed = highlights.Select((el, i) => el.Grid(column: i)).ToArray();
                highlightsBlock = Grid(columns: cols, rows: [GridSize.Auto], placed) with { ColumnSpacing = 12 };
            }
            else
            {
                highlightsBlock = VStack(12, highlights.ToArray());
            }
        }

        // 4. 周期趋势柱图（16px SemiBold 标题，左缘 x=0）
        var trendBlock = rep.Daily.Count > 0
            ? VStack(12,
                UsageCharts.SwissSectionHeader(rep.Kind == "year" ? L10n.T("年度活跃分布") : L10n.T("周期每日趋势")),
                UsageCharts.WeekBarChart(
                    rep.Daily,
                    maxBarHeight: 132,
                    onSelectDay: maskPrivacy ? null : onOpenDay))
            : null;

        // 5. Top 应用排行（定宽瑞士表列，严格对齐左缘 x=0 与右缘）
        var topAppRows = new List<Element>();
        for (var i = 0; i < Math.Min(6, rep.TopApps.Count); i++)
        {
            var app = rep.TopApps[i];
            var alias = L10n.F("常用应用 {0}", (char)('A' + i));
            var displayName = maskPrivacy ? alias : app.Name;
            var pctText = $"{Math.Round(app.Share * 100, 1):0.#}%";
            var share = Math.Clamp(app.Share, 0.02, 1.0);
            var color = DataVizPalette.ColorAt(app.ColorIndex);

            var iconEl = maskPrivacy
                ? UsageCharts.AppIcon(null, app.ColorIndex, 24)
                : UsageCharts.AppIcon(app.IconPath, app.ColorIndex, 24);

            var bar = Border(
                Grid(
                    columns: [GridSize.Star(share), GridSize.Star(Math.Max(0.001, 1.0 - share))],
                    rows: [GridSize.Px(4)],
                    Border(Empty()).CornerRadius(2).Background(new SolidColorBrush(color)).Grid(column: 0),
                    Empty().Grid(column: 1)
                )
            ).Height(4).CornerRadius(2).Background(Theme.SubtleFill);

            var rowContent = (Grid(
                columns: [GridSize.Px(22), GridSize.Px(28), GridSize.Star(), GridSize.Px(48), GridSize.Px(92)],
                rows: [GridSize.Auto],
                Caption($"{i + 1}")
                    .Set(SetTabularNumerals)
                    .Foreground(Theme.TertiaryText)
                    .HAlign(HorizontalAlignment.Left)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 0),
                iconEl.VAlign(VerticalAlignment.Center).Grid(column: 1),
                VStack(4,
                    HStack(6,
                        BodyStrong(displayName).TextTrimming(TextTrimming.CharacterEllipsis),
                        UsageCharts.CategoryPill(string.IsNullOrWhiteSpace(app.Category) ? L10n.Category("其他") : L10n.Category(app.Category))
                    ),
                    bar
                ).VAlign(VerticalAlignment.Center).Grid(column: 2),
                Caption(pctText)
                    .Set(SetTabularNumerals)
                    .Foreground(Theme.SecondaryText)
                    .HAlign(HorizontalAlignment.Right)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 3),
                BodyStrong(app.DurationText)
                    .Set(SetTabularNumerals)
                    .Foreground(Theme.PrimaryText)
                    .HAlign(HorizontalAlignment.Right)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 4)) with
            {
                ColumnSpacing = 12
            });

            var capturedId = app.AppId;
            var detailMode = rep.Kind == "month" ? "month" : "week";
            Element rowEl = maskPrivacy
                ? Border(rowContent).Padding(8, 8, 8, 8)
                : Button(rowContent, () => onOpenAppDetail(capturedId, detailMode, rep.LastDay))
                    .SubtleButton()
                    .Padding(8, 8, 8, 8)
                    .HAlign(HorizontalAlignment.Stretch)
                    .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                    .AutomationName(L10n.F("第 {0} 名：{1}，{2}，占比 {3}，点击查看应用详情", i + 1, displayName, app.DurationText, pctText));

            topAppRows.Add(rowEl.WithKey($"rep-app-{i}-{app.AppId}"));
        }

        var footerBrand = Grid(
            columns: [GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            Caption(L10n.T("FluentTime · 本地离线屏幕使用时间统计")).Foreground(Theme.TertiaryText).Grid(column: 0),
            Caption(!string.IsNullOrWhiteSpace(rep.MouseLine) ? rep.MouseLine : L10n.T("零云端上传 · 仅本机记录"))
                .Foreground(Theme.TertiaryText)
                .Grid(column: 1))
            .Margin(0, 4, 0, 0);

        var cardItems = new List<Element>
        {
            reportHeader,
            Border(Empty()).Height(1).Background(UsageCharts.CardStroke),
            statGrid
        };

        if (highlightsBlock is not null)
        {
            cardItems.Add(highlightsBlock);
        }

        if (trendBlock is not null)
        {
            cardItems.Add(trendBlock);
        }

        if (topAppRows.Count > 0)
        {
            cardItems.Add(VStack(12,
                UsageCharts.SwissSectionHeader(maskPrivacy ? L10n.T("高频应用构成（已脱敏）") : L10n.T("高频应用构成")),
                VStack(2, topAppRows.ToArray())));
        }

        cardItems.Add(Border(Empty()).Height(1).Background(UsageCharts.CardStroke));
        cardItems.Add(footerBrand);

        return Border(VStack(20, cardItems.ToArray()))
            .Set(b =>
            {
                cardRef.Current = b;
                b.BackgroundSizing = BackgroundSizing.InnerBorderEdge;
            })
            .Background(UsageCharts.CardBackground)
            .WithBorder(UsageCharts.CardStroke, 1)
            .CornerRadius(8)
            .Padding(20)
            .HAlign(HorizontalAlignment.Stretch);
    }

    private static Element HighlightTile(string iconGlyph, string label, string value, string sub, string key) =>
        Border(
            VStack(4,
                HStack(6,
                    FluentSystemIcons.Glyph(iconGlyph, size: 14, foreground: Theme.AccentText),
                    Caption(label).Foreground(Theme.SecondaryText)),
                BodyStrong(value).Set(SetTabularNumerals).Foreground(Theme.PrimaryText),
                Caption(sub).TextTrimming(TextTrimming.CharacterEllipsis).Foreground(Theme.TertiaryText)
            )
        )
        .Background(Theme.SubtleFill)
        .WithBorder(UsageCharts.CardStroke, 1)
        .CornerRadius(4)
        .Padding(12)
        .VAlign(VerticalAlignment.Stretch)
        .WithKey(key);

    private static string SanitizeSummaryLine(ReportOverviewDto rep) =>
        L10n.F("本周期累计屏幕活跃 {0}，活跃 {1} 天，日均 {2}，共敲击键盘 {3} 次。", rep.TotalDurationText, rep.ActiveDays, rep.DailyAvgText, rep.Input.KeysText);

    private static string BuildExportFileName(string kind, ReportOverviewDto? rep, bool masked)
    {
        var suffix = masked ? "-masked" : "";
        var range = rep is not null && !string.IsNullOrWhiteSpace(rep.FirstDay) ? rep.FirstDay : DateTime.Now.ToString("yyyy-MM-dd");
        return $"FluentTime-{kind}-{range}{suffix}";
    }

    private static void SetTabularNumerals(TextBlock tb) =>
        PageChrome.SetTabularNumerals(tb);

    private static string NormalizeKind(string? raw) => raw switch
    {
        "month" => "month",
        "year" => "year",
        _ => "week"
    };

    private static DateOnly LatestReportEndDate(string kind, DateOnly today)
    {
        return kind switch
        {
            "month" => new DateOnly(today.Year, today.Month, 1).AddDays(-1),
            "year" => new DateOnly(today.Year, 1, 1),
            _ =>
                // 上一完整自然周的周日（todayMonday - 1 天）
                today.AddDays(-(((int)today.DayOfWeek + 6) % 7) - 1)
        };
    }

    private static string ResolveToolbarRangeLabel(
        string kind,
        string? anchor,
        ReportOverviewDto? report,
        (string Kind, string? Anchor)? loadedRequest)
    {
        if (report is not null
            && loadedRequest is { } loaded
            && string.Equals(loaded.Kind, kind, StringComparison.Ordinal)
            && string.Equals(loaded.Anchor ?? string.Empty, anchor ?? string.Empty, StringComparison.Ordinal)
            && !string.IsNullOrWhiteSpace(report.Title))
        {
            return report.Title;
        }

        if (PageDataCache.TryGetReport(kind, anchor) is { } cached && !string.IsNullOrWhiteSpace(cached.Title))
        {
            return cached.Title;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var target = TryParseDayKey(anchor) ?? LatestReportEndDate(kind, today);

        return kind switch
        {
            "month" => L10n.F("{0} 年 {1} 月", target.Year, target.Month),
            "year" => L10n.F("{0} 年度总结", target.Year),
            _ => FormatWeekRange(target)
        };
    }

    private static string FormatWeekRange(DateOnly date)
    {
        var mon = date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
        var sun = mon.AddDays(6);
        return L10n.F("{0} 月 {1} 日 – {2} 月 {3} 日", mon.Month, mon.Day, sun.Month, sun.Day);
    }

    private static DateOnly? TryParseDayKey(string? key) =>
        !string.IsNullOrWhiteSpace(key)
        && DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : null;
}
