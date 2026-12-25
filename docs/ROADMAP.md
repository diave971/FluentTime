# FluentTime 开发路线图

> 当前工作区版本 `0.1.0`。本文仅列出已落地基线以及 `TECH_SPEC.md`、`UI_IMPLEMENTATION.md` 中已确定的演进与验收事项。未实际在真机/沙盒中完成的验证一律标为「待实机验收」。

---

## 1. 已定型基线（核心内核与工程基础设施）

以下能力已在当前仓库（`0.1.0`）落地并通过自动化门禁（`scripts\check.ps1`）：

| 阶段 / 模块 | 内容摘要 |
| --- | --- |
| **Rust 双进程与 FFI 架构** | `fluenttime-core`（SQLite WAL、统计聚合、日期/时区换算、TOML 配置、IPC 协议、里程碑与报告、导出）、`fluenttime-daemon`（纯单线程 Win32 `FluentTimeDaemon.exe`）、`fluenttime-ffi`（`cdylib` + `csbindgen` 自动生成 `NativeMethods.g.cs`）。 |
| **Reactor 原生桌面端** | `src/FluentTime.App`（`.NET 10` Native AOT、`Microsoft.UI.Reactor`、`WinAppSDK 2.7.0` 自包含非打包、`Win2D 1.4.0`、零 XAML、零 WebView2、`System.Text.Json` Source Generator）。 |
| **数据一致性与用户控制** | 安全清库（暂停 → 事务清库 → 后台 `DataReset` → 恢复原状态）、原子配置写盘与后台 `ReloadConfig` 同步、排除名单 / 白名单双模式、SQLite 一致性只读快照 CSV / JSON 导出、后台落盘状态上报。 |
| **T0 工程基线** | 建立完整仓库基线与 `scripts\Run-Dev.ps1` / `scripts\demo.ps1` / `scripts\check.ps1` 隔离开发与 Native AOT 0 警告门禁。 |
| **T1 安装、打包与协议注册** | 迁移 `scripts\package.ps1`（`dotnet publish` 联动 Rust 产物输出 `FluentTime-Setup-<版本>.exe`）与 `installer\fluenttime.iss`（新 AppId GUID、`FluentTime.App` AUMID、`HKCU\...\Run\FluentTime` 自启、`fluenttime://` URL 协议注册、随包附带 `LICENSE` 与 `THIRD-PARTY-NOTICES.txt`）。 |
| **T2 系统通知统一化** | 移除旧 `launch_card` 独立窗口路径，欢迎、早安、收工与里程碑统一通过 Windows 系统 Toast 发出，点击经 `fluenttime://open/...` 唤起对应页面；保留 `ritual_log` 防重与 `notification_log` 记录。 |
| **T3 技术验证** | 确定胶囊 `AutoSuggestBox`（保持胶囊圆角 + 独立弹层）、原生 `SelectorBar` 替换自绘分段控件、单色 `NavIconDecorator`、`Expander` + `ToggleSwitch` 及底部胶囊 Toast + `UseAnnounce` 的可行方案。 |
| **T4 应用外壳** | 标题栏胶囊搜索框与 `Ctrl+F` 聚焦、搜索结果锚点直达设置/提醒并短暂高亮、单色导航图标（里程碑改用 `Trophy` 图标）、后台记录 PID/落盘时间收进详情。 |

---

## 2. UI/UX 现代化与质量收尾（T5 – T9）

对应 `UI_IMPLEMENTATION.md` 的分阶段交付计划（每项独立验收并通过 `scripts\check.ps1`）：

| 任务 | 目标与关键交付 | 验收重点 |
| --- | --- | --- |
| **T5 反馈与可逆操作** | 新增 `State/ToastStore.cs` 与 `MainShell` 底部居中胶囊 Toast 宿主；支持撤销删除应用限额、移除过滤名单项与排除应用（仅回写单项至最新配置）；输入校验改为字段旁提示；切换空白名单前显式确认；同步补齐根 `DESIGN.md` 的 Toast 规范。 | 连续触发仅留最后一条；键盘可触发撤销；悬停/聚焦不提前消失；页面切换后状态一致。 |
| **T6 首次说明与主页精简** | 主页新增可关闭首次说明卡（状态存入 SQLite `meta`，并纳入 `export.rs` 的 `KEPT_META_KEYS`）；按新层次精简主页，移除专注守护快捷开关、主页限额列表与“按分类”切换（保留 Rust `notifications.toggle_quick` 命令兼容）。 | 有数据、无数据、后台停止、暂停、超限 5 种状态核验；后台未运行时不宣称已开始记录。 |
| **T7 逐页 Fluent 2 视觉迁移** | 按「设置 → 提醒与通知 → 屏幕使用与应用详情 → 键鼠 → 报告 → 里程碑」逐页迁移；用原生 `SelectorBar` 替换自绘 `SegmentedSwitchControl`；全部沿用经典 `ScrollViewer` / `ListView<T>` / `GridView<T>` 且不嵌套。 | 设置保留自定义时区/换日/空闲值；提醒展开态刷新不丢失；屏幕页返回保留筛选与滚动位置；键鼠键位几何不变；报告 PNG 导出与分享脱敏复测；隐藏里程碑不泄露名称。 |
| **T8 文档重写与旧残留清理** | 按 FluentTime 定位重写 `docs/PRODUCT.md`、`docs/ROADMAP.md`，将 `docs/DESIGN.md` 改为指向外层根目录 `DESIGN.md` 的短说明，更新 `docs/ARCHITECTURE.md`、`docs/TESTING.md`、`docs/perf.md`、`docs/spikes.md`、工作流及源码过期注释；保留许可与上游致谢，暂不重命名内部类型/ID（如 `EchoUri`、`first_echo`）。 | 门禁全通过；全仓残留 `Echo` / `echo://` 审计清单清晰区分已清理项与有意保留项。 |
| **T9 无障碍与收尾验收** | 在隔离数据环境下开展完整真机与无障碍验收。 | 纯键盘走完看今日数据、暂停、设限额、排除、撤销、导出；高对比度、200% DPI 缩放、减少动画、760px 最小宽度；图表文字值与读屏 `AutomationProperties` 完备；深浅色视觉复核。 |

---

## 3. 发布前实机与分发验收（待实机验收）

在标记正式发行版前，需在真实 Windows 10 1903+ / Windows 11 环境（或 Windows Sandbox / 虚拟机）完成以下检查并留存记录：

- [ ] **安装、自启与协议验收**：通过 `scripts\package.ps1` 构建 `FluentTime-Setup-<版本>.exe`，按 [安装清单](../installer/README.md) 逐项验证全新安装、开始菜单 AUMID（`FluentTime.App`）、注销重登自启、`fluenttime://open/...` 与 `fluenttime://snooze/...` 协议唤起、带数据覆盖升级、卸载保留/清除数据与注册表清理。
- [ ] **后台采集兼容性与稳定性**：按 [手动验收清单](TESTING.md) 实测管理员窗口（UIPI）、UWP 应用、多显示器、锁屏/熄屏/睡眠与媒体播放延长；连续采样 1 小时并开展 7 天日常稳定性观测，将实测工作集（目标 `< 8 MB`）、CPU（目标 `< 0.1%`）、体积与每日写入量记录至 [性能记录](perf.md)。
- [ ] **分发与许可核对**：复核 `LICENSE`（GPL-3.0-only）与 `THIRD-PARTY-NOTICES.txt`（含上游 `Mystic-Stars/echo`、`Microsoft.UI.Reactor`、`Microsoft Fluent System Icons`、WinAppSDK/Win2D、SQLite 与 Rust 依赖声明）；在确定正式发布仓库后对齐 `crates/fluenttime-core/src/update.rs` 的发布地址与安装包命名规则，并完成可执行文件及安装包的代码签名验证。

---

## 4. 本期明确不做的项

依据 `UI_IMPLEMENTATION.md` §1 已定决策，下列内容不在当前版本范围内：

| 项 | 决策 |
| --- | --- |
| **独立仪式卡片小窗（`--card`）** | 本期统一使用 Windows 系统 Toast 通知，不再维护独立浮窗。 |
| **应用限额智能默认值（近 7 天日均）** | 本期不做，由用户按需显式设定限额。 |
| **吉祥物插画与拟人化文案** | 永久放弃，严格坚持纯正 Windows 11 Fluent 2 系统工具风格。 |
