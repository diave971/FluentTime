using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Storage;
using Windows.System;
using FluentTime.App.Localization;

namespace FluentTime.App.Platform;

internal static partial class PackageIdentity
{
    public const string DaemonStartupTaskId = "FluentTimeDaemonStartup";

    private const int ErrorSuccess = 0;
    private const int ErrorInsufficientBuffer = 122;

    private static readonly Lazy<bool> PackagedLazy = new(DetectPackaged);

    /// <summary>
    /// 当前进程是否运行在 MSIX（含 Microsoft Store）包身份下。
    /// </summary>
    public static bool IsPackaged => PackagedLazy.Value;

    /// <summary>
    /// 在 MSIX / Microsoft Store 打包环境下返回四段应用包版本号（如 `1.2612.1.0`）；非打包环境返回 null。
    /// </summary>
    public static string? TryGetPackageVersion()
    {
        if (!IsPackaged)
        {
            return null;
        }

        try
        {
            var v = Package.Current.Id.Version;
            return $"{v.Major}.{v.Minor}.{v.Build}.{v.Revision}";
        }
        catch
        {
            return null;
        }
    }

    internal sealed record PackagedStartupState(
        bool Available,
        bool Enabled,
        bool DisabledByUser,
        bool DisabledByPolicy,
        string Description);

    private static bool DetectPackaged()
    {
        try
        {
            uint length = 0;
            var rc = GetCurrentPackageFullName(ref length, 0);
            return rc == ErrorInsufficientBuffer || rc == ErrorSuccess;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<PackagedStartupState> GetStartupTaskStatusAsync()
    {
        if (!IsPackaged)
        {
            return new PackagedStartupState(
                Available: false,
                Enabled: false,
                DisabledByUser: false,
                DisabledByPolicy: false,
                Description: L10n.T("当前未以商店应用包身份运行"));
        }

        try
        {
            var task = await StartupTask.GetAsync(DaemonStartupTaskId);
            return MapState(task.State);
        }
        catch (Exception ex)
        {
            return new PackagedStartupState(
                Available: false,
                Enabled: false,
                DisabledByUser: false,
                DisabledByPolicy: false,
                Description: L10n.F("无法读取 Windows 启动任务状态：{0}", ex.Message));
        }
    }

    public static async Task<PackagedStartupState> SetStartupTaskEnabledAsync(bool enabled)
    {
        var task = await StartupTask.GetAsync(DaemonStartupTaskId);
        if (enabled)
        {
            var next = await task.RequestEnableAsync();
            return MapState(next);
        }

        task.Disable();
        return MapState(task.State);
    }

    public static async Task<bool> OpenWindowsStartupSettingsAsync()
    {
        try
        {
            return await Launcher.LaunchUriAsync(new Uri("ms-settings:startupapps"));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// MSIX 下 `%LOCALAPPDATA%\FluentTime` 会被 VFS 重定向至包内 `LocalCache\Local\FluentTime`。
    /// 外部进程（如 explorer.exe）无法看到包内虚拟路径，需解析为真实物理路径。
    /// </summary>
    public static string? ResolveExternalFolderPath(string kind)
    {
        if (!IsPackaged || AppDataPaths.IsIsolated)
        {
            return null;
        }

        try
        {
            // 先通过包内标准路径确保目录存在，促使 VFS 在 LocalCache 下落盘实体目录
            var virtualRoot = AppDataPaths.DataDir;
            Directory.CreateDirectory(virtualRoot);
            if (string.Equals(kind, "logs", StringComparison.OrdinalIgnoreCase))
            {
                Directory.CreateDirectory(Path.Combine(virtualRoot, "logs"));
            }

            var localCache = ApplicationData.Current.LocalCacheFolder.Path;
            var physicalRoot = Path.Combine(localCache, "Local", "FluentTime");
            var target = string.Equals(kind, "logs", StringComparison.OrdinalIgnoreCase)
                ? Path.Combine(physicalRoot, "logs")
                : physicalRoot;

            if (Directory.Exists(target))
            {
                return target;
            }

            if (Directory.Exists(physicalRoot))
            {
                return physicalRoot;
            }

            return ApplicationData.Current.LocalFolder.Path;
        }
        catch
        {
            return null;
        }
    }

    private static PackagedStartupState MapState(StartupTaskState state) =>
        state switch
        {
            StartupTaskState.Enabled => new PackagedStartupState(
                Available: true,
                Enabled: true,
                DisabledByUser: false,
                DisabledByPolicy: false,
                Description: L10n.T("登录 Windows 后自动在后台启动记录（由 Windows 启动任务管理）")),
            StartupTaskState.EnabledByPolicy => new PackagedStartupState(
                Available: false,
                Enabled: true,
                DisabledByUser: false,
                DisabledByPolicy: false,
                Description: L10n.T("已由系统策略强制开启开机自启")),
            StartupTaskState.Disabled => new PackagedStartupState(
                Available: true,
                Enabled: false,
                DisabledByUser: false,
                DisabledByPolicy: false,
                Description: L10n.T("登录 Windows 后自动在后台启动记录（由 Windows 启动任务管理）")),
            StartupTaskState.DisabledByUser => new PackagedStartupState(
                Available: false,
                Enabled: false,
                DisabledByUser: true,
                DisabledByPolicy: false,
                Description: L10n.T("已在 Windows 任务管理器或系统设置中禁用，请前往「系统设置 → 应用 → 启动」重新开启")),
            StartupTaskState.DisabledByPolicy => new PackagedStartupState(
                Available: false,
                Enabled: false,
                DisabledByUser: false,
                DisabledByPolicy: true,
                Description: L10n.T("已被系统组策略禁用开机自启")),
            _ => new PackagedStartupState(
                Available: false,
                Enabled: false,
                DisabledByUser: false,
                DisabledByPolicy: false,
                Description: L10n.T("当前无法管理 Windows 启动任务")),
        };

    [LibraryImport("kernel32.dll")]
    private static partial int GetCurrentPackageFullName(ref uint packageFullNameLength, nint packageFullName);
}
