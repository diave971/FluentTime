using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;

namespace FluentTime.App.Platform;

/// <summary>
/// 窗口背景材质策略：Win11 Mica / MicaAlt → Win10 DesktopAcrylic → None 平滑降级。
/// </summary>
internal static class BackdropPolicy
{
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

    public static BackdropKind ResolveBackdrop(BackdropKind preferred = BackdropKind.Mica) =>
        preferred switch
        {
            BackdropKind.Mica or BackdropKind.MicaAlt =>
                IsMicaSupported ? preferred : (IsDesktopAcrylicSupported ? BackdropKind.DesktopAcrylic : BackdropKind.None),
            BackdropKind.DesktopAcrylic or BackdropKind.AcrylicThin =>
                IsDesktopAcrylicSupported ? preferred : BackdropKind.None,
            _ => preferred
        };

    public static BackdropChoice GetBackdropChoice(BackdropKind preferred = BackdropKind.Mica) =>
        BackdropChoice.Of(ResolveBackdrop(preferred));
}
