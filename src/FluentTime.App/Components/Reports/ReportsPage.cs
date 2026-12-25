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
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Pickers;
using FluentTime.App.Components.Charts;
using FluentTime.App.Interop;
using FluentTime.App.Platform;
using FluentTime.App.Styling;
using static Microsoft.UI.Reactor.Factories;

namespace FluentTime.App.Components.Reports;

internal sealed record ReportsPageProps(
    int DataVersion,
    bool IsDark,
    string Kind,
    string? Anchor,
    Action<string, string?> OnRouteStateChanged,
    Action<long, string, string?> OnOpenAppDetail,
    Action<string> OnOpenDay);

internal sealed class ReportsPage : Component<ReportsPageProps>
{
    private static readonly string[] ReportKindLabels = ["周报", "月报", "年度总结"];

    public override Element Render()
    {
        // 所有 Hooks 严格位于顶部无条件调用
        var (kind, setKind) = UseState(NormalizeKind(Props.Kind));
        var (anchor, setAnchor) = UseState(Props.Anchor);
        var (report, setReport) = UseState<ReportOverviewDto?>(null, threadSafe: true);
        var (loading, setLoading) = UseState(true, threadSafe: true);
        var (errorText, setErrorText) = UseState<string?>(null, threadSafe: true);
        var (maskPrivacy, setMaskPrivacy) = UseState(false);
        var (exporting, setExporting) = UseState(false, threadSafe: true);
        var (exportNotice, setExportNotice) = UseState<string?>(null, threadSafe: true);
        var (refreshTick, setRefreshTick) = UseState(0);

        var lastPropKindRef = UseRef(Props.Kind);
        var lastPropAnchorRef = UseRef(Props.Anchor);
        var cardRef = UseRef<Border?>(null);
        var mountedRef = UseRef(true);

        var isWide = UseBreakpoint(880);
        var isMedium = UseBreakpoint(640);

        UseEffect(() =>
        {
            mountedRef.Current = true;
            return () => { mountedRef.Current = false; };
        });

        // 外部路由状态变化时同步本地 kind / anchor
        UseEffect(() =>
        {
            if (!string.Equals(Props.Kind, lastPropKindRef.Current, StringComparison.Ordinal))
            {
                lastPropKindRef.Current = Props.Kind;
                var normalized = NormalizeKind(Props.Kind);
                if (!string.Equals(normalized, kind, StringComparison.Ordinal))
                {
                    setKind(normalized);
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
        }, Props.Kind, Props.Anchor ?? string.Empty);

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

            if (report is null)
            {
                setLoading(true);
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    var res = await CoreBridge.GetReportAsync(kind, anchor, cts.Token).ConfigureAwait(false);
                    if (disposed || cts.IsCancellationRequested) return;

                    Dispatch(() =>
                    {
                        if (res.IsOk && res.Data is not null)
                        {
                            setReport(res.Data);
                            setErrorText(null);
                        }
                        else
                        {
                            setErrorText(res.ErrorMessage ?? "无法生成周期报告");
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
        }, kind, anchor ?? string.Empty, Props.DataVersion, refreshTick);

        var pageInset = isWide ? 32.0 : (isMedium ? 24.0 : 16.0);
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
                Props.OnRouteStateChanged(next, null);
            }
        }

        void StepPeriod(int direction)
        {
            var baseKey = !string.IsNullOrWhiteSpace(report?.LastDay) ? report.LastDay : anchor;
            var current = TryParseDayKey(baseKey) ?? DateOnly.FromDateTime(DateTime.Today);
            var nextDate = kind switch
            {
                "month" => current.AddMonths(direction),
                "year" => current.AddYears(direction),
                _ => current.AddDays(direction * 7)
            };
            var today = DateOnly.FromDateTime(DateTime.Today);
            var nextAnchor = direction > 0 && nextDate >= today
                ? null
                : nextDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            setAnchor(nextAnchor);
            Props.OnRouteStateChanged(kind, nextAnchor);
        }

        void GoLatest()
        {
            setAnchor(null);
            Props.OnRouteStateChanged(kind, null);
        }

        void RefreshNow() => setRefreshTick(refreshTick + 1);

        async Task ExportCardPngAsync()
        {
            if (exporting || cardRef.Current is not UIElement targetEl) return;
            setExporting(true);
            setExportNotice(null);

            try
            {
                var rtb = new RenderTargetBitmap();
                await rtb.RenderAsync(targetEl);
                var pixelBuf = await rtb.GetPixelsAsync();
                var pixels = pixelBuf.ToArray();

                var picker = new FileSavePicker
                {
                    SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                    SuggestedFileName = BuildExportFileName(kind, report, maskPrivacy)
                };
                picker.FileTypeChoices.Add("PNG 图片", [".png"]);

                if (SingleInstanceGuard.TryGetPrimaryHwnd(out var hwnd))
                {
                    WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
                }

                var file = await picker.PickSaveFileAsync();
                if (file is null)
                {
                    setExporting(false);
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
                    setExportNotice($"报告长图已导出至：{file.Path}");
                }
            }
            catch (Exception ex)
            {
                if (mountedRef.Current)
                {
                    setExportNotice($"导出图片失败：{ex.Message}");
                }
            }
            finally
            {
                if (mountedRef.Current)
                {
                    setExporting(false);
                }
            }
        }

        var canGoNext = !string.IsNullOrWhiteSpace(anchor);

        // 顶部页头：28px SemiBold 标题 + 等高对齐的脱敏开关与导出 PNG 按钮
        var titleBlock = VStack(4,
            Title("周期报告")
                .HeadingLevel(AutomationHeadingLevel.Level1),
            Caption("本地汇总周报、月报与年度回顾，支持一键隐私脱敏后导出分享")
                .Foreground(Theme.SecondaryText));

        var privacyPill = Border(
            HStack(8,
                FluentSystemIcons.Glyph(
                    maskPrivacy ? FluentSystemIcons.EyeOff : FluentSystemIcons.Eye,
                    size: 14,
                    foreground: maskPrivacy ? Theme.AccentText : Theme.SecondaryText)
                    .VAlign(VerticalAlignment.Center),
                Caption("分享脱敏")
                    .Foreground(Theme.PrimaryText)
                    .VAlign(VerticalAlignment.Center),
                ToggleSwitch(maskPrivacy, setMaskPrivacy, onContent: "", offContent: "")
                    .MinWidth(0)
                    .Width(42)
                    .VAlign(VerticalAlignment.Center)
                    .AutomationName("分享脱敏（隐藏应用名与图标）")
            ).VAlign(VerticalAlignment.Center)
        )
        .MinHeight(36)
        .Background(UsageCharts.CardBackground)
        .WithBorder(UsageCharts.CardStroke, 1)
        .CornerRadius(4)
        .Padding(12, 4, 8, 4)
        .VAlign(VerticalAlignment.Center)
        .ToolTip("开启后隐藏所有真实应用名称与图标，安全截图或导出分享");

        var exportButton = Button(
            HStack(8,
                FluentSystemIcons.Glyph(FluentSystemIcons.Share, size: 14),
                TextBlock(exporting ? "正在导出…" : "导出 PNG").VAlign(VerticalAlignment.Center)),
            () => _ = ExportCardPngAsync())
            .AccentButton()
            .MinHeight(36)
            .Padding(16, 4, 16, 4)
            .VAlign(VerticalAlignment.Center)
            .IsEnabled(!exporting && report is { HasData: true })
            .AutomationName("导出当前报告为 PNG 图片");

        var toolbarRight = (FlexRow(privacyPill, exportButton) with
        {
            Wrap = FlexWrap.Wrap,
            ColumnGap = 8,
            RowGap = 8,
            AlignItems = FlexAlign.Center
        });

        Element headerTop = isWide
            ? (Grid(
                columns: [GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto],
                titleBlock.Grid(column: 0).VAlign(VerticalAlignment.Center),
                toolbarRight.Grid(column: 1).HAlign(HorizontalAlignment.Right).VAlign(VerticalAlignment.Center)) with
            {
                ColumnSpacing = 16
            })
            : VStack(12, titleBlock, toolbarRight);

        var kindSwitch = UsageCharts.SegmentedSwitch(
            ReportKindLabels,
            kindIndex,
            SwitchKind,
            keyPrefix: "rep-kind")
            .VAlign(VerticalAlignment.Center);

        var periodStepper = HStack(4,
            Button(FluentSystemIcons.Glyph(FluentSystemIcons.ChevronLeft, size: 14), () => StepPeriod(-1))
                .SubtleButton().Size(32, 32).Padding(0).ToolTip("上一期").AutomationName("上一期"),
            Border(
                BodyStrong(report?.Title ?? "周期报告")
                    .Set(SetTabularNumerals)
                    .HAlign(HorizontalAlignment.Center)
                    .VAlign(VerticalAlignment.Center)
            )
            .MinWidth(164)
            .MinHeight(32)
            .Padding(12, 4, 12, 4)
            .CornerRadius(4)
            .Background(Theme.SubtleFill)
            .WithBorder(UsageCharts.CardStroke, 1)
            .VAlign(VerticalAlignment.Center),
            Button(FluentSystemIcons.Glyph(FluentSystemIcons.ChevronRight, size: 14), () => StepPeriod(1))
                .SubtleButton().Size(32, 32).Padding(0).IsEnabled(canGoNext).ToolTip("下一期").AutomationName("下一期"),
            Button("最近一期", GoLatest)
                .MinHeight(32)
                .Padding(12, 4, 12, 4)
                .Margin(4, 0, 0, 0)
                .IsEnabled(canGoNext)
                .AutomationName("回到最近一期"),
            Button(FluentSystemIcons.Glyph(FluentSystemIcons.ArrowSync, size: 14), RefreshNow)
                .SubtleButton().Size(32, 32).Padding(0).ToolTip("刷新报告").AutomationName("刷新报告")
        ).VAlign(VerticalAlignment.Center);

        Element periodNavRow = isWide
            ? (Grid(
                columns: [GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto],
                kindSwitch.Grid(column: 0).HAlign(HorizontalAlignment.Left).VAlign(VerticalAlignment.Center),
                periodStepper.Grid(column: 1).HAlign(HorizontalAlignment.Right).VAlign(VerticalAlignment.Center)) with
            {
                ColumnSpacing = 12
            })
            : (FlexRow(kindSwitch, periodStepper) with
            {
                Wrap = FlexWrap.Wrap,
                ColumnGap = 12,
                RowGap = 8,
                AlignItems = FlexAlign.Center
            });

        var bodyChildren = new List<Element>
        {
            VStack(12, headerTop, periodNavRow).WithKey("rep-header")
        };

        if (!string.IsNullOrWhiteSpace(errorText))
        {
            bodyChildren.Add(
                (InfoBar("生成报告失败", errorText) with
                {
                    IsOpen = true,
                    IsClosable = true,
                    Severity = InfoBarSeverity.Warning,
                    ActionButtonContent = "重试",
                    OnActionButtonClick = RefreshNow,
                    OnClosed = () => setErrorText(null)
                })
                .WithKey("rep-err"));
        }

        if (!string.IsNullOrWhiteSpace(exportNotice))
        {
            bodyChildren.Add(
                (InfoBar("报告导出", exportNotice) with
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
                VStack(12,
                    ProgressRing().Size(32, 32).HAlign(HorizontalAlignment.Center),
                    Body("正在整理周期报告…").Foreground(Theme.SecondaryText).HAlign(HorizontalAlignment.Center)
                )
                .HAlign(HorizontalAlignment.Center)
                .Margin(0, 72, 0, 0)
                .WithKey("rep-loading"));
        }
        else if (report is not null)
        {
            if (kind == "year" && !report.YearOpen && !report.HasData)
            {
                bodyChildren.Add(
                    UsageCharts.SwissCard(
                        VStack(12,
                            FluentSystemIcons.Glyph(FluentSystemIcons.Calendar, size: 28, foreground: Theme.AccentText)
                                .HAlign(HorizontalAlignment.Left),
                            BodyStrong("年度总结将于年末开放").FontSize(16).Foreground(Theme.PrimaryText),
                            Body("当前年度尚在记录中，你可先查看每周与每月的周期报告。")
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
                            BodyStrong("该周期暂无使用记录").FontSize(16).Foreground(Theme.PrimaryText),
                            Body($"{report.FirstDay} 至 {report.LastDay} 期间尚未记录到活跃屏幕时间，请切换其他周期查看。")
                                .TextWrapping(TextWrapping.WrapWholeWords)
                                .Foreground(Theme.SecondaryText)
                        ))
                    .WithKey("rep-empty"));
            }
            else
            {
                bodyChildren.Add(RenderExportableReportCard(report, maskPrivacy, isWide, isMedium, cardRef)
                    .WithKey("rep-canvas-card"));
            }
        }

        return ScrollViewer(
            (FlexColumn(bodyChildren.ToArray()) with { RowGap = 16 })
                .FlexPadding(pageInset, 24, pageInset, 36)
        )
        .Landmark(AutomationLandmarkType.Main)
        .Set(ConfigureVerticalScroll);
    }

    private Element RenderExportableReportCard(
        ReportOverviewDto rep,
        bool maskPrivacy,
        bool isWide,
        bool isMedium,
        Ref<Border?> cardRef)
    {
        // 1. 报告头部抬头（严格左缘 x=0）
        var headerBadges = new List<Element>
        {
            Border(Caption($"{rep.FirstDay} – {rep.LastDay}").Set(SetTabularNumerals).Foreground(Theme.SecondaryText))
                .Background(Theme.SubtleFill)
                .WithBorder(UsageCharts.CardStroke, 1)
                .CornerRadius(4)
                .Padding(8, 2, 8, 2)
        };
        if (maskPrivacy)
        {
            headerBadges.Add(
                Border(
                    HStack(4,
                        FluentSystemIcons.Glyph(FluentSystemIcons.Shield, size: 12, foreground: Theme.AccentText),
                        Caption("已脱敏隐藏应用信息").Foreground(Theme.AccentText)))
                    .Background(Theme.SubtleFill)
                    .WithBorder(UsageCharts.CardStroke, 1)
                    .CornerRadius(4)
                    .Padding(8, 2, 8, 2));
        }
        if (UsageCharts.NeutralDeltaBadge(rep.DeltaText) is { } deltaBadge)
        {
            headerBadges.Add(deltaBadge);
        }

        var reportHeader = VStack(8,
            HStack(8,
                FluentSystemIcons.Glyph(FluentSystemIcons.DataBarVerticalFilled, size: 20, foreground: Theme.AccentText),
                Subtitle(rep.Title).Foreground(Theme.PrimaryText)
            ).VAlign(VerticalAlignment.Center),
            (FlexRow(headerBadges.ToArray()) with { Wrap = FlexWrap.Wrap, ColumnGap = 8, RowGap = 8 }),
            !string.IsNullOrWhiteSpace(rep.SummaryLine)
                ? Body(maskPrivacy ? SanitizeSummaryLine(rep) : rep.SummaryLine)
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(Theme.SecondaryText)
                : Empty()
        );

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

        var s0 = StatCol("屏幕总时长", rep.TotalDurationText, $"活跃 {rep.ActiveDays} 天", "rs-0");
        var s1 = StatCol("日均活跃", rep.DailyAvgText, "周期内有记录天数均值", "rs-1");
        var s2 = StatCol(
            "键盘按键",
            rep.Input.KeysText,
            rep.TopKeyLabel is not null ? $"最常按键：{rep.TopKeyLabel}" : "仅计数，不记录内容",
            "rs-2");
        var s3 = StatCol(
            "鼠标交互",
            $"{rep.Input.ClicksText} 点击",
            $"鼠标里程 {rep.Input.MouseDistanceText}",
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
                "最活跃的一天",
                rep.BusiestDayDuration ?? "—",
                rep.BusiestDayLabel!,
                "hl-busy"));
        }

        if (!string.IsNullOrWhiteSpace(rep.LongestFocusDuration))
        {
            var appLabel = maskPrivacy ? "常用应用 A" : (rep.LongestFocusApp ?? "单应用");
            highlights.Add(HighlightTile(
                FluentSystemIcons.Timer,
                "最长连续专注",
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
                            Caption("高频快捷键").Foreground(Theme.SecondaryText)),
                        UsageCharts.ShortcutKeyCapCombo(rep.TopShortcutCombo!),
                        Caption($"{rep.TopShortcutCountText ?? ""} 次")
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
                "最晚活跃时间",
                rep.LatestUseLabel!,
                "本周期最晚使用记录",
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
                UsageCharts.SwissSectionHeader(rep.Kind == "year" ? "年度活跃分布" : "周期每日趋势"),
                UsageCharts.WeekBarChart(
                    rep.Daily,
                    maxBarHeight: 132,
                    onSelectDay: maskPrivacy ? null : Props.OnOpenDay))
            : null;

        // 5. Top 应用排行（定宽瑞士表列，严格对齐左缘 x=0 与右缘）
        var topAppRows = new List<Element>();
        for (var i = 0; i < Math.Min(6, rep.TopApps.Count); i++)
        {
            var app = rep.TopApps[i];
            var alias = $"常用应用 {(char)('A' + i)}";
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
                        UsageCharts.CategoryPill(app.Category)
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
                ? Border(rowContent).Padding(0, 8, 0, 8)
                : Button(rowContent, () => Props.OnOpenAppDetail(capturedId, detailMode, rep.LastDay))
                    .SubtleButton()
                    .Padding(8, 8, 8, 8)
                    .Margin(-8, 0, -8, 0)
                    .HAlign(HorizontalAlignment.Stretch)
                    .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                    .AutomationName($"第 {i + 1} 名：{displayName}，{app.DurationText}，占比 {pctText}，点击查看应用详情");

            topAppRows.Add(rowEl.WithKey($"rep-app-{i}-{app.AppId}"));
        }

        var footerBrand = Grid(
            columns: [GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            Caption("FluentTime · 本地离线屏幕使用时间统计").Foreground(Theme.TertiaryText).Grid(column: 0),
            Caption(!string.IsNullOrWhiteSpace(rep.MouseLine) ? rep.MouseLine : "零云端上传 · 仅本机记录")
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
                UsageCharts.SwissSectionHeader(maskPrivacy ? "高频应用构成（已脱敏）" : "高频应用构成"),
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
        $"本周期累计屏幕活跃 {rep.TotalDurationText}，活跃 {rep.ActiveDays} 天，日均 {rep.DailyAvgText}，共敲击键盘 {rep.Input.KeysText} 次。";

    private static string BuildExportFileName(string kind, ReportOverviewDto? rep, bool masked)
    {
        var suffix = masked ? "-masked" : "";
        var range = rep is not null && !string.IsNullOrWhiteSpace(rep.FirstDay) ? rep.FirstDay : DateTime.Now.ToString("yyyy-MM-dd");
        return $"FluentTime-{kind}-{range}{suffix}";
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

    private static string NormalizeKind(string? raw) => raw switch
    {
        "month" => "month",
        "year" => "year",
        _ => "week"
    };

    private static DateOnly? TryParseDayKey(string? key) =>
        !string.IsNullOrWhiteSpace(key)
        && DateOnly.TryParseExact(key, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
            ? d
            : null;
}
