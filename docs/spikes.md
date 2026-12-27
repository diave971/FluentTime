# FluentTime 技术验证结论（Spikes）

本文件记录当前架构继续沿用的关键 Windows 底层方案，以及 FluentTime UI 现代化阶段（T3）的最小原型验证结论。所有视觉与安装行为的最终确认仍需按 [TESTING.md](TESTING.md) 与 [installer/README.md](../installer/README.md) 在实机或沙盒完成。

---

## 1. 后台采集与事件循环（`fluenttime-daemon`）

- **隐藏普通顶层窗口**：[crates/fluenttime-daemon/src/main.rs](../crates/fluenttime-daemon/src/main.rs) 创建隐藏普通顶层窗口（而非 `HWND_MESSAGE`），以接收 `WM_POWERBROADCAST`、`WM_WTSSESSION_CHANGE` 与 `TaskbarCreated` 广播；单线程通过 `MsgWaitForMultipleObjectsEx` 同时处理窗口消息与命名管道事件，无需 Tokio。
- **状态机与空闲回溯**：[crates/fluenttime-daemon/src/app.rs](../crates/fluenttime-daemon/src/app.rs) 每 5 秒检查状态、约每 60 秒批量落盘。仅提交已确认的在场区间，未确认区间暂留内存以便在判定离开后回溯撤回。[crates/fluenttime-daemon/src/recorder_tests.rs](../crates/fluenttime-daemon/src/recorder_tests.rs) 覆盖跨落盘切窗、锁屏、熄屏、暂停与睡眠中断。
- **实时统计合并**：`fluenttime-ffi` 在查询实时页面数据时，先以只读事务读取 SQLite WAL 快照，再通过命名管道读取 daemon 内存增量（`LiveDelta`）合并，避免落盘边界处漏计或重复计数。
- **跨完整性通信**：[crates/fluenttime-daemon/src/security.rs](../crates/fluenttime-daemon/src/security.rs) 为管道与单实例 Mutex 设置「当前用户可访问 + Medium 完整性标签」安全描述符，使提权运行的后台仍能与标准权限的 `FluentTime.exe` 及 `--quit` 通信，同时拦截远程与低完整性访问。
- **待实机验证项**：管理员窗口 UIPI、UWP 应用、多显示器、媒体播放延长以及 1 小时性能 / 7 天稳定性，执行步骤见 [TESTING.md](TESTING.md) 与 [perf.md](perf.md)。

---

## 2. Windows 系统 Toast 与 `fluenttime://` 协议激活

- **WinRT 发送方式**：[crates/fluenttime-daemon/src/toast.rs](../crates/fluenttime-daemon/src/toast.rs) 在主线程调用 `RoInitialize(RO_INIT_MULTITHREADED)`（选用 MTA 防止跨进程 `Show` 调用在 STA 模态循环中重入窗口过程），通过 `ToastNotificationManager::CreateToastNotifierWithId("FluentTime.App")` 发送原生 `ToastGeneric` 通知；不嵌入吉祥物插画，由系统自动展示应用图标（应用限额通知可选附带该应用本地图标）。所有错误仅写日志，不影响采集。
- **AUMID 依赖说明**：非打包（非 MSIX）桌面程序在免 COM `CustomActivator` 模式下调用 `CreateToastNotifierWithId` 时，Windows 11 依赖开始菜单中绑定同一 `AppUserModelID`（`FluentTime.App`）的快捷方式（`shell:AppsFolder\FluentTime.App`）以及 `HKCU\Software\Classes\AppUserModelId\FluentTime.App`（`DisplayName` / `IconUri` / `ShowInSettings`）解析应用名称与图标；[toast.rs](../crates/fluenttime-daemon/src/toast.rs) 会在 `Toaster::init()` 时自动注册当前用户 `HKCU` 键值并在缺失或目标失效时补建开始菜单快捷方式（已有有效安装快捷方式时保持不覆盖），[installer/fluenttime.iss](../installer/fluenttime.iss) 亦同步写入并在卸载时清理。
- **协议激活（免 COM 激活器）**：安装包在 `HKCU\Software\Classes\fluenttime` 注册 `"{app}\FluentTime.exe" "%1"`（卸载时清理）。
  - `fluenttime://open/<page>`：打开主窗口或经 `SingleInstanceGuard` 唤醒已有窗口并路由至目标页面（`home` / `screen` / `keyboard` / `reports` / `achievements` / `notifications` / `settings` 等）。
  - `fluenttime://snooze/<sedentary|eye|late_night>?minutes=N`：`FluentTime.exe` 入口同步经 `fluenttime-ffi` 转发 `Request::Snooze` 后立即退出，不占单实例锁、不弹出窗口。
  - 「知道了」类关闭按钮使用系统内置 `activationType="system" arguments="dismiss"`，不拉起任何进程。
- **统一系统通知决策（T2）**：欢迎、早安、收工与里程碑均统一通过系统 Toast 发出，不再启动独立卡片窗口；同类通知使用相同 `Tag` 与 `Group = "fluenttime"` 在通知中心去重覆盖。
- **免打扰判定**：通过 `SHQueryUserNotificationState` 识别全屏（`QUNS_BUSY` / `QUNS_RUNNING_D3D_FULL_SCREEN` / `QUNS_APP`）、演示模式（`QUNS_PRESENTATION_MODE`）与专注状态（`QUNS_QUIET_TIME`），结合用户配置的安静时段推迟提醒；不依赖未公开的 WNF 状态。

---

## 3. Fluent 2 / Reactor 界面技术验证结论（T3）

基于 `Microsoft.UI.Reactor 0.1.0-preview.18` 与 `WindowsAppSDK 2.7.0`（`.NET 10` Native AOT）在 UI 改造前完成的最小验证结论：

| 验证项 | 实测结论 | 落地约定 |
| --- | --- | --- |
| **胶囊 `AutoSuggestBox`（圆角 16）** | **通过**。配合 `AutoSuggestBoxHelper.KeepInteriorCornersSquare = false`，静止、聚焦、下拉展开及高对比度下均无直角残边，下拉建议作为独立 `8px` 圆角浮层呈现。 | 仅限标题栏全局搜索框，已作为正式例外记入外层根目录 `DESIGN.md`；页内搜索/输入框保持标准 `4px` 圆角。 |
| **原生 `SelectorBar` 替换自绘 `SegmentedSwitchControl`** | **通过**。在快速点击、`nav.Replace` 路由切换以及浅/深色切换下均无闪烁或残色。 | 删除约 140 行自绘 `SegmentedSwitchControl`，在 `UsageCharts.SegmentedSwitch` 内直接委托原生 `SelectorBar`。 |
| **单色导航图标** | **通过**。单层渲染在选中（Filled + 系统强调色）、未选（Regular）与高对比度下表现稳定，`InfoBadge` 正常保留。 | 在 `NavIconDecorator` 中去掉旧双色分层，改用单色 Microsoft Fluent System Icons；里程碑改用 `Trophy` 图标。 |
| **`Expander` 头部放 `ToggleSwitch`** | **通过**。切换开关不误触卡片展开，键盘可分别操作展开与开关。 | 应用于「提醒与通知」页带子参数的规则卡片。 |
| **底部居中胶囊 Toast + `UseAnnounce`** | **通过**。讲述人可经 `UseAnnounce()`（`LiveSetting="Polite"`）播报，且浮层不遮挡底层输入交互。 | 宿主置于 `MainShell` 根浮层，规范已补充至外层根目录 `DESIGN.md`。 |
| **原生滚动体系** | WinUI 3 `ScrollView` / `ItemsView` 存在滚轮与白帧风险。 | 全站坚持经典 `ScrollViewer` / `ListView<T>` / `GridView<T>`，严禁在 `ScrollViewer` 内嵌套 `ListView` / `GridView`。 |

---

## 4. 已退役的历史验证项（原上游 Echo / Slint 方案）

以下历史 Spike 属于上游 Slint 架构，FluentTime 已全面迁移至 **Microsoft.UI.Reactor（.NET 10 Native AOT）+ Win2D + 原生系统通知**，不再适用或维护：

- **原 S1（Slint 自绘无边框窗口与 CBT 子类化）**：已由 WinUI 3 原生 `Window`、`ExtendsContentIntoTitleBar = true`、`TitleBar` 与 Reactor `WithPersistence` 取代。
- **原 S2（HarmonyOS Sans 嵌入字体与 FemtoVG/Skia 渲染器）**：已由 Windows 11 原生 `Segoe UI Variable` / `Microsoft YaHei UI` 与 WinUI 3 DirectComposition / Win2D 取代。
- **原 S5（`--render-report` 独立软件渲染子进程出图）**：已由 `ReportsPage` 进程内 Win2D 高 DPI PNG 导出取代。
- **原 S6（`--card` 独立仪式卡片浮窗）**：已于 T2 统一改为 Windows 原生系统 Toast 通知。
