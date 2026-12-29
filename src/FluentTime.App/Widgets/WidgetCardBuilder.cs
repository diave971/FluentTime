using System;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Windows.Widgets;
using FluentTime.App.Interop;

namespace FluentTime.App.Widgets;

/// <summary>
/// Phone Link 风格分层底板 + 模块化 Direct2D 2x Retina 悬浮 Bento 子块的零反射 Adaptive Card 1.5 数据模型：
/// - 根卡片采用极小缓存 8x256 分层渐变底板（高对比度模式下自动退让为空字符串，交由系统接管）；
/// - 每个子块为独立可悬停、带语义化 Tooltip 与精确深链/微交互 Verb 的 2x Retina 圆角 Bento 卡片；
/// - 动态数量槽位（分类筹码、常用应用、常用快捷键）通过 hasCat* / hasSlot* 双分支确保空槽位无悬停框、无空 URL。
/// </summary>
public sealed class WidgetModularCardData
{
    [JsonPropertyName("bgLight")]
    public string BgLight { get; set; } = WidgetPngCharts.LayeredBgLightDataUri;

    [JsonPropertyName("bgDark")]
    public string BgDark { get; set; } = WidgetPngCharts.LayeredBgDarkDataUri;

    // ── 顶部微交互控件（今日/昨日、视图切换、守护进程启停、手动刷新） ──

    [JsonPropertyName("dayLight")] public string? DayLight { get; set; }
    [JsonPropertyName("dayDark")] public string? DayDark { get; set; }
    [JsonPropertyName("dayTip")] public string? DayTip { get; set; }

    [JsonPropertyName("viewLight")] public string? ViewLight { get; set; }
    [JsonPropertyName("viewDark")] public string? ViewDark { get; set; }
    [JsonPropertyName("viewTip")] public string? ViewTip { get; set; }

    [JsonPropertyName("canPause")] public bool CanPause { get; set; }
    [JsonPropertyName("canResume")] public bool CanResume { get; set; }
    [JsonPropertyName("canStart")] public bool CanStart { get; set; }
    [JsonPropertyName("daemonLight")] public string DaemonLight { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("daemonDark")] public string DaemonDark { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("daemonTip")] public string DaemonTip { get; set; } = "FluentTime";

    [JsonPropertyName("refreshLight")] public string RefreshLight { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("refreshDark")] public string RefreshDark { get; set; } = WidgetPngCharts.Transparent1x1DataUri;
    [JsonPropertyName("refreshTip")] public string RefreshTip { get; set; } = "FluentTime";

    // ── 主图表 / 概览 Bento 块 ──

    [JsonPropertyName("heroLight")] public string? HeroLight { get; set; }
    [JsonPropertyName("heroDark")] public string? HeroDark { get; set; }
    [JsonPropertyName("heroUrl")] public string? HeroUrl { get; set; }
    [JsonPropertyName("heroTip")] public string? HeroTip { get; set; }

    [JsonPropertyName("subHeroLight")] public string? SubHeroLight { get; set; }
    [JsonPropertyName("subHeroDark")] public string? SubHeroDark { get; set; }
    [JsonPropertyName("subHeroUrl")] public string? SubHeroUrl { get; set; }
    [JsonPropertyName("subHeroTip")] public string? SubHeroTip { get; set; }

    [JsonPropertyName("extraLight")] public string? ExtraLight { get; set; }
    [JsonPropertyName("extraDark")] public string? ExtraDark { get; set; }
    [JsonPropertyName("extraUrl")] public string? ExtraUrl { get; set; }
    [JsonPropertyName("extraTip")] public string? ExtraTip { get; set; }

    // ── 独立 KPI Bento 卡片（最多 3 个） ──

    [JsonPropertyName("kpi0Light")] public string? Kpi0Light { get; set; }
    [JsonPropertyName("kpi0Dark")] public string? Kpi0Dark { get; set; }
    [JsonPropertyName("kpi0Url")] public string? Kpi0Url { get; set; }
    [JsonPropertyName("kpi0Tip")] public string? Kpi0Tip { get; set; }

    [JsonPropertyName("kpi1Light")] public string? Kpi1Light { get; set; }
    [JsonPropertyName("kpi1Dark")] public string? Kpi1Dark { get; set; }
    [JsonPropertyName("kpi1Url")] public string? Kpi1Url { get; set; }
    [JsonPropertyName("kpi1Tip")] public string? Kpi1Tip { get; set; }

    [JsonPropertyName("kpi2Light")] public string? Kpi2Light { get; set; }
    [JsonPropertyName("kpi2Dark")] public string? Kpi2Dark { get; set; }
    [JsonPropertyName("kpi2Url")] public string? Kpi2Url { get; set; }
    [JsonPropertyName("kpi2Tip")] public string? Kpi2Tip { get; set; }

    // ── 独立分类 Bento 筹码（Bars M/L 3 列，空槽位安全降级为无交互占位卡） ──

    [JsonPropertyName("hasCat0")] public bool HasCat0 { get; set; }
    [JsonPropertyName("cat0Light")] public string? Cat0Light { get; set; }
    [JsonPropertyName("cat0Dark")] public string? Cat0Dark { get; set; }
    [JsonPropertyName("cat0Url")] public string? Cat0Url { get; set; }
    [JsonPropertyName("cat0Tip")] public string? Cat0Tip { get; set; }

    [JsonPropertyName("hasCat1")] public bool HasCat1 { get; set; }
    [JsonPropertyName("cat1Light")] public string? Cat1Light { get; set; }
    [JsonPropertyName("cat1Dark")] public string? Cat1Dark { get; set; }
    [JsonPropertyName("cat1Url")] public string? Cat1Url { get; set; }
    [JsonPropertyName("cat1Tip")] public string? Cat1Tip { get; set; }

    [JsonPropertyName("hasCat2")] public bool HasCat2 { get; set; }
    [JsonPropertyName("cat2Light")] public string? Cat2Light { get; set; }
    [JsonPropertyName("cat2Dark")] public string? Cat2Dark { get; set; }
    [JsonPropertyName("cat2Url")] public string? Cat2Url { get; set; }
    [JsonPropertyName("cat2Tip")] public string? Cat2Tip { get; set; }

    // ── 分区导航条（Ring L / Input L 18px） ──

    [JsonPropertyName("secLight")] public string? SecLight { get; set; }
    [JsonPropertyName("secDark")] public string? SecDark { get; set; }
    [JsonPropertyName("secUrl")] public string? SecUrl { get; set; }
    [JsonPropertyName("secTip")] public string? SecTip { get; set; }

    // ── 应用 / 快捷键独立 Bento 槽位（最多 6 个，空槽位安全降级为无交互占位卡） ──

    [JsonPropertyName("hasSlot0")] public bool HasSlot0 { get; set; }
    [JsonPropertyName("slot0Light")] public string? Slot0Light { get; set; }
    [JsonPropertyName("slot0Dark")] public string? Slot0Dark { get; set; }
    [JsonPropertyName("slot0Url")] public string? Slot0Url { get; set; }
    [JsonPropertyName("slot0Tip")] public string? Slot0Tip { get; set; }

    [JsonPropertyName("hasSlot1")] public bool HasSlot1 { get; set; }
    [JsonPropertyName("slot1Light")] public string? Slot1Light { get; set; }
    [JsonPropertyName("slot1Dark")] public string? Slot1Dark { get; set; }
    [JsonPropertyName("slot1Url")] public string? Slot1Url { get; set; }
    [JsonPropertyName("slot1Tip")] public string? Slot1Tip { get; set; }

    [JsonPropertyName("hasSlot2")] public bool HasSlot2 { get; set; }
    [JsonPropertyName("slot2Light")] public string? Slot2Light { get; set; }
    [JsonPropertyName("slot2Dark")] public string? Slot2Dark { get; set; }
    [JsonPropertyName("slot2Url")] public string? Slot2Url { get; set; }
    [JsonPropertyName("slot2Tip")] public string? Slot2Tip { get; set; }

    [JsonPropertyName("hasSlot3")] public bool HasSlot3 { get; set; }
    [JsonPropertyName("slot3Light")] public string? Slot3Light { get; set; }
    [JsonPropertyName("slot3Dark")] public string? Slot3Dark { get; set; }
    [JsonPropertyName("slot3Url")] public string? Slot3Url { get; set; }
    [JsonPropertyName("slot3Tip")] public string? Slot3Tip { get; set; }

    [JsonPropertyName("hasSlot4")] public bool HasSlot4 { get; set; }
    [JsonPropertyName("slot4Light")] public string? Slot4Light { get; set; }
    [JsonPropertyName("slot4Dark")] public string? Slot4Dark { get; set; }
    [JsonPropertyName("slot4Url")] public string? Slot4Url { get; set; }
    [JsonPropertyName("slot4Tip")] public string? Slot4Tip { get; set; }

    [JsonPropertyName("hasSlot5")] public bool HasSlot5 { get; set; }
    [JsonPropertyName("slot5Light")] public string? Slot5Light { get; set; }
    [JsonPropertyName("slot5Dark")] public string? Slot5Dark { get; set; }
    [JsonPropertyName("slot5Url")] public string? Slot5Url { get; set; }
    [JsonPropertyName("slot5Tip")] public string? Slot5Tip { get; set; }

    public void SetCategorySlot(int index, bool hasData, string light, string dark, string url, string tip)
    {
        var safeUrl = string.IsNullOrWhiteSpace(url) ? "fluenttime://open/screen" : url;
        var safeTip = string.IsNullOrWhiteSpace(tip) ? "FluentTime" : tip;
        switch (index)
        {
            case 0:
                HasCat0 = hasData; Cat0Light = light; Cat0Dark = dark; Cat0Url = safeUrl; Cat0Tip = safeTip;
                break;
            case 1:
                HasCat1 = hasData; Cat1Light = light; Cat1Dark = dark; Cat1Url = safeUrl; Cat1Tip = safeTip;
                break;
            case 2:
                HasCat2 = hasData; Cat2Light = light; Cat2Dark = dark; Cat2Url = safeUrl; Cat2Tip = safeTip;
                break;
        }
    }

    public void SetItemSlot(int index, bool hasData, string light, string dark, string url, string tip)
    {
        var safeUrl = string.IsNullOrWhiteSpace(url) ? "fluenttime://open/home" : url;
        var safeTip = string.IsNullOrWhiteSpace(tip) ? "FluentTime" : tip;
        switch (index)
        {
            case 0:
                HasSlot0 = hasData; Slot0Light = light; Slot0Dark = dark; Slot0Url = safeUrl; Slot0Tip = safeTip;
                break;
            case 1:
                HasSlot1 = hasData; Slot1Light = light; Slot1Dark = dark; Slot1Url = safeUrl; Slot1Tip = safeTip;
                break;
            case 2:
                HasSlot2 = hasData; Slot2Light = light; Slot2Dark = dark; Slot2Url = safeUrl; Slot2Tip = safeTip;
                break;
            case 3:
                HasSlot3 = hasData; Slot3Light = light; Slot3Dark = dark; Slot3Url = safeUrl; Slot3Tip = safeTip;
                break;
            case 4:
                HasSlot4 = hasData; Slot4Light = light; Slot4Dark = dark; Slot4Url = safeUrl; Slot4Tip = safeTip;
                break;
            case 5:
                HasSlot5 = hasData; Slot5Light = light; Slot5Dark = dark; Slot5Url = safeUrl; Slot5Tip = safeTip;
                break;
        }
    }
}

/// <summary>
/// 4 款 Windows 11 模块化 Bento 小组件（FluentTimeRing / FluentTimeBars / FluentTimeTrends / FluentTimeInput）
/// 精确像素网格 Adaptive Cards 1.5 模板构建器（对标微软原生 PhoneLinkWidget.json）：
/// - 所有 ColumnSet 横向像素列宽严格加总为 268px（含显式空列间距），全部设置 "spacing": "None"；
/// - 纵向间距全部由显式 minHeight 空 Container 控制，总高严格锁定为 Small 90px / Medium 244px / Large 396px；
/// - 每个 Image 采用单节点主题表达式切换 Dark / Light，消除双倍 DOM。
/// </summary>
public static class WidgetCardBuilder
{
    private static readonly string RingSmallTemplate = BuildRingSmallTemplate();
    private static readonly string RingMediumTemplate = BuildRingMediumTemplate();
    private static readonly string RingLargeTemplate = BuildRingLargeTemplate();

    private static readonly string BarsSmallTemplate = BuildBarsSmallTemplate();
    private static readonly string BarsMediumTemplate = BuildBarsMediumTemplate();
    private static readonly string BarsLargeTemplate = BuildBarsLargeTemplate();

    private static readonly string TrendsSmallTemplate = BuildTrendsSmallTemplate();
    private static readonly string TrendsMediumTemplate = BuildTrendsMediumTemplate();
    private static readonly string TrendsLargeTemplate = BuildTrendsLargeTemplate();

    private static readonly string InputSmallTemplate = BuildInputSmallTemplate();
    private static readonly string InputMediumTemplate = BuildInputMediumTemplate();
    private static readonly string InputLargeTemplate = BuildInputLargeTemplate();

    public static string GetTemplate(string? definitionId, WidgetSize size)
    {
        var normDef = FluentTimeWidgetProvider.NormalizeDefinitionId(definitionId);
        return (normDef, size) switch
        {
            (FluentTimeWidgetProvider.RingDefinitionId, WidgetSize.Small) => RingSmallTemplate,
            (FluentTimeWidgetProvider.RingDefinitionId, WidgetSize.Large) => RingLargeTemplate,
            (FluentTimeWidgetProvider.RingDefinitionId, _) => RingMediumTemplate,

            (FluentTimeWidgetProvider.TrendsDefinitionId, WidgetSize.Small) => TrendsSmallTemplate,
            (FluentTimeWidgetProvider.TrendsDefinitionId, WidgetSize.Large) => TrendsLargeTemplate,
            (FluentTimeWidgetProvider.TrendsDefinitionId, _) => TrendsMediumTemplate,

            (FluentTimeWidgetProvider.InputDefinitionId, WidgetSize.Small) => InputSmallTemplate,
            (FluentTimeWidgetProvider.InputDefinitionId, WidgetSize.Large) => InputLargeTemplate,
            (FluentTimeWidgetProvider.InputDefinitionId, _) => InputMediumTemplate,

            (_, WidgetSize.Small) => BarsSmallTemplate,
            (_, WidgetSize.Large) => BarsLargeTemplate,
            _ => BarsMediumTemplate,
        };
    }

    public static string BuildDataJson(
        WidgetSummaryDto summary,
        string? definitionId,
        WidgetSize size,
        WidgetInstanceStateDto? state = null)
    {
        var normDef = FluentTimeWidgetProvider.NormalizeDefinitionId(definitionId);
        var data = WidgetCanvasRenderer.RenderCardData(summary, normDef, size, state);
        return JsonSerializer.Serialize(data, AppJsonContext.Default.WidgetModularCardData);
    }

    public static string BuildFallbackDataJson(
        string? definitionId,
        WidgetSize size,
        string? message,
        WidgetInstanceStateDto? state = null)
    {
        var normDef = FluentTimeWidgetProvider.NormalizeDefinitionId(definitionId);
        var data = WidgetCanvasRenderer.RenderFallbackCardData(normDef, size, message, state);
        return JsonSerializer.Serialize(data, AppJsonContext.Default.WidgetModularCardData);
    }

    // ═══════════════════════════════════════════════════════════════════════════
    // 1. FluentTimeRing Templates (Small 268x90 | Medium 268x244 | Large 268x396)
    // ═══════════════════════════════════════════════════════════════════════════

    private static string BuildRingSmallTemplate() =>
        RootCard(
            ColumnSet(
                Col(90, OpenUrlImage("hero")),
                SpacerCol(6),
                Col(172,
                    ColumnSet(
                        Col(116, ExecuteImage("day", "toggle_day", "dayTip")),
                        SpacerCol(4),
                        Col(26, DaemonExecuteImages()),
                        SpacerCol(4),
                        Col(22, ExecuteImage("refresh", "refresh", "refreshTip"))),
                    SpacerRow(4),
                    OptionalSlotImages("hasSlot0", "slot0"),
                    SpacerRow(4),
                    OptionalSlotImages("hasSlot1", "slot1"))));

    private static string BuildRingMediumTemplate() =>
        RootCard(
            TopDayDaemonRefreshBar(88, 6, 146, 4, 24),
            SpacerRow(5),
            ColumnSet(
                Col(104, OpenUrlImage("hero")),
                SpacerCol(6),
                Col(158, OpenUrlImage("subHero"))),
            SpacerRow(5),
            FullWidthOptionalRow("hasSlot0", "slot0"),
            SpacerRow(5),
            FullWidthOptionalRow("hasSlot1", "slot1"),
            SpacerRow(5),
            FullWidthOptionalRow("hasSlot2", "slot2"));

    private static string BuildRingLargeTemplate() =>
        RootCard(
            TopDayDaemonRefreshBar(88, 6, 146, 4, 24),
            SpacerRow(6),
            ColumnSet(
                Col(110, OpenUrlImage("hero")),
                SpacerCol(6),
                Col(152, OpenUrlImage("subHero"))),
            SpacerRow(6),
            ThreeKpiRow(),
            SpacerRow(6),
            FullWidthOpenUrlRow("sec"),
            SpacerRow(4),
            TwoColumnSlotRow("hasSlot0", "slot0", "hasSlot1", "slot1"),
            SpacerRow(5),
            TwoColumnSlotRow("hasSlot2", "slot2", "hasSlot3", "slot3"),
            SpacerRow(5),
            TwoColumnSlotRow("hasSlot4", "slot4", "hasSlot5", "slot5"));

    // ═══════════════════════════════════════════════════════════════════════════
    // 2. FluentTimeBars Templates (Small 268x90 | Medium 268x244 | Large 268x396)
    // ═══════════════════════════════════════════════════════════════════════════

    private static string BuildBarsSmallTemplate() =>
        RootCard(
            ColumnSet(
                Col(160, OpenUrlImage("hero")),
                SpacerCol(6),
                Col(102,
                    ColumnSet(
                        Col(50, ExecuteImage("day", "toggle_day", "dayTip")),
                        SpacerCol(4),
                        Col(22, DaemonExecuteImages()),
                        SpacerCol(4),
                        Col(22, ExecuteImage("refresh", "refresh", "refreshTip"))),
                    SpacerRow(4),
                    OptionalSlotImages("hasSlot0", "slot0"),
                    SpacerRow(3),
                    OptionalSlotImages("hasSlot1", "slot1"),
                    SpacerRow(3),
                    OptionalSlotImages("hasSlot2", "slot2"))));

    private static string BuildBarsMediumTemplate() =>
        RootCard(
            TopDayDaemonRefreshBar(88, 6, 146, 4, 24),
            SpacerRow(5),
            FullWidthOpenUrlRow("hero"),
            SpacerRow(5),
            ThreeCategoryRow(),
            SpacerRow(5),
            TwoColumnSlotRow("hasSlot0", "slot0", "hasSlot1", "slot1"),
            SpacerRow(5),
            TwoColumnSlotRow("hasSlot2", "slot2", "hasSlot3", "slot3"));

    private static string BuildBarsLargeTemplate() =>
        RootCard(
            TopDayDaemonRefreshBar(88, 6, 146, 4, 24),
            SpacerRow(6),
            FullWidthOpenUrlRow("hero"),
            SpacerRow(6),
            ThreeCategoryRow(),
            SpacerRow(6),
            TwoColumnSlotRow("hasSlot0", "slot0", "hasSlot1", "slot1"),
            SpacerRow(5),
            TwoColumnSlotRow("hasSlot2", "slot2", "hasSlot3", "slot3"),
            SpacerRow(5),
            TwoColumnSlotRow("hasSlot4", "slot4", "hasSlot5", "slot5"));

    // ═══════════════════════════════════════════════════════════════════════════
    // 3. FluentTimeTrends Templates (Small 268x90 | Medium 268x244 | Large 268x396)
    // ═══════════════════════════════════════════════════════════════════════════

    private static string BuildTrendsSmallTemplate() =>
        RootCard(
            ColumnSet(
                Col(186, ExecuteImage("view", "toggle_view", "viewTip")),
                SpacerCol(6),
                Col(50, DaemonExecuteImages()),
                SpacerCol(4),
                Col(22, ExecuteImage("refresh", "refresh", "refreshTip"))),
            SpacerRow(4),
            FullWidthOpenUrlRow("hero"));

    private static string BuildTrendsMediumTemplate() =>
        RootCard(
            ColumnSet(
                Col(92, ExecuteImage("view", "toggle_view", "viewTip")),
                SpacerCol(6),
                Col(142, DaemonExecuteImages()),
                SpacerCol(4),
                Col(24, ExecuteImage("refresh", "refresh", "refreshTip"))),
            SpacerRow(5),
            ThreeKpiRow(),
            SpacerRow(5),
            FullWidthOpenUrlRow("hero"),
            SpacerRow(5),
            FullWidthOpenUrlRow("subHero"));

    private static string BuildTrendsLargeTemplate() =>
        RootCard(
            ColumnSet(
                Col(92, ExecuteImage("view", "toggle_view", "viewTip")),
                SpacerCol(6),
                Col(142, DaemonExecuteImages()),
                SpacerCol(4),
                Col(24, ExecuteImage("refresh", "refresh", "refreshTip"))),
            SpacerRow(6),
            ThreeKpiRow(),
            SpacerRow(6),
            FullWidthOpenUrlRow("hero"),
            SpacerRow(6),
            FullWidthOpenUrlRow("subHero"),
            SpacerRow(6),
            FullWidthOpenUrlRow("extra"));

    // ═══════════════════════════════════════════════════════════════════════════
    // 4. FluentTimeInput Templates (Small 268x90 | Medium 268x244 | Large 268x396)
    // ═══════════════════════════════════════════════════════════════════════════

    private static string BuildInputSmallTemplate() =>
        RootCard(
            ThreeKpiRow(),
            SpacerRow(4),
            ColumnSet(
                Col(214, OpenUrlImage("hero")),
                SpacerCol(4),
                Col(50,
                    ExecuteImage("day", "toggle_day", "dayTip"),
                    SpacerRow(4),
                    ColumnSet(
                        Col(24, DaemonExecuteImages()),
                        SpacerCol(2),
                        Col(24, ExecuteImage("refresh", "refresh", "refreshTip"))))));

    private static string BuildInputMediumTemplate() =>
        RootCard(
            TopDayViewDaemonRefreshBar(),
            SpacerRow(5),
            ThreeKpiRow(),
            SpacerRow(5),
            FullWidthOpenUrlRow("hero"),
            SpacerRow(5),
            TwoColumnSlotRow("hasSlot0", "slot0", "hasSlot1", "slot1"),
            SpacerRow(5),
            TwoColumnSlotRow("hasSlot2", "slot2", "hasSlot3", "slot3"));

    private static string BuildInputLargeTemplate() =>
        RootCard(
            TopDayViewDaemonRefreshBar(),
            SpacerRow(6),
            ColumnSet(
                Col(104, OpenUrlImage("kpi0")),
                SpacerCol(6),
                Col(158, OpenUrlImage("kpi1"))),
            SpacerRow(6),
            FullWidthOpenUrlRow("hero"),
            SpacerRow(6),
            FullWidthOpenUrlRow("sec"),
            SpacerRow(4),
            TwoColumnSlotRow("hasSlot0", "slot0", "hasSlot1", "slot1"),
            SpacerRow(5),
            TwoColumnSlotRow("hasSlot2", "slot2", "hasSlot3", "slot3"),
            SpacerRow(5),
            TwoColumnSlotRow("hasSlot4", "slot4", "hasSlot5", "slot5"));

    // ═══════════════════════════════════════════════════════════════════════════
    // 零间隙 Adaptive Cards 1.5 组合原语
    // ═══════════════════════════════════════════════════════════════════════════

    private static string TopDayDaemonRefreshBar(int dayW, int g1, int daemonW, int g2, int refW) =>
        ColumnSet(
            Col(dayW, ExecuteImage("day", "toggle_day", "dayTip")),
            SpacerCol(g1),
            Col(daemonW, DaemonExecuteImages()),
            SpacerCol(g2),
            Col(refW, ExecuteImage("refresh", "refresh", "refreshTip")));

    private static string TopDayViewDaemonRefreshBar() =>
        ColumnSet(
            Col(72, ExecuteImage("day", "toggle_day", "dayTip")),
            SpacerCol(4),
            Col(80, ExecuteImage("view", "toggle_view", "viewTip")),
            SpacerCol(4),
            Col(80, DaemonExecuteImages()),
            SpacerCol(4),
            Col(24, ExecuteImage("refresh", "refresh", "refreshTip")));

    private static string ThreeKpiRow() =>
        ColumnSet(
            Col(86, OpenUrlImage("kpi0")),
            SpacerCol(5),
            Col(86, OpenUrlImage("kpi1")),
            SpacerCol(5),
            Col(86, OpenUrlImage("kpi2")));

    private static string ThreeCategoryRow() =>
        ColumnSet(
            Col(86, OptionalSlotImages("hasCat0", "cat0")),
            SpacerCol(5),
            Col(86, OptionalSlotImages("hasCat1", "cat1")),
            SpacerCol(5),
            Col(86, OptionalSlotImages("hasCat2", "cat2")));

    private static string FullWidthOpenUrlRow(string slot) =>
        ColumnSet(Col(268, OpenUrlImage(slot)));

    private static string FullWidthOptionalRow(string hasFlag, string slot) =>
        ColumnSet(Col(268, OptionalSlotImages(hasFlag, slot)));

    private static string TwoColumnSlotRow(string leftFlag, string leftSlot, string rightFlag, string rightSlot) =>
        ColumnSet(
            Col(131, OptionalSlotImages(leftFlag, leftSlot)),
            SpacerCol(6),
            Col(131, OptionalSlotImages(rightFlag, rightSlot)));

    private static string RootCard(params string[] bodyElements) =>
        $$"""
        {
          "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
          "type": "AdaptiveCard",
          "version": "1.5",
          "verticalContentAlignment": "Top",
          "backgroundImage": {
            "url": "${if($host.hostTheme == 'light', bgLight, if($host.hostTheme == 'dark', bgDark, ''))}"
          },
          "refresh": {
            "action": {
              "type": "Action.Execute",
              "verb": "refresh"
            }
          },
          "body": [
            {{string.Join(",\n    ", bodyElements)}}
          ]
        }
        """;

    private static string ColumnSet(params string[] columns) =>
        $$"""
        {
          "type": "ColumnSet",
          "spacing": "None",
          "columns": [
            {{string.Join(",\n    ", columns)}}
          ]
        }
        """;

    private static string Col(int widthPx, params string[] items) =>
        $$"""
        {
          "type": "Column",
          "width": "{{widthPx}}px",
          "spacing": "None",
          "items": [
            {{string.Join(",\n    ", items)}}
          ]
        }
        """;

    private static string SpacerCol(int widthPx) =>
        $$"""
        {
          "type": "Column",
          "width": "{{widthPx}}px",
          "minHeight": "0px",
          "spacing": "None",
          "items": []
        }
        """;

    private static string SpacerRow(int heightPx) =>
        $$"""
        {
          "type": "Container",
          "minHeight": "{{heightPx}}px",
          "spacing": "None",
          "items": []
        }
        """;

    private static string ThemeImageExpr(string slot) =>
        $"${{if($host.hostTheme == 'dark' || $host.hostTheme == 'highcontrastdark', {slot}Dark, {slot}Light)}}";

    private static string OpenUrlImage(string slot) =>
        $$"""
        {
          "type": "Image",
          "url": "{{ThemeImageExpr(slot)}}",
          "size": "Stretch",
          "spacing": "None",
          "altText": "${{{slot}}Tip}",
          "selectAction": {
            "type": "Action.OpenUrl",
            "url": "${{{slot}}Url}",
            "tooltip": "${{{slot}}Tip}"
          }
        }
        """;

    private static string OptionalSlotImages(string hasFlag, string slot) =>
        $$"""
        {
          "type": "Image",
          "url": "{{ThemeImageExpr(slot)}}",
          "size": "Stretch",
          "spacing": "None",
          "altText": "${{{slot}}Tip}",
          "selectAction": {
            "type": "Action.OpenUrl",
            "url": "${{{slot}}Url}",
            "tooltip": "${{{slot}}Tip}"
          },
          "$when": "${{{hasFlag}}}"
        },
        {
          "type": "Image",
          "url": "{{ThemeImageExpr(slot)}}",
          "size": "Stretch",
          "spacing": "None",
          "altText": "FluentTime",
          "$when": "${!{{hasFlag}}}"
        }
        """;

    private static string ExecuteImage(string slot, string verb, string tipProp) =>
        $$"""
        {
          "type": "Image",
          "url": "{{ThemeImageExpr(slot)}}",
          "size": "Stretch",
          "spacing": "None",
          "altText": "${{{tipProp}}}",
          "selectAction": {
            "type": "Action.Execute",
            "verb": "{{verb}}",
            "tooltip": "${{{tipProp}}}"
          }
        }
        """;

    private static string DaemonExecuteImages() =>
        $$"""
        {
          "type": "Image",
          "url": "{{ThemeImageExpr("daemon")}}",
          "size": "Stretch",
          "spacing": "None",
          "altText": "${daemonTip}",
          "selectAction": {
            "type": "Action.Execute",
            "verb": "pause",
            "tooltip": "${daemonTip}"
          },
          "$when": "${canPause}"
        },
        {
          "type": "Image",
          "url": "{{ThemeImageExpr("daemon")}}",
          "size": "Stretch",
          "spacing": "None",
          "altText": "${daemonTip}",
          "selectAction": {
            "type": "Action.Execute",
            "verb": "resume",
            "tooltip": "${daemonTip}"
          },
          "$when": "${canResume}"
        },
        {
          "type": "Image",
          "url": "{{ThemeImageExpr("daemon")}}",
          "size": "Stretch",
          "spacing": "None",
          "altText": "${daemonTip}",
          "selectAction": {
            "type": "Action.Execute",
            "verb": "start_daemon",
            "tooltip": "${daemonTip}"
          },
          "$when": "${canStart}"
        }
        """;
}
