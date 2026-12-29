using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Windows.Widgets;
using Microsoft.Windows.Widgets.Providers;
using FluentTime.App.Interop;

namespace FluentTime.App.Widgets;

/// <summary>
/// FluentTime Windows 11 4 款模块化 Bento 小组件统一提供程序（IWidgetProvider + IWidgetProviderErrors）：
/// - 托管 FluentTimeRing、FluentTimeBars、FluentTimeTrends、FluentTimeInput 四套定义；
/// - 维护每个小组件实例持久化的 CustomState（dayOffset: 今日/昨日切换；viewMode: 图表/指标视图切换）；
/// - 内置按 dayOffset 分槽的 2 秒 TTL 线程安全单飞内存缓存，确保今日与昨日组件互不干扰且零重复查库。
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

    private sealed record CachedSummarySlot(
        Task<CoreResult<WidgetSummaryDto>> Task,
        long TickMs,
        long Generation);

    private static readonly Lock SummaryCacheGate = new();
    private static readonly Dictionary<int, CachedSummarySlot> SummaryCacheByOffset = new();
    private static long _cacheGeneration;

    private sealed record TrackedWidget(
        string Id,
        string DefinitionId,
        WidgetSize Size,
        bool IsActive,
        WidgetInstanceStateDto State);

    private readonly ConcurrentDictionary<string, TrackedWidget> _widgets = new(StringComparer.Ordinal);
    private readonly ManualResetEventSlim _shutdownEvent = new(false);
    private readonly Lock _timerGate = new();
    private readonly Lock _refreshGate = new();
    private readonly Timer _refreshTimer;
    private int _timerRefreshingFlag;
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

    internal static WidgetInstanceStateDto ParseInstanceState(string? customStateJson)
    {
        if (string.IsNullOrWhiteSpace(customStateJson))
        {
            return new WidgetInstanceStateDto();
        }

        try
        {
            var parsed = JsonSerializer.Deserialize(customStateJson, AppJsonContext.Default.WidgetInstanceStateDto);
            if (parsed is null)
            {
                return new WidgetInstanceStateDto();
            }

            return new WidgetInstanceStateDto
            {
                DayOffset = Math.Clamp(parsed.DayOffset, -7, 0),
                ViewMode = parsed.ViewMode == 1 ? 1 : 0,
            };
        }
        catch
        {
            return new WidgetInstanceStateDto();
        }
    }

    internal static string SerializeInstanceState(WidgetInstanceStateDto? state)
    {
        var normalized = new WidgetInstanceStateDto
        {
            DayOffset = state is not null ? Math.Clamp(state.DayOffset, -7, 0) : 0,
            ViewMode = state is { ViewMode: 1 } ? 1 : 0,
        };
        return JsonSerializer.Serialize(normalized, AppJsonContext.Default.WidgetInstanceStateDto);
    }

    internal static void InvalidateSummaryCache()
    {
        lock (SummaryCacheGate)
        {
            _cacheGeneration++;
            SummaryCacheByOffset.Clear();
        }
    }

    internal static Task<CoreResult<WidgetSummaryDto>> GetSummaryCachedAsync(int dayOffset = 0)
    {
        var clampedOffset = Math.Clamp(dayOffset, -7, 0);
        var now = Environment.TickCount64;
        lock (SummaryCacheGate)
        {
            if (SummaryCacheByOffset.TryGetValue(clampedOffset, out var slot) &&
                !slot.Task.IsFaulted &&
                !slot.Task.IsCanceled &&
                now - slot.TickMs < SummaryCacheTtlMs)
            {
                return slot.Task;
            }

            var gen = _cacheGeneration;
            var task = FetchAndValidateCacheAsync(clampedOffset, gen);
            SummaryCacheByOffset[clampedOffset] = new CachedSummarySlot(task, now, gen);
            return task;
        }
    }

    private static async Task<CoreResult<WidgetSummaryDto>> FetchAndValidateCacheAsync(int clampedOffset, long generation)
    {
        var res = await CoreBridge.GetWidgetSummaryAsync(dayOffset: clampedOffset).ConfigureAwait(false);
        if (!res.IsOk || res.Data is null)
        {
            lock (SummaryCacheGate)
            {
                if (SummaryCacheByOffset.TryGetValue(clampedOffset, out var cur) && cur.Generation == generation)
                {
                    SummaryCacheByOffset.Remove(clampedOffset);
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
        string? fallbackMessage = null,
        WidgetInstanceStateDto? state = null)
    {
        if (string.IsNullOrEmpty(widgetId))
        {
            return;
        }

        try
        {
            var normDef = NormalizeDefinitionId(definitionId);
            var effectiveState = state ?? TryReadHostPersistedState(widgetId);
            var targetOffset = Math.Clamp(effectiveState.DayOffset, -7, 0);

            var effectiveSummary = summaryOrNull;
            var effectiveFallback = fallbackMessage;
            if (effectiveSummary is not null && effectiveSummary.DayOffset != targetOffset)
            {
                var (offsetSummary, offsetErr) = FetchSummaryOrError(targetOffset);
                if (offsetSummary is not null)
                {
                    effectiveSummary = offsetSummary;
                }
                else if (offsetErr is not null)
                {
                    effectiveFallback = offsetErr;
                }
            }

            var options = new WidgetUpdateRequestOptions(widgetId)
            {
                Template = WidgetCardBuilder.GetTemplate(normDef, size),
                Data = effectiveSummary is not null
                    ? WidgetCardBuilder.BuildDataJson(effectiveSummary, normDef, size, effectiveState)
                    : WidgetCardBuilder.BuildFallbackDataJson(normDef, size, effectiveFallback, effectiveState),
                CustomState = SerializeInstanceState(effectiveState),
            };
            WidgetManager.GetDefault().UpdateWidget(options);
        }
        catch (Exception ex)
        {
            WidgetComServer.Log($"PushWidgetUpdate failed for {widgetId} (def={definitionId}, size={size}): {ex}");
        }
    }

    private static WidgetInstanceStateDto TryReadHostPersistedState(string widgetId)
    {
        try
        {
            var info = WidgetManager.GetDefault().GetWidgetInfo(widgetId);
            if (info is not null && !string.IsNullOrWhiteSpace(info.CustomState))
            {
                return ParseInstanceState(info.CustomState);
            }
        }
        catch
        {
            // 宿主查询不可用时安全回退默认状态
        }
        return new WidgetInstanceStateDto();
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

                _ = UpsertWidget(ctx, fallbackCustomState: info.CustomState);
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
        var tracked = UpsertWidget(widgetContext, fallbackCustomState: "{}");
        WidgetComServer.Log($"CreateWidget: id={tracked.Id}, def={tracked.DefinitionId}, size={tracked.Size}");
        SyncRefreshTimer();
        var (summary, err) = FetchSummaryOrError(tracked.State.DayOffset);
        PushWidgetUpdate(tracked.Id, tracked.DefinitionId, tracked.Size, summary, err, tracked.State);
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
        var tracked = UpsertWidget(ctx, fallbackCustomState: actionInvokedArgs.CustomState);
        WidgetComServer.Log($"OnActionInvoked: id={tracked.Id}, def={tracked.DefinitionId}, verb={verb}, dayOffset={tracked.State.DayOffset}, viewMode={tracked.State.ViewMode}");

        if (verb == "toggle_day")
        {
            var updated = _widgets.AddOrUpdate(
                tracked.Id,
                _ =>
                {
                    var baseState = ParseInstanceState(actionInvokedArgs.CustomState);
                    var nextState = new WidgetInstanceStateDto
                    {
                        DayOffset = baseState.DayOffset == 0 ? -1 : 0,
                        ViewMode = baseState.ViewMode,
                    };
                    return tracked with { State = nextState };
                },
                (_, old) => old with
                {
                    State = new WidgetInstanceStateDto
                    {
                        DayOffset = old.State.DayOffset == 0 ? -1 : 0,
                        ViewMode = old.State.ViewMode,
                    },
                });

            var (summary, err) = FetchSummaryOrError(updated.State.DayOffset);
            PushWidgetUpdate(updated.Id, updated.DefinitionId, updated.Size, summary, err, updated.State);
            return;
        }

        if (verb == "toggle_view")
        {
            var updated = _widgets.AddOrUpdate(
                tracked.Id,
                _ =>
                {
                    var baseState = ParseInstanceState(actionInvokedArgs.CustomState);
                    var nextState = new WidgetInstanceStateDto
                    {
                        DayOffset = baseState.DayOffset,
                        ViewMode = baseState.ViewMode == 0 ? 1 : 0,
                    };
                    return tracked with { State = nextState };
                },
                (_, old) => old with
                {
                    State = new WidgetInstanceStateDto
                    {
                        DayOffset = old.State.DayOffset,
                        ViewMode = old.State.ViewMode == 0 ? 1 : 0,
                    },
                });

            var (summary, err) = FetchSummaryOrError(updated.State.DayOffset);
            PushWidgetUpdate(updated.Id, updated.DefinitionId, updated.Size, summary, err, updated.State);
            return;
        }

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
        var (summary, err) = FetchSummaryOrError(tracked.State.DayOffset);
        PushWidgetUpdate(tracked.Id, tracked.DefinitionId, tracked.Size, summary, err, tracked.State);
    }

    public void Activate(WidgetContext widgetContext)
    {
        var tracked = UpsertWidget(widgetContext, forceActive: true);
        WidgetComServer.Log($"Activate: id={tracked.Id}, def={tracked.DefinitionId}, size={tracked.Size}");
        SyncRefreshTimer();
        var (summary, err) = FetchSummaryOrError(tracked.State.DayOffset);
        PushWidgetUpdate(tracked.Id, tracked.DefinitionId, tracked.Size, summary, err, tracked.State);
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

    private TrackedWidget UpsertWidget(WidgetContext ctx, bool? forceActive = null, string? fallbackCustomState = null)
    {
        var defId = NormalizeDefinitionId(ctx.DefinitionId);
        var active = forceActive ?? ctx.IsActive;
        return _widgets.AddOrUpdate(
            ctx.Id,
            id =>
            {
                var initialState = fallbackCustomState is not null
                    ? ParseInstanceState(fallbackCustomState)
                    : TryReadHostPersistedState(id);
                return new TrackedWidget(id, defId, ctx.Size, active, initialState);
            },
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

        if (Interlocked.Exchange(ref _timerRefreshingFlag, 1) != 0)
        {
            return;
        }

        try
        {
            RefreshAllTrackedWidgets(activeOnly: true);
        }
        finally
        {
            Volatile.Write(ref _timerRefreshingFlag, 0);
        }
    }

    private void RefreshAllTrackedWidgets(bool activeOnly = false)
    {
        lock (_refreshGate)
        {
            foreach (var kv in _widgets)
            {
                var widget = kv.Value;
                if (activeOnly && !widget.IsActive)
                {
                    continue;
                }

                var (summary, err) = FetchSummaryOrError(widget.State.DayOffset);
                PushWidgetUpdate(widget.Id, widget.DefinitionId, widget.Size, summary, err, widget.State);
            }
        }
    }

    private static (WidgetSummaryDto? Summary, string? ErrorMessage) FetchSummaryOrError(int dayOffset = 0)
    {
        try
        {
            var res = GetSummaryCachedAsync(dayOffset).GetAwaiter().GetResult();
            if (res.IsOk && res.Data is not null)
            {
                return (res.Data, null);
            }
            WidgetComServer.Log($"widget.summary.get(dayOffset={dayOffset}) returned error: {res.ErrorCode} - {res.ErrorMessage}");
            return (null, res.ErrorMessage ?? "FluentTime");
        }
        catch (Exception ex)
        {
            WidgetComServer.Log($"FetchSummaryOrError(dayOffset={dayOffset}) failed: {ex}");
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
