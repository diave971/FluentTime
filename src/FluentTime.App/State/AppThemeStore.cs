using System;
using Microsoft.UI.Xaml;

namespace FluentTime.App.State;

/// <summary>
/// 应用主题全局状态（严格遵循 Windows 11 系统强调色，仅管理 Light / Dark / System 切换）。
/// </summary>
internal static class AppThemeStore
{
    private static string _themeMode = "system";

    public static event Action<string>? ThemeModeChanged;

    public static string ThemeMode => _themeMode;

    public static ElementTheme RequestedTheme => _themeMode switch
    {
        "light" => ElementTheme.Light,
        "dark" => ElementTheme.Dark,
        _ => ElementTheme.Default
    };

    public static bool IsEffectiveDark
    {
        get
        {
            if (_themeMode == "dark") return true;
            if (_themeMode == "light") return false;
            try
            {
                return Application.Current?.RequestedTheme == ApplicationTheme.Dark;
            }
            catch
            {
                return false;
            }
        }
    }

    public static void SetThemeMode(string? mode)
    {
        var normalized = mode?.Trim().ToLowerInvariant() switch
        {
            "light" => "light",
            "dark" => "dark",
            _ => "system"
        };
        if (string.Equals(_themeMode, normalized, StringComparison.Ordinal))
        {
            return;
        }

        _themeMode = normalized;
        ThemeModeChanged?.Invoke(normalized);
    }
}
