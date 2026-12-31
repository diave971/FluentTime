using System;
using System.Buffers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading;
using System.Threading.Tasks;
using FluentTime.App.Localization;
using FluentTime.App.Platform;
using FluentTime.App.Widgets;

namespace FluentTime.App.Interop;

public sealed record CoreResult<T>(
    bool IsOk,
    T? Data = default,
    string? ErrorCode = null,
    string? ErrorMessage = null,
    bool Retryable = false,
    string? Source = null)
{
    public static CoreResult<T> Success(T data, string? source = null) =>
        new(true, Data: data, Source: source);

    public static CoreResult<T> Failure(string code, string message, bool retryable = false) =>
        new(false, ErrorCode: code, ErrorMessage: message, Retryable: retryable);
}

public static class CoreBridge
{
    private static readonly Lock InitLock = new();
    private static Task<CoreResult<InitCoreResultDto>>? _initTask;
    private static Task? _startupDaemonTask;

    /// <summary>
    /// 启动期后台确保守护进程运行（幂等，只执行一次）：
    /// 由 Rust 侧 `daemon.launch` 先探活、未运行时拉起并轮询等待管道就绪。
    /// </summary>
    public static void EnsureDaemonRunningOnStartup()
    {
        if (Volatile.Read(ref _startupDaemonTask) is not null)
        {
            return;
        }

        lock (InitLock)
        {
            if (_startupDaemonTask is null)
            {
                Volatile.Write(ref _startupDaemonTask, RunStartupDaemonEnsureAsync());
            }
        }
    }

    private static async Task RunStartupDaemonEnsureAsync()
    {
        try
        {
            var init = await EnsureInitializedAsync().ConfigureAwait(false);
            if (!init.IsOk) return;

            await Task.Run(() => InvokeSync(
                "daemon.launch",
                AppJsonContext.Default.FfiEnvelopeDaemonStatusDto)).ConfigureAwait(false);
        }
        catch
        {
            // 后台自动拉起失败不阻塞主窗口，界面将降级展示手动启动入口
        }
    }

    private static async Task AwaitStartupDaemonIfPendingAsync(CancellationToken ct)
    {
        var task = Volatile.Read(ref _startupDaemonTask);
        if (task is { IsCompleted: false })
        {
            try
            {
                await task.WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                // 启动期自拉起异常不影响后续正常查询
            }
        }
    }

    public static Task<CoreResult<InitCoreResultDto>> EnsureInitializedAsync()
    {
        var task = Volatile.Read(ref _initTask);
        if (task is not null && !task.IsFaulted && !task.IsCanceled)
        {
            return task;
        }

        lock (InitLock)
        {
            if (_initTask is null || _initTask.IsFaulted || _initTask.IsCanceled)
            {
                var dataDir = AppDataPaths.DataDir;
                Volatile.Write(ref _initTask, InitCoreAsync(dataDir));
            }

            return _initTask!;
        }
    }

    private static Task<CoreResult<InitCoreResultDto>> InitCoreAsync(string dataDir) =>
        Task.Run(() =>
        {
            var dirBytes = Encoding.UTF8.GetBytes(dataDir + "\0");
            FfiBuffer outBuf = default;
            int code;

            unsafe
            {
                fixed (byte* pDir = dirBytes)
                {
                    code = NativeMethods.fluenttime_init_core(pDir, &outBuf);
                }
            }

            return ParseEnvelope(code, outBuf, AppJsonContext.Default.FfiEnvelopeInitCoreResultDto);
        });

    private static CoreResult<TResp> InvokeSync<TReq, TResp>(
        string cmd,
        TReq request,
        JsonTypeInfo<TReq> reqTypeInfo,
        JsonTypeInfo<FfiEnvelope<TResp>> respTypeInfo)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            JsonSerializer.Serialize(writer, request, reqTypeInfo);
            writer.Flush();
        }

        var cmdBytes = Encoding.UTF8.GetBytes(cmd + "\0");
        var payloadSpan = buffer.WrittenSpan;
        FfiBuffer outBuf = default;
        int code;

        unsafe
        {
            fixed (byte* pCmd = cmdBytes)
            fixed (byte* pPayload = payloadSpan)
            {
                code = NativeMethods.fluenttime_invoke(pCmd, pPayload, (nuint)payloadSpan.Length, &outBuf);
            }
        }

        return ParseEnvelope(code, outBuf, respTypeInfo);
    }

    private static CoreResult<TResp> InvokeSync<TResp>(
        string cmd,
        JsonTypeInfo<FfiEnvelope<TResp>> respTypeInfo)
    {
        var cmdBytes = Encoding.UTF8.GetBytes(cmd + "\0");
        FfiBuffer outBuf = default;
        int code;

        unsafe
        {
            fixed (byte* pCmd = cmdBytes)
            {
                code = NativeMethods.fluenttime_invoke(pCmd, null, 0, &outBuf);
            }
        }

        return ParseEnvelope(code, outBuf, respTypeInfo);
    }

    private static unsafe CoreResult<TResp> ParseEnvelope<TResp>(
        int code,
        FfiBuffer outBuf,
        JsonTypeInfo<FfiEnvelope<TResp>> respTypeInfo)
    {
        try
        {
            if (code != 0 && (outBuf.ptr == null || outBuf.len == 0))
            {
                return CoreResult<TResp>.Failure("FFI_ERROR", L10n.F("Rust FFI 返回错误码 {0}", code));
            }

            if (outBuf.ptr == null || outBuf.len == 0)
            {
                return CoreResult<TResp>.Failure("EMPTY_BUFFER", L10n.T("Rust FFI 返回空缓冲区"));
            }

            var span = new ReadOnlySpan<byte>(outBuf.ptr, checked((int)outBuf.len));
            var env = JsonSerializer.Deserialize(span, respTypeInfo);
            if (env is null)
            {
                return CoreResult<TResp>.Failure("DESERIALIZE_ERROR", L10n.T("无法解析 FFI 响应"));
            }

            if (env.Ok)
            {
                return CoreResult<TResp>.Success(env.Data!, env.Source);
            }

            return CoreResult<TResp>.Failure(
                env.Error?.Code ?? "UNKNOWN_ERROR",
                env.Error?.Message ?? L10n.T("Rust 核心执行失败"),
                env.Error?.Retryable ?? false);
        }
        catch (Exception ex)
        {
            return CoreResult<TResp>.Failure("BRIDGE_EXCEPTION", ex.Message);
        }
        finally
        {
            if (outBuf.ptr != null)
            {
                NativeMethods.fluenttime_free_buffer(outBuf);
            }
        }
    }

    private static async Task<CoreResult<TResp>> InvokeAsync<TReq, TResp>(
        string cmd,
        TReq request,
        Func<AppJsonContext, JsonTypeInfo<TReq>> reqSelector,
        Func<AppJsonContext, JsonTypeInfo<FfiEnvelope<TResp>>> respSelector,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var init = await EnsureInitializedAsync().ConfigureAwait(false);
        if (!init.IsOk)
        {
            return CoreResult<TResp>.Failure(init.ErrorCode ?? "INIT_FAILED", init.ErrorMessage ?? L10n.T("核心初始化失败"));
        }

        await AwaitStartupDaemonIfPendingAsync(ct).ConfigureAwait(false);

        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            var ctx = AppJsonContext.Default;
            return InvokeSync(cmd, request, reqSelector(ctx), respSelector(ctx));
        }, ct).ConfigureAwait(false);
    }

    private static async Task<CoreResult<TResp>> InvokeAsync<TResp>(
        string cmd,
        Func<AppJsonContext, JsonTypeInfo<FfiEnvelope<TResp>>> respSelector,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var init = await EnsureInitializedAsync().ConfigureAwait(false);
        if (!init.IsOk)
        {
            return CoreResult<TResp>.Failure(init.ErrorCode ?? "INIT_FAILED", init.ErrorMessage ?? L10n.T("核心初始化失败"));
        }

        await AwaitStartupDaemonIfPendingAsync(ct).ConfigureAwait(false);

        return await Task.Run(() =>
        {
            ct.ThrowIfCancellationRequested();
            return InvokeSync(cmd, respSelector(AppJsonContext.Default));
        }, ct).ConfigureAwait(false);
    }

    // ── Domain APIs ──

    public static Task<CoreResult<HomeSummaryDto>> GetHomeSummaryAsync(string? day = null, CancellationToken ct = default) =>
        InvokeAsync(
            "home.summary.get",
            new HomeRequestDto { Day = day },
            static c => c.HomeRequestDto,
            static c => c.FfiEnvelopeHomeSummaryDto,
            ct);

    public static Task<CoreResult<WidgetSummaryDto>> GetWidgetSummaryAsync(
        string? locale = null,
        int? dayOffset = null,
        CancellationToken ct = default) =>
        InvokeAsync(
            "widget.summary.get",
            new WidgetSummaryRequestDto { Locale = locale, DayOffset = dayOffset },
            static c => c.WidgetSummaryRequestDto,
            static c => c.FfiEnvelopeWidgetSummaryDto,
            ct);

    public static Task<CoreResult<bool>> GetHomeIntroDismissedAsync(CancellationToken ct = default) =>
        InvokeAsync("home.intro.get", static c => c.FfiEnvelopeBoolean, ct);

    public static Task<CoreResult<bool>> SetHomeIntroDismissedAsync(bool dismissed = true, CancellationToken ct = default) =>
        InvokeAsync(
            "home.intro.set",
            new HomeIntroSetRequestDto { Dismissed = dismissed },
            static c => c.HomeIntroSetRequestDto,
            static c => c.FfiEnvelopeBoolean,
            ct);

    public static Task<CoreResult<ScreenPeriodDto>> GetScreenPeriodAsync(string mode, string? anchor = null, CancellationToken ct = default) =>
        InvokeAsync(
            "screen.period.get",
            new ScreenPeriodRequestDto { Mode = mode, Anchor = anchor },
            static c => c.ScreenPeriodRequestDto,
            static c => c.FfiEnvelopeScreenPeriodDto,
            ct);

    public static Task<CoreResult<AppDetailDto>> GetAppDetailAsync(long appId, string mode, string? anchor = null, CancellationToken ct = default) =>
        InvokeAsync(
            "screen.app_detail.get",
            new AppDetailRequestDto { AppId = appId, Mode = mode, Anchor = anchor },
            static c => c.AppDetailRequestDto,
            static c => c.FfiEnvelopeAppDetailDto,
            ct);

    public static Task<CoreResult<KeyboardPeriodDto>> GetKeyboardPeriodAsync(string mode, string? anchor = null, CancellationToken ct = default) =>
        InvokeAsync(
            "keyboard.period.get",
            new KeyboardPeriodRequestDto { Mode = mode, Anchor = anchor },
            static c => c.KeyboardPeriodRequestDto,
            static c => c.FfiEnvelopeKeyboardPeriodDto,
            ct);

    public static Task<CoreResult<AppearanceDto>> GetAppearanceAsync(CancellationToken ct = default) =>
        InvokeAsync("settings.appearance.get", static c => c.FfiEnvelopeAppearanceDto, ct);

    public static AppearanceDto? GetAppearanceSync()
    {
        try
        {
            var init = EnsureInitializedAsync().GetAwaiter().GetResult();
            if (!init.IsOk) return null;
            var res = InvokeSync(
                "settings.appearance.get",
                AppJsonContext.Default.FfiEnvelopeAppearanceDto);
            return res.IsOk ? res.Data : null;
        }
        catch
        {
            return null;
        }
    }

    public static Task<CoreResult<SettingsDto>> GetSettingsAsync(CancellationToken ct = default) =>
        InvokeAsync("settings.get", static c => c.FfiEnvelopeSettingsDto, ct);

    public static async Task<CoreResult<SettingsSaveResultDto>> SaveSettingsAsync(SettingsSaveRequestDto req, CancellationToken ct = default)
    {
        var res = await InvokeAsync(
            "settings.save",
            req,
            static c => c.SettingsSaveRequestDto,
            static c => c.FfiEnvelopeSettingsSaveResultDto,
            ct).ConfigureAwait(false);
        if (res.IsOk) WidgetRefreshHelper.NotifyDataChangedInBackground();
        return res;
    }

    public static Task<CoreResult<NotificationsOverviewDto>> GetNotificationsAsync(CancellationToken ct = default) =>
        InvokeAsync("notifications.get", static c => c.FfiEnvelopeNotificationsOverviewDto, ct);

    public static Task<CoreResult<SettingsSaveResultDto>> SaveNotificationsAsync(NotificationsSaveRequestDto req, CancellationToken ct = default) =>
        InvokeAsync(
            "notifications.save",
            req,
            static c => c.NotificationsSaveRequestDto,
            static c => c.FfiEnvelopeSettingsSaveResultDto,
            ct);

    public static Task<CoreResult<NotificationTestResultDto>> SendTestNotificationAsync(CancellationToken ct = default) =>
        InvokeAsync("notifications.test", static c => c.FfiEnvelopeNotificationTestResultDto, ct);

    public static Task<CoreResult<ClearHistoryResultDto>> ClearNotificationHistoryAsync(CancellationToken ct = default) =>
        InvokeAsync("notifications.history.clear", static c => c.FfiEnvelopeClearHistoryResultDto, ct);

    public static Task<CoreResult<AchievementsOverviewDto>> GetAchievementsAsync(CancellationToken ct = default) =>
        InvokeAsync("achievements.list", static c => c.FfiEnvelopeAchievementsOverviewDto, ct);

    public static Task<CoreResult<bool>> ClearAchievementCelebrationsAsync(CancellationToken ct = default) =>
        InvokeAsync("achievements.celebrate.clear", static c => c.FfiEnvelopeBoolean, ct);

    public static async Task<CoreResult<SettingsSaveResultDto>> ToggleAppRuleAsync(string exeName, bool excluded, CancellationToken ct = default)
    {
        var res = await InvokeAsync(
            "settings.toggle_app_rule",
            new ToggleAppRuleRequestDto { ExeName = exeName, Excluded = excluded },
            static c => c.ToggleAppRuleRequestDto,
            static c => c.FfiEnvelopeSettingsSaveResultDto,
            ct).ConfigureAwait(false);
        if (res.IsOk) WidgetRefreshHelper.NotifyDataChangedInBackground();
        return res;
    }

    public static async Task<CoreResult<SettingsSaveResultDto>> SetAppCategoryAsync(string exeName, string category, CancellationToken ct = default)
    {
        var res = await InvokeAsync(
            "settings.set_app_category",
            new SetAppCategoryRequestDto { ExeName = exeName, Category = category },
            static c => c.SetAppCategoryRequestDto,
            static c => c.FfiEnvelopeSettingsSaveResultDto,
            ct).ConfigureAwait(false);
        if (res.IsOk) WidgetRefreshHelper.NotifyDataChangedInBackground();
        return res;
    }

    public static Task<CoreResult<SettingsSaveResultDto>> SetAppLimitAsync(string exeName, bool enabled, uint minutesPerDay, CancellationToken ct = default) =>
        InvokeAsync(
            "notifications.set_app_limit",
            new SetAppLimitRequestDto { ExeName = exeName, Enabled = enabled, MinutesPerDay = minutesPerDay },
            static c => c.SetAppLimitRequestDto,
            static c => c.FfiEnvelopeSettingsSaveResultDto,
            ct);

    public static Task<CoreResult<SettingsSaveResultDto>> QuickToggleReminderAsync(string kind, bool enabled, CancellationToken ct = default) =>
        InvokeAsync(
            "notifications.toggle_quick",
            new QuickToggleReminderRequestDto { Kind = kind, Enabled = enabled },
            static c => c.QuickToggleReminderRequestDto,
            static c => c.FfiEnvelopeSettingsSaveResultDto,
            ct);

    public static Task<CoreResult<ReportOverviewDto>> GetReportAsync(string kind, string? anchor = null, CancellationToken ct = default) =>
        InvokeAsync(
            "report.get",
            new ReportRequestDto { Kind = kind, Anchor = anchor },
            static c => c.ReportRequestDto,
            static c => c.FfiEnvelopeReportOverviewDto,
            ct);

    public static Task<CoreResult<AutostartResultDto>> SetAutostartAsync(bool enabled, CancellationToken ct = default) =>
        InvokeAsync(
            "settings.autostart.set",
            new AutostartSetRequestDto { Enabled = enabled },
            static c => c.AutostartSetRequestDto,
            static c => c.FfiEnvelopeAutostartResultDto,
            ct);

    public static Task<CoreResult<DaemonStatusDto>> GetDaemonStatusAsync(CancellationToken ct = default) =>
        InvokeAsync("daemon.status", static c => c.FfiEnvelopeDaemonStatusDto, ct);

    public static async Task<CoreResult<DaemonStatusDto>> PauseDaemonAsync(uint? minutes, bool untilTomorrow = false, CancellationToken ct = default)
    {
        var res = await InvokeAsync(
            "daemon.pause",
            new PauseRequestDto { Minutes = minutes, UntilTomorrow = untilTomorrow },
            static c => c.PauseRequestDto,
            static c => c.FfiEnvelopeDaemonStatusDto,
            ct).ConfigureAwait(false);
        if (res.IsOk) WidgetRefreshHelper.NotifyDataChangedInBackground();
        return res;
    }

    public static async Task<CoreResult<DaemonStatusDto>> ResumeDaemonAsync(CancellationToken ct = default)
    {
        var res = await InvokeAsync("daemon.resume", static c => c.FfiEnvelopeDaemonStatusDto, ct).ConfigureAwait(false);
        if (res.IsOk) WidgetRefreshHelper.NotifyDataChangedInBackground();
        return res;
    }

    public static async Task<CoreResult<DaemonStatusDto>> LaunchDaemonAsync(CancellationToken ct = default)
    {
        var res = await InvokeAsync("daemon.launch", static c => c.FfiEnvelopeDaemonStatusDto, ct).ConfigureAwait(false);
        if (res.IsOk) WidgetRefreshHelper.NotifyDataChangedInBackground();
        return res;
    }

    public static Task<CoreResult<ExportResultDto>> ExportDataAsync(string format, string targetDir, CancellationToken ct = default) =>
        InvokeAsync(
            "data.export",
            new ExportRequestDto { Format = format, TargetDir = targetDir },
            static c => c.ExportRequestDto,
            static c => c.FfiEnvelopeExportResultDto,
            ct);

    public static async Task<CoreResult<ClearAllResultDto>> ClearAllDataAsync(CancellationToken ct = default)
    {
        var res = await InvokeAsync("data.clear_all", static c => c.FfiEnvelopeClearAllResultDto, ct).ConfigureAwait(false);
        if (res.IsOk) WidgetRefreshHelper.NotifyDataChangedInBackground();
        return res;
    }

    public static Task<CoreResult<bool>> OpenFolderAsync(string kind, string? path = null, CancellationToken ct = default) =>
        InvokeAsync(
            "system.open_folder",
            new OpenFolderRequestDto { Kind = kind, Path = path },
            static c => c.OpenFolderRequestDto,
            static c => c.FfiEnvelopeBoolean,
            ct);

    public static bool ForwardSnoozeUriSync(string uri)
    {
        try
        {
            var init = EnsureInitializedAsync().GetAwaiter().GetResult();
            if (!init.IsOk) return false;
            var res = InvokeSync(
                "protocol.forward_snooze",
                new SnoozeUriRequestDto { Uri = uri },
                AppJsonContext.Default.SnoozeUriRequestDto,
                AppJsonContext.Default.FfiEnvelopeBoolean);
            return res.IsOk && res.Data;
        }
        catch
        {
            return false;
        }
    }
}
