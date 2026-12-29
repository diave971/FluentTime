using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Windows.Widgets;
using Microsoft.Windows.Widgets.Providers;
using FluentTime.App.Interop;
using FluentTime.App.Platform;

namespace FluentTime.App.Widgets;

/// <summary>
/// 主界面发生状态变更（暂停/恢复、启动后台、修改设置、清空数据）时，
/// 在 MSIX 打包模式下顺手把最新数据推送给已固定的 Windows 11 小组件。
/// </summary>
internal static class WidgetRefreshHelper
{
    private static int _inFlight;

    internal static void NotifyDataChangedInBackground()
    {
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

                var summary = await CoreBridge.GetWidgetSummaryAsync().ConfigureAwait(false);
                if (!summary.IsOk || summary.Data is null)
                {
                    return;
                }

                var dataJson = WidgetCardBuilder.BuildDataJson(summary.Data);
                var mgr = WidgetManager.GetDefault();
                foreach (var info in infos)
                {
                    var ctx = info.WidgetContext;
                    if (ctx is null || string.IsNullOrEmpty(ctx.Id))
                    {
                        continue;
                    }

                    var opts = new WidgetUpdateRequestOptions(ctx.Id)
                    {
                        Template = WidgetCardBuilder.GetTemplate(ctx.Size),
                        Data = dataJson,
                    };
                    mgr.UpdateWidget(opts);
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
