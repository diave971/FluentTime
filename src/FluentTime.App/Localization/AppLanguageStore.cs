using System;
using System.Globalization;

namespace FluentTime.App.Localization;

internal enum AppLocale
{
    ZhCn,
    ZhTw,
    EnUs,
    JaJp,
    KoKr,
    RuRu,
}

/// <summary>
/// 应用界面语言全局状态（零反射，Native AOT 安全，支持跟随系统与 6 种语言即时切换）。
/// </summary>
internal static class AppLanguageStore
{
    private static string _languageMode = "system";
    private static AppLocale _currentLocale = ResolveLocale("system");

    public static event Action<string>? LanguageChanged;

    public static string LanguageMode => _languageMode;

    public static AppLocale CurrentLocale => _currentLocale;

    public static string NormalizeLanguageMode(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode)) return "system";
        return mode.Trim().ToLowerInvariant() switch
        {
            "zh-cn" or "zh-hans" or "zh-sg" or "zh" => "zh-CN",
            "zh-tw" or "zh-hant" or "zh-hk" or "zh-mo" => "zh-TW",
            "en-us" or "en" => "en-US",
            "ja-jp" or "ja" => "ja-JP",
            "ko-kr" or "ko" => "ko-KR",
            "ru-ru" or "ru" => "ru-RU",
            _ => "system",
        };
    }

    public static AppLocale ResolveLocale(string? mode)
    {
        var normalized = NormalizeLanguageMode(mode);
        if (normalized != "system")
        {
            return FromTag(normalized);
        }

        var envOverride = Environment.GetEnvironmentVariable("FLUENTTIME_LANG");
        if (!string.IsNullOrWhiteSpace(envOverride))
        {
            return FromTag(envOverride.Trim());
        }

        try
        {
            return FromTag(CultureInfo.CurrentUICulture.Name);
        }
        catch
        {
            return AppLocale.EnUs;
        }
    }

    public static AppLocale FromTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return AppLocale.EnUs;
        var lower = tag.Trim().Replace('_', '-').ToLowerInvariant();
        if (lower.StartsWith("zh-hant", StringComparison.Ordinal)
            || lower.StartsWith("zh-tw", StringComparison.Ordinal)
            || lower.StartsWith("zh-hk", StringComparison.Ordinal)
            || lower.StartsWith("zh-mo", StringComparison.Ordinal))
        {
            return AppLocale.ZhTw;
        }
        if (lower == "zh" || lower.StartsWith("zh-", StringComparison.Ordinal))
        {
            return AppLocale.ZhCn;
        }
        if (lower == "ja" || lower.StartsWith("ja-", StringComparison.Ordinal))
        {
            return AppLocale.JaJp;
        }
        if (lower == "ko" || lower.StartsWith("ko-", StringComparison.Ordinal))
        {
            return AppLocale.KoKr;
        }
        if (lower == "ru" || lower.StartsWith("ru-", StringComparison.Ordinal))
        {
            return AppLocale.RuRu;
        }
        return AppLocale.EnUs;
    }

    public static void SetLanguageMode(string? mode)
    {
        var normalized = NormalizeLanguageMode(mode);
        var resolved = ResolveLocale(normalized);
        if (string.Equals(_languageMode, normalized, StringComparison.Ordinal)
            && _currentLocale == resolved)
        {
            return;
        }

        _languageMode = normalized;
        _currentLocale = resolved;
        LanguageChanged?.Invoke(normalized);
    }
}
