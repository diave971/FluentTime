using System.Collections.Frozen;
using System.Globalization;

namespace FluentTime.App.Localization;

/// <summary>
/// 零反射、Native AOT 安全的 6 语言静态查表本地化入口。
/// 以规范简体中文文案为 Key，zh-CN 零开销直出，其余 5 种语言 O(1) 查表。
/// </summary>
internal static class L10n
{
    public static AppLocale Locale => AppLanguageStore.CurrentLocale;

    public static string T(string zhCn)
    {
        var locale = AppLanguageStore.CurrentLocale;
        if (locale == AppLocale.ZhCn || string.IsNullOrEmpty(zhCn))
        {
            return zhCn;
        }

        var map = GetMap(locale);
        return map.TryGetValue(zhCn, out var translated) ? translated : zhCn;
    }

    public static string F(string zhCnFormat, params object?[] args)
    {
        var template = T(zhCnFormat);
        try
        {
            return string.Format(CultureInfo.InvariantCulture, template, args);
        }
        catch
        {
            return string.Format(CultureInfo.InvariantCulture, zhCnFormat, args);
        }
    }

    public static string Category(string canonicalCategory) => canonicalCategory switch
    {
        "开发" => T("开发"),
        "浏览" => T("浏览"),
        "沟通" => T("沟通"),
        "效率" => T("效率"),
        "媒体" => T("媒体"),
        "设计" => T("设计"),
        "游戏" => T("游戏"),
        "系统" => T("系统"),
        "其他" => T("其他"),
        _ => canonicalCategory,
    };

    private static FrozenDictionary<string, string> GetMap(AppLocale locale) => locale switch
    {
        AppLocale.ZhTw => StringsZhTw.Map,
        AppLocale.EnUs => StringsEnUs.Map,
        AppLocale.JaJp => StringsJaJp.Map,
        AppLocale.KoKr => StringsKoKr.Map,
        AppLocale.RuRu => StringsRuRu.Map,
        _ => StringsEnUs.Map,
    };
}
