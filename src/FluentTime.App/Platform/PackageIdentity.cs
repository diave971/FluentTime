using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.Storage;
using Windows.System;
using FluentTime.App.Interop;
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

    /// <summary>
    /// 商店版安装后不会运行传统安装器脚本；首次打开主界面时若后台守护未启动，则自动拉起。
    /// 子进程自动继承同一 MSIX 包身份，保证数据库、命名管道与 Toast 通知互通。
    /// </summary>
    public static async Task EnsureDaemonRunningIfPackagedAsync()
    {
        if (!IsPackaged || AppDataPaths.IsIsolated)
        {
            return;
        }

        try
        {
            var init = await CoreBridge.EnsureInitializedAsync().ConfigureAwait(false);
            if (!init.IsOk) return;

            var status = await CoreBridge.GetDaemonStatusAsync().ConfigureAwait(false);
            if (status.IsOk && status.Data?.Running == true)
            {
                return;
            }

            _ = await CoreBridge.LaunchDaemonAsync().ConfigureAwait(false);
        }
        catch
        {
            // 后台自动拉起失败不阻塞主窗口，用户可在设置页手动启动或查看详情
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
