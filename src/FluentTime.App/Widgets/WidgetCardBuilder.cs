using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Windows.Widgets;
using FluentTime.App.Interop;

namespace FluentTime.App.Widgets;

public sealed class WidgetCardAppItem
{
    [JsonPropertyName("name")] public string Name { get; set; } = "—";
    [JsonPropertyName("duration")] public string Duration { get; set; } = "0m";
    [JsonPropertyName("shareAndDuration")] public string ShareAndDuration { get; set; } = "0%";
    [JsonPropertyName("iconUrl")] public string IconUrl { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
}

public sealed class WidgetCardAppPairRow
{
    [JsonPropertyName("leftName")] public string LeftName { get; set; } = "—";
    [JsonPropertyName("leftDuration")] public string LeftDuration { get; set; } = "0m";
    [JsonPropertyName("leftIconUrl")] public string LeftIconUrl { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("hasRight")] public bool HasRight { get; set; }
    [JsonPropertyName("rightName")] public string RightName { get; set; } = "—";
    [JsonPropertyName("rightDuration")] public string RightDuration { get; set; } = "0m";
    [JsonPropertyName("rightIconUrl")] public string RightIconUrl { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
}

public sealed class WidgetCardCategoryItem
{
    [JsonPropertyName("label")] public string Label { get; set; } = "—";
    [JsonPropertyName("shortDuration")] public string ShortDuration { get; set; } = "0m";
    [JsonPropertyName("dotUrl")] public string DotUrl { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
}

public sealed class WidgetCardShortcutPairRow
{
    [JsonPropertyName("leftCombo")] public string LeftCombo { get; set; } = "—";
    [JsonPropertyName("leftCount")] public string LeftCount { get; set; } = "0";
    [JsonPropertyName("hasRight")] public bool HasRight { get; set; }
    [JsonPropertyName("rightCombo")] public string RightCombo { get; set; } = "—";
    [JsonPropertyName("rightCount")] public string RightCount { get; set; } = "0";
}

public sealed class WidgetRingCardData
{
    [JsonPropertyName("screenDuration")] public string ScreenDuration { get; set; } = "—";
    [JsonPropertyName("deltaOrStatus")] public string DeltaOrStatus { get; set; } = "—";
    [JsonPropertyName("donutLight")] public string DonutLight { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("donutDark")] public string DonutDark { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("categories")] public List<WidgetCardCategoryItem> Categories { get; set; } = [];
    [JsonPropertyName("topAppsHeading")] public string TopAppsHeading { get; set; } = "Apps";
    [JsonPropertyName("statusShort")] public string StatusShort { get; set; } = "—";
    [JsonPropertyName("emptyTodayText")] public string EmptyTodayText { get; set; } = "FluentTime";
    [JsonPropertyName("hasTopApps")] public bool HasTopApps { get; set; }
    [JsonPropertyName("topApps")] public List<WidgetCardAppItem> TopApps { get; set; } = [];
    [JsonPropertyName("appGridRows")] public List<WidgetCardAppPairRow> AppGridRows { get; set; } = [];
    [JsonPropertyName("activeAppsLabel")] public string ActiveAppsLabel { get; set; } = "Apps";
    [JsonPropertyName("activeAppsValue")] public string ActiveAppsValue { get; set; } = "0";
    [JsonPropertyName("topCategoryLabel")] public string TopCategoryLabel { get; set; } = "Category";
    [JsonPropertyName("topCategoryValue")] public string TopCategoryValue { get; set; } = "—";
    [JsonPropertyName("longestAppLabel")] public string LongestAppLabel { get; set; } = "Top";
    [JsonPropertyName("longestAppValue")] public string LongestAppValue { get; set; } = "—";
    [JsonPropertyName("refreshAction")] public string RefreshAction { get; set; } = "Refresh";
    [JsonPropertyName("pauseAction")] public string PauseAction { get; set; } = "Pause";
    [JsonPropertyName("resumeAction")] public string ResumeAction { get; set; } = "Resume";
    [JsonPropertyName("startDaemonAction")] public string StartDaemonAction { get; set; } = "Start";
    [JsonPropertyName("canPause")] public bool CanPause { get; set; }
    [JsonPropertyName("canResume")] public bool CanResume { get; set; }
    [JsonPropertyName("canStartDaemon")] public bool CanStartDaemon { get; set; }
}

public sealed class WidgetBarsCardData
{
    [JsonPropertyName("todayHeading")] public string TodayHeading { get; set; } = "FluentTime";
    [JsonPropertyName("dateAndStatus")] public string DateAndStatus { get; set; } = "—";
    [JsonPropertyName("screenDuration")] public string ScreenDuration { get; set; } = "—";
    [JsonPropertyName("deltaOrStatus")] public string DeltaOrStatus { get; set; } = "—";
    [JsonPropertyName("hasDelta")] public bool HasDelta { get; set; }
    [JsonPropertyName("deltaText")] public string DeltaText { get; set; } = "—";
    [JsonPropertyName("barsLight")] public string BarsLight { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("barsDark")] public string BarsDark { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("tick0")] public string Tick0 { get; set; } = "0h";
    [JsonPropertyName("tick1")] public string Tick1 { get; set; } = "6h";
    [JsonPropertyName("tick2")] public string Tick2 { get; set; } = "12h";
    [JsonPropertyName("tick3")] public string Tick3 { get; set; } = "18h";
    [JsonPropertyName("hasCategories")] public bool HasCategories { get; set; }
    [JsonPropertyName("cat0Label")] public string Cat0Label { get; set; } = "—";
    [JsonPropertyName("cat0Duration")] public string Cat0Duration { get; set; } = "0m";
    [JsonPropertyName("cat0Dot")] public string Cat0Dot { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("hasCat1")] public bool HasCat1 { get; set; }
    [JsonPropertyName("cat1Label")] public string Cat1Label { get; set; } = "—";
    [JsonPropertyName("cat1Duration")] public string Cat1Duration { get; set; } = "0m";
    [JsonPropertyName("cat1Dot")] public string Cat1Dot { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("hasCat2")] public bool HasCat2 { get; set; }
    [JsonPropertyName("cat2Label")] public string Cat2Label { get; set; } = "—";
    [JsonPropertyName("cat2Duration")] public string Cat2Duration { get; set; } = "0m";
    [JsonPropertyName("cat2Dot")] public string Cat2Dot { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("emptyTodayText")] public string EmptyTodayText { get; set; } = "FluentTime";
    [JsonPropertyName("hasTopApps")] public bool HasTopApps { get; set; }
    [JsonPropertyName("topApps")] public List<WidgetCardAppItem> TopApps { get; set; } = [];
    [JsonPropertyName("appGridRows")] public List<WidgetCardAppPairRow> AppGridRows { get; set; } = [];
    [JsonPropertyName("refreshAction")] public string RefreshAction { get; set; } = "Refresh";
    [JsonPropertyName("pauseAction")] public string PauseAction { get; set; } = "Pause";
    [JsonPropertyName("resumeAction")] public string ResumeAction { get; set; } = "Resume";
    [JsonPropertyName("startDaemonAction")] public string StartDaemonAction { get; set; } = "Start";
    [JsonPropertyName("canPause")] public bool CanPause { get; set; }
    [JsonPropertyName("canResume")] public bool CanResume { get; set; }
    [JsonPropertyName("canStartDaemon")] public bool CanStartDaemon { get; set; }
}

public sealed class WidgetTrendsCardData
{
    [JsonPropertyName("dailyAvgLabel")] public string DailyAvgLabel { get; set; } = "7d avg";
    [JsonPropertyName("dailyAvgText")] public string DailyAvgText { get; set; } = "—";
    [JsonPropertyName("dailyAvgShort")] public string DailyAvgShort { get; set; } = "—";
    [JsonPropertyName("vsLastWeekLabel")] public string VsLastWeekLabel { get; set; } = "vs last wk";
    [JsonPropertyName("weekDeltaDisplay")] public string WeekDeltaDisplay { get; set; } = "—";
    [JsonPropertyName("streakLabel")] public string StreakLabel { get; set; } = "Streak";
    [JsonPropertyName("streakText")] public string StreakText { get; set; } = "0d";
    [JsonPropertyName("streakLine")] public string StreakLine { get; set; } = "—";
    [JsonPropertyName("rightMeta")] public string RightMeta { get; set; } = "—";
    [JsonPropertyName("weekTotalAndDelta")] public string WeekTotalAndDelta { get; set; } = "—";
    [JsonPropertyName("trendHeading")] public string TrendHeading { get; set; } = "7-day";
    [JsonPropertyName("peakHourLine")] public string PeakHourLine { get; set; } = "—";
    [JsonPropertyName("trendLight")] public string TrendLight { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("trendDark")] public string TrendDark { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("day0")] public string Day0 { get; set; } = "1";
    [JsonPropertyName("day1")] public string Day1 { get; set; } = "2";
    [JsonPropertyName("day2")] public string Day2 { get; set; } = "3";
    [JsonPropertyName("day3")] public string Day3 { get; set; } = "4";
    [JsonPropertyName("day4")] public string Day4 { get; set; } = "5";
    [JsonPropertyName("day5")] public string Day5 { get; set; } = "6";
    [JsonPropertyName("day6")] public string Day6 { get; set; } = "7";
    [JsonPropertyName("day0Today")] public bool Day0Today { get; set; }
    [JsonPropertyName("day1Today")] public bool Day1Today { get; set; }
    [JsonPropertyName("day2Today")] public bool Day2Today { get; set; }
    [JsonPropertyName("day3Today")] public bool Day3Today { get; set; }
    [JsonPropertyName("day4Today")] public bool Day4Today { get; set; }
    [JsonPropertyName("day5Today")] public bool Day5Today { get; set; }
    [JsonPropertyName("day6Today")] public bool Day6Today { get; set; }
    [JsonPropertyName("heatmap28dHeading")] public string Heatmap28dHeading { get; set; } = "28 days";
    [JsonPropertyName("totalDaysText")] public string TotalDaysText { get; set; } = "—";
    [JsonPropertyName("lessMoreLegend")] public string LessMoreLegend { get; set; } = "—";
    [JsonPropertyName("heatmapLight")] public string HeatmapLight { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("heatmapDark")] public string HeatmapDark { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("weekCategoriesHeading")] public string WeekCategoriesHeading { get; set; } = "Categories";
    [JsonPropertyName("topCategoriesInline")] public string TopCategoriesInline { get; set; } = "—";
    [JsonPropertyName("segBarLight")] public string SegBarLight { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("segBarDark")] public string SegBarDark { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("refreshAction")] public string RefreshAction { get; set; } = "Refresh";
    [JsonPropertyName("pauseAction")] public string PauseAction { get; set; } = "Pause";
    [JsonPropertyName("resumeAction")] public string ResumeAction { get; set; } = "Resume";
    [JsonPropertyName("startDaemonAction")] public string StartDaemonAction { get; set; } = "Start";
    [JsonPropertyName("canPause")] public bool CanPause { get; set; }
    [JsonPropertyName("canResume")] public bool CanResume { get; set; }
    [JsonPropertyName("canStartDaemon")] public bool CanStartDaemon { get; set; }
}

public sealed class WidgetInputCardData
{
    [JsonPropertyName("keysLabel")] public string KeysLabel { get; set; } = "Keys";
    [JsonPropertyName("keysText")] public string KeysText { get; set; } = "0";
    [JsonPropertyName("clicksLabel")] public string ClicksLabel { get; set; } = "Clicks";
    [JsonPropertyName("clicksText")] public string ClicksText { get; set; } = "0";
    [JsonPropertyName("mouseLabel")] public string MouseLabel { get; set; } = "Mouse";
    [JsonPropertyName("mouseText")] public string MouseText { get; set; } = "0 m";
    [JsonPropertyName("lclickLabel")] public string LclickLabel { get; set; } = "L-Click";
    [JsonPropertyName("lclickText")] public string LclickText { get; set; } = "0";
    [JsonPropertyName("rclickLabel")] public string RclickLabel { get; set; } = "R-Click";
    [JsonPropertyName("rclickText")] public string RclickText { get; set; } = "0";
    [JsonPropertyName("scrollLabel")] public string ScrollLabel { get; set; } = "Scroll";
    [JsonPropertyName("scrollText")] public string ScrollText { get; set; } = "0";
    [JsonPropertyName("keysDeltaOrPeak")] public string KeysDeltaOrPeak { get; set; } = "—";
    [JsonPropertyName("keysDeltaOrStatus")] public string KeysDeltaOrStatus { get; set; } = "—";
    [JsonPropertyName("hourlyKeysHeading")] public string HourlyKeysHeading { get; set; } = "24h";
    [JsonPropertyName("peakHourText")] public string PeakHourText { get; set; } = "—";
    [JsonPropertyName("tick0")] public string Tick0 { get; set; } = "0h";
    [JsonPropertyName("tick1")] public string Tick1 { get; set; } = "6h";
    [JsonPropertyName("tick2")] public string Tick2 { get; set; } = "12h";
    [JsonPropertyName("tick3")] public string Tick3 { get; set; } = "18h";
    [JsonPropertyName("keysChartLight")] public string KeysChartLight { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("keysChartDark")] public string KeysChartDark { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("keyHeatmapHeading")] public string KeyHeatmapHeading { get; set; } = "Keyboard";
    [JsonPropertyName("privacyKeysNote")] public string PrivacyKeysNote { get; set; } = "Counts only";
    [JsonPropertyName("ansiChartLight")] public string AnsiChartLight { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("ansiChartDark")] public string AnsiChartDark { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("shortcutsHeading")] public string ShortcutsHeading { get; set; } = "Shortcuts";
    [JsonPropertyName("emptyTodayText")] public string EmptyTodayText { get; set; } = "FluentTime";
    [JsonPropertyName("hasShortcuts")] public bool HasShortcuts { get; set; }
    [JsonPropertyName("shortcutRows")] public List<WidgetCardShortcutPairRow> ShortcutRows { get; set; } = [];
    [JsonPropertyName("refreshAction")] public string RefreshAction { get; set; } = "Refresh";
    [JsonPropertyName("pauseAction")] public string PauseAction { get; set; } = "Pause";
    [JsonPropertyName("resumeAction")] public string ResumeAction { get; set; } = "Resume";
    [JsonPropertyName("startDaemonAction")] public string StartDaemonAction { get; set; } = "Start";
    [JsonPropertyName("canPause")] public bool CanPause { get; set; }
    [JsonPropertyName("canResume")] public bool CanResume { get; set; }
    [JsonPropertyName("canStartDaemon")] public bool CanStartDaemon { get; set; }
}

/// <summary>
/// 4 款正交 Windows 11 小组件 × 3 尺寸（共 12 套）按需精简 Adaptive Cards 1.5 模板与零反射数据构建器：
/// - FluentTimeRing（今日圆环构成）、FluentTimeBars（24h 分类堆叠双色分栏）、FluentTimeTrends（7d 均值走势 + 28d 热力图）、FluentTimeInput（键鼠遥测 + 61 键热力图 + 白名单快捷键）
/// - 按 (definitionId, size) 仅编码当前尺寸所需的 1~2 张 PNG 图表与应用图标，单次 JSON &lt; 30 KB
/// - 严禁在同一节点混用 $data 与父作用域 $when；严禁 separator: true 生硬分割线；全程 System.Text.Json Source Generator
/// </summary>
internal static class WidgetCardBuilder
{
    public static string GetTemplate(string? definitionId, WidgetSize size) =>
        FluentTimeWidgetProvider.NormalizeDefinitionId(definitionId) switch
        {
            FluentTimeWidgetProvider.RingDefinitionId => size switch
            {
                WidgetSize.Small => RingSmallTemplate,
                WidgetSize.Large => RingLargeTemplate,
                _ => RingMediumTemplate,
            },
            FluentTimeWidgetProvider.TrendsDefinitionId => size switch
            {
                WidgetSize.Small => TrendsSmallTemplate,
                WidgetSize.Large => TrendsLargeTemplate,
                _ => TrendsMediumTemplate,
            },
            FluentTimeWidgetProvider.InputDefinitionId => size switch
            {
                WidgetSize.Small => InputSmallTemplate,
                WidgetSize.Large => InputLargeTemplate,
                _ => InputMediumTemplate,
            },
            _ => size switch
            {
                WidgetSize.Small => BarsSmallTemplate,
                WidgetSize.Large => BarsLargeTemplate,
                _ => BarsMediumTemplate,
            },
        };

    public static string BuildDataJson(WidgetSummaryDto summary, string? definitionId, WidgetSize size) =>
        FluentTimeWidgetProvider.NormalizeDefinitionId(definitionId) switch
        {
            FluentTimeWidgetProvider.RingDefinitionId => BuildRingDataJson(summary, size),
            FluentTimeWidgetProvider.TrendsDefinitionId => BuildTrendsDataJson(summary, size),
            FluentTimeWidgetProvider.InputDefinitionId => BuildInputDataJson(summary, size),
            _ => BuildBarsDataJson(summary, size),
        };

    public static string BuildFallbackDataJson(string? definitionId, WidgetSize size, string? message)
    {
        _ = size;
        var msg = NonEmpty(message, "FluentTime");
        return FluentTimeWidgetProvider.NormalizeDefinitionId(definitionId) switch
        {
            FluentTimeWidgetProvider.RingDefinitionId => JsonSerializer.Serialize(
                new WidgetRingCardData
                {
                    ScreenDuration = "—",
                    DeltaOrStatus = msg,
                    EmptyTodayText = msg,
                },
                AppJsonContext.Default.WidgetRingCardData),
            FluentTimeWidgetProvider.TrendsDefinitionId => JsonSerializer.Serialize(
                new WidgetTrendsCardData
                {
                    DailyAvgText = "—",
                    DailyAvgShort = "—",
                    RightMeta = msg,
                    TotalDaysText = msg,
                },
                AppJsonContext.Default.WidgetTrendsCardData),
            FluentTimeWidgetProvider.InputDefinitionId => JsonSerializer.Serialize(
                new WidgetInputCardData
                {
                    KeysDeltaOrPeak = msg,
                    KeysDeltaOrStatus = msg,
                    EmptyTodayText = msg,
                    PrivacyKeysNote = msg,
                },
                AppJsonContext.Default.WidgetInputCardData),
            _ => JsonSerializer.Serialize(
                new WidgetBarsCardData
                {
                    ScreenDuration = "—",
                    DeltaOrStatus = msg,
                    DateAndStatus = msg,
                    EmptyTodayText = msg,
                },
                AppJsonContext.Default.WidgetBarsCardData),
        };
    }

    private static string BuildRingDataJson(WidgetSummaryDto summary, WidgetSize size)
    {
        var labels = summary.Labels;
        var daemon = summary.Daemon;
        var statusShort = ResolveStatusShort(daemon, labels);
        var statusMeta = string.IsNullOrWhiteSpace(summary.UpdatedAtLabel)
            ? statusShort
            : $"{statusShort} · {summary.UpdatedAtLabel}";
        var deltaOrStatus = !string.IsNullOrWhiteSpace(summary.DeltaText)
            ? summary.DeltaText!
            : statusMeta;

        var (diameter, thickness, catLimit, appListLimit, useGrid) = size switch
        {
            WidgetSize.Small => (76, 13, 0, 2, false),
            WidgetSize.Large => (96, 16, 4, 0, true),
            _ => (92, 15, 3, 3, false),
        };

        var categories = new List<WidgetCardCategoryItem>(catLimit);
        for (var i = 0; i < summary.Categories.Count && i < catLimit; i++)
        {
            var cat = summary.Categories[i];
            categories.Add(new WidgetCardCategoryItem
            {
                Label = NonEmpty(cat.Label, "—"),
                ShortDuration = NonEmpty(cat.ShortDurationText, NonEmpty(cat.DurationText, "0m")),
                DotUrl = WidgetPngCharts.GetColorDotDataUri(cat.ColorIndex),
            });
        }

        var topApps = useGrid ? [] : BuildAppItems(summary.TopApps, appListLimit);
        var appGridRows = useGrid ? BuildAppPairRows(summary.TopApps, maxApps: 6) : [];

        var activeCount = Math.Max(summary.ActiveAppCount, summary.TopApps.Count);
        var topCategoryVal = summary.Categories.Count > 0 ? NonEmpty(summary.Categories[0].Label, "—") : "—";
        var longestAppVal = summary.TopApps.Count > 0 ? NonEmpty(summary.TopApps[0].Name, "—") : "—";

        var data = new WidgetRingCardData
        {
            ScreenDuration = NonEmpty(summary.ScreenDurationText, NonEmpty(summary.ScreenShortDurationText, "0m")),
            DeltaOrStatus = NonEmpty(deltaOrStatus, "—"),
            DonutLight = WidgetPngCharts.CreateDonutDataUri(summary.Categories, diameter, thickness, isDark: false),
            DonutDark = WidgetPngCharts.CreateDonutDataUri(summary.Categories, diameter, thickness, isDark: true),
            Categories = categories,
            TopAppsHeading = NonEmpty(labels.TopAppsHeading, "Apps"),
            StatusShort = statusShort,
            EmptyTodayText = NonEmpty(labels.EmptyTodayText, "FluentTime"),
            HasTopApps = summary.TopApps.Count > 0,
            TopApps = topApps,
            AppGridRows = appGridRows,
            ActiveAppsLabel = NonEmpty(labels.ActiveAppsLabel, "Apps"),
            ActiveAppsValue = activeCount.ToString(CultureInfo.InvariantCulture),
            TopCategoryLabel = NonEmpty(labels.TopCategoryLabel, "Category"),
            TopCategoryValue = topCategoryVal,
            LongestAppLabel = NonEmpty(labels.LongestAppLabel, "Top"),
            LongestAppValue = longestAppVal,
            RefreshAction = NonEmpty(labels.RefreshAction, "Refresh"),
            PauseAction = NonEmpty(labels.PauseAction, "Pause"),
            ResumeAction = NonEmpty(labels.ResumeAction, "Resume"),
            StartDaemonAction = NonEmpty(labels.StartDaemonAction, "Start"),
            CanPause = daemon.Running && !daemon.Paused,
            CanResume = daemon.Running && daemon.Paused,
            CanStartDaemon = !daemon.Running,
        };

        return JsonSerializer.Serialize(data, AppJsonContext.Default.WidgetRingCardData);
    }

    private static string BuildBarsDataJson(WidgetSummaryDto summary, WidgetSize size)
    {
        var labels = summary.Labels;
        var daemon = summary.Daemon;
        var statusShort = ResolveStatusShort(daemon, labels);
        var dateAndStatus = string.IsNullOrWhiteSpace(summary.DateLabel)
            ? statusShort
            : $"{summary.DateLabel} · {statusShort}";
        var hasDelta = !string.IsNullOrWhiteSpace(summary.DeltaText);
        var deltaOrStatus = hasDelta ? summary.DeltaText! : dateAndStatus;

        var (t0, t1, t2, t3) = Resolve24hTicks(labels.HourTicks);
        string barsLight;
        string barsDark;

        if (size == WidgetSize.Small)
        {
            var startHour = PickActive15HourStart(summary.HourlyBars);
            var suffix = ExtractHourSuffix(t0);
            t0 = $"{startHour}{suffix}";
            t1 = $"{startHour + 7}{suffix}";
            t2 = $"{startHour + 14}{suffix}";
            barsLight = WidgetPngCharts.CreateHourlyStackedDataUri(summary.HourlyBars, startHour, 15, 150, 46, isDark: false);
            barsDark = WidgetPngCharts.CreateHourlyStackedDataUri(summary.HourlyBars, startHour, 15, 150, 46, isDark: true);
        }
        else
        {
            var chartH = size == WidgetSize.Large ? 84 : 60;
            barsLight = WidgetPngCharts.CreateHourlyStackedDataUri(summary.HourlyBars, 0, 24, 264, chartH, isDark: false);
            barsDark = WidgetPngCharts.CreateHourlyStackedDataUri(summary.HourlyBars, 0, 24, 264, chartH, isDark: true);
        }

        var data = new WidgetBarsCardData
        {
            TodayHeading = NonEmpty(labels.TodayHeading, NonEmpty(labels.AppTitle, "FluentTime")),
            DateAndStatus = NonEmpty(dateAndStatus, "—"),
            ScreenDuration = size == WidgetSize.Small
                ? NonEmpty(summary.ScreenShortDurationText, NonEmpty(summary.ScreenDurationText, "0m"))
                : NonEmpty(summary.ScreenDurationText, NonEmpty(summary.ScreenShortDurationText, "0m")),
            DeltaOrStatus = NonEmpty(deltaOrStatus, "—"),
            HasDelta = hasDelta,
            DeltaText = hasDelta ? summary.DeltaText! : "—",
            BarsLight = barsLight,
            BarsDark = barsDark,
            Tick0 = t0,
            Tick1 = t1,
            Tick2 = t2,
            Tick3 = t3,
            HasCategories = summary.Categories.Count > 0,
            EmptyTodayText = NonEmpty(labels.EmptyTodayText, "FluentTime"),
            HasTopApps = summary.TopApps.Count > 0,
            TopApps = size == WidgetSize.Small ? BuildAppItems(summary.TopApps, maxApps: 3) : [],
            AppGridRows = size switch
            {
                WidgetSize.Medium => BuildAppPairRows(summary.TopApps, maxApps: 4),
                WidgetSize.Large => BuildAppPairRows(summary.TopApps, maxApps: 6),
                _ => [],
            },
            RefreshAction = NonEmpty(labels.RefreshAction, "Refresh"),
            PauseAction = NonEmpty(labels.PauseAction, "Pause"),
            ResumeAction = NonEmpty(labels.ResumeAction, "Resume"),
            StartDaemonAction = NonEmpty(labels.StartDaemonAction, "Start"),
            CanPause = daemon.Running && !daemon.Paused,
            CanResume = daemon.Running && daemon.Paused,
            CanStartDaemon = !daemon.Running,
        };

        if (summary.Categories.Count > 0)
        {
            var c0 = summary.Categories[0];
            data.Cat0Label = NonEmpty(c0.Label, "—");
            data.Cat0Duration = NonEmpty(c0.ShortDurationText, NonEmpty(c0.DurationText, "0m"));
            data.Cat0Dot = WidgetPngCharts.GetColorDotDataUri(c0.ColorIndex);
        }
        if (summary.Categories.Count > 1)
        {
            var c1 = summary.Categories[1];
            data.HasCat1 = true;
            data.Cat1Label = NonEmpty(c1.Label, "—");
            data.Cat1Duration = NonEmpty(c1.ShortDurationText, NonEmpty(c1.DurationText, "0m"));
            data.Cat1Dot = WidgetPngCharts.GetColorDotDataUri(c1.ColorIndex);
        }
        if (summary.Categories.Count > 2)
        {
            var c2 = summary.Categories[2];
            data.HasCat2 = true;
            data.Cat2Label = NonEmpty(c2.Label, "—");
            data.Cat2Duration = NonEmpty(c2.ShortDurationText, NonEmpty(c2.DurationText, "0m"));
            data.Cat2Dot = WidgetPngCharts.GetColorDotDataUri(c2.ColorIndex);
        }

        return JsonSerializer.Serialize(data, AppJsonContext.Default.WidgetBarsCardData);
    }

    private static string BuildTrendsDataJson(WidgetSummaryDto summary, WidgetSize size)
    {
        var labels = summary.Labels;
        var daemon = summary.Daemon;
        var trends = summary.Trends;

        var dailyAvgShort = NonEmpty(trends.DailyAvgShortText, NonEmpty(trends.DailyAvgText, "0m"));
        var dailyAvgText = NonEmpty(trends.DailyAvgText, dailyAvgShort);
        var weekDeltaDisplay = !string.IsNullOrWhiteSpace(trends.WeekDeltaText) ? trends.WeekDeltaText! : "—";
        var streakText = NonEmpty(trends.StreakText, "0d");
        var streakLabel = NonEmpty(labels.StreakLabel, "Streak");

        var rightMeta = !string.IsNullOrWhiteSpace(trends.WeekDeltaText)
            ? $"{trends.WeekDeltaText} · {streakText}"
            : $"{streakLabel} {streakText}";

        var weekTotalAndDelta = !string.IsNullOrWhiteSpace(trends.WeekDeltaText)
            ? $"{NonEmpty(trends.WeekTotalText, dailyAvgText)} · {trends.WeekDeltaText}"
            : NonEmpty(trends.WeekTotalText, dailyAvgText);

        var (trendW, trendH) = size switch
        {
            WidgetSize.Small => (266, 48),
            WidgetSize.Large => (252, 66),
            _ => (266, 64),
        };

        var heatmapLight = WidgetPngCharts.Transparent1x1DataUri;
        var heatmapDark = WidgetPngCharts.Transparent1x1DataUri;
        if (size is WidgetSize.Medium or WidgetSize.Large)
        {
            var heatH = size == WidgetSize.Large ? 58 : 54;
            heatmapLight = WidgetPngCharts.CreateHeatmap28dDataUri(trends.Heatmap28d, 252, heatH, isDark: false);
            heatmapDark = WidgetPngCharts.CreateHeatmap28dDataUri(trends.Heatmap28d, 252, heatH, isDark: true);
        }

        var segBarLight = WidgetPngCharts.Transparent1x1DataUri;
        var segBarDark = WidgetPngCharts.Transparent1x1DataUri;
        var topCategoriesInline = NonEmpty(labels.EmptyTodayText, "—");
        if (size == WidgetSize.Large)
        {
            segBarLight = WidgetPngCharts.CreateSegmentedBarDataUri(summary.Categories, 264, 10, isDark: false);
            segBarDark = WidgetPngCharts.CreateSegmentedBarDataUri(summary.Categories, 264, 10, isDark: true);
            if (summary.Categories.Count > 0)
            {
                var parts = new List<string>(Math.Min(3, summary.Categories.Count));
                for (var i = 0; i < summary.Categories.Count && i < 3; i++)
                {
                    var c = summary.Categories[i];
                    parts.Add($"{c.Label} {c.SharePercent}%");
                }
                topCategoriesInline = string.Join(" · ", parts);
            }
        }

        var peakLabel = NonEmpty(labels.PeakHourLabel, "Peak");
        var peakVal = NonEmpty(trends.PeakHourLabel, "—");
        var lessMore = (!string.IsNullOrWhiteSpace(labels.LessLabel) && !string.IsNullOrWhiteSpace(labels.MoreLabel))
            ? $"{labels.LessLabel} → {labels.MoreLabel}"
            : "0 → 4";

        var data = new WidgetTrendsCardData
        {
            DailyAvgLabel = NonEmpty(labels.DailyAvgLabel, "7d avg"),
            DailyAvgText = dailyAvgText,
            DailyAvgShort = dailyAvgShort,
            VsLastWeekLabel = NonEmpty(labels.VsLastWeekLabel, "vs last wk"),
            WeekDeltaDisplay = weekDeltaDisplay,
            StreakLabel = streakLabel,
            StreakText = streakText,
            StreakLine = $"{streakLabel} {streakText}",
            RightMeta = rightMeta,
            WeekTotalAndDelta = weekTotalAndDelta,
            TrendHeading = NonEmpty(labels.TrendHeading, "7-day"),
            PeakHourLine = $"{peakLabel} {peakVal}",
            TrendLight = WidgetPngCharts.CreateTrend7dDataUri(summary.Trend7d, trends.AvgRatio, trendW, trendH, isDark: false),
            TrendDark = WidgetPngCharts.CreateTrend7dDataUri(summary.Trend7d, trends.AvgRatio, trendW, trendH, isDark: true),
            Day0 = DayLabelAt(summary.Trend7d, 0),
            Day1 = DayLabelAt(summary.Trend7d, 1),
            Day2 = DayLabelAt(summary.Trend7d, 2),
            Day3 = DayLabelAt(summary.Trend7d, 3),
            Day4 = DayLabelAt(summary.Trend7d, 4),
            Day5 = DayLabelAt(summary.Trend7d, 5),
            Day6 = DayLabelAt(summary.Trend7d, 6),
            Day0Today = DayIsTodayAt(summary.Trend7d, 0),
            Day1Today = DayIsTodayAt(summary.Trend7d, 1),
            Day2Today = DayIsTodayAt(summary.Trend7d, 2),
            Day3Today = DayIsTodayAt(summary.Trend7d, 3),
            Day4Today = DayIsTodayAt(summary.Trend7d, 4),
            Day5Today = DayIsTodayAt(summary.Trend7d, 5),
            Day6Today = DayIsTodayAt(summary.Trend7d, 6),
            Heatmap28dHeading = NonEmpty(labels.Heatmap28dHeading, "28 days"),
            TotalDaysText = NonEmpty(trends.TotalDaysText, streakText),
            LessMoreLegend = lessMore,
            HeatmapLight = heatmapLight,
            HeatmapDark = heatmapDark,
            WeekCategoriesHeading = NonEmpty(labels.WeekCategoriesHeading, NonEmpty(labels.CategoriesHeading, "Categories")),
            TopCategoriesInline = topCategoriesInline,
            SegBarLight = segBarLight,
            SegBarDark = segBarDark,
            RefreshAction = NonEmpty(labels.RefreshAction, "Refresh"),
            PauseAction = NonEmpty(labels.PauseAction, "Pause"),
            ResumeAction = NonEmpty(labels.ResumeAction, "Resume"),
            StartDaemonAction = NonEmpty(labels.StartDaemonAction, "Start"),
            CanPause = daemon.Running && !daemon.Paused,
            CanResume = daemon.Running && daemon.Paused,
            CanStartDaemon = !daemon.Running,
        };

        return JsonSerializer.Serialize(data, AppJsonContext.Default.WidgetTrendsCardData);
    }

    private static string BuildInputDataJson(WidgetSummaryDto summary, WidgetSize size)
    {
        var labels = summary.Labels;
        var daemon = summary.Daemon;
        var kb = summary.Keyboard;
        var statusShort = ResolveStatusShort(daemon, labels);
        var (t0, t1, t2, t3) = Resolve24hTicks(labels.HourTicks);

        var keysDeltaOrPeak = !string.IsNullOrWhiteSpace(kb.KeysDeltaText)
            ? kb.KeysDeltaText!
            : NonEmpty(kb.PeakHourText, statusShort);

        var keysDeltaOrStatus = !string.IsNullOrWhiteSpace(kb.KeysDeltaText)
            ? $"{kb.KeysDeltaText} · {statusShort}"
            : statusShort;

        var keysChartLight = WidgetPngCharts.Transparent1x1DataUri;
        var keysChartDark = WidgetPngCharts.Transparent1x1DataUri;
        var ansiChartLight = WidgetPngCharts.Transparent1x1DataUri;
        var ansiChartDark = WidgetPngCharts.Transparent1x1DataUri;

        if (size == WidgetSize.Small)
        {
            keysChartLight = WidgetPngCharts.CreateHourlyKeysDataUri(kb.HourlyKeys, 266, 28, compact: true, isDark: false);
            keysChartDark = WidgetPngCharts.CreateHourlyKeysDataUri(kb.HourlyKeys, 266, 28, compact: true, isDark: true);
        }
        else if (size == WidgetSize.Medium)
        {
            keysChartLight = WidgetPngCharts.CreateHourlyKeysDataUri(kb.HourlyKeys, 266, 52, compact: false, isDark: false);
            keysChartDark = WidgetPngCharts.CreateHourlyKeysDataUri(kb.HourlyKeys, 266, 52, compact: false, isDark: true);
        }
        else
        {
            ansiChartLight = WidgetPngCharts.CreateAnsiKeyboardDataUri(kb.AnsiHeatLevels, isDark: false);
            ansiChartDark = WidgetPngCharts.CreateAnsiKeyboardDataUri(kb.AnsiHeatLevels, isDark: true);
        }

        var maxShortcuts = size switch
        {
            WidgetSize.Medium => 4,
            WidgetSize.Large => 6,
            _ => 0,
        };
        var shortcutRows = maxShortcuts > 0 ? BuildShortcutPairRows(kb.TopShortcuts, maxShortcuts) : [];

        var data = new WidgetInputCardData
        {
            KeysLabel = NonEmpty(labels.KeysLabel, "Keys"),
            KeysText = NonEmpty(summary.Input.KeysText, "0"),
            ClicksLabel = NonEmpty(labels.ClicksLabel, "Clicks"),
            ClicksText = NonEmpty(summary.Input.ClicksText, "0"),
            MouseLabel = NonEmpty(labels.MouseLabel, "Mouse"),
            MouseText = NonEmpty(summary.Input.MouseDistanceText, "0 m"),
            LclickLabel = NonEmpty(labels.LclickLabel, "L-Click"),
            LclickText = NonEmpty(kb.LclickText, "0"),
            RclickLabel = NonEmpty(labels.RclickLabel, "R-Click"),
            RclickText = NonEmpty(kb.RclickText, "0"),
            ScrollLabel = NonEmpty(labels.ScrollLabel, "Scroll"),
            ScrollText = NonEmpty(kb.ScrollText, "0"),
            KeysDeltaOrPeak = keysDeltaOrPeak,
            KeysDeltaOrStatus = keysDeltaOrStatus,
            HourlyKeysHeading = NonEmpty(labels.HourlyKeysHeading, "24h"),
            PeakHourText = NonEmpty(kb.PeakHourText, "—"),
            Tick0 = t0,
            Tick1 = t1,
            Tick2 = t2,
            Tick3 = t3,
            KeysChartLight = keysChartLight,
            KeysChartDark = keysChartDark,
            KeyHeatmapHeading = NonEmpty(labels.KeyHeatmapHeading, "Keyboard"),
            PrivacyKeysNote = NonEmpty(labels.PrivacyKeysNote, "Counts only"),
            AnsiChartLight = ansiChartLight,
            AnsiChartDark = ansiChartDark,
            ShortcutsHeading = NonEmpty(labels.ShortcutsHeading, "Shortcuts"),
            EmptyTodayText = NonEmpty(labels.EmptyTodayText, "FluentTime"),
            HasShortcuts = shortcutRows.Count > 0,
            ShortcutRows = shortcutRows,
            RefreshAction = NonEmpty(labels.RefreshAction, "Refresh"),
            PauseAction = NonEmpty(labels.PauseAction, "Pause"),
            ResumeAction = NonEmpty(labels.ResumeAction, "Resume"),
            StartDaemonAction = NonEmpty(labels.StartDaemonAction, "Start"),
            CanPause = daemon.Running && !daemon.Paused,
            CanResume = daemon.Running && daemon.Paused,
            CanStartDaemon = !daemon.Running,
        };

        return JsonSerializer.Serialize(data, AppJsonContext.Default.WidgetInputCardData);
    }

    private static List<WidgetCardAppItem> BuildAppItems(IReadOnlyList<WidgetAppRowDto> apps, int maxApps)
    {
        var count = Math.Min(maxApps, apps.Count);
        var list = new List<WidgetCardAppItem>(count);
        for (var i = 0; i < count; i++)
        {
            var app = apps[i];
            var shortDur = NonEmpty(app.ShortDurationText, NonEmpty(app.DurationText, "0m"));
            list.Add(new WidgetCardAppItem
            {
                Name = NonEmpty(app.Name, "—"),
                Duration = shortDur,
                ShareAndDuration = $"{app.SharePercent}% · {shortDur}",
                IconUrl = WidgetPngCharts.GetAppIconDataUri(app.IconPath, app.ColorIndex),
            });
        }
        return list;
    }

    private static List<WidgetCardAppPairRow> BuildAppPairRows(IReadOnlyList<WidgetAppRowDto> apps, int maxApps)
    {
        var count = Math.Min(maxApps, apps.Count);
        var rows = new List<WidgetCardAppPairRow>((count + 1) / 2);
        for (var i = 0; i < count; i += 2)
        {
            var left = apps[i];
            var row = new WidgetCardAppPairRow
            {
                LeftName = NonEmpty(left.Name, "—"),
                LeftDuration = NonEmpty(left.ShortDurationText, NonEmpty(left.DurationText, "0m")),
                LeftIconUrl = WidgetPngCharts.GetAppIconDataUri(left.IconPath, left.ColorIndex),
            };
            if (i + 1 < count)
            {
                var right = apps[i + 1];
                row.HasRight = true;
                row.RightName = NonEmpty(right.Name, "—");
                row.RightDuration = NonEmpty(right.ShortDurationText, NonEmpty(right.DurationText, "0m"));
                row.RightIconUrl = WidgetPngCharts.GetAppIconDataUri(right.IconPath, right.ColorIndex);
            }
            rows.Add(row);
        }
        return rows;
    }

    private static List<WidgetCardShortcutPairRow> BuildShortcutPairRows(IReadOnlyList<WidgetShortcutDto> shortcuts, int maxItems)
    {
        var count = Math.Min(maxItems, shortcuts.Count);
        var rows = new List<WidgetCardShortcutPairRow>((count + 1) / 2);
        for (var i = 0; i < count; i += 2)
        {
            var left = shortcuts[i];
            var row = new WidgetCardShortcutPairRow
            {
                LeftCombo = NonEmpty(left.Combo, "—"),
                LeftCount = NonEmpty(left.CountText, left.Count.ToString(CultureInfo.InvariantCulture)),
            };
            if (i + 1 < count)
            {
                var right = shortcuts[i + 1];
                row.HasRight = true;
                row.RightCombo = NonEmpty(right.Combo, "—");
                row.RightCount = NonEmpty(right.CountText, right.Count.ToString(CultureInfo.InvariantCulture));
            }
            rows.Add(row);
        }
        return rows;
    }

    private static string ResolveStatusShort(DaemonStatusDto daemon, WidgetLabelsDto labels) =>
        !daemon.Running
            ? NonEmpty(labels.StatusOfflineShort, "Offline")
            : daemon.Paused
                ? NonEmpty(labels.StatusPausedShort, "Paused")
                : NonEmpty(labels.StatusRecordingShort, "Live");

    private static (string T0, string T1, string T2, string T3) Resolve24hTicks(IReadOnlyList<string> ticks)
    {
        var t0 = ticks.Count > 0 ? NonEmpty(ticks[0], "0h") : "0h";
        var t1 = ticks.Count > 1 ? NonEmpty(ticks[1], "6h") : "6h";
        var t2 = ticks.Count > 2 ? NonEmpty(ticks[2], "12h") : "12h";
        var t3 = ticks.Count > 3 ? NonEmpty(ticks[3], "18h") : "18h";
        return (t0, t1, t2, t3);
    }

    private static string ExtractHourSuffix(string tick0) =>
        tick0.Length > 1 && tick0[0] == '0' ? tick0[1..] : "h";

    private static int PickActive15HourStart(IReadOnlyList<WidgetHourlySlotDto> hourlyBars)
    {
        var firstActive = -1;
        var lastActive = -1;
        for (var i = 0; i < hourlyBars.Count; i++)
        {
            var h = hourlyBars[i].Hour;
            if ((uint)h < 24u && hourlyBars[i].TotalSecs > 0)
            {
                if (firstActive < 0 || h < firstActive) firstActive = h;
                if (h > lastActive) lastActive = h;
            }
        }

        if (firstActive < 0)
        {
            return 8; // 默认展示 08:00..22:00 黄金 15 小时区间
        }

        if (firstActive >= 8 && lastActive <= 22)
        {
            return 8;
        }

        return Math.Clamp(Math.Max(0, lastActive - 14), 0, 9);
    }

    private static string DayLabelAt(IReadOnlyList<WidgetTrendDayDto> days, int index) =>
        index < days.Count ? NonEmpty(days[index].Label, (index + 1).ToString(CultureInfo.InvariantCulture)) : (index + 1).ToString(CultureInfo.InvariantCulture);

    private static bool DayIsTodayAt(IReadOnlyList<WidgetTrendDayDto> days, int index) =>
        index < days.Count ? days[index].IsToday : index == 6;

    private static string NonEmpty(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value;

    // ═══════════════════════════════════════════════════════════════════════════
    // 1. FluentTimeRing — 圆环构成概览（fluenttime://open/home）
    // ═══════════════════════════════════════════════════════════════════════════

    private const string RingSmallTemplate = """
    {
      "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
      "type": "AdaptiveCard",
      "version": "1.5",
      "selectAction": {
        "type": "Action.OpenUrl",
        "url": "fluenttime://open/home"
      },
      "body": [
        {
          "type": "ColumnSet",
          "columns": [
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "Center",
              "items": [
                {
                  "type": "Image",
                  "url": "${donutLight}",
                  "width": "76px",
                  "height": "76px",
                  "altText": "${screenDuration}",
                  "$when": "${$host.hostTheme != 'dark'}"
                },
                {
                  "type": "Image",
                  "url": "${donutDark}",
                  "width": "76px",
                  "height": "76px",
                  "altText": "${screenDuration}",
                  "$when": "${$host.hostTheme == 'dark'}"
                }
              ]
            },
            {
              "type": "Column",
              "width": "stretch",
              "verticalContentAlignment": "Center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${screenDuration}",
                  "size": "Large",
                  "weight": "Bolder",
                  "maxLines": 1
                },
                {
                  "type": "TextBlock",
                  "text": "${deltaOrStatus}",
                  "size": "Small",
                  "isSubtle": true,
                  "spacing": "None",
                  "maxLines": 1
                },
                {
                  "type": "TextBlock",
                  "text": "${emptyTodayText}",
                  "size": "Small",
                  "isSubtle": true,
                  "spacing": "Small",
                  "maxLines": 1,
                  "$when": "${!hasTopApps}"
                },
                {
                  "type": "ColumnSet",
                  "spacing": "None",
                  "$data": "${topApps}",
                  "columns": [
                    {
                      "type": "Column",
                      "width": "auto",
                      "verticalContentAlignment": "Center",
                      "items": [
                        {
                          "type": "Image",
                          "url": "${iconUrl}",
                          "width": "14px",
                          "height": "14px",
                          "altText": ""
                        }
                      ]
                    },
                    {
                      "type": "Column",
                      "width": "stretch",
                      "verticalContentAlignment": "Center",
                      "items": [
                        {
                          "type": "TextBlock",
                          "text": "${name}",
                          "size": "Small",
                          "maxLines": 1
                        }
                      ]
                    },
                    {
                      "type": "Column",
                      "width": "auto",
                      "verticalContentAlignment": "Center",
                      "items": [
                        {
                          "type": "TextBlock",
                          "text": "${duration}",
                          "size": "Small",
                          "isSubtle": true,
                          "horizontalAlignment": "Right",
                          "maxLines": 1
                        }
                      ]
                    }
                  ]
                }
              ]
            }
          ]
        }
      ]
    }
    """;

    private const string RingMediumTemplate = """
    {
      "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
      "type": "AdaptiveCard",
      "version": "1.5",
      "selectAction": {
        "type": "Action.OpenUrl",
        "url": "fluenttime://open/home"
      },
      "body": [
        {
          "type": "ColumnSet",
          "columns": [
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "Center",
              "items": [
                {
                  "type": "Image",
                  "url": "${donutLight}",
                  "width": "92px",
                  "height": "92px",
                  "altText": "${screenDuration}",
                  "$when": "${$host.hostTheme != 'dark'}"
                },
                {
                  "type": "Image",
                  "url": "${donutDark}",
                  "width": "92px",
                  "height": "92px",
                  "altText": "${screenDuration}",
                  "$when": "${$host.hostTheme == 'dark'}"
                }
              ]
            },
            {
              "type": "Column",
              "width": "stretch",
              "verticalContentAlignment": "Center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${screenDuration}",
                  "size": "Large",
                  "weight": "Bolder",
                  "maxLines": 1
                },
                {
                  "type": "TextBlock",
                  "text": "${deltaOrStatus}",
                  "size": "Small",
                  "isSubtle": true,
                  "spacing": "None",
                  "maxLines": 1
                },
                {
                  "type": "ColumnSet",
                  "spacing": "None",
                  "$data": "${categories}",
                  "columns": [
                    {
                      "type": "Column",
                      "width": "auto",
                      "verticalContentAlignment": "Center",
                      "items": [
                        {
                          "type": "Image",
                          "url": "${dotUrl}",
                          "width": "8px",
                          "height": "8px",
                          "altText": ""
                        }
                      ]
                    },
                    {
                      "type": "Column",
                      "width": "stretch",
                      "verticalContentAlignment": "Center",
                      "items": [
                        {
                          "type": "TextBlock",
                          "text": "${label}",
                          "size": "Small",
                          "isSubtle": true,
                          "maxLines": 1
                        }
                      ]
                    },
                    {
                      "type": "Column",
                      "width": "auto",
                      "verticalContentAlignment": "Center",
                      "items": [
                        {
                          "type": "TextBlock",
                          "text": "${shortDuration}",
                          "size": "Small",
                          "weight": "Bolder",
                          "horizontalAlignment": "Right",
                          "maxLines": 1
                        }
                      ]
                    }
                  ]
                }
              ]
            }
          ]
        },
        {
          "type": "Container",
          "style": "emphasis",
          "spacing": "Small",
          "items": [
            {
              "type": "ColumnSet",
              "columns": [
                {
                  "type": "Column",
                  "width": "stretch",
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${topAppsHeading}",
                      "size": "Small",
                      "weight": "Bolder",
                      "isSubtle": true,
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": "auto",
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${statusShort}",
                      "size": "Small",
                      "isSubtle": true,
                      "horizontalAlignment": "Right",
                      "maxLines": 1
                    }
                  ]
                }
              ]
            },
            {
              "type": "TextBlock",
              "text": "${emptyTodayText}",
              "size": "Small",
              "isSubtle": true,
              "spacing": "Small",
              "wrap": true,
              "$when": "${!hasTopApps}"
            },
            {
              "type": "ColumnSet",
              "spacing": "Small",
              "$data": "${topApps}",
              "columns": [
                {
                  "type": "Column",
                  "width": "auto",
                  "verticalContentAlignment": "Center",
                  "items": [
                    {
                      "type": "Image",
                      "url": "${iconUrl}",
                      "width": "20px",
                      "height": "20px",
                      "altText": ""
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": "stretch",
                  "verticalContentAlignment": "Center",
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${name}",
                      "size": "Small",
                      "weight": "Bolder",
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": "auto",
                  "verticalContentAlignment": "Center",
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${shareAndDuration}",
                      "size": "Small",
                      "isSubtle": true,
                      "horizontalAlignment": "Right",
                      "maxLines": 1
                    }
                  ]
                }
              ]
            }
          ]
        }
      ]
    }
    """;

    private const string RingLargeTemplate = """
    {
      "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
      "type": "AdaptiveCard",
      "version": "1.5",
      "selectAction": {
        "type": "Action.OpenUrl",
        "url": "fluenttime://open/home"
      },
      "body": [
        {
          "type": "ColumnSet",
          "columns": [
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "Center",
              "items": [
                {
                  "type": "Image",
                  "url": "${donutLight}",
                  "width": "96px",
                  "height": "96px",
                  "altText": "${screenDuration}",
                  "$when": "${$host.hostTheme != 'dark'}"
                },
                {
                  "type": "Image",
                  "url": "${donutDark}",
                  "width": "96px",
                  "height": "96px",
                  "altText": "${screenDuration}",
                  "$when": "${$host.hostTheme == 'dark'}"
                }
              ]
            },
            {
              "type": "Column",
              "width": "stretch",
              "verticalContentAlignment": "Center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${screenDuration}",
                  "size": "Large",
                  "weight": "Bolder",
                  "maxLines": 1
                },
                {
                  "type": "TextBlock",
                  "text": "${deltaOrStatus}",
                  "size": "Small",
                  "isSubtle": true,
                  "spacing": "None",
                  "maxLines": 1
                },
                {
                  "type": "ColumnSet",
                  "spacing": "None",
                  "$data": "${categories}",
                  "columns": [
                    {
                      "type": "Column",
                      "width": "auto",
                      "verticalContentAlignment": "Center",
                      "items": [
                        {
                          "type": "Image",
                          "url": "${dotUrl}",
                          "width": "8px",
                          "height": "8px",
                          "altText": ""
                        }
                      ]
                    },
                    {
                      "type": "Column",
                      "width": "stretch",
                      "verticalContentAlignment": "Center",
                      "items": [
                        {
                          "type": "TextBlock",
                          "text": "${label}",
                          "size": "Small",
                          "isSubtle": true,
                          "maxLines": 1
                        }
                      ]
                    },
                    {
                      "type": "Column",
                      "width": "auto",
                      "verticalContentAlignment": "Center",
                      "items": [
                        {
                          "type": "TextBlock",
                          "text": "${shortDuration}",
                          "size": "Small",
                          "weight": "Bolder",
                          "horizontalAlignment": "Right",
                          "maxLines": 1
                        }
                      ]
                    }
                  ]
                }
              ]
            }
          ]
        },
        {
          "type": "Container",
          "style": "emphasis",
          "spacing": "Small",
          "items": [
            {
              "type": "ColumnSet",
              "columns": [
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${activeAppsLabel}",
                      "size": "Small",
                      "isSubtle": true,
                      "maxLines": 1
                    },
                    {
                      "type": "TextBlock",
                      "text": "${activeAppsValue}",
                      "size": "Default",
                      "weight": "Bolder",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${topCategoryLabel}",
                      "size": "Small",
                      "isSubtle": true,
                      "maxLines": 1
                    },
                    {
                      "type": "TextBlock",
                      "text": "${topCategoryValue}",
                      "size": "Default",
                      "weight": "Bolder",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${longestAppLabel}",
                      "size": "Small",
                      "isSubtle": true,
                      "maxLines": 1
                    },
                    {
                      "type": "TextBlock",
                      "text": "${longestAppValue}",
                      "size": "Default",
                      "weight": "Bolder",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                }
              ]
            }
          ]
        },
        {
          "type": "Container",
          "style": "emphasis",
          "spacing": "Small",
          "items": [
            {
              "type": "TextBlock",
              "text": "${topAppsHeading}",
              "size": "Small",
              "weight": "Bolder",
              "isSubtle": true,
              "maxLines": 1
            },
            {
              "type": "TextBlock",
              "text": "${emptyTodayText}",
              "size": "Small",
              "isSubtle": true,
              "spacing": "Small",
              "wrap": true,
              "$when": "${!hasTopApps}"
            },
            {
              "type": "ColumnSet",
              "spacing": "Small",
              "$data": "${appGridRows}",
              "columns": [
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "ColumnSet",
                      "columns": [
                        {
                          "type": "Column",
                          "width": "auto",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "Image",
                              "url": "${leftIconUrl}",
                              "width": "20px",
                              "height": "20px",
                              "altText": ""
                            }
                          ]
                        },
                        {
                          "type": "Column",
                          "width": "stretch",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "TextBlock",
                              "text": "${leftName}",
                              "size": "Small",
                              "weight": "Bolder",
                              "maxLines": 1
                            },
                            {
                              "type": "TextBlock",
                              "text": "${leftDuration}",
                              "size": "Small",
                              "isSubtle": true,
                              "spacing": "None",
                              "maxLines": 1
                            }
                          ]
                        }
                      ]
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "ColumnSet",
                      "$when": "${hasRight}",
                      "columns": [
                        {
                          "type": "Column",
                          "width": "auto",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "Image",
                              "url": "${rightIconUrl}",
                              "width": "20px",
                              "height": "20px",
                              "altText": ""
                            }
                          ]
                        },
                        {
                          "type": "Column",
                          "width": "stretch",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "TextBlock",
                              "text": "${rightName}",
                              "size": "Small",
                              "weight": "Bolder",
                              "maxLines": 1
                            },
                            {
                              "type": "TextBlock",
                              "text": "${rightDuration}",
                              "size": "Small",
                              "isSubtle": true,
                              "spacing": "None",
                              "maxLines": 1
                            }
                          ]
                        }
                      ]
                    }
                  ]
                }
              ]
            }
          ]
        }
      ],
      "actions": [
        {
          "type": "Action.Execute",
          "title": "${refreshAction}",
          "verb": "refresh"
        },
        {
          "type": "Action.Execute",
          "title": "${pauseAction}",
          "verb": "pause",
          "$when": "${canPause}"
        },
        {
          "type": "Action.Execute",
          "title": "${resumeAction}",
          "verb": "resume",
          "$when": "${canResume}"
        },
        {
          "type": "Action.Execute",
          "title": "${startDaemonAction}",
          "verb": "start_daemon",
          "$when": "${canStartDaemon}"
        }
      ]
    }
    """;

    // ═══════════════════════════════════════════════════════════════════════════
    // 2. FluentTimeBars — 24h 分类堆叠双色分栏概览（fluenttime://open/home）
    // ═══════════════════════════════════════════════════════════════════════════

    private const string BarsSmallTemplate = """
    {
      "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
      "type": "AdaptiveCard",
      "version": "1.5",
      "selectAction": {
        "type": "Action.OpenUrl",
        "url": "fluenttime://open/home"
      },
      "body": [
        {
          "type": "ColumnSet",
          "columns": [
            {
              "type": "Column",
              "width": "stretch",
              "verticalContentAlignment": "Center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${screenDuration}",
                  "size": "Large",
                  "weight": "Bolder",
                  "maxLines": 1
                },
                {
                  "type": "Image",
                  "url": "${barsLight}",
                  "width": "150px",
                  "height": "46px",
                  "spacing": "Small",
                  "altText": "${screenDuration}",
                  "$when": "${$host.hostTheme != 'dark'}"
                },
                {
                  "type": "Image",
                  "url": "${barsDark}",
                  "width": "150px",
                  "height": "46px",
                  "spacing": "Small",
                  "altText": "${screenDuration}",
                  "$when": "${$host.hostTheme == 'dark'}"
                },
                {
                  "type": "ColumnSet",
                  "spacing": "None",
                  "columns": [
                    {
                      "type": "Column",
                      "width": 1,
                      "items": [
                        {
                          "type": "TextBlock",
                          "text": "${tick0}",
                          "size": "Small",
                          "isSubtle": true,
                          "maxLines": 1
                        }
                      ]
                    },
                    {
                      "type": "Column",
                      "width": 1,
                      "items": [
                        {
                          "type": "TextBlock",
                          "text": "${tick1}",
                          "size": "Small",
                          "isSubtle": true,
                          "horizontalAlignment": "Center",
                          "maxLines": 1
                        }
                      ]
                    },
                    {
                      "type": "Column",
                      "width": 1,
                      "items": [
                        {
                          "type": "TextBlock",
                          "text": "${tick2}",
                          "size": "Small",
                          "isSubtle": true,
                          "horizontalAlignment": "Right",
                          "maxLines": 1
                        }
                      ]
                    }
                  ]
                }
              ]
            },
            {
              "type": "Column",
              "width": "106px",
              "style": "emphasis",
              "bleed": true,
              "verticalContentAlignment": "Center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${emptyTodayText}",
                  "size": "Small",
                  "isSubtle": true,
                  "wrap": true,
                  "$when": "${!hasTopApps}"
                },
                {
                  "type": "ColumnSet",
                  "spacing": "Small",
                  "$data": "${topApps}",
                  "columns": [
                    {
                      "type": "Column",
                      "width": "auto",
                      "verticalContentAlignment": "Center",
                      "items": [
                        {
                          "type": "Image",
                          "url": "${iconUrl}",
                          "width": "16px",
                          "height": "16px",
                          "altText": ""
                        }
                      ]
                    },
                    {
                      "type": "Column",
                      "width": "stretch",
                      "verticalContentAlignment": "Center",
                      "items": [
                        {
                          "type": "TextBlock",
                          "text": "${duration}",
                          "size": "Small",
                          "weight": "Bolder",
                          "maxLines": 1
                        }
                      ]
                    }
                  ]
                }
              ]
            }
          ]
        }
      ]
    }
    """;

    private const string BarsMediumTemplate = """
    {
      "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
      "type": "AdaptiveCard",
      "version": "1.5",
      "selectAction": {
        "type": "Action.OpenUrl",
        "url": "fluenttime://open/home"
      },
      "body": [
        {
          "type": "ColumnSet",
          "columns": [
            {
              "type": "Column",
              "width": "stretch",
              "verticalContentAlignment": "Center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${screenDuration}",
                  "size": "Large",
                  "weight": "Bolder",
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "Center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${deltaOrStatus}",
                  "size": "Small",
                  "isSubtle": true,
                  "horizontalAlignment": "Right",
                  "maxLines": 1
                }
              ]
            }
          ]
        },
        {
          "type": "Image",
          "url": "${barsLight}",
          "width": "264px",
          "height": "60px",
          "horizontalAlignment": "Center",
          "spacing": "Small",
          "altText": "${screenDuration}",
          "$when": "${$host.hostTheme != 'dark'}"
        },
        {
          "type": "Image",
          "url": "${barsDark}",
          "width": "264px",
          "height": "60px",
          "horizontalAlignment": "Center",
          "spacing": "Small",
          "altText": "${screenDuration}",
          "$when": "${$host.hostTheme == 'dark'}"
        },
        {
          "type": "ColumnSet",
          "spacing": "None",
          "columns": [
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${tick0}",
                  "size": "Small",
                  "isSubtle": true,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${tick1}",
                  "size": "Small",
                  "isSubtle": true,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${tick2}",
                  "size": "Small",
                  "isSubtle": true,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${tick3}",
                  "size": "Small",
                  "isSubtle": true,
                  "maxLines": 1
                }
              ]
            }
          ]
        },
        {
          "type": "ColumnSet",
          "spacing": "Small",
          "$when": "${hasCategories}",
          "columns": [
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "ColumnSet",
                  "columns": [
                    {
                      "type": "Column",
                      "width": "auto",
                      "verticalContentAlignment": "Center",
                      "items": [
                        {
                          "type": "Image",
                          "url": "${cat0Dot}",
                          "width": "8px",
                          "height": "8px",
                          "altText": ""
                        }
                      ]
                    },
                    {
                      "type": "Column",
                      "width": "stretch",
                      "verticalContentAlignment": "Center",
                      "items": [
                        {
                          "type": "TextBlock",
                          "text": "${cat0Label}",
                          "size": "Small",
                          "isSubtle": true,
                          "maxLines": 1
                        }
                      ]
                    }
                  ]
                },
                {
                  "type": "TextBlock",
                  "text": "${cat0Duration}",
                  "size": "Small",
                  "weight": "Bolder",
                  "spacing": "None",
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "Container",
                  "$when": "${hasCat1}",
                  "items": [
                    {
                      "type": "ColumnSet",
                      "columns": [
                        {
                          "type": "Column",
                          "width": "auto",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "Image",
                              "url": "${cat1Dot}",
                              "width": "8px",
                              "height": "8px",
                              "altText": ""
                            }
                          ]
                        },
                        {
                          "type": "Column",
                          "width": "stretch",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "TextBlock",
                              "text": "${cat1Label}",
                              "size": "Small",
                              "isSubtle": true,
                              "maxLines": 1
                            }
                          ]
                        }
                      ]
                    },
                    {
                      "type": "TextBlock",
                      "text": "${cat1Duration}",
                      "size": "Small",
                      "weight": "Bolder",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "Container",
                  "$when": "${hasCat2}",
                  "items": [
                    {
                      "type": "ColumnSet",
                      "columns": [
                        {
                          "type": "Column",
                          "width": "auto",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "Image",
                              "url": "${cat2Dot}",
                              "width": "8px",
                              "height": "8px",
                              "altText": ""
                            }
                          ]
                        },
                        {
                          "type": "Column",
                          "width": "stretch",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "TextBlock",
                              "text": "${cat2Label}",
                              "size": "Small",
                              "isSubtle": true,
                              "maxLines": 1
                            }
                          ]
                        }
                      ]
                    },
                    {
                      "type": "TextBlock",
                      "text": "${cat2Duration}",
                      "size": "Small",
                      "weight": "Bolder",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                }
              ]
            }
          ]
        },
        {
          "type": "Container",
          "style": "emphasis",
          "bleed": true,
          "spacing": "Small",
          "items": [
            {
              "type": "TextBlock",
              "text": "${emptyTodayText}",
              "size": "Small",
              "isSubtle": true,
              "wrap": true,
              "$when": "${!hasTopApps}"
            },
            {
              "type": "ColumnSet",
              "spacing": "Small",
              "$data": "${appGridRows}",
              "columns": [
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "ColumnSet",
                      "columns": [
                        {
                          "type": "Column",
                          "width": "auto",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "Image",
                              "url": "${leftIconUrl}",
                              "width": "20px",
                              "height": "20px",
                              "altText": ""
                            }
                          ]
                        },
                        {
                          "type": "Column",
                          "width": "stretch",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "TextBlock",
                              "text": "${leftName}",
                              "size": "Small",
                              "weight": "Bolder",
                              "maxLines": 1
                            },
                            {
                              "type": "TextBlock",
                              "text": "${leftDuration}",
                              "size": "Small",
                              "isSubtle": true,
                              "spacing": "None",
                              "maxLines": 1
                            }
                          ]
                        }
                      ]
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "ColumnSet",
                      "$when": "${hasRight}",
                      "columns": [
                        {
                          "type": "Column",
                          "width": "auto",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "Image",
                              "url": "${rightIconUrl}",
                              "width": "20px",
                              "height": "20px",
                              "altText": ""
                            }
                          ]
                        },
                        {
                          "type": "Column",
                          "width": "stretch",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "TextBlock",
                              "text": "${rightName}",
                              "size": "Small",
                              "weight": "Bolder",
                              "maxLines": 1
                            },
                            {
                              "type": "TextBlock",
                              "text": "${rightDuration}",
                              "size": "Small",
                              "isSubtle": true,
                              "spacing": "None",
                              "maxLines": 1
                            }
                          ]
                        }
                      ]
                    }
                  ]
                }
              ]
            }
          ]
        }
      ]
    }
    """;

    private const string BarsLargeTemplate = """
    {
      "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
      "type": "AdaptiveCard",
      "version": "1.5",
      "selectAction": {
        "type": "Action.OpenUrl",
        "url": "fluenttime://open/home"
      },
      "body": [
        {
          "type": "ColumnSet",
          "columns": [
            {
              "type": "Column",
              "width": "stretch",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${todayHeading}",
                  "size": "Small",
                  "weight": "Bolder",
                  "isSubtle": true,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": "auto",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${dateAndStatus}",
                  "size": "Small",
                  "isSubtle": true,
                  "horizontalAlignment": "Right",
                  "maxLines": 1
                }
              ]
            }
          ]
        },
        {
          "type": "ColumnSet",
          "spacing": "None",
          "columns": [
            {
              "type": "Column",
              "width": "stretch",
              "verticalContentAlignment": "Center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${screenDuration}",
                  "size": "ExtraLarge",
                  "weight": "Bolder",
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "Bottom",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${deltaText}",
                  "size": "Small",
                  "isSubtle": true,
                  "horizontalAlignment": "Right",
                  "maxLines": 1,
                  "$when": "${hasDelta}"
                }
              ]
            }
          ]
        },
        {
          "type": "Image",
          "url": "${barsLight}",
          "width": "264px",
          "height": "84px",
          "horizontalAlignment": "Center",
          "spacing": "Small",
          "altText": "${screenDuration}",
          "$when": "${$host.hostTheme != 'dark'}"
        },
        {
          "type": "Image",
          "url": "${barsDark}",
          "width": "264px",
          "height": "84px",
          "horizontalAlignment": "Center",
          "spacing": "Small",
          "altText": "${screenDuration}",
          "$when": "${$host.hostTheme == 'dark'}"
        },
        {
          "type": "ColumnSet",
          "spacing": "None",
          "columns": [
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${tick0}",
                  "size": "Small",
                  "isSubtle": true,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${tick1}",
                  "size": "Small",
                  "isSubtle": true,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${tick2}",
                  "size": "Small",
                  "isSubtle": true,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${tick3}",
                  "size": "Small",
                  "isSubtle": true,
                  "maxLines": 1
                }
              ]
            }
          ]
        },
        {
          "type": "ColumnSet",
          "spacing": "Small",
          "$when": "${hasCategories}",
          "columns": [
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "ColumnSet",
                  "columns": [
                    {
                      "type": "Column",
                      "width": "auto",
                      "verticalContentAlignment": "Center",
                      "items": [
                        {
                          "type": "Image",
                          "url": "${cat0Dot}",
                          "width": "8px",
                          "height": "8px",
                          "altText": ""
                        }
                      ]
                    },
                    {
                      "type": "Column",
                      "width": "stretch",
                      "verticalContentAlignment": "Center",
                      "items": [
                        {
                          "type": "TextBlock",
                          "text": "${cat0Label}",
                          "size": "Small",
                          "isSubtle": true,
                          "maxLines": 1
                        }
                      ]
                    }
                  ]
                },
                {
                  "type": "TextBlock",
                  "text": "${cat0Duration}",
                  "size": "Small",
                  "weight": "Bolder",
                  "spacing": "None",
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "Container",
                  "$when": "${hasCat1}",
                  "items": [
                    {
                      "type": "ColumnSet",
                      "columns": [
                        {
                          "type": "Column",
                          "width": "auto",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "Image",
                              "url": "${cat1Dot}",
                              "width": "8px",
                              "height": "8px",
                              "altText": ""
                            }
                          ]
                        },
                        {
                          "type": "Column",
                          "width": "stretch",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "TextBlock",
                              "text": "${cat1Label}",
                              "size": "Small",
                              "isSubtle": true,
                              "maxLines": 1
                            }
                          ]
                        }
                      ]
                    },
                    {
                      "type": "TextBlock",
                      "text": "${cat1Duration}",
                      "size": "Small",
                      "weight": "Bolder",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "Container",
                  "$when": "${hasCat2}",
                  "items": [
                    {
                      "type": "ColumnSet",
                      "columns": [
                        {
                          "type": "Column",
                          "width": "auto",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "Image",
                              "url": "${cat2Dot}",
                              "width": "8px",
                              "height": "8px",
                              "altText": ""
                            }
                          ]
                        },
                        {
                          "type": "Column",
                          "width": "stretch",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "TextBlock",
                              "text": "${cat2Label}",
                              "size": "Small",
                              "isSubtle": true,
                              "maxLines": 1
                            }
                          ]
                        }
                      ]
                    },
                    {
                      "type": "TextBlock",
                      "text": "${cat2Duration}",
                      "size": "Small",
                      "weight": "Bolder",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                }
              ]
            }
          ]
        },
        {
          "type": "Container",
          "style": "emphasis",
          "bleed": true,
          "spacing": "Small",
          "items": [
            {
              "type": "TextBlock",
              "text": "${emptyTodayText}",
              "size": "Small",
              "isSubtle": true,
              "wrap": true,
              "$when": "${!hasTopApps}"
            },
            {
              "type": "ColumnSet",
              "spacing": "Small",
              "$data": "${appGridRows}",
              "columns": [
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "ColumnSet",
                      "columns": [
                        {
                          "type": "Column",
                          "width": "auto",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "Image",
                              "url": "${leftIconUrl}",
                              "width": "22px",
                              "height": "22px",
                              "altText": ""
                            }
                          ]
                        },
                        {
                          "type": "Column",
                          "width": "stretch",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "TextBlock",
                              "text": "${leftName}",
                              "size": "Small",
                              "weight": "Bolder",
                              "maxLines": 1
                            },
                            {
                              "type": "TextBlock",
                              "text": "${leftDuration}",
                              "size": "Small",
                              "isSubtle": true,
                              "spacing": "None",
                              "maxLines": 1
                            }
                          ]
                        }
                      ]
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "ColumnSet",
                      "$when": "${hasRight}",
                      "columns": [
                        {
                          "type": "Column",
                          "width": "auto",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "Image",
                              "url": "${rightIconUrl}",
                              "width": "22px",
                              "height": "22px",
                              "altText": ""
                            }
                          ]
                        },
                        {
                          "type": "Column",
                          "width": "stretch",
                          "verticalContentAlignment": "Center",
                          "items": [
                            {
                              "type": "TextBlock",
                              "text": "${rightName}",
                              "size": "Small",
                              "weight": "Bolder",
                              "maxLines": 1
                            },
                            {
                              "type": "TextBlock",
                              "text": "${rightDuration}",
                              "size": "Small",
                              "isSubtle": true,
                              "spacing": "None",
                              "maxLines": 1
                            }
                          ]
                        }
                      ]
                    }
                  ]
                }
              ]
            }
          ]
        }
      ],
      "actions": [
        {
          "type": "Action.Execute",
          "title": "${refreshAction}",
          "verb": "refresh"
        },
        {
          "type": "Action.Execute",
          "title": "${pauseAction}",
          "verb": "pause",
          "$when": "${canPause}"
        },
        {
          "type": "Action.Execute",
          "title": "${resumeAction}",
          "verb": "resume",
          "$when": "${canResume}"
        },
        {
          "type": "Action.Execute",
          "title": "${startDaemonAction}",
          "verb": "start_daemon",
          "$when": "${canStartDaemon}"
        }
      ]
    }
    """;

    // ═══════════════════════════════════════════════════════════════════════════
    // 3. FluentTimeTrends — 近 7 日日均走势与 28 日热力图（fluenttime://open/screen）
    // ═══════════════════════════════════════════════════════════════════════════

    private const string SevenDayLabelsBlock = """
        {
          "type": "ColumnSet",
          "spacing": "None",
          "columns": [
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${day0}",
                  "size": "Small",
                  "color": "Accent",
                  "weight": "Bolder",
                  "horizontalAlignment": "Center",
                  "maxLines": 1,
                  "$when": "${day0Today}"
                },
                {
                  "type": "TextBlock",
                  "text": "${day0}",
                  "size": "Small",
                  "isSubtle": true,
                  "horizontalAlignment": "Center",
                  "maxLines": 1,
                  "$when": "${!day0Today}"
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${day1}",
                  "size": "Small",
                  "color": "Accent",
                  "weight": "Bolder",
                  "horizontalAlignment": "Center",
                  "maxLines": 1,
                  "$when": "${day1Today}"
                },
                {
                  "type": "TextBlock",
                  "text": "${day1}",
                  "size": "Small",
                  "isSubtle": true,
                  "horizontalAlignment": "Center",
                  "maxLines": 1,
                  "$when": "${!day1Today}"
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${day2}",
                  "size": "Small",
                  "color": "Accent",
                  "weight": "Bolder",
                  "horizontalAlignment": "Center",
                  "maxLines": 1,
                  "$when": "${day2Today}"
                },
                {
                  "type": "TextBlock",
                  "text": "${day2}",
                  "size": "Small",
                  "isSubtle": true,
                  "horizontalAlignment": "Center",
                  "maxLines": 1,
                  "$when": "${!day2Today}"
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${day3}",
                  "size": "Small",
                  "color": "Accent",
                  "weight": "Bolder",
                  "horizontalAlignment": "Center",
                  "maxLines": 1,
                  "$when": "${day3Today}"
                },
                {
                  "type": "TextBlock",
                  "text": "${day3}",
                  "size": "Small",
                  "isSubtle": true,
                  "horizontalAlignment": "Center",
                  "maxLines": 1,
                  "$when": "${!day3Today}"
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${day4}",
                  "size": "Small",
                  "color": "Accent",
                  "weight": "Bolder",
                  "horizontalAlignment": "Center",
                  "maxLines": 1,
                  "$when": "${day4Today}"
                },
                {
                  "type": "TextBlock",
                  "text": "${day4}",
                  "size": "Small",
                  "isSubtle": true,
                  "horizontalAlignment": "Center",
                  "maxLines": 1,
                  "$when": "${!day4Today}"
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${day5}",
                  "size": "Small",
                  "color": "Accent",
                  "weight": "Bolder",
                  "horizontalAlignment": "Center",
                  "maxLines": 1,
                  "$when": "${day5Today}"
                },
                {
                  "type": "TextBlock",
                  "text": "${day5}",
                  "size": "Small",
                  "isSubtle": true,
                  "horizontalAlignment": "Center",
                  "maxLines": 1,
                  "$when": "${!day5Today}"
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${day6}",
                  "size": "Small",
                  "color": "Accent",
                  "weight": "Bolder",
                  "horizontalAlignment": "Center",
                  "maxLines": 1,
                  "$when": "${day6Today}"
                },
                {
                  "type": "TextBlock",
                  "text": "${day6}",
                  "size": "Small",
                  "isSubtle": true,
                  "horizontalAlignment": "Center",
                  "maxLines": 1,
                  "$when": "${!day6Today}"
                }
              ]
            }
          ]
        }
    """;

    private static readonly string TrendsSmallTemplate = $$"""
    {
      "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
      "type": "AdaptiveCard",
      "version": "1.5",
      "selectAction": {
        "type": "Action.OpenUrl",
        "url": "fluenttime://open/screen"
      },
      "body": [
        {
          "type": "ColumnSet",
          "columns": [
            {
              "type": "Column",
              "width": "stretch",
              "verticalContentAlignment": "Center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${dailyAvgShort}",
                  "size": "Large",
                  "weight": "Bolder",
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "Center",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${rightMeta}",
                  "size": "Small",
                  "isSubtle": true,
                  "horizontalAlignment": "Right",
                  "maxLines": 1
                }
              ]
            }
          ]
        },
        {
          "type": "Image",
          "url": "${trendLight}",
          "width": "266px",
          "height": "48px",
          "horizontalAlignment": "Center",
          "spacing": "Small",
          "altText": "${trendHeading}",
          "$when": "${$host.hostTheme != 'dark'}"
        },
        {
          "type": "Image",
          "url": "${trendDark}",
          "width": "266px",
          "height": "48px",
          "horizontalAlignment": "Center",
          "spacing": "Small",
          "altText": "${trendHeading}",
          "$when": "${$host.hostTheme == 'dark'}"
        },
    {{SevenDayLabelsBlock}}
      ]
    }
    """;

    private static readonly string TrendsMediumTemplate = $$"""
    {
      "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
      "type": "AdaptiveCard",
      "version": "1.5",
      "selectAction": {
        "type": "Action.OpenUrl",
        "url": "fluenttime://open/screen"
      },
      "body": [
        {
          "type": "Container",
          "style": "emphasis",
          "items": [
            {
              "type": "ColumnSet",
              "columns": [
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${dailyAvgLabel}",
                      "size": "Small",
                      "isSubtle": true,
                      "maxLines": 1
                    },
                    {
                      "type": "TextBlock",
                      "text": "${dailyAvgShort}",
                      "size": "Default",
                      "weight": "Bolder",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${vsLastWeekLabel}",
                      "size": "Small",
                      "isSubtle": true,
                      "maxLines": 1
                    },
                    {
                      "type": "TextBlock",
                      "text": "${weekDeltaDisplay}",
                      "size": "Default",
                      "weight": "Bolder",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${streakLabel}",
                      "size": "Small",
                      "isSubtle": true,
                      "maxLines": 1
                    },
                    {
                      "type": "TextBlock",
                      "text": "${streakText}",
                      "size": "Default",
                      "weight": "Bolder",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                }
              ]
            }
          ]
        },
        {
          "type": "Image",
          "url": "${trendLight}",
          "width": "266px",
          "height": "64px",
          "horizontalAlignment": "Center",
          "spacing": "Small",
          "altText": "${trendHeading}",
          "$when": "${$host.hostTheme != 'dark'}"
        },
        {
          "type": "Image",
          "url": "${trendDark}",
          "width": "266px",
          "height": "64px",
          "horizontalAlignment": "Center",
          "spacing": "Small",
          "altText": "${trendHeading}",
          "$when": "${$host.hostTheme == 'dark'}"
        },
    {{SevenDayLabelsBlock}},
        {
          "type": "Container",
          "style": "emphasis",
          "spacing": "Small",
          "items": [
            {
              "type": "ColumnSet",
              "columns": [
                {
                  "type": "Column",
                  "width": "stretch",
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${heatmap28dHeading}",
                      "size": "Small",
                      "weight": "Bolder",
                      "isSubtle": true,
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": "auto",
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${totalDaysText}",
                      "size": "Small",
                      "isSubtle": true,
                      "horizontalAlignment": "Right",
                      "maxLines": 1
                    }
                  ]
                }
              ]
            },
            {
              "type": "Image",
              "url": "${heatmapLight}",
              "width": "252px",
              "height": "54px",
              "horizontalAlignment": "Center",
              "spacing": "Small",
              "altText": "${heatmap28dHeading}",
              "$when": "${$host.hostTheme != 'dark'}"
            },
            {
              "type": "Image",
              "url": "${heatmapDark}",
              "width": "252px",
              "height": "54px",
              "horizontalAlignment": "Center",
              "spacing": "Small",
              "altText": "${heatmap28dHeading}",
              "$when": "${$host.hostTheme == 'dark'}"
            }
          ]
        }
      ]
    }
    """;

    private static readonly string TrendsLargeTemplate = $$"""
    {
      "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
      "type": "AdaptiveCard",
      "version": "1.5",
      "selectAction": {
        "type": "Action.OpenUrl",
        "url": "fluenttime://open/screen"
      },
      "body": [
        {
          "type": "ColumnSet",
          "columns": [
            {
              "type": "Column",
              "width": "stretch",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${dailyAvgLabel}",
                  "size": "Small",
                  "weight": "Bolder",
                  "isSubtle": true,
                  "maxLines": 1
                },
                {
                  "type": "TextBlock",
                  "text": "${dailyAvgText}",
                  "size": "Large",
                  "weight": "Bolder",
                  "spacing": "None",
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "Bottom",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${weekTotalAndDelta}",
                  "size": "Small",
                  "isSubtle": true,
                  "horizontalAlignment": "Right",
                  "maxLines": 1
                }
              ]
            }
          ]
        },
        {
          "type": "Container",
          "style": "emphasis",
          "spacing": "Small",
          "items": [
            {
              "type": "ColumnSet",
              "columns": [
                {
                  "type": "Column",
                  "width": "stretch",
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${trendHeading}",
                      "size": "Small",
                      "weight": "Bolder",
                      "isSubtle": true,
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": "auto",
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${peakHourLine}",
                      "size": "Small",
                      "isSubtle": true,
                      "horizontalAlignment": "Right",
                      "maxLines": 1
                    }
                  ]
                }
              ]
            },
            {
              "type": "Image",
              "url": "${trendLight}",
              "width": "252px",
              "height": "66px",
              "horizontalAlignment": "Center",
              "spacing": "Small",
              "altText": "${trendHeading}",
              "$when": "${$host.hostTheme != 'dark'}"
            },
            {
              "type": "Image",
              "url": "${trendDark}",
              "width": "252px",
              "height": "66px",
              "horizontalAlignment": "Center",
              "spacing": "Small",
              "altText": "${trendHeading}",
              "$when": "${$host.hostTheme == 'dark'}"
            },
    {{SevenDayLabelsBlock}}
          ]
        },
        {
          "type": "Container",
          "style": "emphasis",
          "spacing": "Small",
          "items": [
            {
              "type": "ColumnSet",
              "columns": [
                {
                  "type": "Column",
                  "width": "stretch",
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${heatmap28dHeading}",
                      "size": "Small",
                      "weight": "Bolder",
                      "isSubtle": true,
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": "auto",
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${streakLine}",
                      "size": "Small",
                      "weight": "Bolder",
                      "horizontalAlignment": "Right",
                      "maxLines": 1
                    }
                  ]
                }
              ]
            },
            {
              "type": "Image",
              "url": "${heatmapLight}",
              "width": "252px",
              "height": "58px",
              "horizontalAlignment": "Center",
              "spacing": "Small",
              "altText": "${heatmap28dHeading}",
              "$when": "${$host.hostTheme != 'dark'}"
            },
            {
              "type": "Image",
              "url": "${heatmapDark}",
              "width": "252px",
              "height": "58px",
              "horizontalAlignment": "Center",
              "spacing": "Small",
              "altText": "${heatmap28dHeading}",
              "$when": "${$host.hostTheme == 'dark'}"
            },
            {
              "type": "ColumnSet",
              "spacing": "Small",
              "columns": [
                {
                  "type": "Column",
                  "width": "stretch",
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${totalDaysText}",
                      "size": "Small",
                      "isSubtle": true,
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": "auto",
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${lessMoreLegend}",
                      "size": "Small",
                      "isSubtle": true,
                      "horizontalAlignment": "Right",
                      "maxLines": 1
                    }
                  ]
                }
              ]
            }
          ]
        },
        {
          "type": "Container",
          "spacing": "Small",
          "items": [
            {
              "type": "ColumnSet",
              "columns": [
                {
                  "type": "Column",
                  "width": "auto",
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${weekCategoriesHeading}",
                      "size": "Small",
                      "weight": "Bolder",
                      "isSubtle": true,
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": "stretch",
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${topCategoriesInline}",
                      "size": "Small",
                      "isSubtle": true,
                      "horizontalAlignment": "Right",
                      "maxLines": 1
                    }
                  ]
                }
              ]
            },
            {
              "type": "Image",
              "url": "${segBarLight}",
              "width": "264px",
              "height": "10px",
              "horizontalAlignment": "Center",
              "spacing": "Small",
              "altText": "${weekCategoriesHeading}",
              "$when": "${$host.hostTheme != 'dark'}"
            },
            {
              "type": "Image",
              "url": "${segBarDark}",
              "width": "264px",
              "height": "10px",
              "horizontalAlignment": "Center",
              "spacing": "Small",
              "altText": "${weekCategoriesHeading}",
              "$when": "${$host.hostTheme == 'dark'}"
            }
          ]
        }
      ],
      "actions": [
        {
          "type": "Action.Execute",
          "title": "${refreshAction}",
          "verb": "refresh"
        },
        {
          "type": "Action.Execute",
          "title": "${pauseAction}",
          "verb": "pause",
          "$when": "${canPause}"
        },
        {
          "type": "Action.Execute",
          "title": "${resumeAction}",
          "verb": "resume",
          "$when": "${canResume}"
        },
        {
          "type": "Action.Execute",
          "title": "${startDaemonAction}",
          "verb": "start_daemon",
          "$when": "${canStartDaemon}"
        }
      ]
    }
    """;

    // ═══════════════════════════════════════════════════════════════════════════
    // 4. FluentTimeInput — 键鼠活跃遥测、ANSI 键位热力图与常用快捷键（fluenttime://open/keyboard）
    // ═══════════════════════════════════════════════════════════════════════════

    private const string InputSmallTemplate = """
    {
      "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
      "type": "AdaptiveCard",
      "version": "1.5",
      "selectAction": {
        "type": "Action.OpenUrl",
        "url": "fluenttime://open/keyboard"
      },
      "body": [
        {
          "type": "Container",
          "style": "emphasis",
          "items": [
            {
              "type": "ColumnSet",
              "columns": [
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${keysLabel}",
                      "size": "Small",
                      "isSubtle": true,
                      "maxLines": 1
                    },
                    {
                      "type": "TextBlock",
                      "text": "${keysText}",
                      "size": "Default",
                      "weight": "Bolder",
                      "color": "Accent",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${clicksLabel}",
                      "size": "Small",
                      "isSubtle": true,
                      "maxLines": 1
                    },
                    {
                      "type": "TextBlock",
                      "text": "${clicksText}",
                      "size": "Default",
                      "weight": "Bolder",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${mouseLabel}",
                      "size": "Small",
                      "isSubtle": true,
                      "maxLines": 1
                    },
                    {
                      "type": "TextBlock",
                      "text": "${mouseText}",
                      "size": "Default",
                      "weight": "Bolder",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                }
              ]
            }
          ]
        },
        {
          "type": "Image",
          "url": "${keysChartLight}",
          "width": "266px",
          "height": "28px",
          "horizontalAlignment": "Center",
          "spacing": "Small",
          "altText": "${hourlyKeysHeading}",
          "$when": "${$host.hostTheme != 'dark'}"
        },
        {
          "type": "Image",
          "url": "${keysChartDark}",
          "width": "266px",
          "height": "28px",
          "horizontalAlignment": "Center",
          "spacing": "Small",
          "altText": "${hourlyKeysHeading}",
          "$when": "${$host.hostTheme == 'dark'}"
        },
        {
          "type": "ColumnSet",
          "spacing": "None",
          "columns": [
            {
              "type": "Column",
              "width": "stretch",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${hourlyKeysHeading}",
                  "size": "Small",
                  "isSubtle": true,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": "auto",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${keysDeltaOrPeak}",
                  "size": "Small",
                  "isSubtle": true,
                  "horizontalAlignment": "Right",
                  "maxLines": 1
                }
              ]
            }
          ]
        }
      ]
    }
    """;

    private const string InputMediumTemplate = """
    {
      "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
      "type": "AdaptiveCard",
      "version": "1.5",
      "selectAction": {
        "type": "Action.OpenUrl",
        "url": "fluenttime://open/keyboard"
      },
      "body": [
        {
          "type": "Container",
          "style": "emphasis",
          "items": [
            {
              "type": "ColumnSet",
              "columns": [
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${keysLabel}",
                      "size": "Small",
                      "isSubtle": true,
                      "maxLines": 1
                    },
                    {
                      "type": "TextBlock",
                      "text": "${keysText}",
                      "size": "Default",
                      "weight": "Bolder",
                      "color": "Accent",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${clicksLabel}",
                      "size": "Small",
                      "isSubtle": true,
                      "maxLines": 1
                    },
                    {
                      "type": "TextBlock",
                      "text": "${clicksText}",
                      "size": "Default",
                      "weight": "Bolder",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${mouseLabel}",
                      "size": "Small",
                      "isSubtle": true,
                      "maxLines": 1
                    },
                    {
                      "type": "TextBlock",
                      "text": "${mouseText}",
                      "size": "Default",
                      "weight": "Bolder",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                }
              ]
            }
          ]
        },
        {
          "type": "ColumnSet",
          "spacing": "Small",
          "columns": [
            {
              "type": "Column",
              "width": "stretch",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${hourlyKeysHeading}",
                  "size": "Small",
                  "weight": "Bolder",
                  "isSubtle": true,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": "auto",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${peakHourText}",
                  "size": "Small",
                  "isSubtle": true,
                  "horizontalAlignment": "Right",
                  "maxLines": 1
                }
              ]
            }
          ]
        },
        {
          "type": "Image",
          "url": "${keysChartLight}",
          "width": "266px",
          "height": "52px",
          "horizontalAlignment": "Center",
          "spacing": "Small",
          "altText": "${hourlyKeysHeading}",
          "$when": "${$host.hostTheme != 'dark'}"
        },
        {
          "type": "Image",
          "url": "${keysChartDark}",
          "width": "266px",
          "height": "52px",
          "horizontalAlignment": "Center",
          "spacing": "Small",
          "altText": "${hourlyKeysHeading}",
          "$when": "${$host.hostTheme == 'dark'}"
        },
        {
          "type": "ColumnSet",
          "spacing": "None",
          "columns": [
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${tick0}",
                  "size": "Small",
                  "isSubtle": true,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${tick1}",
                  "size": "Small",
                  "isSubtle": true,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${tick2}",
                  "size": "Small",
                  "isSubtle": true,
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": 1,
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${tick3}",
                  "size": "Small",
                  "isSubtle": true,
                  "maxLines": 1
                }
              ]
            }
          ]
        },
        {
          "type": "Container",
          "style": "emphasis",
          "spacing": "Small",
          "items": [
            {
              "type": "TextBlock",
              "text": "${shortcutsHeading}",
              "size": "Small",
              "weight": "Bolder",
              "isSubtle": true,
              "maxLines": 1
            },
            {
              "type": "TextBlock",
              "text": "${privacyKeysNote}",
              "size": "Small",
              "isSubtle": true,
              "spacing": "Small",
              "wrap": true,
              "$when": "${!hasShortcuts}"
            },
            {
              "type": "ColumnSet",
              "spacing": "Small",
              "$data": "${shortcutRows}",
              "columns": [
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "ColumnSet",
                      "columns": [
                        {
                          "type": "Column",
                          "width": "stretch",
                          "items": [
                            {
                              "type": "TextBlock",
                              "text": "${leftCombo}",
                              "fontType": "Monospace",
                              "weight": "Bolder",
                              "size": "Small",
                              "maxLines": 1
                            }
                          ]
                        },
                        {
                          "type": "Column",
                          "width": "auto",
                          "items": [
                            {
                              "type": "TextBlock",
                              "text": "${leftCount}",
                              "size": "Small",
                              "isSubtle": true,
                              "horizontalAlignment": "Right",
                              "maxLines": 1
                            }
                          ]
                        }
                      ]
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "ColumnSet",
                      "$when": "${hasRight}",
                      "columns": [
                        {
                          "type": "Column",
                          "width": "stretch",
                          "items": [
                            {
                              "type": "TextBlock",
                              "text": "${rightCombo}",
                              "fontType": "Monospace",
                              "weight": "Bolder",
                              "size": "Small",
                              "maxLines": 1
                            }
                          ]
                        },
                        {
                          "type": "Column",
                          "width": "auto",
                          "items": [
                            {
                              "type": "TextBlock",
                              "text": "${rightCount}",
                              "size": "Small",
                              "isSubtle": true,
                              "horizontalAlignment": "Right",
                              "maxLines": 1
                            }
                          ]
                        }
                      ]
                    }
                  ]
                }
              ]
            }
          ]
        }
      ]
    }
    """;

    private const string InputLargeTemplate = """
    {
      "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
      "type": "AdaptiveCard",
      "version": "1.5",
      "selectAction": {
        "type": "Action.OpenUrl",
        "url": "fluenttime://open/keyboard"
      },
      "body": [
        {
          "type": "ColumnSet",
          "columns": [
            {
              "type": "Column",
              "width": "stretch",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${keysLabel}",
                  "size": "Small",
                  "weight": "Bolder",
                  "isSubtle": true,
                  "maxLines": 1
                },
                {
                  "type": "TextBlock",
                  "text": "${keysText}",
                  "size": "ExtraLarge",
                  "weight": "Bolder",
                  "color": "Accent",
                  "spacing": "None",
                  "maxLines": 1
                }
              ]
            },
            {
              "type": "Column",
              "width": "auto",
              "verticalContentAlignment": "Bottom",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${keysDeltaOrStatus}",
                  "size": "Small",
                  "isSubtle": true,
                  "horizontalAlignment": "Right",
                  "maxLines": 1
                }
              ]
            }
          ]
        },
        {
          "type": "Container",
          "style": "emphasis",
          "spacing": "Small",
          "items": [
            {
              "type": "ColumnSet",
              "columns": [
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${lclickLabel}",
                      "size": "Small",
                      "isSubtle": true,
                      "maxLines": 1
                    },
                    {
                      "type": "TextBlock",
                      "text": "${lclickText}",
                      "size": "Small",
                      "weight": "Bolder",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${rclickLabel}",
                      "size": "Small",
                      "isSubtle": true,
                      "maxLines": 1
                    },
                    {
                      "type": "TextBlock",
                      "text": "${rclickText}",
                      "size": "Small",
                      "weight": "Bolder",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${scrollLabel}",
                      "size": "Small",
                      "isSubtle": true,
                      "maxLines": 1
                    },
                    {
                      "type": "TextBlock",
                      "text": "${scrollText}",
                      "size": "Small",
                      "weight": "Bolder",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${mouseLabel}",
                      "size": "Small",
                      "isSubtle": true,
                      "maxLines": 1
                    },
                    {
                      "type": "TextBlock",
                      "text": "${mouseText}",
                      "size": "Small",
                      "weight": "Bolder",
                      "spacing": "None",
                      "maxLines": 1
                    }
                  ]
                }
              ]
            }
          ]
        },
        {
          "type": "Container",
          "style": "emphasis",
          "spacing": "Small",
          "items": [
            {
              "type": "ColumnSet",
              "columns": [
                {
                  "type": "Column",
                  "width": "stretch",
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${keyHeatmapHeading}",
                      "size": "Small",
                      "weight": "Bolder",
                      "isSubtle": true,
                      "maxLines": 1
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": "auto",
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${peakHourText}",
                      "size": "Small",
                      "isSubtle": true,
                      "horizontalAlignment": "Right",
                      "maxLines": 1
                    }
                  ]
                }
              ]
            },
            {
              "type": "Image",
              "url": "${ansiChartLight}",
              "width": "252px",
              "height": "82px",
              "horizontalAlignment": "Center",
              "spacing": "Small",
              "altText": "${keyHeatmapHeading}",
              "$when": "${$host.hostTheme != 'dark'}"
            },
            {
              "type": "Image",
              "url": "${ansiChartDark}",
              "width": "252px",
              "height": "82px",
              "horizontalAlignment": "Center",
              "spacing": "Small",
              "altText": "${keyHeatmapHeading}",
              "$when": "${$host.hostTheme == 'dark'}"
            },
            {
              "type": "TextBlock",
              "text": "${privacyKeysNote}",
              "size": "Small",
              "isSubtle": true,
              "spacing": "Small",
              "maxLines": 1
            }
          ]
        },
        {
          "type": "Container",
          "style": "emphasis",
          "spacing": "Small",
          "items": [
            {
              "type": "TextBlock",
              "text": "${shortcutsHeading}",
              "size": "Small",
              "weight": "Bolder",
              "isSubtle": true,
              "maxLines": 1
            },
            {
              "type": "TextBlock",
              "text": "${emptyTodayText}",
              "size": "Small",
              "isSubtle": true,
              "spacing": "Small",
              "maxLines": 1,
              "$when": "${!hasShortcuts}"
            },
            {
              "type": "ColumnSet",
              "spacing": "Small",
              "$data": "${shortcutRows}",
              "columns": [
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "ColumnSet",
                      "columns": [
                        {
                          "type": "Column",
                          "width": "stretch",
                          "items": [
                            {
                              "type": "TextBlock",
                              "text": "${leftCombo}",
                              "fontType": "Monospace",
                              "weight": "Bolder",
                              "size": "Small",
                              "maxLines": 1
                            }
                          ]
                        },
                        {
                          "type": "Column",
                          "width": "auto",
                          "items": [
                            {
                              "type": "TextBlock",
                              "text": "${leftCount}",
                              "size": "Small",
                              "isSubtle": true,
                              "horizontalAlignment": "Right",
                              "maxLines": 1
                            }
                          ]
                        }
                      ]
                    }
                  ]
                },
                {
                  "type": "Column",
                  "width": 1,
                  "items": [
                    {
                      "type": "ColumnSet",
                      "$when": "${hasRight}",
                      "columns": [
                        {
                          "type": "Column",
                          "width": "stretch",
                          "items": [
                            {
                              "type": "TextBlock",
                              "text": "${rightCombo}",
                              "fontType": "Monospace",
                              "weight": "Bolder",
                              "size": "Small",
                              "maxLines": 1
                            }
                          ]
                        },
                        {
                          "type": "Column",
                          "width": "auto",
                          "items": [
                            {
                              "type": "TextBlock",
                              "text": "${rightCount}",
                              "size": "Small",
                              "isSubtle": true,
                              "horizontalAlignment": "Right",
                              "maxLines": 1
                            }
                          ]
                        }
                      ]
                    }
                  ]
                }
              ]
            }
          ]
        }
      ],
      "actions": [
        {
          "type": "Action.Execute",
          "title": "${refreshAction}",
          "verb": "refresh"
        },
        {
          "type": "Action.Execute",
          "title": "${pauseAction}",
          "verb": "pause",
          "$when": "${canPause}"
        },
        {
          "type": "Action.Execute",
          "title": "${resumeAction}",
          "verb": "resume",
          "$when": "${canResume}"
        },
        {
          "type": "Action.Execute",
          "title": "${startDaemonAction}",
          "verb": "start_daemon",
          "$when": "${canStartDaemon}"
        }
      ]
    }
    """;
}
