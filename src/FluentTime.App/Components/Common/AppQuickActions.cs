using System;
using System.Threading.Tasks;
using Microsoft.UI.Reactor;
using Microsoft.UI.Reactor.Core;
using FluentTime.App.Interop;
using FluentTime.App.Localization;
using FluentTime.App.State;
using FluentTime.App.Styling;
using static Microsoft.UI.Reactor.Factories;

namespace FluentTime.App.Components.Common;

/// <summary>
/// 应用行原生 Fluent 2 右键快捷菜单（查看详情 / 快速分类子菜单 / 排除此应用，带 Undo Toast 撤销）。
/// 用于主页前 5 应用行与屏幕使用页应用排行行，零静态视觉噪音、零反射。
/// </summary>
internal static class AppQuickActions
{
    internal static readonly string[] CategoryOptions =
    [
        "开发", "浏览", "沟通", "效率", "设计", "媒体", "游戏", "系统", "其他"
    ];

    public static Element BuildContextMenu(
        AppUsageRowDto app,
        Action onViewDetail,
        Action? onDataMutated)
    {
        var appName = app.Name;
        var exeName = app.ExeName;
        var prevCategory = string.IsNullOrWhiteSpace(app.Category) ? "其他" : app.Category;
        var radioGroup = $"app-cat-{app.AppId}";

        var categoryItems = new MenuFlyoutItemBase[CategoryOptions.Length];
        for (var i = 0; i < CategoryOptions.Length; i++)
        {
            var targetCat = CategoryOptions[i];
            var targetLabel = L10n.Category(targetCat);
            var isCurrent = string.Equals(prevCategory, targetCat, StringComparison.Ordinal);

            categoryItems[i] = RadioMenuItem(
                text: targetLabel,
                groupName: radioGroup,
                isChecked: isCurrent,
                onClick: () =>
                {
                    if (string.Equals(prevCategory, targetCat, StringComparison.Ordinal)) return;
                    _ = ChangeCategoryWithUndoAsync(exeName, appName, prevCategory, targetCat, onDataMutated);
                });
        }

        MenuFlyoutItemBase[] menuItems =
        [
            MenuItem(L10n.T("查看详情"), onViewDetail) with
            {
                IconElement = FluentSystemIcons.IconData(FluentSystemIcons.Open, size: 16)
            },
            MenuSubItem(L10n.T("快速分类"), categoryItems) with
            {
                IconElement = FluentSystemIcons.IconData(FluentSystemIcons.Tag, size: 16)
            },
            MenuSeparator(),
            MenuItem(L10n.T("排除此应用"), () => _ = ExcludeAppWithUndoAsync(exeName, appName, onDataMutated)) with
            {
                IconElement = FluentSystemIcons.IconData(FluentSystemIcons.Prohibited, size: 16)
            }
        ];

        return MenuItems(menuItems);
    }

    private static async Task ChangeCategoryWithUndoAsync(
        string exeName,
        string appName,
        string prevCategory,
        string nextCategory,
        Action? onDataMutated)
    {
        try
        {
            var res = await CoreBridge.SetAppCategoryAsync(exeName, nextCategory).ConfigureAwait(false);
            if (res.IsOk && res.Data?.Saved == true)
            {
                onDataMutated?.Invoke();
                var nextLabel = L10n.Category(nextCategory);
                var prevLabel = L10n.Category(prevCategory);
                ToastStore.Show(
                    L10n.F("已将 {0} 归类为「{1}」", appName, nextLabel),
                    L10n.T("撤销"),
                    async () =>
                    {
                        var undoRes = await CoreBridge.SetAppCategoryAsync(exeName, prevCategory).ConfigureAwait(false);
                        if (undoRes.IsOk && undoRes.Data?.Saved == true)
                        {
                            onDataMutated?.Invoke();
                            ToastStore.Show(L10n.F("已恢复 {0} 的分类为「{1}」", appName, prevLabel));
                        }
                        else
                        {
                            ToastStore.Show(
                                L10n.F("撤销分类修改失败：{0}", undoRes.ErrorMessage ?? L10n.T("无法写回最新配置")),
                                kind: ToastKind.Warning);
                        }
                    });
            }
            else
            {
                ToastStore.Show(
                    L10n.F("修改应用分类失败：{0}", res.ErrorMessage ?? L10n.T("无法写回最新配置")),
                    kind: ToastKind.Warning);
            }
        }
        catch (Exception ex)
        {
            ToastStore.Show(L10n.F("修改应用分类失败：{0}", ex.Message), kind: ToastKind.Warning);
        }
    }

    private static async Task ExcludeAppWithUndoAsync(
        string exeName,
        string appName,
        Action? onDataMutated)
    {
        try
        {
            var res = await CoreBridge.ToggleAppRuleAsync(exeName, excluded: true).ConfigureAwait(false);
            if (res.IsOk && res.Data?.Saved == true)
            {
                onDataMutated?.Invoke();
                ToastStore.Show(
                    L10n.F("已排除 {0}", appName),
                    L10n.T("撤销"),
                    async () =>
                    {
                        var undoRes = await CoreBridge.ToggleAppRuleAsync(exeName, excluded: false).ConfigureAwait(false);
                        if (undoRes.IsOk && undoRes.Data?.Saved == true)
                        {
                            onDataMutated?.Invoke();
                            ToastStore.Show(L10n.F("已恢复统计 {0}", appName));
                        }
                        else
                        {
                            ToastStore.Show(
                                L10n.F("撤销排除失败：{0}", undoRes.ErrorMessage ?? L10n.T("无法写回最新配置")),
                                kind: ToastKind.Warning);
                        }
                    });
            }
            else
            {
                ToastStore.Show(
                    L10n.F("排除应用失败：{0}", res.ErrorMessage ?? L10n.T("无法写回最新配置")),
                    kind: ToastKind.Warning);
            }
        }
        catch (Exception ex)
        {
            ToastStore.Show(L10n.F("排除应用失败：{0}", ex.Message), kind: ToastKind.Warning);
        }
    }
}
