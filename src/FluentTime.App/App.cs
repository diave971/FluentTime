using System;
using System.IO;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Xaml;
using FluentTime.App.Components;
using FluentTime.App.Interop;
using FluentTime.App.Localization;
using FluentTime.App.Navigation;
using FluentTime.App.Platform;
using FluentTime.App.State;
using FluentTime.App.Styling;
using FluentTime.App.Widgets;

namespace FluentTime.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // 0. Windows 11 小组件 Out-of-Process COM Server 模式（无窗口、不占单实例锁）
        if (WidgetComServer.IsComServerLaunch(args))
        {
            return WidgetComServer.Run();
        }

        // 1. Toast 按钮「稍后提醒」协议快速转发：无需打开主窗口，也不占单实例锁
        // 同时兼容传统命令行传参（非打包）与 MSIX WinRT ProtocolActivatedEventArgs
        if (SingleInstanceGuard.TryExtractInitialSnoozeUri(args, out var snoozeUri))
        {
            _ = CoreBridge.ForwardSnoozeUriSync(snoozeUri);
            return 0;
        }

        // 2. 单实例检测：已有同数据目录实例在运行时激活旧窗并重定向协议参数
        if (!SingleInstanceGuard.TryAcquirePrimaryOrRedirect(args))
        {
            return 0;
        }

        // 3. 启动前同步预加载外观与语言配置（纯读 config.toml，首帧即匹配已保存的材质、主题、强调色与语言）；
        // 非隔离环境下若后台尚未运行则自动拉起守护进程（与主窗口初始化并行，首屏查询自动等待其就绪）
        var initialAppearance = CoreBridge.GetAppearanceSync();
        if (initialAppearance is not null)
        {
            AppThemeStore.ApplySnapshot(
                initialAppearance.Theme,
                initialAppearance.Backdrop,
                initialAppearance.AccentMode,
                initialAppearance.AccentColor);
            AppLanguageStore.SetLanguageMode(initialAppearance.Language);
        }
        else
        {
            _ = CoreBridge.EnsureInitializedAsync();
        }
        if (ShouldAutoLaunchDaemon())
        {
            CoreBridge.EnsureDaemonRunningOnStartup();
        }

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "appicon.ico");
        var initialTitleBarTheme = AppThemeStore.ThemeMode switch
        {
            "light" => WindowTitleBarTheme.Light,
            "dark" => WindowTitleBarTheme.Dark,
            _ => WindowTitleBarTheme.UseDefaultAppMode
        };
        var windowSpec = new WindowSpec
        {
            Title = "FluentTime",
            Width = 1120,
            Height = 740,
            MinWidth = 760,
            MinHeight = 560,
            ExtendsContentIntoTitleBar = true,
            TitleBarHeight = WindowTitleBarHeight.Tall,
            TitleBarTheme = initialTitleBarTheme,
            Icon = File.Exists(iconPath) ? WindowIcon.FromPath(iconPath) : null,
            Backdrop = BackdropPolicy.GetBackdropChoice(AppThemeStore.BackdropMode)
        }.WithPersistence("main", fallback: WindowStartPosition.CenterOnPrimary);

        ReactorApp.Run(_ =>
        {
            FluentThemeResources.Register();

            Directory.CreateDirectory(AppDataPaths.DataDir);
            ReactorApp.WindowPersistenceStore = new Microsoft.UI.Reactor.Hosting.Persistence.JsonFileStore(
                Path.Combine(AppDataPaths.DataDir, "reactor-windows.json"));

            ReactorApp.OpenWindow(
                windowSpec,
                () => new MainShell(),
                configure: host =>
                {
                    var window = host.Window;
                    SingleInstanceGuard.BindPrimaryWindow(window, window.DispatcherQueue);
                    var detachWindowMetrics = WindowMetricsStore.AttachWindow(window);
                    var navInputBinding = NavigationInputBridge.AttachWindow(window);

                    void ApplyRootAppearance(bool accentChanged)
                    {
                        try
                        {
                            FluentThemeResources.Register();
                            FluentThemeResources.ApplyCurrentAccent(notifyReactor: false);

                            var target = AppThemeStore.RequestedTheme;
                            if (window.Content is FrameworkElement fe)
                            {
                                if (accentChanged)
                                {
                                    // 同帧快速翻转再恢复 RequestedTheme，促使 WinUI 3 内置控件模板立即重算 ThemeResource 强调色
                                    var opposite = AppThemeStore.IsEffectiveDark ? ElementTheme.Light : ElementTheme.Dark;
                                    fe.RequestedTheme = opposite;
                                    fe.RequestedTheme = target;
                                    try
                                    {
                                        Theme.NotifyResourcesChanged();
                                    }
                                    catch (Exception notifyEx)
                                    {
                                        Console.Error.WriteLine($"[Theme] NotifyResourcesChanged failed: {notifyEx}");
                                    }
                                }
                                else if (fe.RequestedTheme != target)
                                {
                                    fe.RequestedTheme = target;
                                    try
                                    {
                                        Theme.NotifyResourcesChanged();
                                    }
                                    catch (Exception notifyEx)
                                    {
                                        Console.Error.WriteLine($"[Theme] NotifyResourcesChanged failed: {notifyEx}");
                                    }
                                }
                            }
                            else if (accentChanged)
                            {
                                try { Theme.NotifyResourcesChanged(); } catch { }
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.Error.WriteLine($"[Theme] ApplyRootAppearance failed: {ex}");
                        }
                    }

                    void OnThemeModeChanged(string mode)
                    {
                        try { window.DispatcherQueue.TryEnqueue(() => ApplyRootAppearance(accentChanged: false)); } catch { }
                    }

                    void OnAccentChanged(int revision)
                    {
                        try { window.DispatcherQueue.TryEnqueue(() => ApplyRootAppearance(accentChanged: true)); } catch { }
                    }

                    ApplyRootAppearance(accentChanged: false);
                    AppThemeStore.ThemeModeChanged += OnThemeModeChanged;
                    AppThemeStore.AccentChanged += OnAccentChanged;

                    void OnActivated(object sender, WindowActivatedEventArgs e)
                    {
                        SingleInstanceGuard.MarkPrimaryWindowActivated();
                    }

#if DEBUG
                    Microsoft.UI.Dispatching.DispatcherQueueTimer? snapshotTimer = null;
                    var snapshotDir = Environment.GetEnvironmentVariable("FLUENTTIME_SNAPSHOT_DIR");
                    if (!string.IsNullOrWhiteSpace(snapshotDir))
                    {
                        var dir = snapshotDir.Trim();
                        var reqPath = Path.Combine(dir, "capture.req");
                        var donePath = Path.Combine(dir, "capture.done");
                        var busy = false;

                        snapshotTimer = window.DispatcherQueue.CreateTimer();
                        snapshotTimer.Interval = TimeSpan.FromMilliseconds(200);
                        snapshotTimer.IsRepeating = true;
                        snapshotTimer.Tick += async (_, _) =>
                        {
                            if (busy || !File.Exists(reqPath)) return;
                            busy = true;
                            try
                            {
                                var targetPath = File.ReadAllText(reqPath).Trim().Trim('\uFEFF');
                                try { File.Delete(reqPath); } catch { }

                                if (string.IsNullOrWhiteSpace(targetPath))
                                {
                                    File.WriteAllText(donePath, "ERR:Empty target path");
                                    return;
                                }

                                if (window.Content is not UIElement root)
                                {
                                    File.WriteAllText(donePath, "ERR:Window.Content is not UIElement");
                                    return;
                                }

                                var rtb = new Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap();
                                await rtb.RenderAsync(root);
                                var buf = await rtb.GetPixelsAsync();
                                var bytes = new byte[checked((int)buf.Length)];
                                using (var reader = Windows.Storage.Streams.DataReader.FromBuffer(buf))
                                {
                                    reader.ReadBytes(bytes);
                                }

                                var parentDir = Path.GetDirectoryName(targetPath);
                                if (!string.IsNullOrEmpty(parentDir))
                                {
                                    Directory.CreateDirectory(parentDir);
                                }

                                using (var fs = File.Create(targetPath))
                                using (var bw = new BinaryWriter(fs))
                                {
                                    bw.Write(rtb.PixelWidth);
                                    bw.Write(rtb.PixelHeight);
                                    bw.Write(bytes);
                                }

                                File.WriteAllText(donePath, "OK");
                            }
                            catch (Exception ex)
                            {
                                try { File.WriteAllText(donePath, $"ERR:{ex.GetType().Name}:{ex.Message}"); } catch { }
                            }
                            finally
                            {
                                busy = false;
                            }
                        };
                        snapshotTimer.Start();
                    }
#endif

                    window.Activated += OnActivated;
                    window.Closed += (_, _) =>
                    {
#if DEBUG
                        snapshotTimer?.Stop();
#endif
                        navInputBinding.Dispose();
                        detachWindowMetrics();
                        AppThemeStore.ThemeModeChanged -= OnThemeModeChanged;
                        AppThemeStore.AccentChanged -= OnAccentChanged;
                        window.Activated -= OnActivated;
                        SingleInstanceGuard.ReleasePrimaryOnClosing();
                    };
                });
        });

        return 0;
    }

    private static bool ShouldAutoLaunchDaemon()
    {
        if (AppDataPaths.IsIsolated)
        {
            return false;
        }
#if DEBUG
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FLUENTTIME_SNAPSHOT_DIR")))
        {
            return false;
        }
#endif
        return true;
    }
}
