using System;
using System.Threading;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using Windows.UI;
using FluentTime.App.Platform;
using FluentTime.App.Styling;

namespace FluentTime.App.State;

/// <summary>
/// 应用外观全局状态（统一管理应用主题、窗口背景材质与主题强调色，支持自动跟随系统与手动热切换）。
/// </summary>
internal static class AppThemeStore
{
    public const string AccentModeSystem = "system";
    public const string AccentModeManual = "manual";

    private static readonly Lock SyncLock = new();
    private static string _themeMode = "system";
    private static string _backdropMode = BackdropPolicy.ModeMica;
    private static string _accentMode = AccentModeSystem;
    private static string? _accentColorHex;
    private static AccentColorRamp _systemRamp = AccentPalette.CaptureSystemRamp();
    private static int _appearanceRevision;
    private static int _accentRevision;

    public static event Action<string>? ThemeModeChanged;
    public static event Action<int>? AppearanceChanged;
    public static event Action<int>? AccentChanged;

    public static string ThemeMode => Volatile.Read(ref _themeMode);
    public static string BackdropMode => Volatile.Read(ref _backdropMode);
    public static string AccentMode => Volatile.Read(ref _accentMode);
    public static string? AccentColorHex => Volatile.Read(ref _accentColorHex);
    public static int AppearanceRevision => Volatile.Read(ref _appearanceRevision);
    public static int AccentRevision => Volatile.Read(ref _accentRevision);

    public static BackdropKind ResolvedBackdropKind => BackdropPolicy.ResolveMode(BackdropMode);

    public static bool IsManualAccent
    {
        get
        {
            lock (SyncLock)
            {
                return string.Equals(_accentMode, AccentModeManual, StringComparison.Ordinal)
                    && AccentPalette.TryParseHex(_accentColorHex, out _);
            }
        }
    }

    public static AccentColorRamp SystemAccentRamp
    {
        get
        {
            lock (SyncLock)
            {
                return _systemRamp;
            }
        }
    }

    public static AccentColorRamp EffectiveAccentRamp
    {
        get
        {
            lock (SyncLock)
            {
                if (string.Equals(_accentMode, AccentModeManual, StringComparison.Ordinal)
                    && AccentPalette.TryParseHex(_accentColorHex, out var custom))
                {
                    return AccentPalette.ComputeRamp(custom);
                }

                return _systemRamp;
            }
        }
    }

    public static Color GetEffectiveAccentColor(bool isDark)
    {
        var ramp = EffectiveAccentRamp;
        return isDark ? ramp.Light2 : ramp.Dark1;
    }

    public static string EffectiveBaseHex => AccentPalette.ToHex(EffectiveAccentRamp.Base);

    public static ElementTheme RequestedTheme => ThemeMode switch
    {
        "light" => ElementTheme.Light,
        "dark" => ElementTheme.Dark,
        _ => ElementTheme.Default
    };

    public static bool IsEffectiveDark
    {
        get
        {
            var mode = ThemeMode;
            if (mode == "dark") return true;
            if (mode == "light") return false;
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

    public static string NormalizeThemeMode(string? mode) =>
        mode?.Trim().ToLowerInvariant() switch
        {
            "light" => "light",
            "dark" => "dark",
            _ => "system"
        };

    public static string NormalizeAccentMode(string? mode) =>
        mode?.Trim().ToLowerInvariant() switch
        {
            "manual" or "custom" => AccentModeManual,
            _ => AccentModeSystem
        };

    public static void SetThemeMode(string? mode)
    {
        var normalized = NormalizeThemeMode(mode);
        int rev;
        lock (SyncLock)
        {
            if (string.Equals(_themeMode, normalized, StringComparison.Ordinal))
            {
                return;
            }
            _themeMode = normalized;
            rev = ++_appearanceRevision;
        }

        ThemeModeChanged?.Invoke(normalized);
        AppearanceChanged?.Invoke(rev);
    }

    public static void SetBackdropMode(string? mode)
    {
        var normalized = BackdropPolicy.NormalizeMode(mode);
        int rev;
        lock (SyncLock)
        {
            if (string.Equals(_backdropMode, normalized, StringComparison.Ordinal))
            {
                return;
            }
            _backdropMode = normalized;
            rev = ++_appearanceRevision;
        }

        AppearanceChanged?.Invoke(rev);
    }

    public static void SetAccent(string? mode, string? colorHex)
    {
        var normMode = NormalizeAccentMode(mode);
        var normHex = AccentPalette.NormalizeHex(colorHex);
        int appRev;
        int accRev;
        lock (SyncLock)
        {
            var effectiveHex = normHex ?? _accentColorHex;
            if (string.Equals(_accentMode, normMode, StringComparison.Ordinal)
                && string.Equals(_accentColorHex, effectiveHex, StringComparison.Ordinal))
            {
                return;
            }

            _accentMode = normMode;
            _accentColorHex = effectiveHex;
            appRev = ++_appearanceRevision;
            accRev = ++_accentRevision;
        }

        AccentChanged?.Invoke(accRev);
        AppearanceChanged?.Invoke(appRev);
    }

    public static void ApplySnapshot(string? theme, string? backdrop, string? accentMode, string? accentColorHex)
    {
        var normTheme = NormalizeThemeMode(theme);
        var normBackdrop = BackdropPolicy.NormalizeMode(backdrop);
        var normAccentMode = NormalizeAccentMode(accentMode);
        var normAccentHex = AccentPalette.NormalizeHex(accentColorHex);

        bool themeChanged;
        bool accentChanged;
        int appRev = 0;
        int accRev = 0;

        lock (SyncLock)
        {
            themeChanged = !string.Equals(_themeMode, normTheme, StringComparison.Ordinal);
            var backdropChanged = !string.Equals(_backdropMode, normBackdrop, StringComparison.Ordinal);
            var nextHex = normAccentHex ?? _accentColorHex;
            accentChanged = !string.Equals(_accentMode, normAccentMode, StringComparison.Ordinal)
                || !string.Equals(_accentColorHex, nextHex, StringComparison.Ordinal);

            if (!themeChanged && !backdropChanged && !accentChanged)
            {
                return;
            }

            _themeMode = normTheme;
            _backdropMode = normBackdrop;
            _accentMode = normAccentMode;
            _accentColorHex = nextHex;
            appRev = ++_appearanceRevision;
            if (accentChanged)
            {
                accRev = ++_accentRevision;
            }
        }

        if (themeChanged)
        {
            ThemeModeChanged?.Invoke(normTheme);
        }
        if (accentChanged)
        {
            AccentChanged?.Invoke(accRev);
        }
        AppearanceChanged?.Invoke(appRev);
    }

    public static void RefreshSystemAccent(AccentColorRamp latestSystemRamp)
    {
        bool shouldNotify;
        int appRev = 0;
        int accRev = 0;

        lock (SyncLock)
        {
            var changed = !_systemRamp.Equals(latestSystemRamp);
            _systemRamp = latestSystemRamp;
            shouldNotify = changed && string.Equals(_accentMode, AccentModeSystem, StringComparison.Ordinal);
            if (shouldNotify)
            {
                appRev = ++_appearanceRevision;
                accRev = ++_accentRevision;
            }
        }

        if (shouldNotify)
        {
            AccentChanged?.Invoke(accRev);
            AppearanceChanged?.Invoke(appRev);
        }
    }
}
