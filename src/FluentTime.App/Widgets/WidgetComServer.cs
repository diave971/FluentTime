using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;
using Microsoft.Windows.Widgets.Providers;
using FluentTime.App.Platform;

namespace FluentTime.App.Widgets;

/// <summary>
/// Windows 11 小组件 Out-of-Process COM Server（纯 .NET 10 Native AOT 零反射实现）：
/// 通过 [GeneratedComInterface]/[GeneratedComClass] + StrategyBasedComWrappers 注册 IClassFactory，
/// 并在 CreateInstance 中经 CsWinRT MarshalInterface 导出 IWidgetProvider CCW。
/// </summary>
internal static partial class WidgetComServer
{
    public const string ComServerArg = "-RegisterProcessAsComServer";

    private const uint CLSCTX_LOCAL_SERVER = 0x4;
    private const uint REGCLS_MULTIPLEUSE = 0x1;

    internal const int S_OK = 0;
    internal const int E_NOINTERFACE = unchecked((int)0x80004002);
    internal const int CLASS_E_NOAGGREGATION = unchecked((int)0x80040110);
    internal const int E_UNEXPECTED = unchecked((int)0x8000FFFF);

    private const long MaxLogBytes = 1024 * 1024;
    private static readonly Lock LogGate = new();

    internal static bool IsRunningAsComServer { get; private set; }

    internal static bool IsComServerLaunch(string[] args)
    {
        foreach (var arg in args)
        {
            if (string.Equals(arg.Trim().Trim('"'), ComServerArg, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    internal static int Run()
    {
        IsRunningAsComServer = true;
        var exitCode = 0;
        var mtaThread = new Thread(() =>
        {
            exitCode = RunOnMtaThread();
        })
        {
            Name = "FluentTime.WidgetComServer",
            IsBackground = false,
        };
        mtaThread.SetApartmentState(ApartmentState.MTA);
        mtaThread.Start();
        mtaThread.Join();
        return exitCode;
    }

    private static int RunOnMtaThread()
    {
        uint registrationCookie = 0;
        nint factoryUnk = 0;
        FluentTimeWidgetProvider? provider = null;

        try
        {
            WinRT.ComWrappersSupport.InitializeComWrappers();

            provider = new FluentTimeWidgetProvider();
            var factory = new WidgetProviderClassFactory(provider);
            var comWrappers = new StrategyBasedComWrappers();
            factoryUnk = comWrappers.GetOrCreateComInterfaceForObject(factory, CreateComInterfaceFlags.None);

            var clsid = FluentTimeWidgetProvider.Clsid;
            var hr = CoRegisterClassObject(
                in clsid,
                factoryUnk,
                CLSCTX_LOCAL_SERVER,
                REGCLS_MULTIPLEUSE,
                out registrationCookie);

            if (hr < 0)
            {
                Log($"CoRegisterClassObject failed: 0x{hr:X8}");
                return hr;
            }

            Log("Widget COM server registered.");

            // 恢复宿主中已固定的小组件并推送首帧数据；若所有小组件被移除，则收到退出信号
            provider.RecoverExistingWidgets();
            provider.WaitUntilShutdown();

            Log("Widget COM server shutting down cleanly.");
            return 0;
        }
        catch (Exception ex)
        {
            Log($"Unhandled exception in WidgetComServer: {ex}");
            return unchecked((int)0x80004005);
        }
        finally
        {
            if (registrationCookie != 0)
            {
                try { _ = CoRevokeClassObject(registrationCookie); } catch { }
            }

            if (factoryUnk != 0)
            {
                try { Marshal.Release(factoryUnk); } catch { }
            }

            provider?.Dispose();
        }
    }

    internal static void Log(string message)
    {
        try
        {
            var logsDir = Path.Combine(AppDataPaths.DataDir, "logs");
            Directory.CreateDirectory(logsDir);
            var logPath = Path.Combine(logsDir, "widget.log");
            var oldLogPath = Path.Combine(logsDir, "widget.old.log");
            var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] [PID {Environment.ProcessId}] {message}{Environment.NewLine}";

            lock (LogGate)
            {
                try
                {
                    var info = new FileInfo(logPath);
                    if (info.Exists && info.Length >= MaxLogBytes)
                    {
                        File.Move(logPath, oldLogPath, overwrite: true);
                    }
                }
                catch
                {
                    // 单次轮转失败时继续追加，绝不中断小组件宿主回调
                }

                File.AppendAllText(logPath, line);
            }
        }
        catch
        {
            // 日志写入失败绝不影响小组件宿主回调
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoRegisterClassObject(
        in Guid rclsid,
        nint pUnk,
        uint dwClsContext,
        uint flags,
        out uint lpdwRegister);

    [LibraryImport("ole32.dll")]
    private static partial int CoRevokeClassObject(uint dwRegister);

    [GeneratedComInterface]
    [Guid("00000001-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal partial interface IClassFactory
    {
        [PreserveSig]
        int CreateInstance(nint pUnkOuter, in Guid riid, out nint ppvObject);

        [PreserveSig]
        int LockServer([MarshalAs(UnmanagedType.Bool)] bool fLock);
    }

    [GeneratedComClass]
    internal sealed partial class WidgetProviderClassFactory(FluentTimeWidgetProvider provider) : IClassFactory
    {
        public int CreateInstance(nint pUnkOuter, in Guid riid, out nint ppvObject)
        {
            ppvObject = 0;
            if (pUnkOuter != 0)
            {
                return CLASS_E_NOAGGREGATION;
            }

            try
            {
                // 通过 CsWinRT 静态生成的 ABI 封送器获取 CCW，再按调用方请求的 riid 精确 QueryInterface
                nint ccw = WinRT.MarshalInterface<IWidgetProvider>.FromManaged(provider);
                if (ccw == 0)
                {
                    return E_UNEXPECTED;
                }

                try
                {
                    var requestedIid = riid;
                    return Marshal.QueryInterface(ccw, in requestedIid, out ppvObject);
                }
                finally
                {
                    Marshal.Release(ccw);
                }
            }
            catch (Exception ex)
            {
                Log($"IClassFactory.CreateInstance failed: {ex}");
                return E_UNEXPECTED;
            }
        }

        public int LockServer([MarshalAs(UnmanagedType.Bool)] bool fLock) => S_OK;
    }
}
