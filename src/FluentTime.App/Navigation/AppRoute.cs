using System;
using FluentTime.App.Localization;

namespace FluentTime.App.Navigation;

/// <summary>
/// 应用统一强类型路由（支持真后退/前进历史栈、鼠标侧键、面包屑回溯与搜索锚点定位）。
/// </summary>
internal abstract record AppRoute
{
    public sealed record Home : AppRoute;

    public sealed record Screen(
        string Mode = "day",
        string? Anchor = null,
        string? SearchQuery = null,
        bool GroupByCategory = false) : AppRoute;

    public sealed record AppDetail(
        long AppId,
        string Mode = "day",
        string? Anchor = null,
        string SourceLabel = "屏幕使用") : AppRoute;

    public sealed record Keyboard(
        string Mode = "day",
        string? Anchor = null) : AppRoute;

    public sealed record Reports(
        string Kind = "week",
        string? Anchor = null) : AppRoute;

    public sealed record Achievements : AppRoute;

    public sealed record Notifications(
        string? TargetSection = null,
        int HighlightNonce = 0) : AppRoute;

    public sealed record Settings(
        string? TargetSection = null,
        int HighlightNonce = 0) : AppRoute;

    public string ResolveNavTag() => this switch
    {
        Screen => "screen",
        AppDetail detail => detail.SourceLabel switch
        {
            "主页" => "home",
            "键盘与鼠标" => "keyboard",
            "周期报告" => "reports",
            "里程碑" => "achievements",
            "提醒与通知" => "notifications",
            "设置" => "settings",
            _ => "screen"
        },
        Keyboard => "keyboard",
        Reports => "reports",
        Achievements => "achievements",
        Notifications => "notifications",
        Settings => "settings",
        _ => "home"
    };

    public string DisplayTitle => this switch
    {
        Screen => L10n.T("屏幕使用"),
        AppDetail => L10n.T("应用详情"),
        Keyboard => L10n.T("键盘与鼠标"),
        Reports => L10n.T("周期报告"),
        Achievements => L10n.T("里程碑"),
        Notifications => L10n.T("提醒与通知"),
        Settings => L10n.T("设置"),
        _ => L10n.T("主页")
    };

    public static AppRoute FromNavTag(string? tag) => tag switch
    {
        "screen" => new Screen(),
        "keyboard" => new Keyboard(),
        "reports" => new Reports(),
        "achievements" or "milestones" => new Achievements(),
        "notifications" => new Notifications(),
        "settings" => new Settings(),
        _ => new Home()
    };

    public bool IsTopLevel => this is not AppDetail;

    public static bool IsSameTopLevel(AppRoute a, AppRoute b) =>
        string.Equals(a.ResolveNavTag(), b.ResolveNavTag(), StringComparison.Ordinal)
        && a.GetType() == b.GetType();
}
