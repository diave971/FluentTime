using System.Threading;
using System.Threading.Tasks;
using Microsoft.Windows.Widgets.Providers;
using FluentTime.App.Platform;

namespace FluentTime.App.Widgets;

/// <summary>
/// 主界面发生状态变更（暂停/恢复、启动后台、修改设置、清空数据）时，
/// 立即失效 2s 摘要缓存，并在 MSIX 打包模式下按各固定小组件自身的 (DefinitionId, Size) 推送最新卡片。
/// </summary>
internal static class WidgetRefreshHelper
{
    private static int _inFlight;

    internal static void NotifyDataChangedInBackground()
    {
        FluentTimeWidgetProvider.InvalidateSummaryCache();

        if (!PackageIdentity.IsPackaged || WidgetComServer.IsRunningAsComServer)
        {
            return;
        }

        if (Interlocked.Exchange(ref _inFlight, 1) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                var infos = WidgetManager.GetDefault().GetWidgetInfos();
                if (infos is null || infos.Length == 0)
                {
                    return;
                }

                FluentTimeWidgetProvider.InvalidateSummaryCache();
                var summary = await FluentTimeWidgetProvider.GetSummaryCachedAsync().ConfigureAwait(false);
                if (!summary.IsOk || summary.Data is null)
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

                    FluentTimeWidgetProvider.PushWidgetUpdate(
                        ctx.Id,
                        ctx.DefinitionId,
                        ctx.Size,
                        summary.Data);
                }
            }
            catch
            {
                // 小组件未启用或宿主不可达时静默忽略，绝不影响主界面操作
            }
            finally
            {
                Volatile.Write(ref _inFlight, 0);
            }
        });
    }
}
