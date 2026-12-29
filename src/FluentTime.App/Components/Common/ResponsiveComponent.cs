using System;
using Microsoft.UI.Reactor.Core;
using FluentTime.App.State;

namespace FluentTime.App.Components.Common;

internal static class BreakpointSubscription
{
    public static Action Subscribe(double minWidth, Ref<bool> matchedRef, Action<bool> setMatched)
    {
        void Sync(double width)
        {
            if (width <= 0) return;
            var next = width >= minWidth;
            if (next != matchedRef.Current)
            {
                matchedRef.Current = next;
                setMatched(next);
            }
        }

        Sync(WindowMetricsStore.CurrentWidth);
        WindowMetricsStore.WidthChanged += Sync;
        return () => WindowMetricsStore.WidthChanged -= Sync;
    }
}

/// <summary>
/// 仅在跨过宽度断点阈值时触发重渲的组件基类（替代逐像素订阅的 Reactor 内置 <c>UseBreakpoint</c>）。
/// </summary>
internal abstract class ResponsiveComponent : Component
{
    protected new bool UseBreakpoint(double minWidth)
    {
        var (matched, setMatched) = UseState(WindowMetricsStore.ResolveCurrentWidth(UseWindow()) >= minWidth);
        var matchedRef = UseRef(matched);
        matchedRef.Current = matched;
        UseEffect(() => BreakpointSubscription.Subscribe(minWidth, matchedRef, setMatched), minWidth);
        return matched;
    }
}

/// <inheritdoc cref="ResponsiveComponent" />
internal abstract class ResponsiveComponent<TProps> : Component<TProps>
{
    protected new bool UseBreakpoint(double minWidth)
    {
        var (matched, setMatched) = UseState(WindowMetricsStore.ResolveCurrentWidth(UseWindow()) >= minWidth);
        var matchedRef = UseRef(matched);
        matchedRef.Current = matched;
        UseEffect(() => BreakpointSubscription.Subscribe(minWidth, matchedRef, setMatched), minWidth);
        return matched;
    }
}
