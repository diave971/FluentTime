using System;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;

namespace FluentTime.App.Platform;

/// <summary>
/// 窗口背景材质策略：支持 Mica / Mica Alt / Acrylic / Acrylic Thin / 无材质，并在低版本系统平滑降级。
/// </summary>
internal static class BackdropPolicy
{
    public const string ModeMica = "mica";
    public const string ModeMicaAlt = "mica_alt";
    public const string ModeAcrylic = "acrylic";
    public const string ModeAcrylicThin = "acrylic_thin";
    public const string ModeNone = "none";

    public static readonly string[] AllModes =
    [
        ModeMica,
        ModeMicaAlt,
        ModeAcrylic,
        ModeAcrylicThin,
        ModeNone,
    ];

    public static readonly string[] AllLabels =
    [
        "Mica",
        "Mica Alt",
        "Acrylic",
        "Acrylic Thin",
        "无材质",
    ];

    public static bool IsMicaSupported
    {
        get
        {
            try { return MicaController.IsSupported(); }
            catch { return false; }
        }
    }

    public static bool IsDesktopAcrylicSupported
    {
        get
        {
            try { return DesktopAcrylicController.IsSupported(); }
            catch { return false; }
        }
    }

    public static string NormalizeMode(string? mode) =>
        mode?.Trim().ToLowerInvariant() switch
        {
            "mica_alt" or "micaalt" or "mica-alt" => ModeMicaAlt,
            "acrylic" or "desktop_acrylic" or "desktopacrylic" or "desktop-acrylic" => ModeAcrylic,
            "acrylic_thin" or "acrylicthin" or "acrylic-thin" => ModeAcrylicThin,
            "none" or "solid" => ModeNone,
            _ => ModeMica
        };

    public static BackdropKind ParseKind(string? mode) =>
        NormalizeMode(mode) switch
        {
            ModeMicaAlt => BackdropKind.MicaAlt,
            ModeAcrylic => BackdropKind.DesktopAcrylic,
            ModeAcrylicThin => BackdropKind.AcrylicThin,
            ModeNone => BackdropKind.None,
            _ => BackdropKind.Mica
        };

    public static string DisplayLabel(string? mode) =>
        NormalizeMode(mode) switch
        {
            ModeMicaAlt => "Mica Alt",
            ModeAcrylic => "Acrylic",
            ModeAcrylicThin => "Acrylic Thin",
            ModeNone => "无材质",
            _ => "Mica"
        };

    public static bool IsModeSupported(string? mode) =>
        NormalizeMode(mode) switch
        {
            ModeMica or ModeMicaAlt => IsMicaSupported,
            ModeAcrylic or ModeAcrylicThin => IsDesktopAcrylicSupported,
            _ => true
        };

    public static BackdropKind ResolveBackdrop(BackdropKind preferred = BackdropKind.Mica) =>
        preferred switch
        {
            BackdropKind.Mica or BackdropKind.MicaAlt =>
                IsMicaSupported ? preferred : (IsDesktopAcrylicSupported ? BackdropKind.DesktopAcrylic : BackdropKind.None),
            BackdropKind.DesktopAcrylic or BackdropKind.AcrylicThin =>
                IsDesktopAcrylicSupported ? preferred : BackdropKind.None,
            _ => preferred
        };

    public static BackdropKind ResolveMode(string? mode) =>
        ResolveBackdrop(ParseKind(mode));

    public static BackdropChoice GetBackdropChoice(BackdropKind preferred = BackdropKind.Mica) =>
        BackdropChoice.Of(ResolveBackdrop(preferred));

    public static BackdropChoice GetBackdropChoice(string? mode) =>
        BackdropChoice.Of(ResolveMode(mode));
}
