using System;
using System.Threading;
using System.Threading.Tasks;

namespace FluentTime.App.State;

internal enum ToastKind
{
    Success,
    Info,
    Warning
}

internal sealed record ToastMessage(
    long Id,
    ToastKind Kind,
    string Message,
    string? ActionLabel = null,
    Func<Task>? OnAction = null,
    int DurationMs = 3000);

/// <summary>
/// 应用级底部胶囊 Toast 状态源（参照 AppThemeStore 订阅模式，同时仅显示一条）。
/// </summary>
internal static class ToastStore
{
    private static long _nextId;
    private static ToastMessage? _current;

    public static event Action<ToastMessage?>? ToastChanged;

    public static ToastMessage? Current => Volatile.Read(ref _current);

    public static long Show(
        string message,
        string? actionLabel = null,
        Func<Task>? onAction = null,
        ToastKind kind = ToastKind.Success,
        int? durationMs = null)
    {
        var id = Interlocked.Increment(ref _nextId);
        var duration = durationMs ?? (!string.IsNullOrWhiteSpace(actionLabel) || kind != ToastKind.Success ? 6000 : 3000);
        var toast = new ToastMessage(id, kind, message, actionLabel, onAction, duration);
        Volatile.Write(ref _current, toast);
        ToastChanged?.Invoke(toast);
        return id;
    }

    public static void Dismiss(long? expectedId = null)
    {
        var cur = Volatile.Read(ref _current);
        if (cur is null) return;
        if (expectedId.HasValue && cur.Id != expectedId.Value) return;
        if (Interlocked.CompareExchange(ref _current, null, cur) == cur)
        {
            ToastChanged?.Invoke(null);
        }
    }
}
