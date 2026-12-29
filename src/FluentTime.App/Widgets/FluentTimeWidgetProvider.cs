using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Windows.Widgets;
using Microsoft.Windows.Widgets.Providers;
using FluentTime.App.Interop;

namespace FluentTime.App.Widgets;

/// <summary>
/// FluentTime Windows 11 4 款正交小组件统一提供程序（IWidgetProvider + IWidgetProviderErrors）：
/// 托管 FluentTimeRing、FluentTimeBars、FluentTimeTrends、FluentTimeInput 四套定义；
/// 内置 2 秒 TTL 线程安全单飞内存缓存，确保 4 组件并发 Activate 时仅查询一次 Rust/SQLite。
/// </summary>
public sealed partial class FluentTimeWidgetProvider : IWidgetProvider, IWidgetProviderErrors, IDisposable
{
    public const string ClsidString = "8A3F5C1E-7B24-4D9A-B6E2-1F4C8A9D3E72";
    public static readonly Guid Clsid = new(ClsidString);

    public const string RingDefinitionId = "FluentTimeRing";
    public const string BarsDefinitionId = "FluentTimeBars";
    public const string TrendsDefinitionId = "FluentTimeTrends";
    public const string InputDefinitionId = "FluentTimeInput";
    public const string TodayDefinitionId = "FluentTimeToday";

    private const uint DefaultPauseMinutes = 30;
    private const long SummaryCacheTtlMs = 2000;
    private static readonly TimeSpan ActiveRefreshInterval = TimeSpan.FromSeconds(60);

    private static readonly Lock SummaryCacheGate = new();
    private static Task<CoreResult<WidgetSummaryDto>>? _cachedSummaryTask;
    private static long _cachedSummaryTickMs;
    private static long _cacheGeneration;

    private sealed record TrackedWidget(string Id, string DefinitionId, WidgetSize Size, bool IsActive);

    private readonly ConcurrentDictionary<string, TrackedWidget> _widgets = new(StringComparer.Ordinal);
    private readonly ManualResetEventSlim _shutdownEvent = new(false);
    private readonly Lock _timerGate = new();
    private readonly Timer _refreshTimer;
    private int _refreshingFlag;
    private bool _disposed;

    public FluentTimeWidgetProvider()
    {
        _refreshTimer = new Timer(OnRefreshTimerTick, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public static string NormalizeDefinitionId(string? definitionId) => definitionId switch
    {
        RingDefinitionId => RingDefinitionId,
        BarsDefinitionId => BarsDefinitionId,
        TrendsDefinitionId => TrendsDefinitionId,
        InputDefinitionId => InputDefinitionId,
        _ => BarsDefinitionId,
    };

    internal static void InvalidateSummaryCache()
    {
        lock (SummaryCacheGate)
        {
            _cacheGeneration++;
            _cachedSummaryTask = null;
            _cachedSummaryTickMs = 0;
        }
    }

    internal static Task<CoreResult<WidgetSummaryDto>> GetSummaryCachedAsync()
    {
        var now = Environment.TickCount64;
        lock (SummaryCacheGate)
        {
            if (_cachedSummaryTask is not null &&
                !_cachedSummaryTask.IsFaulted &&
                !_cachedSummaryTask.IsCanceled &&
                now - _cachedSummaryTickMs < SummaryCacheTtlMs)
            {
                return _cachedSummaryTask;
            }

            var gen = _cacheGeneration;
            var task = FetchAndValidateCacheAsync(gen);
            _cachedSummaryTask = task;
            _cachedSummaryTickMs = now;
            return task;
        }
    }

    private static async Task<CoreResult<WidgetSummaryDto>> FetchAndValidateCacheAsync(long generation)
    {
        var res = await CoreBridge.GetWidgetSummaryAsync().ConfigureAwait(false);
        if (!res.IsOk || res.Data is null)
        {
            lock (SummaryCacheGate)
            {
                if (_cacheGeneration == generation)
                {
                    _cachedSummaryTask = null;
                    _cachedSummaryTickMs = 0;
                }
            }
        }
        return res;
    }

    internal static void PushWidgetUpdate(
        string widgetId,
        string? definitionId,
        WidgetSize size,
        WidgetSummaryDto? summaryOrNull,
        string? fallbackMessage = null)
    {
        if (string.IsNullOrEmpty(widgetId))
        {
            return;
        }

        try
        {
            var normDef = NormalizeDefinitionId(definitionId);
            var options = new WidgetUpdateRequestOptions(widgetId)
            {
                Template = WidgetCardBuilder.GetTemplate(normDef, size),
                Data = summaryOrNull is not null
                    ? WidgetCardBuilder.BuildDataJson(summaryOrNull, normDef, size)
                    : WidgetCardBuilder.BuildFallbackDataJson(normDef, size, fallbackMessage),
            };
            WidgetManager.GetDefault().UpdateWidget(options);
        }
        catch (Exception ex)
        {
            WidgetComServer.Log($"PushWidgetUpdate failed for {widgetId} (def={definitionId}, size={size}): {ex}");
        }
    }

    public void RecoverExistingWidgets()
    {
        try
        {
            var infos = WidgetManager.GetDefault().GetWidgetInfos();
            if (infos is null || infos.Length == 0)
            {
                return;
            }

            foreach (var info in infos)
            {
                var ctx = info.WidgetContext;
                if (ctx is null || string.IsNullOrEmpty(ctx.Id))
                {
                    continue;
                }

                _ = UpsertWidget(ctx);
            }

            SyncRefreshTimer();
            RefreshAllTrackedWidgets();
        }
        catch (Exception ex)
        {
            WidgetComServer.Log($"RecoverExistingWidgets failed: {ex}");
        }
    }

    public void WaitUntilShutdown()
    {
        _shutdownEvent.Wait();
    }

    public void CreateWidget(WidgetContext widgetContext)
    {
        var tracked = UpsertWidget(widgetContext);
        WidgetComServer.Log($"CreateWidget: id={tracked.Id}, def={tracked.DefinitionId}, size={tracked.Size}");
        SyncRefreshTimer();
        var (summary, err) = FetchSummaryOrError();
        PushWidgetUpdate(tracked.Id, tracked.DefinitionId, tracked.Size, summary, err);
    }

    public void DeleteWidget(string widgetId, string customState)
    {
        _widgets.TryRemove(widgetId, out _);
        WidgetComServer.Log($"DeleteWidget: id={widgetId}, remaining={_widgets.Count}");
        SyncRefreshTimer();

        if (_widgets.IsEmpty)
        {
            _shutdownEvent.Set();
        }
    }

    public void OnActionInvoked(WidgetActionInvokedArgs actionInvokedArgs)
    {
        var ctx = actionInvokedArgs.WidgetContext;
        if (ctx is null)
        {
            return;
        }

        var verb = (actionInvokedArgs.Verb ?? string.Empty).Trim().ToLowerInvariant();
        var tracked = UpsertWidget(ctx);
        WidgetComServer.Log($"OnActionInvoked: id={tracked.Id}, def={tracked.DefinitionId}, verb={verb}");

        try
        {
            switch (verb)
            {
                case "pause":
                    _ = CoreBridge.PauseDaemonAsync(DefaultPauseMinutes, untilTomorrow: false).GetAwaiter().GetResult();
                    break;
                case "resume":
                    _ = CoreBridge.ResumeDaemonAsync().GetAwaiter().GetResult();
                    break;
                case "start_daemon":
                    _ = CoreBridge.LaunchDaemonAsync().GetAwaiter().GetResult();
                    break;
                case "refresh":
                default:
                    break;
            }
        }
        catch (Exception ex)
        {
            WidgetComServer.Log($"OnActionInvoked({verb}) failed: {ex}");
        }

        InvalidateSummaryCache();
        RefreshAllTrackedWidgets();
    }

    public void OnWidgetContextChanged(WidgetContextChangedArgs contextChangedArgs)
    {
        var ctx = contextChangedArgs.WidgetContext;
        if (ctx is null)
        {
            return;
        }

        var tracked = UpsertWidget(ctx);
        WidgetComServer.Log($"OnWidgetContextChanged: id={tracked.Id}, def={tracked.DefinitionId}, size={tracked.Size}, active={tracked.IsActive}");
        SyncRefreshTimer();
        var (summary, err) = FetchSummaryOrError();
        PushWidgetUpdate(tracked.Id, tracked.DefinitionId, tracked.Size, summary, err);
    }

    public void Activate(WidgetContext widgetContext)
    {
        var tracked = UpsertWidget(widgetContext, forceActive: true);
        WidgetComServer.Log($"Activate: id={tracked.Id}, def={tracked.DefinitionId}, size={tracked.Size}");
        SyncRefreshTimer();
        var (summary, err) = FetchSummaryOrError();
        PushWidgetUpdate(tracked.Id, tracked.DefinitionId, tracked.Size, summary, err);
    }

    public void Deactivate(string widgetId)
    {
        if (_widgets.TryGetValue(widgetId, out var existing))
        {
            _widgets[widgetId] = existing with { IsActive = false };
        }
        WidgetComServer.Log($"Deactivate: id={widgetId}");
        SyncRefreshTimer();
    }

    public void OnErrorInfoReported(WidgetErrorInfoReportedArgs args)
    {
        WidgetComServer.Log($"Host error reported for widget {args.WidgetContext?.Id} ({args.WidgetContext?.DefinitionId}): {args.ErrorJson}");
    }

    private TrackedWidget UpsertWidget(WidgetContext ctx, bool? forceActive = null)
    {
        var defId = NormalizeDefinitionId(ctx.DefinitionId);
        var active = forceActive ?? ctx.IsActive;
        return _widgets.AddOrUpdate(
            ctx.Id,
            _ => new TrackedWidget(ctx.Id, defId, ctx.Size, active),
            (_, old) => old with
            {
                DefinitionId = string.IsNullOrEmpty(ctx.DefinitionId) ? old.DefinitionId : defId,
                Size = ctx.Size,
                IsActive = active,
            });
    }

    private void SyncRefreshTimer()
    {
        var hasActive = false;
        foreach (var kv in _widgets)
        {
            if (kv.Value.IsActive)
            {
                hasActive = true;
                break;
            }
        }

        lock (_timerGate)
        {
            if (_disposed) return;
            if (hasActive)
            {
                _refreshTimer.Change(ActiveRefreshInterval, ActiveRefreshInterval);
            }
            else
            {
                _refreshTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            }
        }
    }

    private void OnRefreshTimerTick(object? state)
    {
        if (_disposed || _widgets.IsEmpty)
        {
            return;
        }
        RefreshAllTrackedWidgets(activeOnly: true);
    }

    private void RefreshAllTrackedWidgets(bool activeOnly = false)
    {
        if (Interlocked.Exchange(ref _refreshingFlag, 1) != 0)
        {
            return;
        }

        try
        {
            var (summary, err) = FetchSummaryOrError();
            foreach (var kv in _widgets)
            {
                var widget = kv.Value;
                if (activeOnly && !widget.IsActive)
                {
                    continue;
                }
                PushWidgetUpdate(widget.Id, widget.DefinitionId, widget.Size, summary, err);
            }
        }
        finally
        {
            Volatile.Write(ref _refreshingFlag, 0);
        }
    }

    private static (WidgetSummaryDto? Summary, string? ErrorMessage) FetchSummaryOrError()
    {
        try
        {
            var res = GetSummaryCachedAsync().GetAwaiter().GetResult();
            if (res.IsOk && res.Data is not null)
            {
                return (res.Data, null);
            }
            WidgetComServer.Log($"widget.summary.get returned error: {res.ErrorCode} - {res.ErrorMessage}");
            return (null, res.ErrorMessage ?? "FluentTime");
        }
        catch (Exception ex)
        {
            WidgetComServer.Log($"FetchSummaryOrError failed: {ex}");
            return (null, "FluentTime");
        }
    }

    public void Dispose()
    {
        lock (_timerGate)
        {
            if (_disposed) return;
            _disposed = true;
            _refreshTimer.Dispose();
        }
        _shutdownEvent.Dispose();
    }
}
