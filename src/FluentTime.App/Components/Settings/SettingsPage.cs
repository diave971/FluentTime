using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using Microsoft.UI.Reactor.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;
using FluentTime.App.Components.Charts;
using FluentTime.App.Interop;
using FluentTime.App.Platform;
using FluentTime.App.State;
using FluentTime.App.Styling;
using static Microsoft.UI.Reactor.Factories;

namespace FluentTime.App.Components.Settings;

internal sealed record SettingsPageProps(
    int DataVersion,
    Action OnDataMutated,
    string? TargetSection = null,
    int HighlightNonce = 0);

internal sealed class SettingsPage : Component<SettingsPageProps>
{
    private sealed record NoticeBanner(
        InfoBarSeverity Severity,
        string Title,
        string Message);

    private sealed record TimezoneOption(int? OffsetMinutes, string Label);
    private sealed record DayStartOption(byte Hour, byte Minute, string Label);
    private sealed record IdleOption(uint Minutes, string Label);
    private sealed record ThirdPartyCredit(string Name, string License, string Role);

    private const double ControlColumnWidth = 216.0;

    private static readonly string[] ThemeValues = ["system", "light", "dark"];
    private static readonly string[] ThemeLabels = ["跟随系统", "浅色", "深色"];

    private static readonly string[] AccentModeValues = [AppThemeStore.AccentModeSystem, AppThemeStore.AccentModeManual];
    private static readonly string[] AccentModeLabels = ["自动", "手动"];

    private static readonly TimezoneOption[] PresetTimezones =
    [
        new(null, "跟随系统"),
        new(480, "UTC+08:00（北京 / 上海）"),
        new(0, "UTC+00:00（协调世界时）"),
        new(540, "UTC+09:00（东京 / 首尔）"),
        new(60, "UTC+01:00（柏林 / 巴黎）"),
        new(-300, "UTC-05:00（纽约 / 多伦多）"),
        new(-480, "UTC-08:00（洛杉矶 / 温哥华）"),
    ];

    private static readonly uint[] PresetIdleMinutes = [3, 5, 10, 15, 30];

    private static readonly ThirdPartyCredit[] Credits =
    [
        new("Mystic-Stars/echo", "GPL-3.0", "核心窗口采集与屏幕统计模型承继"),
        new("Microsoft.UI.Reactor", "MIT", ".NET 10 Native AOT 声明式 WinUI 3 UI 框架"),
        new("Microsoft Fluent System Icons", "MIT", "微软原生 Fluent 2 系统矢量图标集"),
        new("SQLite", "Public Domain", "本地 WAL 模式轻量持久化存储引擎"),
    ];

    public override Element Render()
    {
        // 所有 Hooks 严格位于顶部无条件调用
        var (settings, setSettings) = UseState<SettingsDto?>(null, threadSafe: true);
        var (loadError, setLoadError) = UseState<string?>(null, threadSafe: true);
        var (reloadTick, setReloadTick) = UseState(0);
        var (isBusy, setIsBusy) = UseState(false, threadSafe: true);
        var (isClearing, setIsClearing) = UseState(false, threadSafe: true);
        var (confirmClear, setConfirmClear) = UseState(false, threadSafe: true);
        var (confirmEmptyAllowlist, setConfirmEmptyAllowlist) = UseState(false);
        var (manualExe, setManualExe) = UseState(string.Empty);
        var (manualExeError, setManualExeError) = UseState<string?>(null);
        var (notice, setNotice) = UseState<NoticeBanner?>(null, threadSafe: true);
        var (aboutExpanded, setAboutExpanded) = UseState(false);
        var (accentExpanded, setAccentExpanded) = UseState(false);
        var (customColorDialogOpen, setCustomColorDialogOpen) = UseState(false);
        var (customDraftColor, setCustomDraftColor) = UseState(AccentPalette.DefaultBlueRamp.Base);
        var (showDaemonDetails, setShowDaemonDetails) = UseState(false);
        var (highlightedSection, setHighlightedSection) = UseState<string?>(null);
        var sectionRefs = UseRef(new Dictionary<string, FrameworkElement>(StringComparer.Ordinal));
        var mountedRef = UseRef(true);

        var isWide = UseBreakpoint(880);
        var isMedium = UseBreakpoint(640);
        var systemIsDark = UseIsDarkTheme();
        var isHighContrast = UseHighContrast();
        var reducedMotion = UseReducedMotion();

        UseEffect(() =>
        {
            var target = Props.TargetSection;
            if (string.IsNullOrWhiteSpace(target) || settings is null) return () => { };
            if (string.Equals(target, "about", StringComparison.Ordinal))
            {
                setAboutExpanded(true);
            }
            else if (string.Equals(target, "accent", StringComparison.Ordinal))
            {
                setAccentExpanded(true);
            }
            setHighlightedSection(target);
            var cts = new CancellationTokenSource();
            var ct = cts.Token;
            var dq = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
            dq?.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (ct.IsCancellationRequested) return;
                if (sectionRefs.Current.TryGetValue(target, out var el))
                {
                    try
                    {
                        el.StartBringIntoView(new BringIntoViewOptions
                        {
                            VerticalAlignmentRatio = 0.35,
                            AnimationDesired = !reducedMotion
                        });
                    }
                    catch { }
                }
            });
            _ = Task.Delay(1600, ct).ContinueWith(_ =>
            {
                if (!ct.IsCancellationRequested && mountedRef.Current)
                {
                    dq?.TryEnqueue(() => setHighlightedSection(null));
                }
            }, TaskScheduler.Default);
            return () => { cts.Cancel(); cts.Dispose(); };
        }, Props.TargetSection ?? string.Empty, Props.HighlightNonce, settings is not null);

        UseEffect(() =>
        {
            mountedRef.Current = true;
            return () => { mountedRef.Current = false; };
        });

        UseEffect(() =>
        {
            var cts = new CancellationTokenSource();
            var ct = cts.Token;

            async Task LoadAsync()
            {
                try
                {
                    var res = await CoreBridge.GetSettingsAsync(ct).ConfigureAwait(false);
                    if (ct.IsCancellationRequested || !mountedRef.Current) return;

                    if (res.IsOk && res.Data is not null)
                    {
                        setSettings(CloneSettings(res.Data));
                        setLoadError(null);
                    }
                    else
                    {
                        setLoadError(res.ErrorMessage ?? "无法读取本地设置");
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    if (!ct.IsCancellationRequested && mountedRef.Current)
                    {
                        setLoadError($"读取设置时发生异常：{ex.Message}");
                    }
                }
            }

            _ = LoadAsync();

            return () =>
            {
                cts.Cancel();
                cts.Dispose();
            };
        }, Props.DataVersion, reloadTick);

        // ── 异步操作（严格遵守不可变快照 + A2 原子保存失败回滚 + A1 安全清库） ──

        async Task SaveSettingsWithRollbackAsync(
            SettingsDto previous,
            SettingsDto updated,
            string successTitle,
            bool appearanceChanged = false,
            string? toastActionLabel = null,
            Func<Task>? toastOnAction = null)
        {
            if (isBusy) return;
            setIsBusy(true);
            setSettings(updated);
            if (appearanceChanged)
            {
                AppThemeStore.ApplySnapshot(
                    updated.Theme,
                    updated.Backdrop,
                    updated.AccentMode,
                    updated.AccentColor);
            }

            try
            {
                var req = BuildSaveRequest(updated);
                var res = await CoreBridge.SaveSettingsAsync(req);
                if (!mountedRef.Current) return;

                if (!res.IsOk || res.Data is null || !res.Data.Saved)
                {
                    setSettings(previous);
                    if (appearanceChanged)
                    {
                        AppThemeStore.ApplySnapshot(
                            previous.Theme,
                            previous.Backdrop,
                            previous.AccentMode,
                            previous.AccentColor);
                    }

                    setNotice(new NoticeBanner(
                        InfoBarSeverity.Error,
                        "保存设置失败，已恢复原配置",
                        res.ErrorMessage ?? "写入配置文件失败，请检查文件权限或配置格式。"));
                    return;
                }

                if (!string.IsNullOrWhiteSpace(res.Data.Warning))
                {
                    setNotice(new NoticeBanner(
                        InfoBarSeverity.Warning,
                        successTitle,
                        res.Data.Warning));
                }
                else
                {
                    setNotice(null);
                }

                ToastStore.Show(successTitle, toastActionLabel, toastOnAction);
                Props.OnDataMutated();
            }
            catch (Exception ex)
            {
                if (!mountedRef.Current) return;
                setSettings(previous);
                if (appearanceChanged)
                {
                    AppThemeStore.ApplySnapshot(
                        previous.Theme,
                        previous.Backdrop,
                        previous.AccentMode,
                        previous.AccentColor);
                }
                setNotice(new NoticeBanner(
                    InfoBarSeverity.Error,
                    "保存设置失败，已恢复原配置",
                    ex.Message));
            }
            finally
            {
                if (mountedRef.Current)
                {
                    setIsBusy(false);
                }
            }
        }

        void ApplyManualAccentColor(SettingsDto currentDto, string rawHex)
        {
            if (isBusy) return;
            var normHex = AccentPalette.NormalizeHex(rawHex);
            if (normHex is null) return;

            var prev = CloneSettings(currentDto);
            var next = CloneSettings(currentDto);
            next.AccentMode = AppThemeStore.AccentModeManual;
            next.AccentColor = normHex;
            next.RecentAccentColors = PushRecentAccentColor(next.RecentAccentColors, normHex);

            var label = AccentPalette.GetDisplayName(normHex);
            var toastMsg = string.Equals(label, normHex, StringComparison.OrdinalIgnoreCase)
                ? $"主题色已切换为 {normHex}"
                : $"主题色已切换为「{label}」";
            _ = SaveSettingsWithRollbackAsync(
                prev,
                next,
                toastMsg,
                appearanceChanged: true);
        }

        async Task ToggleAutostartAsync(SettingsDto current, bool enabled)
        {
            if (isBusy || !current.AutostartAvailable || enabled == current.AutostartEnabled) return;
            var previous = CloneSettings(current);
            var optimistic = CloneSettings(current);
            optimistic.AutostartEnabled = enabled;

            setIsBusy(true);
            setSettings(optimistic);

            try
            {
                var res = await CoreBridge.SetAutostartAsync(enabled);
                if (!mountedRef.Current) return;

                if (!res.IsOk || res.Data is null)
                {
                    setSettings(previous);
                    setNotice(new NoticeBanner(
                        InfoBarSeverity.Error,
                        "修改开机自启失败",
                        res.ErrorMessage ?? "无法更新 Windows 登录自启配置，已恢复原状态。"));
                    return;
                }

                var synced = CloneSettings(optimistic);
                synced.AutostartEnabled = res.Data.Enabled;
                synced.AutostartAvailable = res.Data.Available;
                setSettings(synced);
                setNotice(null);
                ToastStore.Show(synced.AutostartEnabled ? "已开启开机自动启动" : "已关闭开机自动启动");
            }
            catch (Exception ex)
            {
                if (!mountedRef.Current) return;
                setSettings(previous);
                setNotice(new NoticeBanner(InfoBarSeverity.Error, "修改开机自启失败", ex.Message));
            }
            finally
            {
                if (mountedRef.Current)
                {
                    setIsBusy(false);
                }
            }
        }

        async Task RunDaemonActionAsync(
            SettingsDto current,
            Func<Task<CoreResult<DaemonStatusDto>>> action,
            string successTitle,
            string failureTitle)
        {
            if (isBusy) return;
            setIsBusy(true);
            try
            {
                var res = await action();
                if (!mountedRef.Current) return;

                if (!res.IsOk || res.Data is null)
                {
                    setNotice(new NoticeBanner(
                        InfoBarSeverity.Error,
                        failureTitle,
                        res.ErrorMessage ?? "后台记录服务操作失败。"));
                    return;
                }

                var updated = CloneSettings(current);
                updated.Daemon = CloneDaemon(res.Data);
                setSettings(updated);

                if (res.Data.Running)
                {
                    setNotice(null);
                    ToastStore.Show(successTitle);
                }
                else
                {
                    setNotice(new NoticeBanner(
                        InfoBarSeverity.Warning,
                        "后台服务尚未就绪",
                        "已发出指令，但尚未检测到运行中的后台进程，可稍候点击刷新重试。"));
                }

                Props.OnDataMutated();
            }
            catch (Exception ex)
            {
                if (!mountedRef.Current) return;
                setNotice(new NoticeBanner(InfoBarSeverity.Error, failureTitle, ex.Message));
            }
            finally
            {
                if (mountedRef.Current)
                {
                    setIsBusy(false);
                }
            }
        }

        async Task RefreshDaemonStatusAsync(SettingsDto current)
        {
            if (isBusy) return;
            setIsBusy(true);
            try
            {
                var res = await CoreBridge.GetDaemonStatusAsync();
                if (!mountedRef.Current) return;

                if (res.IsOk && res.Data is not null)
                {
                    var updated = CloneSettings(current);
                    updated.Daemon = CloneDaemon(res.Data);
                    setSettings(updated);
                    Props.OnDataMutated();
                }
                else
                {
                    setNotice(new NoticeBanner(
                        InfoBarSeverity.Error,
                        "刷新后台状态失败",
                        res.ErrorMessage ?? "无法读取后台服务状态。"));
                }
            }
            catch (Exception ex)
            {
                if (!mountedRef.Current) return;
                setNotice(new NoticeBanner(InfoBarSeverity.Error, "刷新后台状态失败", ex.Message));
            }
            finally
            {
                if (mountedRef.Current)
                {
                    setIsBusy(false);
                }
            }
        }

        async Task AddAppToActiveFilterAsync(SettingsDto current, string rawExe, bool clearInput)
        {
            if (isBusy) return;
            var normalized = NormalizeExeInput(rawExe);
            if (string.IsNullOrEmpty(normalized))
            {
                setManualExeError("请输入有效的进程名，例如 Code.exe、msedge.exe");
                return;
            }

            var activeList = current.AllowlistEnabled ? current.AllowedApps : current.ExcludedApps;
            if (activeList.Any(x => x.Equals(normalized, StringComparison.OrdinalIgnoreCase)))
            {
                setManualExeError($"{normalized} 已在当前{(current.AllowlistEnabled ? "白名单" : "排除名单")}中");
                return;
            }

            var previous = CloneSettings(current);
            var updated = CloneSettings(current);
            if (updated.AllowlistEnabled)
            {
                updated.AllowedApps.Add(normalized);
            }
            else
            {
                updated.ExcludedApps.Add(normalized);
            }

            setManualExeError(null);
            if (clearInput) setManualExe(string.Empty);

            var modeLabel = updated.AllowlistEnabled ? "白名单" : "排除名单";
            await SaveSettingsWithRollbackAsync(
                previous,
                updated,
                $"已将 {normalized} 加入{modeLabel}");
        }

        async Task RemoveAppFromActiveFilterAsync(SettingsDto current, string exeName)
        {
            if (isBusy) return;
            var previous = CloneSettings(current);
            var updated = CloneSettings(current);
            var wasAllowlist = updated.AllowlistEnabled;
            var targetList = wasAllowlist ? updated.AllowedApps : updated.ExcludedApps;
            var removed = targetList.RemoveAll(x => x.Equals(exeName, StringComparison.OrdinalIgnoreCase));
            if (removed <= 0) return;

            var removedExe = exeName;
            var modeLabel = wasAllowlist ? "白名单" : "排除名单";
            var onDataMutated = Props.OnDataMutated;

            await SaveSettingsWithRollbackAsync(
                previous,
                updated,
                $"已从{modeLabel}移除 {removedExe}",
                toastActionLabel: "撤销",
                toastOnAction: async () =>
                {
                    var latestRes = await CoreBridge.GetSettingsAsync().ConfigureAwait(false);
                    if (!latestRes.IsOk || latestRes.Data is null)
                    {
                        ToastStore.Show(
                            $"撤销移除失败：{latestRes.ErrorMessage ?? "无法读取最新配置"}",
                            kind: ToastKind.Warning);
                        return;
                    }

                    var latest = CloneSettings(latestRes.Data);
                    var restoreList = wasAllowlist ? latest.AllowedApps : latest.ExcludedApps;
                    if (!restoreList.Any(x => x.Equals(removedExe, StringComparison.OrdinalIgnoreCase)))
                    {
                        restoreList.Add(removedExe);
                    }

                    var saveRes = await CoreBridge.SaveSettingsAsync(BuildSaveRequest(latest)).ConfigureAwait(false);
                    if (saveRes.IsOk && saveRes.Data?.Saved == true)
                    {
                        onDataMutated();
                        ToastStore.Show($"已将 {removedExe} 恢复至{modeLabel}");
                    }
                    else
                    {
                        ToastStore.Show(
                            $"撤销移除失败：{saveRes.ErrorMessage ?? "无法写回最新配置"}",
                            kind: ToastKind.Warning);
                    }
                });
        }

        async Task OpenFolderSafeAsync(string kind, string? path = null)
        {
            try
            {
                var res = await CoreBridge.OpenFolderAsync(kind, path);
                if (!mountedRef.Current) return;
                if (!res.IsOk)
                {
                    setNotice(new NoticeBanner(
                        InfoBarSeverity.Error,
                        "无法打开目录",
                        res.ErrorMessage ?? "目标目录不存在或无法启动资源管理器。"));
                }
            }
            catch (Exception ex)
            {
                if (mountedRef.Current)
                {
                    setNotice(new NoticeBanner(InfoBarSeverity.Error, "无法打开目录", ex.Message));
                }
            }
        }

        async Task ExportDataAsync(string format)
        {
            if (isBusy) return;
            try
            {
                var folder = await PickFolderAsync(new()
                {
                    Title = format.Equals("json", StringComparison.OrdinalIgnoreCase)
                        ? "选择 JSON 导出目标文件夹"
                        : "选择 CSV 导出目标文件夹"
                });
                if (!mountedRef.Current || folder is null || string.IsNullOrWhiteSpace(folder.Path))
                {
                    return;
                }

                setIsBusy(true);
                var res = await CoreBridge.ExportDataAsync(format, folder.Path);
                if (!mountedRef.Current) return;

                if (!res.IsOk || res.Data is null)
                {
                    setNotice(new NoticeBanner(
                        InfoBarSeverity.Error,
                        $"导出 {format.ToUpperInvariant()} 失败",
                        res.ErrorMessage ?? "导出数据时发生错误。"));
                    return;
                }

                var outputPath = res.Data.OutputPath;
                setNotice(null);
                ToastStore.Show(
                    $"已导出 {res.Data.Format.ToUpperInvariant()}（共 {res.Data.FileCount} 个文件）",
                    actionLabel: "打开导出目录",
                    onAction: async () =>
                    {
                        var openRes = await CoreBridge.OpenFolderAsync("path", outputPath).ConfigureAwait(false);
                        if (!openRes.IsOk)
                        {
                            ToastStore.Show(
                                $"无法打开导出目录：{openRes.ErrorMessage ?? "目标目录不存在"}",
                                kind: ToastKind.Warning);
                        }
                    });
            }
            catch (Exception ex)
            {
                if (mountedRef.Current)
                {
                    setNotice(new NoticeBanner(
                        InfoBarSeverity.Error,
                        $"导出 {format.ToUpperInvariant()} 失败",
                        ex.Message));
                }
            }
            finally
            {
                if (mountedRef.Current)
                {
                    setIsBusy(false);
                }
            }
        }

        async Task ExecuteClearAllAsync()
        {
            if (isBusy) return;
            setIsBusy(true);
            setIsClearing(true);
            try
            {
                var res = await CoreBridge.ClearAllDataAsync();
                if (!mountedRef.Current) return;

                setConfirmClear(false);

                if (!res.IsOk || res.Data is null || !res.Data.Cleared)
                {
                    setNotice(new NoticeBanner(
                        InfoBarSeverity.Error,
                        "已取消或未能清除数据",
                        res.ErrorMessage ?? "清除数据时发生异常，请稍后重试。"));
                    return;
                }

                if (!string.IsNullOrWhiteSpace(res.Data.Warning))
                {
                    setNotice(new NoticeBanner(
                        InfoBarSeverity.Warning,
                        "数据库已清空，请注意后台状态",
                        res.Data.Warning));
                }
                else
                {
                    setNotice(null);
                    ToastStore.Show("已清除全部使用记录");
                }

                Props.OnDataMutated();
            }
            catch (Exception ex)
            {
                if (!mountedRef.Current) return;
                setConfirmClear(false);
                setNotice(new NoticeBanner(InfoBarSeverity.Error, "清除全部数据失败", ex.Message));
            }
            finally
            {
                if (mountedRef.Current)
                {
                    setIsClearing(false);
                    setIsBusy(false);
                }
            }
        }

        var pageInset = isWide ? 32.0 : (isMedium ? 24.0 : 16.0);

        // ── 页面主体构建（全站一致 32px/24px/16px 页边距 + Fluent 2 28px SemiBold 页头） ──

        var pageItems = new List<Element>
        {
            VStack(4,
                Title("设置")
                    .FontSize(28)
                    .SemiBold()
                    .HeadingLevel(AutomationHeadingLevel.Level1),
                Caption("配置应用外观、采集规则、过滤名单与本机隐私数据")
                    .Foreground(Theme.SecondaryText)
            )
            .Margin(0, 0, 0, 20)
            .WithKey("settings-header")
        };

        if (notice is not null)
        {
            var bar = (InfoBar(notice.Title, notice.Message) with
            {
                IsOpen = true,
                Severity = notice.Severity,
                IsClosable = true
            })
            .Closed(() => setNotice(null))
            .Margin(0, 0, 0, 16)
            .WithKey("settings-notice");

            pageItems.Add(bar);
        }

        if (settings is null)
        {
            if (!string.IsNullOrWhiteSpace(loadError))
            {
                pageItems.Add(
                    (InfoBar("无法加载设置", loadError) with
                    {
                        IsOpen = true,
                        Severity = InfoBarSeverity.Error,
                        IsClosable = false,
                        ActionButtonContent = "重试"
                    })
                    .ActionButtonClick(() =>
                    {
                        setLoadError(null);
                        setReloadTick(reloadTick + 1);
                    })
                    .WithKey("settings-load-err")
                );
            }
            else
            {
                pageItems.Add(
                    HStack(12,
                        ProgressRing().IsActive(true).Size(20, 20),
                        Body("正在读取配置与后台状态...").Foreground(Theme.SecondaryText)
                    )
                    .VAlign(VerticalAlignment.Center)
                    .Padding(0, 12, 0, 12)
                    .WithKey("settings-loading")
                );
            }
        }
        else
        {
            var current = settings;

            // ════════════════════════════════════════════════════════════════
            // 分组 1：外观与行为
            // ════════════════════════════════════════════════════════════════
            pageItems.Add(GroupTitle("外观与行为", firstGroup: true));

            var themeIndex = Array.FindIndex(
                ThemeValues,
                v => v.Equals(current.Theme, StringComparison.OrdinalIgnoreCase));
            if (themeIndex < 0) themeIndex = 0;

            Element WrapAnchor(string id, Element card)
            {
                var isHi = string.Equals(highlightedSection, id, StringComparison.Ordinal);
                return Border(card)
                    .CornerRadius(9)
                    .WithBorder(isHi ? Theme.Accent : FluentThemeResources.SubtleTransparent, isHi ? 2 : 0)
                    .HAlign(HorizontalAlignment.Stretch)
                    .Set(b => sectionRefs.Current[id] = b);
            }

            var themeCard = WrapAnchor("theme", SettingsRowCard(
                FluentSystemIcons.DarkTheme,
                "应用主题",
                "切换浅色、深色或跟随 Windows 系统",
                trailing: ComboBox(
                    ThemeLabels,
                    selectedIndex: themeIndex,
                    onSelectedIndexChanged: idx =>
                    {
                        if (idx < 0 || idx >= ThemeValues.Length || idx == themeIndex || isBusy) return;
                        var prev = CloneSettings(current);
                        var next = CloneSettings(current);
                        next.Theme = ThemeValues[idx];
                        _ = SaveSettingsWithRollbackAsync(
                            prev,
                            next,
                            $"已切换至「{ThemeLabels[idx]}」主题",
                            appearanceChanged: true);
                    })
                    .Width(ControlColumnWidth)
                    .IsEnabled(!isBusy)
                    .AutomationName("应用主题")));

            var normalizedBackdrop = BackdropPolicy.NormalizeMode(current.Backdrop);
            var backdropIndex = Array.IndexOf(BackdropPolicy.AllModes, normalizedBackdrop);
            if (backdropIndex < 0) backdropIndex = 0;

            var backdropDesc = BackdropPolicy.IsMicaSupported
                ? "设置应用窗口的 Mica / Mica Alt / Acrylic / Acrylic Thin 或纯色背景效果"
                : "设置应用窗口的 Mica / Mica Alt / Acrylic / Acrylic Thin 或纯色背景效果（当前系统不支持的材质将自动降级）";

            var backdropCard = WrapAnchor("backdrop", SettingsRowCard(
                FluentSystemIcons.LayerDiagonal,
                "窗口背景材质",
                backdropDesc,
                trailing: ComboBox(
                    BackdropPolicy.AllLabels,
                    selectedIndex: backdropIndex,
                    onSelectedIndexChanged: idx =>
                    {
                        if (idx < 0 || idx >= BackdropPolicy.AllModes.Length || idx == backdropIndex || isBusy) return;
                        var prev = CloneSettings(current);
                        var next = CloneSettings(current);
                        next.Backdrop = BackdropPolicy.AllModes[idx];
                        _ = SaveSettingsWithRollbackAsync(
                            prev,
                            next,
                            $"窗口背景材质已切换为「{BackdropPolicy.AllLabels[idx]}」",
                            appearanceChanged: true);
                    })
                    .Width(ControlColumnWidth)
                    .IsEnabled(!isBusy)
                    .AutomationName("窗口背景材质")));

            var accentCard = WrapAnchor("accent", BuildAccentColorCard(
                current,
                isBusy: isBusy,
                isHighContrast: isHighContrast,
                expanded: accentExpanded,
                setExpanded: setAccentExpanded,
                onModeChanged: nextMode =>
                {
                    if (isBusy) return;
                    var prev = CloneSettings(current);
                    var next = CloneSettings(current);
                    next.AccentMode = nextMode;

                    if (string.Equals(nextMode, AppThemeStore.AccentModeManual, StringComparison.Ordinal))
                    {
                        setAccentExpanded(true);
                        var seedHex = AccentPalette.NormalizeHex(next.AccentColor)
                            ?? AccentPalette.ToHex(AppThemeStore.SystemAccentRamp.Base);
                        next.AccentColor = seedHex;
                        if (next.RecentAccentColors.Count == 0)
                        {
                            next.RecentAccentColors = PushRecentAccentColor(next.RecentAccentColors, seedHex);
                        }
                        _ = SaveSettingsWithRollbackAsync(
                            prev,
                            next,
                            "主题色已切换为手动模式",
                            appearanceChanged: true);
                    }
                    else
                    {
                        _ = SaveSettingsWithRollbackAsync(
                            prev,
                            next,
                            "主题色已恢复自动跟随系统",
                            appearanceChanged: true);
                    }
                },
                onSelectHex: hex => ApplyManualAccentColor(current, hex),
                onOpenCustomPicker: () =>
                {
                    var seedHex = AccentPalette.NormalizeHex(current.AccentColor)
                        ?? AppThemeStore.EffectiveBaseHex;
                    if (AccentPalette.TryParseHex(seedHex, out var initialColor))
                    {
                        setCustomDraftColor(initialColor);
                    }
                    setCustomColorDialogOpen(true);
                }));

            var autostartDesc = current.AutostartAvailable
                ? "登录 Windows 后自动在后台启动记录"
                : "未在程序同目录找到 FluentTimeDaemon.exe，当前不可配置开机自启";

            var autostartCard = WrapAnchor("autostart", SettingsRowCard(
                FluentSystemIcons.Power,
                "开机自动启动",
                autostartDesc,
                trailing: ToggleSwitch(
                    isOn: current.AutostartEnabled,
                    onIsOnChanged: next => _ = ToggleAutostartAsync(current, next),
                    onContent: "开",
                    offContent: "关")
                    .MinWidth(0)
                    .IsEnabled(current.AutostartAvailable && !isBusy)
                    .AutomationName("开机自动启动")));

            var daemonCard = WrapAnchor("daemon", BuildDaemonCard(
                current,
                isBusy,
                showDaemonDetails,
                setShowDaemonDetails,
                onLaunch: () => _ = RunDaemonActionAsync(
                    current,
                    () => CoreBridge.LaunchDaemonAsync(),
                    "后台记录已启动",
                    "启动后台记录失败"),
                onResume: () => _ = RunDaemonActionAsync(
                    current,
                    () => CoreBridge.ResumeDaemonAsync(),
                    "已恢复后台记录",
                    "恢复后台记录失败"),
                onPause: (mins, untilTomorrow, label) => _ = RunDaemonActionAsync(
                    current,
                    () => CoreBridge.PauseDaemonAsync(mins, untilTomorrow),
                    $"已暂停记录（{label}）",
                    "暂停后台记录失败"),
                onRefresh: () => _ = RefreshDaemonStatusAsync(current)));

            pageItems.Add(VStack(4, themeCard, backdropCard, accentCard, autostartCard, daemonCard).WithKey("settings-grp-appear"));

            // ════════════════════════════════════════════════════════════════
            // 分组 2：记录与统计
            // ════════════════════════════════════════════════════════════════
            pageItems.Add(GroupTitle("记录与统计"));

            var tzOptions = BuildTimezoneOptions(current.UtcOffsetMinutes);
            var tzIndex = tzOptions.FindIndex(o => o.OffsetMinutes == current.UtcOffsetMinutes);
            if (tzIndex < 0) tzIndex = 0;

            var tzCard = WrapAnchor("tz", SettingsRowCard(
                FluentSystemIcons.Globe,
                "统计与提醒时区",
                "控制逻辑日切分、24 小时时间轴与统计汇总使用的时区",
                trailing: ComboBox(
                    tzOptions.Select(o => o.Label).ToArray(),
                    selectedIndex: tzIndex,
                    onSelectedIndexChanged: idx =>
                    {
                        if (idx < 0 || idx >= tzOptions.Count || idx == tzIndex || isBusy) return;
                        var prev = CloneSettings(current);
                        var next = CloneSettings(current);
                        next.UtcOffsetMinutes = tzOptions[idx].OffsetMinutes;
                        _ = SaveSettingsWithRollbackAsync(
                            prev,
                            next,
                            $"统计时区已更新为「{tzOptions[idx].Label}」");
                    })
                    .Width(ControlColumnWidth)
                    .IsEnabled(!isBusy)
                    .AutomationName("统计与提醒时区")));

            var dayStartOptions = BuildDayStartOptions(current.DayStartHour, current.DayStartMinute);
            var dayStartIndex = dayStartOptions.FindIndex(o =>
                o.Hour == current.DayStartHour && o.Minute == current.DayStartMinute);
            if (dayStartIndex < 0) dayStartIndex = 8;

            var dayStartCard = WrapAnchor("daystart", SettingsRowCard(
                FluentSystemIcons.Clock,
                "逻辑日切换起点",
                "设定每天统计归属的分界时刻，凌晨使用可计入前一天（默认 04:00）",
                trailing: ComboBox(
                    dayStartOptions.Select(o => o.Label).ToArray(),
                    selectedIndex: dayStartIndex,
                    onSelectedIndexChanged: idx =>
                    {
                        if (idx < 0 || idx >= dayStartOptions.Count || idx == dayStartIndex || isBusy) return;
                        var chosen = dayStartOptions[idx];
                        var prev = CloneSettings(current);
                        var next = CloneSettings(current);
                        next.DayStartHour = chosen.Hour;
                        next.DayStartMinute = chosen.Minute;
                        _ = SaveSettingsWithRollbackAsync(
                            prev,
                            next,
                            $"逻辑日切换起点已更新为 {chosen.Label}");
                    })
                    .Width(ControlColumnWidth)
                    .IsEnabled(!isBusy)
                    .AutomationName("逻辑日切换起点")));

            var idleOptions = BuildIdleOptions(current.IdleMinutes);
            var idleIndex = idleOptions.FindIndex(o => o.Minutes == current.IdleMinutes);
            if (idleIndex < 0) idleIndex = 1;

            var idleCard = WrapAnchor("idle", SettingsRowCard(
                FluentSystemIcons.Timer,
                "离开空闲判定",
                "连续无键盘和鼠标操作达到设定时长后自动暂停计时（默认 5 分钟）",
                trailing: ComboBox(
                    idleOptions.Select(o => o.Label).ToArray(),
                    selectedIndex: idleIndex,
                    onSelectedIndexChanged: idx =>
                    {
                        if (idx < 0 || idx >= idleOptions.Count || idx == idleIndex || isBusy) return;
                        var chosen = idleOptions[idx];
                        var prev = CloneSettings(current);
                        var next = CloneSettings(current);
                        next.IdleMinutes = chosen.Minutes;
                        _ = SaveSettingsWithRollbackAsync(
                            prev,
                            next,
                            $"离开空闲判定已更新为 {chosen.Label}");
                    })
                    .Width(ControlColumnWidth)
                    .IsEnabled(!isBusy)
                    .AutomationName("离开空闲判定")));

            var filterModeDesc = current.AllowlistEnabled
                ? "白名单模式：仅记录下方名单内的应用，其余应用均不参与统计"
                : "排除名单（默认）：不记录下方名单内的应用，其余应用正常统计";

            var filterModeCard = WrapAnchor("filter", SettingsRowCard(
                FluentSystemIcons.Filter,
                "应用统计过滤模式",
                filterModeDesc,
                trailing: ToggleSwitch(
                    isOn: current.AllowlistEnabled,
                    onIsOnChanged: nextAllow =>
                    {
                        if (nextAllow == current.AllowlistEnabled || isBusy) return;
                        if (nextAllow && current.AllowedApps.Count == 0)
                        {
                            setConfirmEmptyAllowlist(true);
                            return;
                        }

                        setConfirmEmptyAllowlist(false);
                        setManualExeError(null);
                        var prev = CloneSettings(current);
                        var next = CloneSettings(current);
                        next.AllowlistEnabled = nextAllow;
                        _ = SaveSettingsWithRollbackAsync(
                            prev,
                            next,
                            nextAllow ? "已切换为白名单模式" : "已切换为排除名单模式");
                    },
                    onContent: "白名单",
                    offContent: "排除名单")
                    .MinWidth(0)
                    .IsEnabled(!isBusy && !confirmEmptyAllowlist)
                    .AutomationName("应用统计过滤模式")
                    .Set(ts =>
                    {
                        if (ts.IsOn != current.AllowlistEnabled)
                        {
                            ts.IsOn = current.AllowlistEnabled;
                        }
                    })));

            var filterManagerCard = BuildFilterManagerCard(
                current,
                manualExe,
                manualExeError,
                v =>
                {
                    setManualExe(v);
                    if (manualExeError is not null) setManualExeError(null);
                },
                isBusy,
                isMedium,
                onAddKnown: exe => _ = AddAppToActiveFilterAsync(current, exe, clearInput: false),
                onAddManual: () => _ = AddAppToActiveFilterAsync(current, manualExe, clearInput: true),
                onRemove: exe => _ = RemoveAppFromActiveFilterAsync(current, exe));

            var recordCards = new List<Element> { tzCard, dayStartCard, idleCard, filterModeCard };
            if (confirmEmptyAllowlist && !current.AllowlistEnabled && current.AllowedApps.Count == 0)
            {
                recordCards.Add(BuildEmptyAllowlistConfirmPanel(
                    isBusy,
                    onCancel: () => setConfirmEmptyAllowlist(false),
                    onConfirm: () =>
                    {
                        setConfirmEmptyAllowlist(false);
                        setManualExeError(null);
                        var prev = CloneSettings(current);
                        var next = CloneSettings(current);
                        next.AllowlistEnabled = true;
                        _ = SaveSettingsWithRollbackAsync(
                            prev,
                            next,
                            "已切换为白名单模式");
                    }));
            }

            pageItems.Add(VStack(4, recordCards.ToArray()).WithKey("settings-grp-record"));
            pageItems.Add(filterManagerCard.Margin(0, 12, 0, 0).WithKey("settings-filter-manager"));

            // ════════════════════════════════════════════════════════════════
            // 分组 3：隐私与数据（右侧按钮总宽严格对齐 216px 列轴；危险按钮独立 Key 防资源串色）
            // ════════════════════════════════════════════════════════════════
            pageItems.Add(GroupTitle("隐私与数据"));

            var storageDesc =
                $"{current.DataDir}\n" +
                $"数据库体积 {FormatBytes(current.DbSizeBytes)} · 结构版本 v{current.SchemaVersion} · 仅存本机，不记录按键内容与窗口标题";

            var storageCard = WrapAnchor("storage", SettingsRowCard(
                FluentSystemIcons.Database,
                "本地存储",
                storageDesc,
                trailing: HStack(8,
                    Button("打开数据目录", () => _ = OpenFolderSafeAsync("data"))
                        .Width(116)
                        .IsEnabled(!isBusy)
                        .AutomationName("打开本地数据目录"),
                    Button("打开日志", () => _ = OpenFolderSafeAsync("logs"))
                        .Width(92)
                        .IsEnabled(!isBusy)
                        .AutomationName("打开本地日志目录")
                ).VAlign(VerticalAlignment.Center)));

            var exportCard = WrapAnchor("export", SettingsRowCard(
                FluentSystemIcons.ArrowExport,
                "导出全部数据",
                "基于 SQLite 只读一致性快照导出本地记录，用于个人备份或外部分析",
                trailing: HStack(8,
                    Button("导出 CSV", () => _ = ExportDataAsync("csv"))
                        .Width(104)
                        .IsEnabled(!isBusy)
                        .AutomationName("导出全部数据为 CSV"),
                    Button("导出 JSON", () => _ = ExportDataAsync("json"))
                        .Width(104)
                        .IsEnabled(!isBusy)
                        .AutomationName("导出全部数据为 JSON")
                ).VAlign(VerticalAlignment.Center)));

            var clearCard = WrapAnchor("clear", SettingsRowCard(
                FluentSystemIcons.Delete,
                "清除全部记录",
                "永久清空数据库中的所有应用使用记录与键鼠汇总，保留配置文件与过滤名单",
                trailing: confirmClear
                    ? Button("取消", () => setConfirmClear(false))
                        .Width(124)
                        .IsEnabled(!isBusy)
                        .AutomationName("取消清除全部数据")
                        .WithKey("settings-clear-cancel")
                    : Button("删除全部数据", () => setConfirmClear(true))
                        .Width(124)
                        .IsEnabled(!isBusy)
                        .AutomationName("删除全部使用记录")
                        .Resources(r => r
                            .Set("ButtonBackground", UsageCharts.CardBackground)
                            .Set("ButtonBackgroundPointerOver", Theme.SystemCriticalBackground)
                            .Set("ButtonBackgroundPressed", Theme.SystemCriticalBackground)
                            .Set("ButtonBorderBrush", UsageCharts.SystemCritical)
                            .Set("ButtonBorderBrushPointerOver", UsageCharts.SystemCritical)
                            .Set("ButtonBorderBrushPressed", UsageCharts.SystemCritical)
                            .Set("ButtonForeground", UsageCharts.SystemCritical)
                            .Set("ButtonForegroundPointerOver", UsageCharts.SystemCritical)
                            .Set("ButtonForegroundPressed", UsageCharts.SystemCritical))
                        .WithKey("settings-clear-trigger")));

            var privacyCards = new List<Element> { storageCard, exportCard, clearCard };
            if (confirmClear)
            {
                privacyCards.Add(BuildClearConfirmPanel(
                    isBusy,
                    isClearing,
                    onCancel: () => setConfirmClear(false),
                    onConfirm: () => _ = ExecuteClearAllAsync()));
            }

            pageItems.Add(VStack(4, privacyCards.ToArray()).WithKey("settings-grp-privacy"));

            // ════════════════════════════════════════════════════════════════
            // 分组 4：关于
            // ════════════════════════════════════════════════════════════════
            pageItems.Add(GroupTitle("关于"));
            pageItems.Add(WrapAnchor("about", BuildAboutCard(current.Version, aboutExpanded, setAboutExpanded))
                .WithKey("settings-about"));
        }

        var contentColumn = FlexColumn(pageItems.ToArray())
            .FlexPadding(pageInset, 24, pageInset, 36)
            .HAlign(HorizontalAlignment.Stretch);

        var scrollViewer = ScrollViewer(contentColumn)
            .HorizontalScrollMode(ScrollMode.Disabled)
            .Landmark(AutomationLandmarkType.Main)
            .Set(sv =>
            {
                sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
                sv.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            });

        var effectiveDark = (settings?.Theme ?? AppThemeStore.ThemeMode) switch
        {
            "dark" => true,
            "light" => false,
            _ => systemIsDark
        };

        var customColorDialog = BuildCustomColorDialog(
            isOpen: customColorDialogOpen,
            isDark: effectiveDark,
            draftColor: customDraftColor,
            onDraftColorChanged: setCustomDraftColor,
            onClosed: result =>
            {
                setCustomColorDialogOpen(false);
                if (result == ContentDialogResult.Primary && settings is not null)
                {
                    ApplyManualAccentColor(settings, AccentPalette.ToHex(customDraftColor));
                }
            });

        return Grid(
            columns: [GridSize.Star()],
            rows: [GridSize.Star()],
            scrollViewer,
            customColorDialog);
    }

    // ── 分组标题与 Fluent 2 SettingsCard 行 ──

    private static Element GroupTitle(string title, bool firstGroup = false) =>
        BodyStrong(title)
            .SemiBold()
            .Foreground(Theme.PrimaryText)
            .HeadingLevel(AutomationHeadingLevel.Level2)
            .Margin(0, firstGroup ? 0 : 24, 0, 8);

    private static Element SettingsRowCard(
        string iconGlyph,
        string title,
        string description,
        Element trailing)
    {
        var iconView = FluentSystemIcons.Glyph(iconGlyph, size: 20, foreground: Theme.PrimaryText)
            .HAlign(HorizontalAlignment.Center)
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 0);

        var rowGrid = (Grid(
            columns: [GridSize.Px(24), GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            iconView,
            VStack(2,
                BodyStrong(title)
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(Theme.PrimaryText),
                Caption(description)
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(Theme.SecondaryText)
            )
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 1),
            trailing
                .HAlign(HorizontalAlignment.Right)
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 2)
        ) with
        {
            ColumnSpacing = 16
        })
        .HAlign(HorizontalAlignment.Stretch);

        return Border(rowGrid)
            .MinHeight(68)
            .Padding(16, 14, 16, 14)
            .CornerRadius(8)
            .Background(UsageCharts.CardBackground)
            .WithBorder(UsageCharts.CardStroke, 1)
            .HAlign(HorizontalAlignment.Stretch)
            .Set(b => b.BackgroundSizing = BackgroundSizing.InnerBorderEdge);
    }

    private static Element BuildDaemonCard(
        SettingsDto current,
        bool isBusy,
        bool showDetails,
        Action<bool> setShowDetails,
        Action onLaunch,
        Action onResume,
        Action<uint?, bool, string> onPause,
        Action onRefresh)
    {
        var daemon = current.Daemon;
        string statusDesc;
        string? techDetail = null;
        Element primaryControls;

        var refreshBtn = Button(
            FluentSystemIcons.Glyph(FluentSystemIcons.ArrowSync, size: 16, foreground: Theme.PrimaryText),
            onRefresh)
            .SubtleButton()
            .Size(32, 32)
            .Padding(0)
            .IsEnabled(!isBusy)
            .ToolTip("刷新后台记录状态")
            .AutomationName("刷新后台记录状态");

        if (!daemon.Running)
        {
            statusDesc = "未运行 · 启动后在后台低占用记录应用使用时长与键鼠统计";
            primaryControls = HStack(8,
                Button("启动后台记录", onLaunch)
                    .AccentButton()
                    .IsEnabled(!isBusy)
                    .AutomationName("启动后台记录"),
                refreshBtn
            ).VAlign(VerticalAlignment.Center);
        }
        else if (daemon.Paused)
        {
            var pauseText = string.IsNullOrWhiteSpace(daemon.PauseStatusText)
                ? "已暂停记录"
                : daemon.PauseStatusText;
            var flushSuffix = string.IsNullOrWhiteSpace(daemon.LastFlushLabel) ? "刚刚" : daemon.LastFlushLabel;
            statusDesc = pauseText;
            techDetail = $"PID {daemon.Pid} · 上次落盘：{flushSuffix}";
            primaryControls = HStack(8,
                Button("继续记录", onResume)
                    .AccentButton()
                    .Width(104)
                    .IsEnabled(!isBusy)
                    .AutomationName("继续后台记录"),
                refreshBtn
            ).VAlign(VerticalAlignment.Center);
        }
        else
        {
            var verSuffix = string.IsNullOrWhiteSpace(daemon.Version) ? string.Empty : $" · v{daemon.Version}";
            var flushSuffix = string.IsNullOrWhiteSpace(daemon.LastFlushLabel) ? "刚刚" : daemon.LastFlushLabel;
            statusDesc = "正在后台低占用记录本机活跃时长与键鼠次数";
            techDetail = $"PID {daemon.Pid}{verSuffix} · 上次落盘：{flushSuffix}";
            primaryControls = (FlexRow(
                Button("暂停 30 分钟", () => onPause(30, false, "30 分钟"))
                    .IsEnabled(!isBusy)
                    .AutomationName("暂停记录 30 分钟"),
                Button("暂停 1 小时", () => onPause(60, false, "1 小时"))
                    .IsEnabled(!isBusy)
                    .AutomationName("暂停记录 1 小时"),
                Button("直到明天", () => onPause(null, true, "直到明天"))
                    .IsEnabled(!isBusy)
                    .AutomationName("暂停记录直到明天"),
                refreshBtn
            ) with
            {
                Wrap = FlexWrap.Wrap,
                ColumnGap = 8,
                RowGap = 6,
                AlignItems = FlexAlign.Center,
                JustifyContent = FlexJustify.End
            });
        }

        var iconView = FluentSystemIcons.Glyph(FluentSystemIcons.Shield, size: 20, foreground: Theme.PrimaryText)
            .HAlign(HorizontalAlignment.Center)
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 0);

        var descElements = new List<Element>
        {
            BodyStrong("后台记录")
                .TextWrapping(TextWrapping.WrapWholeWords)
                .Foreground(Theme.PrimaryText),
            Caption(statusDesc)
                .TextWrapping(TextWrapping.WrapWholeWords)
                .Foreground(Theme.SecondaryText)
        };

        if (techDetail is not null)
        {
            descElements.Add(
                HStack(8,
                    Button(showDetails ? "收起详情" : "详情", () => setShowDetails(!showDetails))
                        .SubtleButton()
                        .Padding(6, 1, 6, 1)
                        .MinHeight(24)
                        .AutomationName(showDetails ? "收起后台记录详情" : "查看后台记录详情"),
                    showDetails
                        ? Caption(techDetail).Foreground(Theme.TertiaryText).VAlign(VerticalAlignment.Center)
                        : Empty()
                ).VAlign(VerticalAlignment.Center));
        }

        var rowGrid = (Grid(
            columns: [GridSize.Px(24), GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            iconView,
            VStack(2, descElements.ToArray())
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 1),
            primaryControls
                .HAlign(HorizontalAlignment.Right)
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 2)
        ) with
        {
            ColumnSpacing = 16
        })
        .HAlign(HorizontalAlignment.Stretch);

        return Border(rowGrid)
            .MinHeight(68)
            .Padding(16, 14, 16, 14)
            .CornerRadius(8)
            .Background(UsageCharts.CardBackground)
            .WithBorder(UsageCharts.CardStroke, 1)
            .HAlign(HorizontalAlignment.Stretch)
            .Set(b => b.BackgroundSizing = BackgroundSizing.InnerBorderEdge);
    }

    private static Element BuildFilterManagerCard(
        SettingsDto current,
        string manualExe,
        string? manualExeError,
        Action<string> setManualExe,
        bool isBusy,
        bool isMedium,
        Action<string> onAddKnown,
        Action onAddManual,
        Action<string> onRemove)
    {
        var isAllowlist = current.AllowlistEnabled;
        var activeList = isAllowlist ? current.AllowedApps : current.ExcludedApps;
        var modeName = isAllowlist ? "白名单" : "排除名单";
        var modeKey = isAllowlist ? "allow" : "exclude";

        var knownByExe = new Dictionary<string, KnownAppDto>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in current.KnownApps)
        {
            if (!string.IsNullOrWhiteSpace(app.ExeName) && !knownByExe.ContainsKey(app.ExeName))
            {
                knownByExe[app.ExeName] = app;
            }
        }

        var availableKnown = current.KnownApps
            .Where(a => !string.IsNullOrWhiteSpace(a.ExeName)
                        && !activeList.Any(x => x.Equals(a.ExeName, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var knownLabels = new List<string>(availableKnown.Count + 1)
        {
            availableKnown.Count > 0 ? "从已知应用快速添加..." : "暂无可添加的已知应用"
        };
        foreach (var app in availableKnown)
        {
            var label = string.Equals(app.Name, app.ExeName, StringComparison.OrdinalIgnoreCase)
                ? app.ExeName
                : $"{app.Name} ({app.ExeName})";
            knownLabels.Add(label);
        }

        var headerSection = VStack(2,
            BodyStrong($"{modeName}管理（共 {activeList.Count} 项）")
                .Foreground(Theme.PrimaryText),
            Caption("按进程可执行文件名大小写不敏感匹配；排除名单与白名单独立保存，互不覆盖。")
                .TextWrapping(TextWrapping.WrapWholeWords)
                .Foreground(Theme.SecondaryText)
        );

        var knownCombo = ComboBox(
            knownLabels.ToArray(),
            selectedIndex: 0,
            onSelectedIndexChanged: idx =>
            {
                if (idx <= 0 || idx > availableKnown.Count || isBusy) return;
                onAddKnown(availableKnown[idx - 1].ExeName);
            })
            .HAlign(HorizontalAlignment.Stretch)
            .IsEnabled(!isBusy && availableKnown.Count > 0)
            .AutomationName($"从已知应用添加到{modeName}");

        var manualTextBox = TextBox(
            manualExe,
            setManualExe,
            placeholderText: "手动输入进程名，如 Code.exe")
            .IsEnabled(!isBusy)
            .HAlign(HorizontalAlignment.Stretch)
            .AutomationName($"手动输入要添加到{modeName}的进程名")
            .OnKeyDown((_, e) =>
            {
                if (e.Key == VirtualKey.Enter)
                {
                    e.Handled = true;
                    onAddManual();
                }
            });

        var addButton = Button(
            HStack(8,
                FluentSystemIcons.Glyph(FluentSystemIcons.Add, size: 16),
                Body("添加")
            ).VAlign(VerticalAlignment.Center),
            onAddManual)
            .MinWidth(84)
            .IsEnabled(!isBusy)
            .AutomationName($"添加到{modeName}");

        Element errorHint = !string.IsNullOrEmpty(manualExeError)
            ? Caption(manualExeError)
                .Foreground(UsageCharts.SystemCritical)
                .TextWrapping(TextWrapping.WrapWholeWords)
                .LiveRegion()
                .Margin(0, 4, 0, 0)
            : Empty();

        Element addControls;
        if (isMedium)
        {
            var children = new List<Element>
            {
                knownCombo.Grid(row: 0, column: 0),
                manualTextBox.Grid(row: 0, column: 1),
                addButton.Grid(row: 0, column: 2)
            };
            if (!string.IsNullOrEmpty(manualExeError))
            {
                children.Add(errorHint.Grid(row: 1, column: 1, columnSpan: 2));
            }

            addControls = (Grid(
                columns: [GridSize.Star(1.1), GridSize.Star(1), GridSize.Auto],
                rows: [GridSize.Auto, GridSize.Auto],
                children.ToArray()
            ) with
            {
                ColumnSpacing = 8
            })
            .Margin(0, 12, 0, 0)
            .HAlign(HorizontalAlignment.Stretch);
        }
        else
        {
            var manualRow = (Grid(
                columns: [GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto],
                manualTextBox.Grid(column: 0),
                addButton.Grid(column: 1)
            ) with
            {
                ColumnSpacing = 8
            })
            .HAlign(HorizontalAlignment.Stretch);

            addControls = VStack(8, knownCombo, manualRow, errorHint)
                .Margin(0, 12, 0, 0)
                .HAlign(HorizontalAlignment.Stretch);
        }

        Element listContent;
        if (activeList.Count == 0)
        {
            if (isAllowlist)
            {
                listContent = Border(
                    HStack(8,
                        FluentSystemIcons.Glyph(FluentSystemIcons.Warning, size: 16, foreground: Theme.SystemCaution)
                            .VAlign(VerticalAlignment.Center),
                        Caption("白名单当前为空：在添加至少一个进程名之前，后台不会记录任何应用的使用数据。")
                            .TextWrapping(TextWrapping.WrapWholeWords)
                            .Foreground(Theme.PrimaryText)
                            .VAlign(VerticalAlignment.Center)
                    )
                )
                .Background(Theme.SystemCautionBackground)
                .WithBorder(UsageCharts.CardStroke, 1)
                .CornerRadius(4)
                .Padding(12, 8, 12, 8)
                .Margin(0, 12, 0, 0);
            }
            else
            {
                listContent = Caption("当前排除名单为空，所有前台应用都会正常参与屏幕时间统计。")
                    .Foreground(Theme.SecondaryText)
                    .Margin(0, 12, 0, 0);
            }
        }
        else
        {
            var rows = new List<Element>(activeList.Count * 2);
            for (var i = 0; i < activeList.Count; i++)
            {
                if (i > 0)
                {
                    rows.Add(Border(Empty())
                        .Height(1)
                        .Background(Theme.DividerStroke)
                        .WithKey($"filter-sep-{modeKey}-{i}"));
                }

                var exe = activeList[i];
                var hasKnown = knownByExe.TryGetValue(exe, out var known)
                    && !string.Equals(known.Name, exe, StringComparison.OrdinalIgnoreCase);

                Element labelView = hasKnown
                    ? VStack(2,
                        Body(known!.Name)
                            .TextTrimming(TextTrimming.CharacterEllipsis)
                            .Foreground(Theme.PrimaryText),
                        Caption(exe)
                            .Foreground(Theme.SecondaryText))
                    : Body(exe)
                        .TextTrimming(TextTrimming.CharacterEllipsis)
                        .Foreground(Theme.PrimaryText);

                var removeBtn = Button(
                    FluentSystemIcons.Glyph(FluentSystemIcons.Dismiss, size: 12, foreground: Theme.SecondaryText),
                    () => onRemove(exe))
                    .SubtleButton()
                    .Padding(0)
                    .Size(32, 32)
                    .IsEnabled(!isBusy)
                    .ToolTip($"从{modeName}移除 {exe}")
                    .AutomationName($"从{modeName}移除 {exe}");

                rows.Add(
                    (Grid(
                        columns: [GridSize.Px(20), GridSize.Star(), GridSize.Auto],
                        rows: [GridSize.Auto],
                        FluentSystemIcons.Glyph(FluentSystemIcons.Apps, size: 16, foreground: Theme.SecondaryText)
                            .HAlign(HorizontalAlignment.Center)
                            .VAlign(VerticalAlignment.Center)
                            .Grid(column: 0),
                        labelView
                            .VAlign(VerticalAlignment.Center)
                            .Grid(column: 1),
                        removeBtn
                            .VAlign(VerticalAlignment.Center)
                            .Grid(column: 2)
                    ) with
                    {
                        ColumnSpacing = 12
                    })
                    .MinHeight(44)
                    .Padding(4, 6, 0, 6)
                    .HAlign(HorizontalAlignment.Stretch)
                    .WithKey($"filter-{modeKey}-{exe.ToLowerInvariant()}"));
            }

            listContent = VStack(0, rows.ToArray())
                .Margin(0, 12, 0, 0)
                .HAlign(HorizontalAlignment.Stretch);
        }

        return Border(VStack(0, headerSection, addControls, listContent))
            .Padding(16, 16, 16, 16)
            .CornerRadius(8)
            .Background(UsageCharts.CardBackground)
            .WithBorder(UsageCharts.CardStroke, 1)
            .HAlign(HorizontalAlignment.Stretch)
            .Set(b => b.BackgroundSizing = BackgroundSizing.InnerBorderEdge);
    }

    private static Element BuildEmptyAllowlistConfirmPanel(
        bool isBusy,
        Action onCancel,
        Action onConfirm)
    {
        var body = (Grid(
            columns: [GridSize.Px(24), GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            FluentSystemIcons.Glyph(FluentSystemIcons.Warning, filled: true, size: 20, foreground: Theme.SystemCaution)
                .HAlign(HorizontalAlignment.Center)
                .VAlign(VerticalAlignment.Top)
                .Margin(0, 2, 0, 0)
                .Grid(column: 0),
            VStack(4,
                BodyStrong("确认切换为白名单模式？")
                    .Foreground(Theme.PrimaryText),
                Caption("白名单当前为空，切换后将不记录任何应用。你可以确认切换后再添加进程，或取消并继续使用排除名单。")
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(Theme.SecondaryText)
            )
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 1),
            HStack(8,
                Button("取消", onCancel)
                    .Width(84)
                    .IsEnabled(!isBusy)
                    .AutomationName("取消切换为白名单模式")
                    .WithKey("settings-allowlist-confirm-cancel"),
                Button("确认切换", onConfirm)
                    .AccentButton()
                    .Width(104)
                    .IsEnabled(!isBusy)
                    .AutomationName("确认切换为白名单模式")
                    .WithKey("settings-allowlist-confirm-ok")
            )
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 2)
        ) with
        {
            ColumnSpacing = 16
        })
        .HAlign(HorizontalAlignment.Stretch);

        return Border(body)
            .Padding(16, 14, 16, 14)
            .CornerRadius(8)
            .Background(Theme.SystemCautionBackground)
            .WithBorder(UsageCharts.CardStroke, 1)
            .HAlign(HorizontalAlignment.Stretch)
            .Set(b => b.BackgroundSizing = BackgroundSizing.InnerBorderEdge)
            .WithKey("settings-allowlist-confirm");
    }

    private static Element BuildClearConfirmPanel(
        bool isBusy,
        bool isClearing,
        Action onCancel,
        Action onConfirm)
    {
        var body = (Grid(
            columns: [GridSize.Px(24), GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            FluentSystemIcons.Glyph(FluentSystemIcons.Warning, filled: true, size: 20, foreground: UsageCharts.SystemCritical)
                .HAlign(HorizontalAlignment.Center)
                .VAlign(VerticalAlignment.Top)
                .Margin(0, 2, 0, 0)
                .Grid(column: 0),
            VStack(4,
                BodyStrong("确认永久删除全部本地记录？")
                    .Foreground(Theme.PrimaryText),
                Caption("此操作不可撤销。删除期间系统会先确认暂停后台采集、事务清空数据库并重置后台内存缓存，确保旧记录不会回流。")
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(Theme.SecondaryText)
            )
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 1),
            HStack(8,
                Button("取消", onCancel)
                    .Width(84)
                    .IsEnabled(!isBusy)
                    .AutomationName("取消永久删除")
                    .WithKey("settings-confirm-cancel"),
                Button(isClearing ? "正在清除..." : "确认永久删除", onConfirm)
                    .Width(124)
                    .IsEnabled(!isBusy)
                    .AutomationName("确认永久删除全部本地记录")
                    .Resources(r => r
                        .Set("ButtonBackground", UsageCharts.SystemCritical)
                        .Set("ButtonBackgroundPointerOver", UsageCharts.SystemCritical)
                        .Set("ButtonBackgroundPressed", UsageCharts.SystemCritical)
                        .Set("ButtonBorderBrush", UsageCharts.SystemCritical)
                        .Set("ButtonBorderBrushPointerOver", UsageCharts.SystemCritical)
                        .Set("ButtonBorderBrushPressed", UsageCharts.SystemCritical)
                        .Set("ButtonForeground", UsageCharts.TextOnAccent)
                        .Set("ButtonForegroundPointerOver", UsageCharts.TextOnAccent)
                        .Set("ButtonForegroundPressed", UsageCharts.TextOnAccent))
                    .WithKey("settings-confirm-delete")
            )
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 2)
        ) with
        {
            ColumnSpacing = 16
        })
        .HAlign(HorizontalAlignment.Stretch);

        return Border(body)
            .Padding(16, 14, 16, 14)
            .CornerRadius(8)
            .Background(Theme.SystemCriticalBackground)
            .WithBorder(UsageCharts.SystemCritical, 1)
            .HAlign(HorizontalAlignment.Stretch)
            .Set(b => b.BackgroundSizing = BackgroundSizing.InnerBorderEdge);
    }

    private static Element BuildAccentColorCard(
        SettingsDto current,
        bool isBusy,
        bool isHighContrast,
        bool expanded,
        Action<bool> setExpanded,
        Action<string> onModeChanged,
        Action<string> onSelectHex,
        Action onOpenCustomPicker)
    {
        var isManual = string.Equals(
            AppThemeStore.NormalizeAccentMode(current.AccentMode),
            AppThemeStore.AccentModeManual,
            StringComparison.Ordinal);
        var modeIndex = isManual ? 1 : 0;
        var activeManualHex = isManual ? AccentPalette.NormalizeHex(current.AccentColor) : null;
        var effectivePreviewHex = activeManualHex ?? AppThemeStore.EffectiveBaseHex;
        var hasPreviewColor = AccentPalette.TryParseHex(effectivePreviewHex, out var previewColor);

        string subtitleText;
        if (isHighContrast)
        {
            subtitleText = "当前处于高对比度模式，界面强调色遵循 Windows 系统高对比度方案";
        }
        else if (isManual && activeManualHex is not null)
        {
            var displayName = AccentPalette.GetDisplayName(activeManualHex);
            subtitleText = string.Equals(displayName, activeManualHex, StringComparison.OrdinalIgnoreCase)
                ? $"手动指定主题色（{activeManualHex}）"
                : $"手动指定主题色（{displayName} · {activeManualHex}）";
        }
        else
        {
            subtitleText = "默认自动跟随 Windows 系统主题色，可展开手动切换";
        }

        var previewDot = Border(Empty())
            .Size(16, 16)
            .CornerRadius(4)
            .WithBorder(UsageCharts.CardStroke, 1)
            .VAlign(VerticalAlignment.Center)
            .ToolTip($"当前主题色：{effectivePreviewHex}")
            .AccessibilityHidden();
        previewDot = (!isHighContrast && hasPreviewColor)
            ? previewDot.Background(new SolidColorBrush(previewColor))
            : previewDot.Background(Theme.Accent);

        var headerRow = (Grid(
            columns: [GridSize.Px(24), GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            FluentSystemIcons.Glyph(FluentSystemIcons.Color, size: 20, foreground: Theme.PrimaryText)
                .HAlign(HorizontalAlignment.Center)
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 0),
            VStack(2,
                BodyStrong("主题色")
                    .Foreground(Theme.PrimaryText),
                Caption(subtitleText)
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(Theme.SecondaryText)
            )
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 1),
            HStack(10,
                previewDot,
                ComboBox(
                    AccentModeLabels,
                    selectedIndex: modeIndex,
                    onSelectedIndexChanged: idx =>
                    {
                        if (idx < 0 || idx >= AccentModeValues.Length || idx == modeIndex || isBusy) return;
                        onModeChanged(AccentModeValues[idx]);
                    })
                    .Width(148)
                    .IsEnabled(!isBusy)
                    .AutomationName("主题色模式")
            )
            .VAlign(VerticalAlignment.Center)
            .Margin(0, 0, 4, 0)
            .Grid(column: 2)
        ) with
        {
            ColumnSpacing = 16
        })
        .Padding(0, 12, 0, 12)
        .HAlign(HorizontalAlignment.Stretch);

        var bodySections = new List<Element>();

        // 1. 最近使用的颜色（最多 5 项，与 Windows 11 设置页一致）
        var recentNormalized = new List<string>(5);
        foreach (var raw in current.RecentAccentColors)
        {
            var norm = AccentPalette.NormalizeHex(raw);
            if (norm is not null && !recentNormalized.Contains(norm, StringComparer.OrdinalIgnoreCase))
            {
                recentNormalized.Add(norm);
                if (recentNormalized.Count >= 5) break;
            }
        }

        if (recentNormalized.Count > 0)
        {
            var recentSwatches = new Element[recentNormalized.Count];
            for (var i = 0; i < recentNormalized.Count; i++)
            {
                var hex = recentNormalized[i];
                var name = AccentPalette.GetDisplayName(hex);
                var selected = isManual && string.Equals(activeManualHex, hex, StringComparison.OrdinalIgnoreCase);
                recentSwatches[i] = BuildColorSwatchTile(
                    key: $"swatch-recent-{hex}",
                    hex: hex,
                    label: name,
                    isSelected: selected,
                    isEnabled: !isBusy,
                    onClick: () => onSelectHex(hex));
            }

            bodySections.Add(
                VStack(8,
                    Body("最近使用的颜色").Foreground(Theme.PrimaryText),
                    (FlexRow(recentSwatches) with
                    {
                        Wrap = FlexWrap.Wrap,
                        ColumnGap = 4,
                        RowGap = 4
                    })
                    .HAlign(HorizontalAlignment.Left)
                )
                .Margin(0, 0, 0, 16)
                .WithKey("accent-recent-group"));
        }

        // 2. Windows 颜色（官方 48 色网格：9 列 × 5 行 + 末行 3 色，窄窗自动折行）
        var winSwatches = new Element[AccentPalette.WindowsColors.Length];
        for (var i = 0; i < AccentPalette.WindowsColors.Length; i++)
        {
            var sw = AccentPalette.WindowsColors[i];
            var selected = isManual && string.Equals(activeManualHex, sw.Hex, StringComparison.OrdinalIgnoreCase);
            winSwatches[i] = BuildColorSwatchTile(
                key: $"swatch-win-{sw.Hex}",
                hex: sw.Hex,
                label: sw.Name,
                isSelected: selected,
                isEnabled: !isBusy,
                onClick: () => onSelectHex(sw.Hex));
        }

        bodySections.Add(
            VStack(8,
                Body("Windows 颜色").Foreground(Theme.PrimaryText),
                (FlexRow(winSwatches) with
                {
                    Wrap = FlexWrap.Wrap,
                    ColumnGap = 4,
                    RowGap = 4
                })
                .MaxWidth(416)
                .HAlign(HorizontalAlignment.Left)
            )
            .WithKey("accent-windows-group"));

        // 3. 自定义颜色（调用 WinUI 3 原生 ColorPicker 对话框）
        var customRow = (Grid(
            columns: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            FluentSystemIcons.Glyph(FluentSystemIcons.Eyedropper, size: 18, foreground: Theme.SecondaryText)
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 0),
            VStack(2,
                Body("自定义颜色").Foreground(Theme.PrimaryText),
                Caption("使用 WinUI 3 原生取色器自定义任意十六进制或 RGB 颜色")
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(Theme.SecondaryText)
            )
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 1),
            Button("查看颜色", onOpenCustomPicker)
                .MinWidth(96)
                .IsEnabled(!isBusy)
                .AutomationName("打开自定义颜色取色器")
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 2)
        ) with
        {
            ColumnSpacing = 12
        })
        .Padding(16, 12, 16, 12)
        .HAlign(HorizontalAlignment.Stretch);

        var expanderBody = VStack(0,
            VStack(0, bodySections.ToArray())
                .Padding(16, 16, 16, 16)
                .HAlign(HorizontalAlignment.Stretch),
            Border(Empty()).Height(1).Background(Theme.DividerStroke),
            customRow
        )
        .HAlign(HorizontalAlignment.Stretch);

        return Expander(string.Empty, expanderBody, isExpanded: expanded, onIsExpandedChanged: setExpanded)
            .HeaderContent(headerRow)
            .HorizontalContentAlignment(HorizontalAlignment.Stretch)
            .HAlign(HorizontalAlignment.Stretch)
            .Padding(0)
            .CornerRadius(8);
    }

    private static Element BuildColorSwatchTile(
        string key,
        string hex,
        string label,
        bool isSelected,
        bool isEnabled,
        Action onClick)
    {
        if (!AccentPalette.TryParseHex(hex, out var color))
        {
            color = AccentPalette.DefaultBlueRamp.Base;
        }

        var fillBrush = new SolidColorBrush(color);
        var checkColor = AccentPalette.GetContrastTextColor(color);
        var tooltipText = string.Equals(label, hex, StringComparison.OrdinalIgnoreCase)
            ? hex
            : $"{label} ({hex})";

        Element tileVisual;
        if (isSelected)
        {
            tileVisual = Border(
                Border(
                    FluentSystemIcons.Glyph(
                        FluentSystemIcons.Checkmark,
                        size: 16,
                        foreground: new SolidColorBrush(checkColor))
                )
                .CornerRadius(3)
                .Background(fillBrush)
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Stretch)
            )
            .Padding(2)
            .CornerRadius(6)
            .WithBorder(Theme.PrimaryText, 2)
            .HAlign(HorizontalAlignment.Stretch)
            .VAlign(VerticalAlignment.Stretch);
        }
        else
        {
            tileVisual = Border(Empty())
                .CornerRadius(4)
                .Background(fillBrush)
                .WithBorder(UsageCharts.CardStroke, 1)
                .HAlign(HorizontalAlignment.Stretch)
                .VAlign(VerticalAlignment.Stretch);
        }

        return Button(tileVisual, onClick)
            .SubtleButton()
            .BorderThickness(0)
            .Padding(0)
            .MinWidth(0)
            .MinHeight(0)
            .Size(42, 42)
            .CornerRadius(6)
            .HorizontalContentAlignment(HorizontalAlignment.Stretch)
            .VerticalContentAlignment(VerticalAlignment.Stretch)
            .IsEnabled(isEnabled)
            .ToolTip(tooltipText)
            .AutomationName($"主题色 {tooltipText}{(isSelected ? "，已选中" : string.Empty)}")
            .WithKey(key);
    }

    private static Element BuildCustomColorDialog(
        bool isOpen,
        bool isDark,
        Color draftColor,
        Action<Color> onDraftColorChanged,
        Action<ContentDialogResult> onClosed)
    {
        var hex = AccentPalette.ToHex(draftColor);
        var ramp = AccentPalette.ComputeRamp(draftColor);
        var previewFill = isDark ? ramp.Light2 : ramp.Dark1;
        var previewOnFill = AccentPalette.GetContrastTextColor(previewFill);
        var previewLink = isDark ? ramp.Light3 : ramp.Dark2;

        var previewStrip = Border(
            (Grid(
                columns: [GridSize.Auto, GridSize.Star(), GridSize.Auto],
                rows: [GridSize.Auto],
                Border(Empty())
                    .Size(36, 36)
                    .CornerRadius(4)
                    .Background(new SolidColorBrush(draftColor))
                    .WithBorder(UsageCharts.CardStroke, 1)
                    .Grid(column: 0),
                VStack(2,
                    BodyStrong(hex).Foreground(Theme.PrimaryText),
                    Caption("实时预览（应用后立即生效）").Foreground(Theme.SecondaryText)
                )
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 1),
                HStack(8,
                    Border(
                        Caption("主按钮")
                            .SemiBold()
                            .Foreground(new SolidColorBrush(previewOnFill))
                    )
                    .Background(new SolidColorBrush(previewFill))
                    .CornerRadius(4)
                    .Padding(10, 4, 10, 4)
                    .VAlign(VerticalAlignment.Center),
                    Caption("强调文字")
                        .SemiBold()
                        .Foreground(new SolidColorBrush(previewLink))
                        .VAlign(VerticalAlignment.Center)
                )
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 2)
            ) with
            {
                ColumnSpacing = 12
            })
        )
        .Padding(12)
        .CornerRadius(6)
        .Background(UsageCharts.CardBackground)
        .WithBorder(UsageCharts.CardStroke, 1);

        var picker = ColorPicker(draftColor, onDraftColorChanged)
            .ColorSpectrumShape(ColorSpectrumShape.Box)
            .ColorSpectrumVisible(true)
            .ColorSliderVisible(true)
            .HexInputVisible(true)
            .ColorChannelTextInputVisible(false)
            .MoreButtonVisible(true)
            .AlphaEnabled(false)
            .HAlign(HorizontalAlignment.Center);

        var dialogBody = ScrollViewer(
            VStack(12, previewStrip, picker)
                .MinWidth(320)
                .Padding(0, 4, 8, 4))
            .MaxHeight(500)
            .HorizontalScrollMode(ScrollMode.Disabled)
            .Set(sv =>
            {
                sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                sv.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            });

        return (ContentDialog("选择自定义主题色", dialogBody, primaryButtonText: "应用") with
        {
            IsOpen = isOpen,
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            OnClosed = onClosed
        }).WithKey("settings-custom-color-dialog");
    }

    private static List<string> PushRecentAccentColor(IReadOnlyList<string> existing, string hex)
    {
        var list = new List<string>(5) { hex };
        foreach (var raw in existing)
        {
            var norm = AccentPalette.NormalizeHex(raw);
            if (norm is not null && !list.Contains(norm, StringComparer.OrdinalIgnoreCase))
            {
                list.Add(norm);
                if (list.Count >= 5) break;
            }
        }
        return list;
    }

    private static Element BuildAboutCard(string version, bool expanded, Action<bool> setExpanded)
    {
        var logoElement = BuildAppLogo(28);
        var versionText = string.IsNullOrWhiteSpace(version) ? "0.1.0" : version;

        var headerRow = (Grid(
            columns: [GridSize.Px(28), GridSize.Star(), GridSize.Auto],
            rows: [GridSize.Auto],
            logoElement
                .HAlign(HorizontalAlignment.Center)
                .VAlign(VerticalAlignment.Center)
                .Grid(column: 0),
            VStack(2,
                BodyStrong("关于 FluentTime")
                    .Foreground(Theme.PrimaryText),
                Caption("Windows 11 原生屏幕使用时间工具 · 完全离线 · GPL-3.0 开源许可")
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(Theme.SecondaryText)
            )
            .VAlign(VerticalAlignment.Center)
            .Grid(column: 1),
            Caption($"v{versionText}")
                .Foreground(Theme.SecondaryText)
                .VAlign(VerticalAlignment.Center)
                .Margin(0, 0, 4, 0)
                .Grid(column: 2)
        ) with
        {
            ColumnSpacing = 16
        })
        .Padding(0, 12, 0, 12)
        .HAlign(HorizontalAlignment.Stretch);

        var creditRows = new List<Element>(Credits.Length * 2);
        for (var i = 0; i < Credits.Length; i++)
        {
            if (i > 0)
            {
                creditRows.Add(Border(Empty())
                    .Height(1)
                    .Background(Theme.DividerStroke)
                    .WithKey($"credit-sep-{i}"));
            }

            var c = Credits[i];
            creditRows.Add(
                (Grid(
                    columns: [GridSize.Star(), GridSize.Auto],
                    rows: [GridSize.Auto],
                    VStack(2,
                        Body(c.Name)
                            .Foreground(Theme.PrimaryText),
                        Caption(c.Role)
                            .TextWrapping(TextWrapping.WrapWholeWords)
                            .Foreground(Theme.SecondaryText)
                    )
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 0),
                    Border(
                        Caption(c.License).Foreground(Theme.SecondaryText)
                    )
                    .Background(Theme.SubtleFill)
                    .CornerRadius(4)
                    .Padding(8, 2, 8, 2)
                    .VAlign(VerticalAlignment.Center)
                    .Grid(column: 1)
                ) with
                {
                    ColumnSpacing = 12
                })
                .Padding(16, 10, 16, 10)
                .HAlign(HorizontalAlignment.Stretch)
                .WithKey($"credit-{c.Name}"));
        }

        var detailsBody = VStack(0,
            VStack(4,
                BodyStrong("隐私与开源说明").Foreground(Theme.PrimaryText),
                Caption("FluentTime 基于 Rust 双进程内核与 Microsoft.UI.Reactor（.NET 10 Native AOT）构建，遵循 GPL-3.0-only 开源协议。所有统计仅保留在本机 SQLite 数据库中，绝不记录按键内容、按键顺序或窗口标题，无账号且无遥测。")
                    .TextWrapping(TextWrapping.WrapWholeWords)
                    .Foreground(Theme.SecondaryText)
            ).Padding(16, 14, 16, 14),
            Border(Empty()).Height(1).Background(Theme.DividerStroke),
            BodyStrong("第三方开源致谢")
                .Foreground(Theme.PrimaryText)
                .Padding(16, 12, 16, 4),
            VStack(0, creditRows.ToArray())
        )
        .HAlign(HorizontalAlignment.Stretch);

        return Expander(string.Empty, detailsBody, isExpanded: expanded, onIsExpandedChanged: setExpanded)
            .HeaderContent(headerRow)
            .HorizontalContentAlignment(HorizontalAlignment.Stretch)
            .HAlign(HorizontalAlignment.Stretch)
            .Padding(0)
            .CornerRadius(8);
    }

    private static Element BuildAppLogo(double size)
    {
        var logoPath = Path.Combine(AppContext.BaseDirectory, "Assets", "logo-256.png");
        if (File.Exists(logoPath) && Uri.TryCreate(logoPath, UriKind.Absolute, out var logoUri))
        {
            return Border(
                Image(logoUri.AbsoluteUri)
                    .Size(size, size)
                    .AccessibilityHidden()
            )
            .Size(size, size)
            .CornerRadius(4);
        }

        return Border(
            FluentSystemIcons.Glyph(FluentSystemIcons.Clock, filled: true, size: size * 0.7, foreground: Theme.AccentText)
        )
        .Size(size, size)
        .CornerRadius(4)
        .Background(Theme.SubtleFill);
    }

    // ── 纯函数工具：选项构造、格式化、不可变 DTO 克隆 ──

    private static List<TimezoneOption> BuildTimezoneOptions(int? currentOffset)
    {
        var list = new List<TimezoneOption>(PresetTimezones);
        if (currentOffset.HasValue && !list.Any(o => o.OffsetMinutes == currentOffset.Value))
        {
            list.Add(new TimezoneOption(
                currentOffset.Value,
                $"自定义（{FormatUtcOffset(currentOffset.Value)}）"));
        }
        return list;
    }

    private static List<DayStartOption> BuildDayStartOptions(byte currentHour, byte currentMinute)
    {
        var list = new List<DayStartOption>(14);
        for (var mins = 0; mins <= 360; mins += 30)
        {
            var h = (byte)(mins / 60);
            var m = (byte)(mins % 60);
            var label = mins == 240 ? "04:00（默认）" : $"{h:D2}:{m:D2}";
            list.Add(new DayStartOption(h, m, label));
        }

        if (!list.Any(o => o.Hour == currentHour && o.Minute == currentMinute))
        {
            list.Add(new DayStartOption(
                currentHour,
                currentMinute,
                $"{currentHour:D2}:{currentMinute:D2}（自定义）"));
        }

        return list;
    }

    private static List<IdleOption> BuildIdleOptions(uint currentMinutes)
    {
        var list = new List<IdleOption>(PresetIdleMinutes.Length + 1);
        foreach (var mins in PresetIdleMinutes)
        {
            var label = mins == 5 ? "5 分钟（默认）" : $"{mins} 分钟";
            list.Add(new IdleOption(mins, label));
        }

        if (currentMinutes > 0 && !list.Any(o => o.Minutes == currentMinutes))
        {
            list.Add(new IdleOption(currentMinutes, $"{currentMinutes} 分钟（自定义）"));
        }

        return list;
    }

    private static string FormatUtcOffset(int offsetMinutes)
    {
        var sign = offsetMinutes >= 0 ? "+" : "-";
        var abs = Math.Abs(offsetMinutes);
        return $"UTC{sign}{abs / 60:D2}:{abs % 60:D2}";
    }

    private static string FormatBytes(ulong bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        var kb = bytes / 1024.0;
        if (kb < 1024.0) return $"{kb:0.#} KB";
        var mb = kb / 1024.0;
        if (mb < 1024.0) return $"{mb:0.##} MB";
        var gb = mb / 1024.0;
        return $"{gb:0.##} GB";
    }

    private static string NormalizeExeInput(string raw)
    {
        var trimmed = (raw ?? string.Empty).Trim().Trim('"');
        if (string.IsNullOrEmpty(trimmed)) return string.Empty;
        if (trimmed.Contains('\\') || trimmed.Contains('/'))
        {
            trimmed = Path.GetFileName(trimmed).Trim();
        }
        return trimmed;
    }

    private static SettingsSaveRequestDto BuildSaveRequest(SettingsDto dto) =>
        new()
        {
            Theme = dto.Theme,
            Backdrop = dto.Backdrop,
            AccentMode = dto.AccentMode,
            AccentColor = dto.AccentColor,
            RecentAccentColors = [.. dto.RecentAccentColors],
            DayStartHour = dto.DayStartHour,
            DayStartMinute = dto.DayStartMinute,
            UtcOffsetMinutes = dto.UtcOffsetMinutes,
            IdleMinutes = dto.IdleMinutes,
            AllowlistEnabled = dto.AllowlistEnabled,
            ExcludedApps = [.. dto.ExcludedApps],
            AllowedApps = [.. dto.AllowedApps],
        };

    private static DaemonStatusDto CloneDaemon(DaemonStatusDto src) =>
        new()
        {
            Running = src.Running,
            Pid = src.Pid,
            Paused = src.Paused,
            PausedUntil = src.PausedUntil,
            PauseStatusText = src.PauseStatusText,
            LastFlush = src.LastFlush,
            LastFlushLabel = src.LastFlushLabel,
            Version = src.Version,
        };

    private static SettingsDto CloneSettings(SettingsDto src) =>
        new()
        {
            Theme = src.Theme,
            Backdrop = src.Backdrop,
            AccentMode = src.AccentMode,
            AccentColor = src.AccentColor,
            RecentAccentColors = [.. src.RecentAccentColors],
            DayStartHour = src.DayStartHour,
            DayStartMinute = src.DayStartMinute,
            UtcOffsetMinutes = src.UtcOffsetMinutes,
            IdleMinutes = src.IdleMinutes,
            AllowlistEnabled = src.AllowlistEnabled,
            ExcludedApps = [.. src.ExcludedApps],
            AllowedApps = [.. src.AllowedApps],
            KnownApps = src.KnownApps
                .Select(k => new KnownAppDto
                {
                    AppId = k.AppId,
                    Name = k.Name,
                    ExeName = k.ExeName,
                    Category = k.Category,
                    IconPath = k.IconPath,
                    Excluded = k.Excluded,
                })
                .ToList(),
            AutostartEnabled = src.AutostartEnabled,
            AutostartAvailable = src.AutostartAvailable,
            Daemon = CloneDaemon(src.Daemon),
            DataDir = src.DataDir,
            DbSizeBytes = src.DbSizeBytes,
            SchemaVersion = src.SchemaVersion,
            Version = src.Version,
        };
}
