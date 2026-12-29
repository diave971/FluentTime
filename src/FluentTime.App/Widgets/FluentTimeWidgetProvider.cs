using System;
using System.Collections.Concurrent;
using System.Threading;
using Microsoft.Windows.Widgets;
using Microsoft.Windows.Widgets.Providers;
using FluentTime.App.Interop;

namespace FluentTime.App.Widgets;

/// <summary>
/// FluentTime Windows 11 小组件提供程序（IWidgetProvider + IWidgetProviderErrors）。
/// 数据 100% 来自 Rust FFI `widget.summary.get`；仅在存在处于活跃态的小组件时按 60 秒周期轻量化刷新。
/// </summary>
public sealed partial class FluentTimeWidgetProvider : IWidgetProvider, IWidgetProviderErrors, IDisposable
{
    public const string ClsidString = "8A3F5C1E-7B24-4D9A-B6E2-1F4C8A9D3E72";
    public static readonly Guid Clsid = new(ClsidString);

    public const string TodayDefinitionId = "FluentTimeToday";

    private const uint DefaultPauseMinutes = 30;
    private static readonly TimeSpan ActiveRefreshInterval = TimeSpan.FromSeconds(60);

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

                _widgets[ctx.Id] = new TrackedWidget(
                    ctx.Id,
                    ctx.DefinitionId ?? TodayDefinitionId,
                    ctx.Size,
                    ctx.IsActive);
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
        var tracked = new TrackedWidget(
            widgetContext.Id,
            widgetContext.DefinitionId ?? TodayDefinitionId,
            widgetContext.Size,
            widgetContext.IsActive);
        _widgets[tracked.Id] = tracked;
        WidgetComServer.Log($"CreateWidget: id={tracked.Id}, def={tracked.DefinitionId}, size={tracked.Size}");
        SyncRefreshTimer();
        PushSingleUpdate(tracked, FetchSummaryDataJson());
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
        WidgetComServer.Log($"OnActionInvoked: id={ctx.Id}, verb={verb}");

        _widgets.AddOrUpdate(
            ctx.Id,
            _ => new TrackedWidget(ctx.Id, ctx.DefinitionId ?? TodayDefinitionId, ctx.Size, ctx.IsActive),
            (_, old) => old with { Size = ctx.Size, IsActive = ctx.IsActive });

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

        RefreshAllTrackedWidgets();
    }

    public void OnWidgetContextChanged(WidgetContextChangedArgs contextChangedArgs)
    {
        var ctx = contextChangedArgs.WidgetContext;
        if (ctx is null)
        {
            return;
        }

        var tracked = _widgets.AddOrUpdate(
            ctx.Id,
            _ => new TrackedWidget(ctx.Id, ctx.DefinitionId ?? TodayDefinitionId, ctx.Size, ctx.IsActive),
            (_, old) => old with { Size = ctx.Size, IsActive = ctx.IsActive });
        WidgetComServer.Log($"OnWidgetContextChanged: id={tracked.Id}, size={tracked.Size}, active={tracked.IsActive}");
        SyncRefreshTimer();
        PushSingleUpdate(tracked, FetchSummaryDataJson());
    }

    public void Activate(WidgetContext widgetContext)
    {
        var tracked = _widgets.AddOrUpdate(
            widgetContext.Id,
            _ => new TrackedWidget(widgetContext.Id, widgetContext.DefinitionId ?? TodayDefinitionId, widgetContext.Size, true),
            (_, old) => old with { Size = widgetContext.Size, IsActive = true });
        WidgetComServer.Log($"Activate: id={tracked.Id}, size={tracked.Size}");
        SyncRefreshTimer();
        PushSingleUpdate(tracked, FetchSummaryDataJson());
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
        WidgetComServer.Log($"Host error reported for widget {args.WidgetContext?.Id}: {args.ErrorJson}");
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
            var dataJson = FetchSummaryDataJson();
            foreach (var kv in _widgets)
            {
                var widget = kv.Value;
                if (activeOnly && !widget.IsActive)
                {
                    continue;
                }
                PushSingleUpdate(widget, dataJson);
            }
        }
        finally
        {
            Volatile.Write(ref _refreshingFlag, 0);
        }
    }

    private static string FetchSummaryDataJson()
    {
        try
        {
            var res = CoreBridge.GetWidgetSummaryAsync().GetAwaiter().GetResult();
            if (res.IsOk && res.Data is not null)
            {
                return WidgetCardBuilder.BuildDataJson(res.Data);
            }
            WidgetComServer.Log($"widget.summary.get returned error: {res.ErrorCode} - {res.ErrorMessage}");
            return WidgetCardBuilder.BuildFallbackDataJson(res.ErrorMessage ?? "FluentTime");
        }
        catch (Exception ex)
        {
            WidgetComServer.Log($"FetchSummaryDataJson failed: {ex}");
            return WidgetCardBuilder.BuildFallbackDataJson("FluentTime");
        }
    }

    private static void PushSingleUpdate(TrackedWidget widget, string dataJson)
    {
        try
        {
            var options = new WidgetUpdateRequestOptions(widget.Id)
            {
                Template = WidgetCardBuilder.GetTemplate(widget.Size),
                Data = dataJson,
            };
            WidgetManager.GetDefault().UpdateWidget(options);
        }
        catch (Exception ex)
        {
            WidgetComServer.Log($"PushSingleUpdate failed for {widget.Id}: {ex}");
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
