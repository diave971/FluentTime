using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Windows.Widgets;
using FluentTime.App.Interop;

namespace FluentTime.App.Widgets;

public sealed class WidgetCardAppItem
{
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("duration")] public string Duration { get; set; } = string.Empty;
    [JsonPropertyName("shareText")] public string ShareText { get; set; } = string.Empty;
    [JsonPropertyName("dotUrl")] public string DotUrl { get; set; } = string.Empty;
    [JsonPropertyName("barLightUrl")] public string BarLightUrl { get; set; } = string.Empty;
    [JsonPropertyName("barDarkUrl")] public string BarDarkUrl { get; set; } = string.Empty;
}

public sealed class WidgetCardTrendDay
{
    [JsonPropertyName("label")] public string Label { get; set; } = string.Empty;
    [JsonPropertyName("isToday")] public bool IsToday { get; set; }
}

public sealed class WidgetCardData
{
    [JsonPropertyName("appTitle")] public string AppTitle { get; set; } = "FluentTime";
    [JsonPropertyName("todayHeading")] public string TodayHeading { get; set; } = string.Empty;
    [JsonPropertyName("todayShortHeading")] public string TodayShortHeading { get; set; } = string.Empty;
    [JsonPropertyName("dateLabel")] public string DateLabel { get; set; } = string.Empty;
    [JsonPropertyName("statusShort")] public string StatusShort { get; set; } = string.Empty;
    [JsonPropertyName("statusMeta")] public string StatusMeta { get; set; } = string.Empty;
    [JsonPropertyName("screenDuration")] public string ScreenDuration { get; set; } = string.Empty;
    [JsonPropertyName("screenShortDuration")] public string ScreenShortDuration { get; set; } = string.Empty;
    [JsonPropertyName("hasDelta")] public bool HasDelta { get; set; }
    [JsonPropertyName("deltaText")] public string DeltaText { get; set; } = string.Empty;
    [JsonPropertyName("keysLabel")] public string KeysLabel { get; set; } = string.Empty;
    [JsonPropertyName("keysText")] public string KeysText { get; set; } = "0";
    [JsonPropertyName("clicksLabel")] public string ClicksLabel { get; set; } = string.Empty;
    [JsonPropertyName("clicksText")] public string ClicksText { get; set; } = "0";
    [JsonPropertyName("mouseLabel")] public string MouseLabel { get; set; } = string.Empty;
    [JsonPropertyName("mouseText")] public string MouseText { get; set; } = "0 m";
    [JsonPropertyName("inputCompactLine")] public string InputCompactLine { get; set; } = string.Empty;
    [JsonPropertyName("topAppsHeading")] public string TopAppsHeading { get; set; } = string.Empty;
    [JsonPropertyName("trendHeading")] public string TrendHeading { get; set; } = string.Empty;
    [JsonPropertyName("emptyTodayText")] public string EmptyTodayText { get; set; } = string.Empty;
    [JsonPropertyName("hasTopApps")] public bool HasTopApps { get; set; }
    [JsonPropertyName("top1Line")] public string Top1Line { get; set; } = string.Empty;
    [JsonPropertyName("topAppsMedium")] public List<WidgetCardAppItem> TopAppsMedium { get; set; } = [];
    [JsonPropertyName("topAppsLarge")] public List<WidgetCardAppItem> TopAppsLarge { get; set; } = [];
    [JsonPropertyName("trendChartLight")] public string TrendChartLight { get; set; } = string.Empty;
    [JsonPropertyName("trendChartDark")] public string TrendChartDark { get; set; } = string.Empty;
    [JsonPropertyName("hasTrend")] public bool HasTrend { get; set; }
    [JsonPropertyName("trendAltText")] public string TrendAltText { get; set; } = string.Empty;
    [JsonPropertyName("trendDays")] public List<WidgetCardTrendDay> TrendDays { get; set; } = [];
    [JsonPropertyName("refreshAction")] public string RefreshAction { get; set; } = string.Empty;
    [JsonPropertyName("pauseAction")] public string PauseAction { get; set; } = string.Empty;
    [JsonPropertyName("resumeAction")] public string ResumeAction { get; set; } = string.Empty;
    [JsonPropertyName("startDaemonAction")] public string StartDaemonAction { get; set; } = string.Empty;
    [JsonPropertyName("openAppAction")] public string OpenAppAction { get; set; } = string.Empty;
    [JsonPropertyName("canPause")] public bool CanPause { get; set; }
    [JsonPropertyName("canResume")] public bool CanResume { get; set; }
    [JsonPropertyName("canStartDaemon")] public bool CanStartDaemon { get; set; }
}

/// <summary>
/// 三尺寸（Small / Medium / Large）Adaptive Cards 1.5 模板与零反射数据构建器：
/// - 严格遵循 DESIGN.md Fluent 2 规范（浅/深色自动适配、中性环比、无吉祥物、无说教文案）
/// - 所有文案与统计值来自 Rust `widget.summary.get`，C# 侧不重复写业务统计或翻译
/// - JSON 序列化统一走 System.Text.Json Source Generator（AppJsonContext）
/// </summary>
internal static class WidgetCardBuilder
{

    public static string GetTemplate(WidgetSize size) => size switch
    {
        WidgetSize.Small => SmallTemplate,
        WidgetSize.Large => LargeTemplate,
        _ => MediumTemplate,
    };

    public static string BuildDataJson(WidgetSummaryDto summary)
    {
        var labels = summary.Labels;
        var daemon = summary.Daemon;

        var statusShort = !daemon.Running
            ? labels.StatusOfflineShort
            : daemon.Paused
                ? labels.StatusPausedShort
                : labels.StatusRecordingShort;

        var statusMeta = string.IsNullOrEmpty(summary.UpdatedAtLabel)
            ? statusShort
            : $"{statusShort} · {summary.UpdatedAtLabel}";

        var allApps = new List<WidgetCardAppItem>(summary.TopApps.Count);
        foreach (var app in summary.TopApps)
        {
            allApps.Add(new WidgetCardAppItem
            {
                Name = app.Name,
                Duration = app.ShortDurationText,
                ShareText = $"{app.SharePercent}%",
                DotUrl = WidgetPngCharts.GetColorDotDataUri(app.ColorIndex),
                BarLightUrl = WidgetPngCharts.CreateProgressBarDataUri(app.Share, app.ColorIndex, isDark: false),
                BarDarkUrl = WidgetPngCharts.CreateProgressBarDataUri(app.Share, app.ColorIndex, isDark: true),
            });
        }

        var mediumApps = allApps.Count <= 3 ? allApps : allApps.GetRange(0, 3);
        var top1Line = allApps.Count > 0
            ? $"{allApps[0].Name} · {allApps[0].Duration}"
            : labels.EmptyTodayText;

        var trendDays = new List<WidgetCardTrendDay>(summary.Trend7d.Count);
        var altParts = new List<string>(summary.Trend7d.Count);
        foreach (var day in summary.Trend7d)
        {
            trendDays.Add(new WidgetCardTrendDay
            {
                Label = day.Label,
                IsToday = day.IsToday,
            });
            altParts.Add($"{day.Label} {day.ShortDurationText}");
        }

        var data = new WidgetCardData
        {
            AppTitle = labels.AppTitle,
            TodayHeading = labels.TodayHeading,
            TodayShortHeading = labels.TodayShortHeading,
            DateLabel = summary.DateLabel,
            StatusShort = statusShort,
            StatusMeta = statusMeta,
            ScreenDuration = summary.ScreenDurationText,
            ScreenShortDuration = summary.ScreenShortDurationText,
            HasDelta = !string.IsNullOrWhiteSpace(summary.DeltaText),
            DeltaText = summary.DeltaText ?? string.Empty,
            KeysLabel = labels.KeysLabel,
            KeysText = summary.Input.KeysText,
            ClicksLabel = labels.ClicksLabel,
            ClicksText = summary.Input.ClicksText,
            MouseLabel = labels.MouseLabel,
            MouseText = summary.Input.MouseDistanceText,
            InputCompactLine = $"{labels.KeysLabel} {summary.Input.KeysText} · {labels.ClicksLabel} {summary.Input.ClicksText}",
            TopAppsHeading = labels.TopAppsHeading,
            TrendHeading = labels.TrendHeading,
            EmptyTodayText = labels.EmptyTodayText,
            HasTopApps = allApps.Count > 0,
            Top1Line = top1Line,
            TopAppsMedium = mediumApps,
            TopAppsLarge = allApps,
            TrendChartLight = WidgetPngCharts.CreateTrend7dDataUri(summary.Trend7d, isDark: false),
            TrendChartDark = WidgetPngCharts.CreateTrend7dDataUri(summary.Trend7d, isDark: true),
            HasTrend = trendDays.Count > 0,
            TrendAltText = altParts.Count > 0 ? $"{labels.TrendHeading}: {string.Join(", ", altParts)}" : labels.TrendHeading,
            TrendDays = trendDays,
            RefreshAction = labels.RefreshAction,
            PauseAction = labels.PauseAction,
            ResumeAction = labels.ResumeAction,
            StartDaemonAction = labels.StartDaemonAction,
            OpenAppAction = labels.OpenAppAction,
            CanPause = daemon.Running && !daemon.Paused,
            CanResume = daemon.Running && daemon.Paused,
            CanStartDaemon = !daemon.Running,
        };

        return JsonSerializer.Serialize(data, AppJsonContext.Default.WidgetCardData);
    }

    public static string BuildFallbackDataJson(string message)
    {
        var msg = string.IsNullOrWhiteSpace(message) ? "FluentTime" : message;
        var data = new WidgetCardData
        {
            AppTitle = "FluentTime",
            TodayHeading = "FluentTime",
            TodayShortHeading = "FluentTime",
            DateLabel = "FluentTime",
            StatusShort = "—",
            StatusMeta = "—",
            ScreenDuration = "—",
            ScreenShortDuration = "—",
            HasDelta = false,
            KeysLabel = "Keys",
            KeysText = "0",
            ClicksLabel = "Clicks",
            ClicksText = "0",
            MouseLabel = "Mouse",
            MouseText = "0 m",
            InputCompactLine = "—",
            TopAppsHeading = "Apps",
            TrendHeading = "7-day",
            EmptyTodayText = msg,
            Top1Line = msg,
            HasTrend = false,
            RefreshAction = "Refresh",
            OpenAppAction = "Open",
            CanStartDaemon = false,
            CanPause = false,
            CanResume = false,
        };
        return JsonSerializer.Serialize(data, AppJsonContext.Default.WidgetCardData);
    }

    // ── Small (300×146 epx)：一眼总览，点击打开 FluentTime 主页 ──
    private const string SmallTemplate = """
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
                  "text": "${dateLabel}",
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
                  "text": "${statusMeta}",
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
          "text": "${screenDuration}",
          "size": "ExtraLarge",
          "weight": "Bolder",
          "spacing": "Small",
          "maxLines": 1
        },
        {
          "type": "TextBlock",
          "text": "${deltaText}",
          "size": "Small",
          "isSubtle": true,
          "spacing": "None",
          "maxLines": 1,
          "$when": "${hasDelta}"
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
                  "text": "${top1Line}",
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
                  "text": "${inputCompactLine}",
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

    // ── Medium (300×304 epx)：今日时长 + 中性环比 + 键鼠计数 + Top 3 应用 + 快捷交互 ──
    private const string MediumTemplate = """
    {
      "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
      "type": "AdaptiveCard",
      "version": "1.5",
      "body": [
        {
          "type": "ColumnSet",
          "selectAction": {
            "type": "Action.OpenUrl",
            "url": "fluenttime://open/home"
          },
          "columns": [
            {
              "type": "Column",
              "width": "stretch",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${dateLabel}",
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
                  "text": "${statusMeta}",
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
          "spacing": "Small",
          "selectAction": {
            "type": "Action.OpenUrl",
            "url": "fluenttime://open/home"
          },
          "items": [
            {
              "type": "TextBlock",
              "text": "${screenDuration}",
              "size": "ExtraLarge",
              "weight": "Bolder",
              "maxLines": 1
            },
            {
              "type": "TextBlock",
              "text": "${deltaText}",
              "size": "Small",
              "isSubtle": true,
              "spacing": "None",
              "maxLines": 1,
              "$when": "${hasDelta}"
            }
          ]
        },
        {
          "type": "Container",
          "style": "emphasis",
          "spacing": "Small",
          "selectAction": {
            "type": "Action.OpenUrl",
            "url": "fluenttime://open/keyboard"
          },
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
          "type": "Container",
          "spacing": "Small",
          "selectAction": {
            "type": "Action.OpenUrl",
            "url": "fluenttime://open/screen"
          },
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
              "$data": "${topAppsMedium}",
              "$when": "${hasTopApps}",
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
                      "type": "Image",
                      "url": "${barLightUrl}",
                      "width": "52px",
                      "height": "6px",
                      "altText": "${shareText}",
                      "$when": "${$host.hostTheme != 'dark'}"
                    },
                    {
                      "type": "Image",
                      "url": "${barDarkUrl}",
                      "width": "52px",
                      "height": "6px",
                      "altText": "${shareText}",
                      "$when": "${$host.hostTheme == 'dark'}"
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

    // ── Large (300×462 epx)：今日时长 + 中性环比 + 键鼠计数 + Top 5 应用 + 近 7 日趋势 + 快捷交互 ──
    private const string LargeTemplate = """
    {
      "$schema": "http://adaptivecards.io/schemas/adaptive-card.json",
      "type": "AdaptiveCard",
      "version": "1.5",
      "body": [
        {
          "type": "ColumnSet",
          "selectAction": {
            "type": "Action.OpenUrl",
            "url": "fluenttime://open/home"
          },
          "columns": [
            {
              "type": "Column",
              "width": "stretch",
              "items": [
                {
                  "type": "TextBlock",
                  "text": "${dateLabel}",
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
                  "text": "${statusMeta}",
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
          "spacing": "Small",
          "selectAction": {
            "type": "Action.OpenUrl",
            "url": "fluenttime://open/home"
          },
          "items": [
            {
              "type": "TextBlock",
              "text": "${screenDuration}",
              "size": "ExtraLarge",
              "weight": "Bolder",
              "maxLines": 1
            },
            {
              "type": "TextBlock",
              "text": "${deltaText}",
              "size": "Small",
              "isSubtle": true,
              "spacing": "None",
              "maxLines": 1,
              "$when": "${hasDelta}"
            }
          ]
        },
        {
          "type": "Container",
          "style": "emphasis",
          "spacing": "Small",
          "selectAction": {
            "type": "Action.OpenUrl",
            "url": "fluenttime://open/keyboard"
          },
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
          "type": "Container",
          "spacing": "Small",
          "selectAction": {
            "type": "Action.OpenUrl",
            "url": "fluenttime://open/screen"
          },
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
              "$data": "${topAppsLarge}",
              "$when": "${hasTopApps}",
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
                      "type": "Image",
                      "url": "${barLightUrl}",
                      "width": "56px",
                      "height": "6px",
                      "altText": "${shareText}",
                      "$when": "${$host.hostTheme != 'dark'}"
                    },
                    {
                      "type": "Image",
                      "url": "${barDarkUrl}",
                      "width": "56px",
                      "height": "6px",
                      "altText": "${shareText}",
                      "$when": "${$host.hostTheme == 'dark'}"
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
        },
        {
          "type": "Container",
          "spacing": "Small",
          "separator": true,
          "selectAction": {
            "type": "Action.OpenUrl",
            "url": "fluenttime://open/screen"
          },
          "items": [
            {
              "type": "TextBlock",
              "text": "${trendHeading}",
              "size": "Small",
              "weight": "Bolder",
              "isSubtle": true,
              "maxLines": 1
            },
            {
              "type": "Image",
              "url": "${trendChartLight}",
              "altText": "${trendAltText}",
              "spacing": "Small",
              "horizontalAlignment": "Center",
              "$when": "${hasTrend && $host.hostTheme != 'dark'}"
            },
            {
              "type": "Image",
              "url": "${trendChartDark}",
              "altText": "${trendAltText}",
              "spacing": "Small",
              "horizontalAlignment": "Center",
              "$when": "${hasTrend && $host.hostTheme == 'dark'}"
            },
            {
              "type": "ColumnSet",
              "spacing": "None",
              "columns": [
                {
                  "type": "Column",
                  "width": 1,
                  "$data": "${trendDays}",
                  "items": [
                    {
                      "type": "TextBlock",
                      "text": "${label}",
                      "size": "Small",
                      "horizontalAlignment": "Center",
                      "isSubtle": true,
                      "maxLines": 1,
                      "$when": "${!isToday}"
                    },
                    {
                      "type": "TextBlock",
                      "text": "${label}",
                      "size": "Small",
                      "weight": "Bolder",
                      "color": "Accent",
                      "horizontalAlignment": "Center",
                      "maxLines": 1,
                      "$when": "${isToday}"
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
