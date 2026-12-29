using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Windows.Widgets;
using FluentTime.App.Interop;

namespace FluentTime.App.Widgets;

/// <summary>
/// Direct2D 2x Retina 整卡画布与可选底部状态操作胶囊横幅的单一零反射 Adaptive Card 数据模型。
/// </summary>
public sealed class WidgetCanvasCardData
{
    [JsonPropertyName("canvasLight")]
    public string CanvasLight { get; set; } = WidgetPngCharts.Transparent1x1DataUri;

    [JsonPropertyName("canvasDark")]
    public string CanvasDark { get; set; } = WidgetPngCharts.Transparent1x1DataUri;

    [JsonPropertyName("altText")]
    public string AltText { get; set; } = "FluentTime";

    [JsonPropertyName("hasStartBanner")]
    public bool HasStartBanner { get; set; }

    [JsonPropertyName("hasResumeBanner")]
    public bool HasResumeBanner { get; set; }

    [JsonPropertyName("bannerLight")]
    public string BannerLight { get; set; } = WidgetPngCharts.Transparent1x1DataUri;

    [JsonPropertyName("bannerDark")]
    public string BannerDark { get; set; } = WidgetPngCharts.Transparent1x1DataUri;

    [JsonPropertyName("bannerAltText")]
    public string BannerAltText { get; set; } = "FluentTime";
}

/// <summary>
/// 4 款正交 Windows 11 小组件（FluentTimeRing / FluentTimeBars / FluentTimeTrends / FluentTimeInput）
/// 极简顶对齐 Adaptive Cards 1.5 宿主壳层（对标微软原生 PhoneLinkWidget.json）：
/// - 根节点设置 "verticalContentAlignment": "Top" 与 "refresh" 自动刷新动作，彻底消除 60px 顶部悬空与底部表单按钮栏；
/// - 主体为 Light / Dark 双主题自适应 2x Retina Direct2D 整卡 PNG 画布，点击直达对应路由；
/// - Medium / Large 在后台未运行或已暂停时，自动附加 268x28 DIP 圆角 Fluent 2 操作胶囊横幅。
/// </summary>
internal static class WidgetCardBuilder
{
    private static readonly string HomeCanvasTemplate = BuildShellTemplate("fluenttime://open/home");
    private static readonly string ScreenCanvasTemplate = BuildShellTemplate("fluenttime://open/screen");
    private static readonly string KeyboardCanvasTemplate = BuildShellTemplate("fluenttime://open/keyboard");

    public static string GetTemplate(string? definitionId, WidgetSize size)
    {
        _ = size;
        return FluentTimeWidgetProvider.NormalizeDefinitionId(definitionId) switch
        {
            FluentTimeWidgetProvider.TrendsDefinitionId => ScreenCanvasTemplate,
            FluentTimeWidgetProvider.InputDefinitionId => KeyboardCanvasTemplate,
            _ => HomeCanvasTemplate,
        };
    }

    public static string BuildDataJson(WidgetSummaryDto summary, string? definitionId, WidgetSize size)
    {
        var normDef = FluentTimeWidgetProvider.NormalizeDefinitionId(definitionId);
        var data = WidgetCanvasRenderer.RenderCardData(summary, normDef, size);
        return JsonSerializer.Serialize(data, AppJsonContext.Default.WidgetCanvasCardData);
    }

    public static string BuildFallbackDataJson(string? definitionId, WidgetSize size, string? message)
    {
        var normDef = FluentTimeWidgetProvider.NormalizeDefinitionId(definitionId);
        var data = WidgetCanvasRenderer.RenderFallbackCardData(normDef, size, message);
        return JsonSerializer.Serialize(data, AppJsonContext.Default.WidgetCanvasCardData);
    }

    private static string BuildShellTemplate(string openUrl) => $$"""
    {
      "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
      "type": "AdaptiveCard",
      "version": "1.5",
      "verticalContentAlignment": "Top",
      "refresh": {
        "action": {
          "type": "Action.Execute",
          "verb": "refresh"
        }
      },
      "body": [
        {
          "type": "Image",
          "url": "${canvasLight}",
          "size": "Stretch",
          "spacing": "None",
          "altText": "${altText}",
          "selectAction": {
            "type": "Action.OpenUrl",
            "url": "{{openUrl}}"
          },
          "$when": "${$host.hostTheme != 'dark'}"
        },
        {
          "type": "Image",
          "url": "${canvasDark}",
          "size": "Stretch",
          "spacing": "None",
          "altText": "${altText}",
          "selectAction": {
            "type": "Action.OpenUrl",
            "url": "{{openUrl}}"
          },
          "$when": "${$host.hostTheme == 'dark'}"
        },
        {
          "type": "Image",
          "url": "${bannerLight}",
          "size": "Stretch",
          "spacing": "Small",
          "altText": "${bannerAltText}",
          "selectAction": {
            "type": "Action.Execute",
            "verb": "start_daemon"
          },
          "$when": "${hasStartBanner && $host.hostTheme != 'dark'}"
        },
        {
          "type": "Image",
          "url": "${bannerDark}",
          "size": "Stretch",
          "spacing": "Small",
          "altText": "${bannerAltText}",
          "selectAction": {
            "type": "Action.Execute",
            "verb": "start_daemon"
          },
          "$when": "${hasStartBanner && $host.hostTheme == 'dark'}"
        },
        {
          "type": "Image",
          "url": "${bannerLight}",
          "size": "Stretch",
          "spacing": "Small",
          "altText": "${bannerAltText}",
          "selectAction": {
            "type": "Action.Execute",
            "verb": "resume"
          },
          "$when": "${hasResumeBanner && $host.hostTheme != 'dark'}"
        },
        {
          "type": "Image",
          "url": "${bannerDark}",
          "size": "Stretch",
          "spacing": "Small",
          "altText": "${bannerAltText}",
          "selectAction": {
            "type": "Action.Execute",
            "verb": "resume"
          },
          "$when": "${hasResumeBanner && $host.hostTheme == 'dark'}"
        }
      ]
    }
    """;
}
