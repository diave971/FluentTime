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

namespace FluentTime.App.Components.Keyboard;

internal sealed record KeyboardPageProps(
    int DataVersion,
    bool IsDark,
    string Mode,
    string? Anchor,
    Action<string, string?> OnRouteStateChanged,
    Action<long, string, string?> OnOpenAppDetail);

internal sealed class KeyboardPage : Component<KeyboardPageProps>
{
    private readonly record struct KeyCapSpec(int? Vk, string CapLabel, string FullName, double Units);
    private readonly record struct NumpadKeySpec(int Vk, string CapLabel, string FullName, int Row, int Col, int RowSpan = 1, int ColSpan = 1);

    private static readonly string[] PeriodModeLabels = ["日", "周", "月"];
    private static readonly string[] KeyboardLayoutLabels = ["104 全键盘", "87 键 TKL"];

    private const double ClusterGapUnits = 0.35;
    private const double KeyRowHeight = 40.0;
    private const double KeyRowOuterHeight = 44.0; // 40px 键帽 + 上下各 2px 外边距

    // 标准 ANSI 主键区（每行精确合计 15.0u）
    private static readonly KeyCapSpec[][] MainRows =
    [
        // Row 0: Function row (1 + 1 + 4 + 0.5 + 4 + 0.5 + 4 = 15.0u)
        [
            new(0x1B, "Esc", "Esc", 1.0),
            new(null, "", "", 1.0),
            new(0x70, "F1", "F1", 1.0),
            new(0x71, "F2", "F2", 1.0),
            new(0x72, "F3", "F3", 1.0),
            new(0x73, "F4", "F4", 1.0),
            new(null, "", "", 0.5),
            new(0x74, "F5", "F5", 1.0),
            new(0x75, "F6", "F6", 1.0),
            new(0x76, "F7", "F7", 1.0),
            new(0x77, "F8", "F8", 1.0),
            new(null, "", "", 0.5),
            new(0x78, "F9", "F9", 1.0),
            new(0x79, "F10", "F10", 1.0),
            new(0x7A, "F11", "F11", 1.0),
            new(0x7B, "F12", "F12", 1.0),
        ],
        // Row 1: Number row (13 * 1 + 2 = 15.0u)
        [
            new(0xC0, "`", "`", 1.0),
            new(0x31, "1", "1", 1.0),
            new(0x32, "2", "2", 1.0),
            new(0x33, "3", "3", 1.0),
            new(0x34, "4", "4", 1.0),
            new(0x35, "5", "5", 1.0),
            new(0x36, "6", "6", 1.0),
            new(0x37, "7", "7", 1.0),
            new(0x38, "8", "8", 1.0),
            new(0x39, "9", "9", 1.0),
            new(0x30, "0", "0", 1.0),
            new(0xBD, "-", "-", 1.0),
            new(0xBB, "=", "=", 1.0),
            new(0x08, "⌫", "Backspace", 2.0),
        ],
        // Row 2: QWERTY (1.5 + 12 * 1 + 1.5 = 15.0u)
        [
            new(0x09, "Tab", "Tab", 1.5),
            new(0x51, "Q", "Q", 1.0),
            new(0x57, "W", "W", 1.0),
            new(0x45, "E", "E", 1.0),
            new(0x52, "R", "R", 1.0),
            new(0x54, "T", "T", 1.0),
            new(0x59, "Y", "Y", 1.0),
            new(0x55, "U", "U", 1.0),
            new(0x49, "I", "I", 1.0),
            new(0x4F, "O", "O", 1.0),
            new(0x50, "P", "P", 1.0),
            new(0xDB, "[", "[", 1.0),
            new(0xDD, "]", "]", 1.0),
            new(0xDC, "\\", "\\", 1.5),
        ],
        // Row 3: ASDF (1.75 + 11 * 1 + 2.25 = 15.0u)
        [
            new(0x14, "Caps", "Caps Lock", 1.75),
            new(0x41, "A", "A", 1.0),
            new(0x53, "S", "S", 1.0),
            new(0x44, "D", "D", 1.0),
            new(0x46, "F", "F", 1.0),
            new(0x47, "G", "G", 1.0),
            new(0x48, "H", "H", 1.0),
            new(0x4A, "J", "J", 1.0),
            new(0x4B, "K", "K", 1.0),
            new(0x4C, "L", "L", 1.0),
            new(0xBA, ";", ";", 1.0),
            new(0xDE, "'", "'", 1.0),
            new(0x0D, "Enter", "Enter", 2.25),
        ],
        // Row 4: ZXCV (2.25 + 10 * 1 + 2.75 = 15.0u)
        [
            new(0xA0, "Shift", "左 Shift", 2.25),
            new(0x5A, "Z", "Z", 1.0),
            new(0x58, "X", "X", 1.0),
            new(0x43, "C", "C", 1.0),
            new(0x56, "V", "V", 1.0),
            new(0x42, "B", "B", 1.0),
            new(0x4E, "N", "N", 1.0),
            new(0x4D, "M", "M", 1.0),
            new(0xBC, ",", ",", 1.0),
            new(0xBE, ".", ".", 1.0),
            new(0xBF, "/", "/", 1.0),
            new(0xA1, "Shift", "右 Shift", 2.75),
        ],
        // Row 5: Bottom row (1.25 * 3 + 6.25 + 1.25 * 4 = 15.0u)
        [
            new(0xA2, "Ctrl", "左 Ctrl", 1.25),
            new(0x5B, "Win", "左 Win", 1.25),
            new(0xA4, "Alt", "左 Alt", 1.25),
            new(0x20, "Space", "空格", 6.25),
            new(0xA5, "Alt", "右 Alt", 1.25),
            new(0x5C, "Win", "右 Win", 1.25),
            new(0x5D, "Menu", "Menu", 1.25),
            new(0xA3, "Ctrl", "右 Ctrl", 1.25),
        ],
    ];

    // 导航与方向键区（3.3u）
    private static readonly KeyCapSpec[][] NavRows =
    [
        [
            new(0x2C, "Prt", "Print Screen", 1.1),
            new(0x91, "Scr", "Scroll Lock", 1.1),
            new(0x13, "Pau", "Pause", 1.1),
        ],
        [
            new(0x2D, "Ins", "Insert", 1.1),
            new(0x24, "Home", "Home", 1.1),
            new(0x21, "PgUp", "Page Up", 1.1),
        ],
        [
            new(0x2E, "Del", "Delete", 1.1),
            new(0x23, "End", "End", 1.1),
            new(0x22, "PgDn", "Page Down", 1.1),
        ],
        [
            new(null, "", "", 3.3),
        ],
        [
            new(null, "", "", 1.1),
            new(0x26, "↑", "上方向键", 1.1),
            new(null, "", "", 1.1),
        ],
        [
            new(0x25, "←", "左方向键", 1.1),
            new(0x28, "↓", "下方向键", 1.1),
            new(0x27, "→", "右方向键", 1.1),
        ],
    ];

    // 标准 ANSI 104 键右侧小键盘区（4 列 × 5 行，含 2u 纵向 + / Enter 与 2u 横向 0）
    private static readonly NumpadKeySpec[] NumpadKeys =
    [
        new(0x90, "Num", "Num Lock", 0, 0),
        new(0x6F, "/", "小键盘 /", 0, 1),
        new(0x6A, "*", "小键盘 *", 0, 2),
        new(0x6D, "-", "小键盘 -", 0, 3),

        new(0x67, "7", "小键盘 7", 1, 0),
        new(0x68, "8", "小键盘 8", 1, 1),
        new(0x69, "9", "小键盘 9", 1, 2),
        new(0x6B, "+", "小键盘 +", 1, 3, RowSpan: 2),

        new(0x64, "4", "小键盘 4", 2, 0),
        new(0x65, "5", "小键盘 5", 2, 1),
        new(0x66, "6", "小键盘 6", 2, 2),

        new(0x61, "1", "小键盘 1", 3, 0),
        new(0x62, "2", "小键盘 2", 3, 1),
        new(0x63, "3", "小键盘 3", 3, 2),
        new(0xE8, "Ent", "小键盘 Enter", 3, 3, RowSpan: 2),

        new(0x60, "0", "小键盘 0", 4, 0, ColSpan: 2),
        new(0x6E, ".", "小键盘 .", 4, 2),
    ];

    public override Element Render()
    {
        // 所有 Hooks 严格位于顶部无条件调用
        var (mode, setMode) = UseState(NormalizeMode(Props.Mode));
        var (anchor, setAnchor) = UseState(Props.Anchor);
        var (period, setPeriod) = UseState<KeyboardPeriodDto?>(null, threadSafe: true);
        var (loading, setLoading) = UseState(true, threadSafe: true);
        var (errorText, setErrorText) = UseState<string?>(null, threadSafe: true);
        var (selectedVk, setSelectedVk) = UseState<int?>(null);
        var (full104Mode, setFull104Mode) = UseState(true);
        var (refreshTick, setRefreshTick) = UseState(0);

        var lastPropModeRef = UseRef(Props.Mode);
        var lastPropAnchorRef = UseRef(Props.Anchor);

        var isUltraWide = UseBreakpoint(1040);
        var isWide = UseBreakpoint(880);
        var isMedium = UseBreakpoint(640);

        // 外部路由状态变化时同步本地 mode / anchor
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

            if (period is null)
            {
                setLoading(true);
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    var res = await CoreBridge.GetKeyboardPeriodAsync(mode, anchor, cts.Token).ConfigureAwait(false);
                    if (disposed || cts.IsCancellationRequested) return;

                    Dispatch(() =>
                    {
                        if (res.IsOk && res.Data is not null)
                        {
                            setPeriod(res.Data);
                            setErrorText(null);
                        }
                        else
                        {
                            setErrorText(res.ErrorMessage ?? "无法读取键鼠统计数据");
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
        }, mode, anchor ?? string.Empty, Props.DataVersion, refreshTick);

        var keyMap = UseMemo<IReadOnlyDictionary<int, KeyHeatDto>>(() =>
        {
            var list = period?.Keys;
            if (list is null || list.Count == 0)
            {
                return new Dictionary<int, KeyHeatDto>();
            }
            var dict = new Dictionary<int, KeyHeatDto>(list.Count);
            foreach (var k in list)
            {
                dict[k.Vk] = k;
            }
            return dict;
        }, (object?)period ?? string.Empty);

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
            Props.OnRouteStateChanged(mode, nextAnchor);
        }

        void GoToday()
        {
            setAnchor(null);
            Props.OnRouteStateChanged(mode, null);
        }

        void RefreshNow() => setRefreshTick(refreshTick + 1);

        var rangeLabel = period?.RangeLabel ?? (string.IsNullOrWhiteSpace(anchor) ? "今天" : anchor);
        var canGoNext = period?.CanGoNext ?? !string.IsNullOrWhiteSpace(anchor);

        var headerBar = RenderCompactHeroHeader(
            period,
            modeIndex,
            rangeLabel,
            canGoNext,
            isWide,
            SwitchMode,
            StepPeriod,
            GoToday,
            RefreshNow);

        var bodyChildren = new List<Element> { headerBar.WithKey("kb-header") };

        if (!string.IsNullOrWhiteSpace(errorText))
        {
            bodyChildren.Add(
                (InfoBar("加载键鼠统计数据失败", errorText) with
                {
                    IsOpen = true,
                    IsClosable = true,
                    Severity = InfoBarSeverity.Warning,
                    ActionButtonContent = "重试",
                    OnActionButtonClick = RefreshNow,
                    OnClosed = () => setErrorText(null)
                })
                .WithKey("kb-err"));
        }

        if (loading && period is null)
        {
            bodyChildren.Add(
                VStack(12,
                    ProgressRing().Size(32, 32).HAlign(HorizontalAlignment.Center),
                    Body("正在汇总键盘与鼠标统计…").Foreground(Theme.SecondaryText).HAlign(HorizontalAlignment.Center)
                )
                .HAlign(HorizontalAlignment.Center)
                .Margin(0, 72, 0, 0)
                .WithKey("kb-loading"));
        }
        else if (period is not null)
        {
            // 1. 首屏视觉主角：全尺寸 ANSI 104 键立体热力图（原生 SelectorBar 切换 87 键 TKL）
            var showNumpad = full104Mode && isUltraWide;
            var showNavCluster = isWide;

            bodyChildren.Add(RenderKeyboardHeatmapCard(
                period,
                keyMap,
                selectedVk,
                vk => setSelectedVk(selectedVk == vk ? null : vk),
                () => setSelectedVk(null),
                full104Mode,
                setFull104Mode,
                isUltraWide,
                showNavCluster,
                showNumpad)
                .WithKey("kb-heatmap"));

            // 2. 底部 2×2 严格等高双栏卡片（左：快捷键立体键帽 / 鼠标行为；右：24h 分布 / 应用输入排行）
            var shortcutsCard = RenderShortcutsCard(period);
            var hourlyCard = RenderHourlyKeysCard(period);
            bodyChildren.Add(TwoColumnOrStack(shortcutsCard, hourlyCard, isWide, "kb-mid-row"));

            var mouseCard = RenderMouseDetailCard(period);
            var appInputsCard = RenderAppInputsCard(period);
            bodyChildren.Add(TwoColumnOrStack(mouseCard, appInputsCard, isWide, "kb-bot-row"));
        }

        return ScrollViewer(
            (FlexColumn(bodyChildren.ToArray()) with { RowGap = 16 })
                .FlexPadding(pageInset, 24, pageInset, 36)
        )
        .Landmark(AutomationLandmarkType.Main)
        .Set(ConfigureVerticalScroll);
    }

    /// <summary>
    /// 紧凑页头：左 28px SemiBold 标题 + 日期步进，右原生 SelectorBar + 36px 等宽按键大数字，基线整齐。
    /// </summary>
    private static Element RenderCompactHeroHeader(
        KeyboardPeriodDto? period,
        int modeIndex,
        string rangeLabel,
        bool canGoNext,
        bool isWide,
        Action<int> onModeChanged,
        Action<int> onStep,
        Action onToday,
        Action onRefresh)
    {
        var dateStepper = HStack(4,
            Button(FluentSystemIcons.Glyph(FluentSystemIcons.ChevronLeft, size: 14), () => onStep(-1))
                .SubtleButton().Size(32, 32).Padding(0).ToolTip("上一周期").AutomationName("上一周期"),
            Border(
                Caption(rangeLabel)
                    .SemiBold()
                    .Set(SetTabularNumerals)
                    .Foreground(Theme.PrimaryText)
                    .HAlign(HorizontalAlignment.Center)
                    .VAlign(VerticalAlignment.Center)
            )
            .MinWidth(112)
            .MinHeight(32)
            .Padding(12, 4, 12, 4)
            .CornerRadius(4)
            .Background(Theme.SubtleFill)
            .WithBorder(UsageCharts.CardStroke, 1)
            .VAlign(VerticalAlignment.Center),
            Button(FluentSystemIcons.Glyph(FluentSystemIcons.ChevronRight, size: 14), () => onStep(1))
                .SubtleButton().Size(32, 32).Padding(0).IsEnabled(canGoNext).ToolTip("下一周期").AutomationName("下一周期"),
            Button("今天", onToday)
                .MinHeight(32)
                .Padding(12, 4, 12, 4)
                .IsEnabled(canGoNext)
                .Margin(4, 0, 0, 0)
                .AutomationName("回到今天"),
            Button(FluentSystemIcons.Glyph(FluentSystemIcons.ArrowSync, size: 14), onRefresh)
                .SubtleButton().Size(32, 32).Padding(0).ToolTip("刷新键鼠统计").AutomationName("刷新键鼠统计")
        ).VAlign(VerticalAlignment.Center);

        var leftSide = VStack(8,
            Title("键盘与鼠标")
                .HeadingLevel(AutomationHeadingLevel.Level1),
            dateStepper);

        var modeSwitch = UsageCharts.SegmentedSwitch(
            PeriodModeLabels,
            modeIndex,
            onModeChanged,
            keyPrefix: "kb-mode")
            .VAlign(VerticalAlignment.Center);

        var keysValue = period?.Input.KeysText ?? "0";
        var keysHint = !string.IsNullOrWhiteSpace(period?.KeysConvertText)
            ? period!.KeysConvertText
            : (!string.IsNullOrWhiteSpace(period?.KeysDeltaText) ? period!.KeysDeltaText! : "仅计数，不记录按键内容");

        var heroReadout = VStack(2,
            HStack(6,
                TitleLarge(keysValue)
                    .FontSize(36)
                    .SemiBold()
                    .Set(SetTabularNumerals)
                    .Foreground(Theme.PrimaryText)
                    .VAlign(VerticalAlignment.Bottom),
                Body("次按键")
                    .Foreground(Theme.SecondaryText)
                    .Margin(0, 0, 0, 4)
                    .VAlign(VerticalAlignment.Bottom)
            ).HAlign(HorizontalAlignment.Right),
            Caption(keysHint)
                .TextTrimming(TextTrimming.CharacterEllipsis)
                .Foreground(Theme.SecondaryText)
                .HAlign(HorizontalAlignment.Right)
                .MaxWidth(260)
        ).VAlign(VerticalAlignment.Center);

        var rightSide = (FlexRow(modeSwitch, heroReadout) with
        {
            Wrap = FlexWrap.Wrap,
            ColumnGap = 16,
            RowGap = 8,
            AlignItems = FlexAlign.Center
        });

        if (isWide)
        {
            return (Grid(
                columns: [GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto],
                leftSide.Grid(column: 0).VAlign(VerticalAlignment.Center),
                rightSide.Grid(column: 1).HAlign(HorizontalAlignment.Right).VAlign(VerticalAlignment.Center)) with
            {
                ColumnSpacing = 16
            });
        }

        return VStack(12, leftSide, rightSide);
    }

    private Element RenderKeyboardHeatmapCard(
        KeyboardPeriodDto period,
        IReadOnlyDictionary<int, KeyHeatDto> keyMap,
        int? selectedVk,
        Action<int> onToggleKey,
        Action onClearSelection,
        bool full104Mode,
        Action<bool> setFull104Mode,
        bool canShowNumpad,
        bool showNavCluster,
        bool showNumpad)
    {
        var heatLegend = HStack(4,
            Caption("少").Foreground(Theme.TertiaryText).Margin(0, 0, 2, 0).VAlign(VerticalAlignment.Center),
            Border(Empty()).Size(12, 12).CornerRadius(2).Background(new SolidColorBrush(DataVizPalette.HeatLevelColor(0, Props.IsDark))),
            Border(Empty()).Size(12, 12).CornerRadius(2).Background(new SolidColorBrush(DataVizPalette.HeatLevelColor(1, Props.IsDark))),
            Border(Empty()).Size(12, 12).CornerRadius(2).Background(new SolidColorBrush(DataVizPalette.HeatLevelColor(2, Props.IsDark))),
            Border(Empty()).Size(12, 12).CornerRadius(2).Background(new SolidColorBrush(DataVizPalette.HeatLevelColor(3, Props.IsDark))),
            Border(Empty()).Size(12, 12).CornerRadius(2).Background(new SolidColorBrush(DataVizPalette.HeatLevelColor(4, Props.IsDark))),
            Caption("多").Foreground(Theme.TertiaryText).Margin(2, 0, 0, 0).VAlign(VerticalAlignment.Center)
        ).VAlign(VerticalAlignment.Center);

        var trailingControls = canShowNumpad
            ? HStack(12,
                UsageCharts.SegmentedSwitch(
                    KeyboardLayoutLabels,
                    full104Mode ? 0 : 1,
                    idx => setFull104Mode(idx == 0),
                    keyPrefix: "kb-lyt"),
                heatLegend).VAlign(VerticalAlignment.Center)
            : heatLegend;

        var subtitle = period.TopKeyLabel is not null && period.TopKeyCountText is not null
            ? $"最常按键：{period.TopKeyLabel}（{period.TopKeyCountText} 次） · 点击或悬停任意键帽查看频次"
            : "点击或悬停任意键帽查看周期内敲击频次";

        var header = UsageCharts.SwissSectionHeader(
            "按键热力图",
            subtitle,
            trailing: trailingControls);

        // 渲染单个立体键帽（按键宽与字符数自适应整数 10/11/12px 锐利字号，确保窄键帽多字符绝不裁边）
        Element BuildKeyCap(int vk, string capLabel, string fullName, double units, double? height, string key)
        {
            keyMap.TryGetValue(vk, out var heat);
            var level = heat?.Level ?? 0;
            var count = heat?.Count ?? 0;
            var countText = heat?.CountText ?? "0";
            var pctText = heat is not null ? $"{Math.Round(heat.Share * 100, 1):0.#}%" : "0%";
            var isSelected = selectedVk == vk;

            var fg = level >= 3
                ? UsageCharts.TextOnAccent
                : level > 0
                    ? Theme.PrimaryText
                    : Theme.SecondaryText;

            var isCompactKey = units <= 1.25 && capLabel.Length >= 3;
            var fontSize = isCompactKey
                ? (capLabel.Length >= 4 || units <= 1.0 ? 10.0 : 11.0)
                : 12.0;

            var labelEl = Caption(capLabel)
                .FontSize(fontSize)
                .TextWrapping(TextWrapping.NoWrap);

            if (level >= 2 || isSelected)
            {
                labelEl = labelEl.SemiBold();
            }

            var styledLabel = labelEl
                .Foreground(fg)
                .HAlign(HorizontalAlignment.Center)
                .VAlign(VerticalAlignment.Center);

            var capBorder = Border(styledLabel)
                .CornerRadius(4)
                .Padding(isCompactKey ? 0 : 1, 0, isCompactKey ? 0 : 1, 1)
                .BorderThickness(isSelected ? 2 : 1, isSelected ? 2 : 1, isSelected ? 2 : 1, 2)
                .BorderBrush(isSelected ? Theme.Accent : UsageCharts.KeyCapStroke)
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Stretch);

            capBorder = level == 0
                ? capBorder.Background(UsageCharts.KeyCapBackground)
                : capBorder.Background(new SolidColorBrush(DataVizPalette.HeatLevelColor(level, Props.IsDark)));

            var tip = count > 0
                ? $"{fullName}\n{countText} 次 · 占比 {pctText}"
                : $"{fullName}\n当前周期未按下";

            var capturedVk = vk;
            var capBtn = Button(capBorder, () => onToggleKey(capturedVk))
                .SubtleButton()
                .Padding(0)
                .Margin(2)
                .CornerRadius(4)
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Stretch)
                .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                .VerticalContentAlignment(VerticalAlignment.Stretch)
                .ToolTip(tip)
                .AutomationName(count > 0 ? $"{fullName}，{countText} 次，占比 {pctText}" : $"{fullName}，未按下")
                .WithKey(key);

            if (height is double h)
            {
                capBtn = capBtn.Height(h);
            }

            return capBtn;
        }

        // 构造单行键帽（主键区 + 可选导航区）
        Element BuildRow(int rowIndex, bool includeNav)
        {
            var mainSpecs = MainRows[rowIndex];
            var navSpecs = NavRows[rowIndex];
            var rowHeight = rowIndex == 0 ? 36.0 : KeyRowHeight;

            var cols = new List<GridSize>(mainSpecs.Length + (includeNav ? navSpecs.Length + 1 : 0));
            var cells = new List<Element>(cols.Capacity);

            void AppendSpecs(KeyCapSpec[] specs, string prefix)
            {
                for (var c = 0; c < specs.Length; c++)
                {
                    var spec = specs[c];
                    var colIdx = cols.Count;
                    cols.Add(GridSize.Star(spec.Units));

                    if (spec.Vk is not int vk)
                    {
                        cells.Add(Empty().Grid(column: colIdx).WithKey($"{prefix}-sp-{rowIndex}-{c}"));
                        continue;
                    }

                    cells.Add(BuildKeyCap(vk, spec.CapLabel, spec.FullName, spec.Units, rowHeight, $"vk-{prefix}-{rowIndex}-{c}-{vk}")
                        .Grid(column: colIdx));
                }
            }

            AppendSpecs(mainSpecs, "m");
            if (includeNav)
            {
                var gapIdx = cols.Count;
                cols.Add(GridSize.Star(ClusterGapUnits));
                cells.Add(Empty().Grid(column: gapIdx).WithKey($"nav-gap-{rowIndex}"));
                AppendSpecs(navSpecs, "n");
            }

            return Grid(columns: cols.ToArray(), rows: [GridSize.Auto], cells.ToArray())
                .WithKey($"kb-row-{rowIndex}");
        }

        Element keyboardGrid;
        if (showNumpad)
        {
            // 104 全键盘：左侧（Main 15u + Gap 0.35u + Nav 3.3u = 18.65u），间隙 0.35u，右侧小键盘 4.2u
            var funcRow = BuildRow(0, includeNav: true);
            var leftBodyRows = VStack(0,
                BuildRow(1, includeNav: true),
                BuildRow(2, includeNav: true),
                BuildRow(3, includeNav: true),
                BuildRow(4, includeNav: true),
                BuildRow(5, includeNav: true));

            var numCells = new Element[NumpadKeys.Length];
            for (var i = 0; i < NumpadKeys.Length; i++)
            {
                var nk = NumpadKeys[i];
                numCells[i] = BuildKeyCap(nk.Vk, nk.CapLabel, nk.FullName, nk.ColSpan, height: null, $"vk-num-{nk.Vk}")
                    .Grid(row: nk.Row, column: nk.Col, rowSpan: nk.RowSpan, columnSpan: nk.ColSpan);
            }

            var numpadGrid = Grid(
                columns: [GridSize.Star(), GridSize.Star(), GridSize.Star(), GridSize.Star()],
                rows:
                [
                    GridSize.Px(KeyRowOuterHeight),
                    GridSize.Px(KeyRowOuterHeight),
                    GridSize.Px(KeyRowOuterHeight),
                    GridSize.Px(KeyRowOuterHeight),
                    GridSize.Px(KeyRowOuterHeight),
                ],
                numCells)
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Stretch);

            var topFuncAligned = Grid(
                columns: [GridSize.Star(18.65), GridSize.Star(ClusterGapUnits), GridSize.Star(4.2)],
                rows: [GridSize.Auto],
                funcRow.Grid(column: 0),
                Empty().Grid(column: 1),
                Empty().Grid(column: 2))
                .Margin(0, 0, 0, 8);

            var lowerAligned = Grid(
                columns: [GridSize.Star(18.65), GridSize.Star(ClusterGapUnits), GridSize.Star(4.2)],
                rows: [GridSize.Auto],
                leftBodyRows.Grid(column: 0),
                Empty().Grid(column: 1),
                numpadGrid.Grid(column: 2));

            keyboardGrid = VStack(0, topFuncAligned, lowerAligned);
        }
        else
        {
            var rows = new Element[6];
            for (var r = 0; r < 6; r++)
            {
                rows[r] = BuildRow(r, includeNav: showNavCluster)
                    .Margin(0, r == 1 ? 8 : 0, 0, 0);
            }
            keyboardGrid = VStack(0, rows);
        }

        var keyboardBoard = Border(keyboardGrid)
            .Background(Theme.SubtleFill)
            .WithBorder(UsageCharts.CardStroke, 1)
            .CornerRadius(8)
            .Padding(12);

        // 底部摘要条：选中键位详情 或 Top 6 高频键胶囊
        Element footerStrip;
        if (selectedVk is int selVk)
        {
            keyMap.TryGetValue(selVk, out var selHeat);
            var selName = selHeat?.Label ?? FindSpecName(selVk);
            var selDesc = selHeat is not null
                ? $"{selHeat.CountText} 次 · 占总敲击 {Math.Round(selHeat.Share * 100, 1):0.#}% · 热度 {selHeat.Level}/4"
                : "当前周期无按下记录";

            footerStrip = (Grid(
                columns: [GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto],
                HStack(10,
                    UsageCharts.SculptedKeyCap(selName),
                    BodyStrong(selDesc).Set(SetTabularNumerals).Foreground(Theme.PrimaryText).VAlign(VerticalAlignment.Center)
                ).VAlign(VerticalAlignment.Center).Grid(column: 0),
                Button("清除选中", onClearSelection)
                    .SubtleButton()
                    .Padding(10, 4, 10, 4)
                    .AutomationName("清除选中的键位")
                    .Grid(column: 1)
            ) with
            {
                ColumnSpacing = 12
            });
        }
        else if (period.Keys.Count > 0)
        {
            var topChips = new List<Element>
            {
                Caption("高频键位").Foreground(Theme.SecondaryText).VAlign(VerticalAlignment.Center).WithKey("top-k-lbl")
            };
            foreach (var k in period.Keys.Take(6))
            {
                var capturedVk = k.Vk;
                topChips.Add(
                    Button(
                        HStack(6,
                            Caption(k.Label).SemiBold().Foreground(Theme.PrimaryText),
                            Caption(k.CountText).Set(SetTabularNumerals).Foreground(Theme.SecondaryText)
                        ),
                        () => onToggleKey(capturedVk))
                    .SubtleButton()
                    .Padding(8, 4, 8, 4)
                    .CornerRadius(4)
                    .AutomationName($"定位高频键 {k.Label}，{k.CountText} 次")
                    .WithKey($"top-k-{k.Vk}"));
            }

            footerStrip = FlexRow(topChips.ToArray()) with
            {
                Wrap = FlexWrap.Wrap,
                ColumnGap = 6,
                RowGap = 4,
                AlignItems = FlexAlign.Center
            };
        }
        else
        {
            footerStrip = Caption("当前周期尚无按键热力图记录。").Foreground(Theme.SecondaryText);
        }

        var privacyFoot = HStack(6,
            FluentSystemIcons.Glyph(FluentSystemIcons.Shield, size: 13, foreground: Theme.TertiaryText),
            Caption("只统计次数与白名单组合键，绝不记录输入内容或按键顺序")
                .Foreground(Theme.TertiaryText)
        ).VAlign(VerticalAlignment.Center);

        return UsageCharts.SwissCard(
            VStack(16,
                header,
                keyboardBoard,
                footerStrip,
                privacyFoot));
    }

    private static Element RenderShortcutsCard(KeyboardPeriodDto period)
    {
        var subtitle = period.TotalShortcuts > 0
            ? $"仅统计白名单组合键 · 合计 {period.TotalShortcutsText} 次"
            : "仅统计 Ctrl / Alt / Win 白名单组合键";

        var header = UsageCharts.SwissSectionHeader("常用快捷键", subtitle);

        if (period.Shortcuts.Count == 0)
        {
            return UsageCharts.SwissCard(
                Grid(
                    columns: [GridSize.Star()],
                    rows: [GridSize.Auto, GridSize.Star()],
                    header.Margin(0, 0, 0, 12).Grid(row: 0),
                    Body("当前周期内暂无快捷键使用记录。")
                        .Foreground(Theme.SecondaryText)
                        .VAlign(VerticalAlignment.Top)
                        .Margin(0, 8, 0, 8)
                        .Grid(row: 1)))
                .VAlign(VerticalAlignment.Stretch);
        }

        var top = period.Shortcuts.Take(8).ToList();
        var maxCount = Math.Max(1L, top[0].Count);
        var rows = new List<Element>(top.Count);

        for (var i = 0; i < top.Count; i++)
        {
            var item = top[i];
            var ratio = Math.Clamp((double)item.Count / maxCount, 0.03, 1.0);
            var pctText = $"{Math.Round(item.Share * 100, 1):0.#}%";

            var bar = Border(
                Grid(
                    columns: [GridSize.Star(ratio), GridSize.Star(Math.Max(0.001, 1.0 - ratio))],
                    rows: [GridSize.Px(4)],
                    Border(Empty()).CornerRadius(2).Background(Theme.Accent).Grid(column: 0),
                    Empty().Grid(column: 1)
                )
            )
            .Height(4)
            .CornerRadius(2)
            .Background(Theme.SubtleFill)
            .VAlign(VerticalAlignment.Center);

            var row = (Grid(
                columns: [GridSize.Px(156), GridSize.Star(), GridSize.Px(92)],
                rows: [GridSize.Auto],
                UsageCharts.ShortcutKeyCapCombo(item.Combo).VAlign(VerticalAlignment.Center).Grid(column: 0),
                bar.Grid(column: 1),
                HStack(6,
                    BodyStrong(item.CountText).Set(SetTabularNumerals),
                    Caption(pctText).TextAlignment(TextAlignment.Right).Set(SetTabularNumerals).Foreground(Theme.SecondaryText).MinWidth(38)
                ).HAlign(HorizontalAlignment.Right).VAlign(VerticalAlignment.Center).Grid(column: 2)
            ) with
            {
                ColumnSpacing = 12
            })
            .MinHeight(36)
            .Padding(0, 4, 0, 4)
            .ToolTip($"{item.Combo}：{item.CountText} 次（占全部白名单快捷键 {pctText}）")
            .WithKey($"sc-{item.Combo}");

            rows.Add(row);
        }

        return UsageCharts.SwissCard(
            Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Star()],
                header.Margin(0, 0, 0, 16).Grid(row: 0),
                VStack(2, rows.ToArray()).VAlign(VerticalAlignment.Top).Grid(row: 1)))
            .VAlign(VerticalAlignment.Stretch);
    }

    private Element RenderHourlyKeysCard(KeyboardPeriodDto period)
    {
        var activeHours = period.HourlyKeys.Count(v => v > 0);
        var peakText = period.PeakHour is byte ph
            ? $"{ph:D2}:00 – {(ph + 1) % 24:D2}:00"
            : "—";

        var subtitle = period.PeakHour is byte p
            ? $"峰值时段 {p:D2}:00 – {(p + 1) % 24:D2}:00（{FormatCompactCount(period.PeakHourKeys)} 次）"
            : "按本地整点统计敲击次数";

        var header = UsageCharts.SwissSectionHeader("24 小时敲击分布", subtitle);

        var chart = UsageCharts.HourlyCountBarChart(
            period.HourlyKeys,
            Props.IsDark,
            unitLabel: "次",
            maxHeight: 164);

        var summaryStrip = Border(
            (Grid(
                columns: [GridSize.Star(), GridSize.Star(), GridSize.Star(1.2)],
                rows: [GridSize.Auto],
                RenderMiniStat("区间按键", period.Input.KeysText).Grid(column: 0),
                RenderMiniStat("活跃时段", $"{activeHours} / 24 小时").Grid(column: 1),
                RenderMiniStat("峰值时段", peakText).Grid(column: 2)
            ) with
            {
                ColumnSpacing = 12
            })
        )
        .Background(Theme.SubtleFill)
        .WithBorder(UsageCharts.CardStroke, 1)
        .CornerRadius(4)
        .Padding(12);

        return UsageCharts.SwissCard(
            Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                header.Margin(0, 0, 0, 16).Grid(row: 0),
                chart.VAlign(VerticalAlignment.Center).Margin(0, 8, 0, 16).Grid(row: 1),
                summaryStrip.Grid(row: 2)
            ))
            .VAlign(VerticalAlignment.Stretch);
    }

    private static Element RenderMouseDetailCard(KeyboardPeriodDto period)
    {
        var inp = period.Input;
        var totalClicks = inp.Clicks;

        var header = UsageCharts.SwissSectionHeader(
            "鼠标行为分布",
            "左/右/中键点击构成、滚轮与桌面移动距离");

        var leftColor = DataVizPalette.ColorAt(0);
        var rightColor = DataVizPalette.ColorAt(1);
        var midColor = DataVizPalette.ColorAt(4);

        string Pct(long part) => totalClicks > 0 ? $"{Math.Round((double)part / totalClicks * 100, 1):0.#}%" : "0%";

        Element clickBar;
        if (totalClicks <= 0)
        {
            clickBar = Border(Empty())
                .Height(8)
                .CornerRadius(4)
                .Background(Theme.SubtleFill)
                .AutomationName("鼠标点击比例条，暂无点击记录");
        }
        else
        {
            var segCols = new List<GridSize>(3);
            var segNodes = new List<Element>(3);

            void AddSeg(long count, Windows.UI.Color color, string key, string label)
            {
                if (count <= 0) return;
                var idx = segCols.Count;
                var segText = $"{label}：{count:N0} 次（{Math.Round((double)count / totalClicks * 100, 1):0.#}%）";
                segCols.Add(GridSize.Star(Math.Max(0.02, (double)count / totalClicks)));
                segNodes.Add(Border(Empty())
                    .Background(new SolidColorBrush(color))
                    .ToolTip(segText)
                    .AutomationName(segText)
                    .Grid(column: idx)
                    .WithKey(key));
            }

            AddSeg(inp.Lclick, leftColor, "mc-l", "左键");
            AddSeg(inp.Rclick, rightColor, "mc-r", "右键");
            AddSeg(inp.Mclick, midColor, "mc-m", "中键");

            clickBar = Border(
                (Grid(columns: segCols.ToArray(), rows: [GridSize.Px(8)], segNodes.ToArray()) with
                {
                    ColumnSpacing = 2
                })
            )
            .Height(8)
            .CornerRadius(4)
            .Background(Theme.SubtleFill)
            .AutomationName($"鼠标点击比例：左键 {inp.Lclick:N0} 次（{Pct(inp.Lclick)}），右键 {inp.Rclick:N0} 次（{Pct(inp.Rclick)}），中键 {inp.Mclick:N0} 次（{Pct(inp.Mclick)}）");
        }

        Element ClickLegendItem(string name, long count, Windows.UI.Color color, string key) =>
            VStack(2,
                HStack(6,
                    Border(Empty()).Size(8, 8).CornerRadius(4).Background(new SolidColorBrush(color)).VAlign(VerticalAlignment.Center),
                    Caption(name).Foreground(Theme.SecondaryText)
                ),
                BodyStrong(FormatCompactCount(count)).Set(SetTabularNumerals),
                Caption(Pct(count)).Set(SetTabularNumerals).Foreground(Theme.TertiaryText)
            ).WithKey(key);

        var clickLegend = (Grid(
            columns: [GridSize.Star(), GridSize.Star(), GridSize.Star()],
            rows: [GridSize.Auto],
            ClickLegendItem("左键点击", inp.Lclick, leftColor, "ml-l").Grid(column: 0),
            ClickLegendItem("右键点击", inp.Rclick, rightColor, "ml-r").Grid(column: 1),
            ClickLegendItem("中键点击", inp.Mclick, midColor, "ml-m").Grid(column: 2)
        ) with
        {
            ColumnSpacing = 12
        });

        var scrollDesc = !string.IsNullOrWhiteSpace(period.ScrollConvertText)
            ? period.ScrollConvertText
            : $"估算垂直滚动约 {period.ScrollDistanceText}";
        var mouseDesc = !string.IsNullOrWhiteSpace(period.MouseConvertText)
            ? period.MouseConvertText
            : (period.MouseDeltaText ?? "估算桌面指针移动距离");

        var metricBoxes = (Grid(
            columns: [GridSize.Star(), GridSize.Star()],
            rows: [GridSize.Auto],
            Border(
                VStack(4,
                    Caption("滚轮滚动").Foreground(Theme.SecondaryText),
                    Subtitle($"{FormatCompactCount(inp.Scroll)} 格").Set(SetTabularNumerals),
                    Caption(scrollDesc)
                        .TextWrapping(TextWrapping.WrapWholeWords)
                        .Foreground(Theme.TertiaryText)
                )
            )
            .Background(Theme.SubtleFill)
            .WithBorder(UsageCharts.CardStroke, 1)
            .CornerRadius(4)
            .Padding(12)
            .VAlign(VerticalAlignment.Stretch)
            .Grid(column: 0),
            Border(
                VStack(4,
                    Caption("鼠标移动里程").Foreground(Theme.SecondaryText),
                    Subtitle(inp.MouseDistanceText).Set(SetTabularNumerals),
                    Caption(mouseDesc)
                        .TextWrapping(TextWrapping.WrapWholeWords)
                        .Foreground(Theme.TertiaryText)
                )
            )
            .Background(Theme.SubtleFill)
            .WithBorder(UsageCharts.CardStroke, 1)
            .CornerRadius(4)
            .Padding(12)
            .VAlign(VerticalAlignment.Stretch)
            .Grid(column: 1)
        ) with
        {
            ColumnSpacing = 12
        });

        var keyPerClick = totalClicks > 0
            ? $"{(double)inp.Keys / totalClicks:0.#} : 1"
            : "—";
        var avgMetricLabel = period.Mode == "day" ? "周期点击" : "日均敲击";
        var avgMetricValue = period.Mode == "day" ? inp.ClicksText : $"{period.DailyAvgKeysText} 次";
        var lrRatio = inp.Rclick > 0
            ? $"{(double)inp.Lclick / inp.Rclick:0.#} : 1"
            : (inp.Lclick > 0 ? "全左键" : "—");

        var summaryStrip = Border(
            (Grid(
                columns: [GridSize.Star(), GridSize.Star(), GridSize.Star()],
                rows: [GridSize.Auto],
                RenderMiniStat(avgMetricLabel, avgMetricValue).Grid(column: 0),
                RenderMiniStat("左右键比", lrRatio).Grid(column: 1),
                RenderMiniStat("键击 / 点击", keyPerClick).Grid(column: 2)
            ) with
            {
                ColumnSpacing = 12
            })
        )
        .Background(Theme.SubtleFill)
        .WithBorder(UsageCharts.CardStroke, 1)
        .CornerRadius(4)
        .Padding(12);

        return UsageCharts.SwissCard(
            Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Auto, GridSize.Star(), GridSize.Auto],
                header.Margin(0, 0, 0, 16).Grid(row: 0),
                VStack(12, clickBar, clickLegend).Margin(0, 0, 0, 16).Grid(row: 1),
                metricBoxes.VAlign(VerticalAlignment.Top).Margin(0, 0, 0, 16).Grid(row: 2),
                summaryStrip.Grid(row: 3)
            ))
            .VAlign(VerticalAlignment.Stretch);
    }

    private Element RenderAppInputsCard(KeyboardPeriodDto period)
    {
        var header = UsageCharts.SwissSectionHeader(
            "应用输入排行",
            "按键盘敲击排序 Top 6 · 点击进入应用详情（鼠标侧键可一键返回）");

        if (period.AppInputs.Count == 0)
        {
            return UsageCharts.SwissCard(
                Grid(
                    columns: [GridSize.Star()],
                    rows: [GridSize.Auto, GridSize.Star()],
                    header.Margin(0, 0, 0, 12).Grid(row: 0),
                    Body("当前周期内暂无应用级键鼠输入记录。")
                        .Foreground(Theme.SecondaryText)
                        .VAlign(VerticalAlignment.Top)
                        .Margin(0, 8, 0, 8)
                        .Grid(row: 1)))
                .VAlign(VerticalAlignment.Stretch);
        }

        var topApps = period.AppInputs.Take(6).ToList();
        var rows = new List<Element>(topApps.Count);
        for (var i = 0; i < topApps.Count; i++)
        {
            var app = topApps[i];
            var capturedId = app.AppId;
            var pctText = $"{Math.Round(app.KeyShare * 100)}%";
            var shareClamped = Math.Clamp(app.KeyShare, 0.02, 1.0);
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

            var subLine = $"点击 {app.ClicksText} · 里程 {app.MouseDistanceText}";
            var rowContent = (Grid(
                columns: [GridSize.Px(32), GridSize.Star(), GridSize.Px(84), GridSize.Px(14)],
                rows: [GridSize.Auto],
                UsageCharts.AppIcon(app.IconPath, app.ColorIndex, 28)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 0),
                VStack(4,
                    Grid(
                        columns: [GridSize.Star(), GridSize.Auto],
                        rows: [GridSize.Auto],
                        BodyStrong(app.Name)
                            .TextWrapping(TextWrapping.NoWrap)
                            .TextTrimming(TextTrimming.CharacterEllipsis)
                            .ToolTip($"{app.Name} ({app.ExeName})\n{subLine}")
                            .Grid(column: 0),
                        Caption(pctText)
                            .Set(SetTabularNumerals)
                            .Foreground(Theme.SecondaryText)
                            .Margin(8, 0, 0, 0)
                            .Grid(column: 1)
                    ),
                    progressTrack,
                    Caption(subLine)
                        .TextWrapping(TextWrapping.NoWrap)
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .Set(SetTabularNumerals)
                        .Foreground(Theme.TertiaryText)
                ).VAlign(VerticalAlignment.Center).Grid(column: 1),
                BodyStrong($"{app.KeysText} 键")
                    .Set(SetTabularNumerals)
                    .Foreground(Theme.PrimaryText)
                    .HAlign(HorizontalAlignment.Right)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 2),
                FluentSystemIcons.Glyph(FluentSystemIcons.ChevronRight, size: 12, foreground: Theme.TertiaryText)
                    .HAlign(HorizontalAlignment.Right)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 3)
            ) with
            {
                ColumnSpacing = 12
            });

            rows.Add(
                Button(rowContent, () => Props.OnOpenAppDetail(capturedId, period.Mode, period.Anchor))
                    .SubtleButton()
                    .Padding(8, 8, 8, 8)
                    .Margin(-8, 0, -8, 0)
                    .MinHeight(52)
                    .HAlign(HorizontalAlignment.Stretch)
                    .HorizontalContentAlignment(HorizontalAlignment.Stretch)
                    .PositionInSet(i + 1, topApps.Count)
                    .AutomationName($"{app.Name}，按键 {app.KeysText} 次，{subLine}，点击查看应用详情")
                    .WithKey($"kb-app-{app.AppId}"));
        }

        return UsageCharts.SwissCard(
            Grid(
                columns: [GridSize.Star()],
                rows: [GridSize.Auto, GridSize.Star()],
                header.Margin(0, 0, 0, 12).Grid(row: 0),
                VStack(2, rows.ToArray()).VAlign(VerticalAlignment.Top).Grid(row: 1)))
            .VAlign(VerticalAlignment.Stretch);
    }

    private static Element TwoColumnOrStack(
        Element left,
        Element right,
        bool isWide,
        string key) =>
        isWide
            ? (Grid(
                columns: [GridSize.Star(1), GridSize.Star(1)],
                rows: [GridSize.Auto],
                left.VAlign(VerticalAlignment.Stretch).Grid(column: 0),
                right.VAlign(VerticalAlignment.Stretch).Grid(column: 1)) with
            {
                ColumnSpacing = 16
            }).WithKey(key)
            : VStack(16, left, right).WithKey(key);

    private static string FindSpecName(int vk)
    {
        foreach (var row in MainRows)
            foreach (var spec in row)
                if (spec.Vk == vk) return spec.FullName;
        foreach (var row in NavRows)
            foreach (var spec in row)
                if (spec.Vk == vk) return spec.FullName;
        foreach (var nk in NumpadKeys)
            if (nk.Vk == vk) return nk.FullName;
        return $"VK 0x{vk:X2}";
    }

    private static Element RenderMiniStat(string label, string value) =>
        VStack(2,
            Caption(label).Foreground(Theme.SecondaryText),
            BodyStrong(value)
                .TextWrapping(TextWrapping.NoWrap)
                .TextTrimming(TextTrimming.CharacterEllipsis)
                .Set(SetTabularNumerals)
                .ToolTip(value)
        );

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

    private static string FormatCompactCount(long value)
    {
        if (value >= 1_000_000) return $"{value / 10_000.0:0.#} 万";
        return value.ToString("N0");
    }
}
