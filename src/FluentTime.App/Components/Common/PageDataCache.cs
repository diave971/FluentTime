using System;
using System.Collections.Generic;
using System.Threading;
using FluentTime.App.Interop;

namespace FluentTime.App.Components.Common;

internal readonly record struct AppPreviewMeta(
    string Name,
    string ExeName,
    string? IconPath,
    string Category,
    int ColorIndex);

/// <summary>
/// 轻量级内存 SWR（Stale-While-Revalidate）快照缓存：
/// 跨页面切换时首帧直接携带最近一次成功读取的 DTO 渲染，避免空壳高度坍塌与异步闪断。
/// 全内存零反射，100% 兼容 .NET 10 Native AOT。
/// </summary>
internal static class PageDataCache
{
    public const long DefaultFreshWindowMs = 5_000;

    private const int MaxDictEntries = 16;

    private readonly record struct TimedEntry<T>(T Data, long SavedTick);

    private static readonly Lock SyncRoot = new();

    private static TimedEntry<HomeSummaryDto>? _homeSummary;
    private static readonly Dictionary<(string Mode, string Anchor), TimedEntry<ScreenPeriodDto>> ScreenPeriods = new();
    private static readonly Dictionary<(string Mode, string Anchor), TimedEntry<KeyboardPeriodDto>> KeyboardPeriods = new();
    private static readonly Dictionary<(string Kind, string Anchor), TimedEntry<ReportOverviewDto>> Reports = new();
    private static readonly Dictionary<(long AppId, string Mode, string Anchor), AppDetailDto> AppDetails = new();
    private static TimedEntry<AchievementsOverviewDto>? _achievements;
    private static TimedEntry<NotificationsOverviewDto>? _notifications;
    private static TimedEntry<SettingsDto>? _settings;

    private static bool IsWithinWindow(long savedTick, long freshWindowMs) =>
        freshWindowMs > 0 && Environment.TickCount64 - savedTick <= freshWindowMs;

    public static HomeSummaryDto? GetHomeSummary() =>
        GetHomeSummary(out _);

    public static HomeSummaryDto? GetHomeSummary(out bool isFresh, long freshWindowMs = DefaultFreshWindowMs)
    {
        lock (SyncRoot)
        {
            if (_homeSummary is { } entry)
            {
                isFresh = IsWithinWindow(entry.SavedTick, freshWindowMs);
                return entry.Data;
            }
            isFresh = false;
            return null;
        }
    }

    public static void SetHomeSummary(HomeSummaryDto? value)
    {
        lock (SyncRoot)
        {
            _homeSummary = value is null ? null : new TimedEntry<HomeSummaryDto>(value, Environment.TickCount64);
        }
    }

    public static ScreenPeriodDto? TryGetScreenPeriod(string mode, string? anchor) =>
        TryGetScreenPeriod(mode, anchor, out _);

    public static ScreenPeriodDto? TryGetScreenPeriod(string mode, string? anchor, out bool isFresh, long freshWindowMs = DefaultFreshWindowMs)
    {
        var key = (NormalizeMode(mode), NormalizeAnchor(anchor));
        lock (SyncRoot)
        {
            if (ScreenPeriods.TryGetValue(key, out var entry))
            {
                isFresh = IsWithinWindow(entry.SavedTick, freshWindowMs);
                return entry.Data;
            }
            isFresh = false;
            return null;
        }
    }

    public static void SetScreenPeriod(string mode, string? anchor, ScreenPeriodDto value)
    {
        var key = (NormalizeMode(mode), NormalizeAnchor(anchor));
        lock (SyncRoot)
        {
            if (ScreenPeriods.Count >= MaxDictEntries && !ScreenPeriods.ContainsKey(key))
            {
                ScreenPeriods.Clear();
            }
            ScreenPeriods[key] = new TimedEntry<ScreenPeriodDto>(value, Environment.TickCount64);
        }
    }

    public static KeyboardPeriodDto? TryGetKeyboardPeriod(string mode, string? anchor) =>
        TryGetKeyboardPeriod(mode, anchor, out _);

    public static KeyboardPeriodDto? TryGetKeyboardPeriod(string mode, string? anchor, out bool isFresh, long freshWindowMs = DefaultFreshWindowMs)
    {
        var key = (NormalizeMode(mode), NormalizeAnchor(anchor));
        lock (SyncRoot)
        {
            if (KeyboardPeriods.TryGetValue(key, out var entry))
            {
                isFresh = IsWithinWindow(entry.SavedTick, freshWindowMs);
                return entry.Data;
            }
            isFresh = false;
            return null;
        }
    }

    public static void SetKeyboardPeriod(string mode, string? anchor, KeyboardPeriodDto value)
    {
        var key = (NormalizeMode(mode), NormalizeAnchor(anchor));
        lock (SyncRoot)
        {
            if (KeyboardPeriods.Count >= MaxDictEntries && !KeyboardPeriods.ContainsKey(key))
            {
                KeyboardPeriods.Clear();
            }
            KeyboardPeriods[key] = new TimedEntry<KeyboardPeriodDto>(value, Environment.TickCount64);
        }
    }

    public static ReportOverviewDto? TryGetReport(string kind, string? anchor) =>
        TryGetReport(kind, anchor, out _);

    public static ReportOverviewDto? TryGetReport(string kind, string? anchor, out bool isFresh, long freshWindowMs = DefaultFreshWindowMs)
    {
        var key = (NormalizeReportKind(kind), NormalizeAnchor(anchor));
        lock (SyncRoot)
        {
            if (Reports.TryGetValue(key, out var entry))
            {
                isFresh = IsWithinWindow(entry.SavedTick, freshWindowMs);
                return entry.Data;
            }
            isFresh = false;
            return null;
        }
    }

    public static void SetReport(string kind, string? anchor, ReportOverviewDto value)
    {
        var key = (NormalizeReportKind(kind), NormalizeAnchor(anchor));
        lock (SyncRoot)
        {
            if (Reports.Count >= MaxDictEntries && !Reports.ContainsKey(key))
            {
                Reports.Clear();
            }
            Reports[key] = new TimedEntry<ReportOverviewDto>(value, Environment.TickCount64);
        }
    }

    public static AppDetailDto? TryGetAppDetail(long appId, string mode, string? anchor)
    {
        var key = (appId, NormalizeMode(mode), NormalizeAnchor(anchor));
        lock (SyncRoot)
        {
            return AppDetails.TryGetValue(key, out var dto) ? dto : null;
        }
    }

    public static void SetAppDetail(long appId, string mode, string? anchor, AppDetailDto value)
    {
        var key = (appId, NormalizeMode(mode), NormalizeAnchor(anchor));
        lock (SyncRoot)
        {
            if (AppDetails.Count >= MaxDictEntries && !AppDetails.ContainsKey(key))
            {
                AppDetails.Clear();
            }
            AppDetails[key] = value;
        }
    }

    public static AchievementsOverviewDto? GetAchievements() =>
        GetAchievements(out _);

    public static AchievementsOverviewDto? GetAchievements(out bool isFresh, long freshWindowMs = DefaultFreshWindowMs)
    {
        lock (SyncRoot)
        {
            if (_achievements is { } entry)
            {
                isFresh = IsWithinWindow(entry.SavedTick, freshWindowMs);
                return entry.Data;
            }
            isFresh = false;
            return null;
        }
    }

    public static void SetAchievements(AchievementsOverviewDto? value)
    {
        lock (SyncRoot)
        {
            _achievements = value is null ? null : new TimedEntry<AchievementsOverviewDto>(value, Environment.TickCount64);
        }
    }

    public static void ClearAchievementCelebrations()
    {
        lock (SyncRoot)
        {
            if (_achievements is { Data.PendingCelebrations.Count: > 0 } entry)
            {
                var current = entry.Data;
                _achievements = new TimedEntry<AchievementsOverviewDto>(
                    new AchievementsOverviewDto
                    {
                        TotalCount = current.TotalCount,
                        UnlockedCount = current.UnlockedCount,
                        HiddenTotal = current.HiddenTotal,
                        HiddenUnlocked = current.HiddenUnlocked,
                        DaysRecorded = current.DaysRecorded,
                        Items = current.Items,
                        PendingCelebrations = []
                    },
                    entry.SavedTick);
            }
        }
    }

    public static NotificationsOverviewDto? GetNotifications() =>
        GetNotifications(out _);

    public static NotificationsOverviewDto? GetNotifications(out bool isFresh, long freshWindowMs = DefaultFreshWindowMs)
    {
        lock (SyncRoot)
        {
            if (_notifications is { } entry)
            {
                isFresh = IsWithinWindow(entry.SavedTick, freshWindowMs);
                return entry.Data;
            }
            isFresh = false;
            return null;
        }
    }

    public static void SetNotifications(NotificationsOverviewDto? value)
    {
        lock (SyncRoot)
        {
            _notifications = value is null ? null : new TimedEntry<NotificationsOverviewDto>(value, Environment.TickCount64);
        }
    }

    public static SettingsDto? GetSettings() =>
        GetSettings(out _);

    public static SettingsDto? GetSettings(out bool isFresh, long freshWindowMs = DefaultFreshWindowMs)
    {
        lock (SyncRoot)
        {
            if (_settings is { } entry)
            {
                isFresh = IsWithinWindow(entry.SavedTick, freshWindowMs);
                return entry.Data;
            }
            isFresh = false;
            return null;
        }
    }

    public static void SetSettings(SettingsDto? value)
    {
        lock (SyncRoot)
        {
            _settings = value is null ? null : new TimedEntry<SettingsDto>(value, Environment.TickCount64);
        }
    }

    public static AppPreviewMeta? TryGetAppPreview(long appId)
    {
        lock (SyncRoot)
        {
            foreach (var detail in AppDetails.Values)
            {
                if (detail.AppId == appId)
                {
                    return new AppPreviewMeta(
                        detail.Name,
                        detail.ExeName,
                        detail.IconPath,
                        detail.Category,
                        detail.ColorIndex);
                }
            }

            if (_homeSummary is { Data: { } home })
            {
                foreach (var app in home.TopApps)
                {
                    if (app.AppId == appId)
                    {
                        return new AppPreviewMeta(
                            app.Name,
                            app.ExeName,
                            app.IconPath,
                            app.Category,
                            app.ColorIndex);
                    }
                }
            }

            foreach (var entry in ScreenPeriods.Values)
            {
                foreach (var app in entry.Data.Apps)
                {
                    if (app.AppId == appId)
                    {
                        return new AppPreviewMeta(
                            app.Name,
                            app.ExeName,
                            app.IconPath,
                            app.Category,
                            app.ColorIndex);
                    }
                }
            }

            foreach (var entry in KeyboardPeriods.Values)
            {
                foreach (var app in entry.Data.AppInputs)
                {
                    if (app.AppId == appId)
                    {
                        return new AppPreviewMeta(
                            app.Name,
                            app.ExeName,
                            app.IconPath,
                            app.Category,
                            app.ColorIndex);
                    }
                }
            }

            if (_settings is { Data: { } settings })
            {
                foreach (var app in settings.KnownApps)
                {
                    if (app.AppId == appId)
                    {
                        return new AppPreviewMeta(
                            app.Name,
                            app.ExeName,
                            app.IconPath,
                            app.Category,
                            KnownAppColorIndex(app.AppId));
                    }
                }
            }

            if (_notifications is { Data: { } notifications })
            {
                foreach (var app in notifications.KnownApps)
                {
                    if (app.AppId == appId)
                    {
                        return new AppPreviewMeta(
                            app.Name,
                            app.ExeName,
                            app.IconPath,
                            app.Category,
                            KnownAppColorIndex(app.AppId));
                    }
                }
            }

            return null;
        }
    }

    public static void ClearAll()
    {
        lock (SyncRoot)
        {
            _homeSummary = null;
            ScreenPeriods.Clear();
            KeyboardPeriods.Clear();
            Reports.Clear();
            AppDetails.Clear();
            _achievements = null;
            _notifications = null;
            _settings = null;
        }
    }

    private static int KnownAppColorIndex(long appId) =>
        (int)((appId % 8 + 8) % 8);

    private static string NormalizeAnchor(string? anchor) =>
        anchor?.Trim() ?? string.Empty;

    private static string NormalizeMode(string? mode) =>
        mode?.Trim().ToLowerInvariant() switch
        {
            "week" => "week",
            "month" => "month",
            _ => "day"
        };

    private static string NormalizeReportKind(string? kind) =>
        kind?.Trim().ToLowerInvariant() switch
        {
            "month" => "month",
            "year" => "year",
            _ => "week"
        };
}
