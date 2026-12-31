# FluentTime 开发路线图

> 当前版本 `1.2612.2`（含 P0–P3 工程打磨交付项）。本文记录已落地的架构与功能基线，以及发布前的实机验收事项。未在真机或沙盒中完成的验证一律标为「待实机验收」。

---

## 1. 已定型基线（核心内核与工程基础设施）

以下能力已在当前仓库（`1.2612.2`）落地并通过自动化门禁（`scripts\check.ps1`）：

| 阶段 / 模块 | 内容摘要 |
| --- | --- |
| **Rust 双进程与 FFI 架构** | `fluenttime-core`（SQLite WAL、统计聚合、日期/时区换算、TOML 配置、IPC 协议、里程碑与报告、导出）、`fluenttime-daemon`（纯单线程 Win32 `FluentTimeDaemon.exe`）、`fluenttime-ffi`（`cdylib` + `csbindgen` 自动生成 `NativeMethods.g.cs`）。 |
| **Reactor 原生桌面端** | `src/FluentTime.App`（`.NET 10` Native AOT、`Microsoft.UI.Reactor 0.1.0-preview.19`、`WinAppSDK 2.7.0`、`Win2D 1.4.0`、零 XAML、零 WebView2、`System.Text.Json` Source Generator）。 |
| **数据一致性与用户控制** | 安全清库（暂停 → 事务清库 → 物理擦除 → 后台 `DataReset` → 恢复原状态）、原子配置写盘与后台 `ReloadConfig` 同步、排除名单 / 白名单双模式、SQLite 一致性只读快照 CSV / JSON 导出、后台落盘状态上报。 |
| **T0 工程基线** | 建立完整仓库基线与 `scripts\Run-Dev.ps1` / `scripts\demo.ps1` / `scripts\check.ps1` 隔离开发与 Native AOT 0 警告门禁。 |
| **T1 安装、打包与协议注册** | 落地 `scripts\package.ps1` 与 `installer\fluenttime.iss`（新 AppId GUID、`FluentTime.App` AUMID、`HKCU\...\Run\FluentTime` 自启、`fluenttime://` URL 协议注册、随包附带 `LICENSE` 与 `THIRD-PARTY-NOTICES.txt`），后续已升级为 `x64 + ARM64` 双架构打包。 |
| **T2 系统通知统一化** | 移除旧 `launch_card` 独立窗口路径，欢迎、早安、收工与里程碑统一通过 Windows 系统 Toast 发出，点击经 `fluenttime://open/...` 唤起对应页面；保留 `ritual_log` 防重与 `notification_log` 记录。 |
| **T3 技术验证** | 确定胶囊 `AutoSuggestBox`（保持胶囊圆角 + 独立弹层）、原生 `SelectorBar` 替换自绘分段控件、单色 `NavIconDecorator`、`Expander` + `ToggleSwitch` 及底部胶囊 Toast + `UseAnnounce` 的可行方案。 |
| **T4 应用外壳** | 标题栏胶囊搜索框与 `Ctrl+F` 聚焦、搜索结果锚点直达设置/提醒并短暂高亮、单色导航图标（里程碑改用 `Trophy` 图标）、后台记录 PID/落盘时间收进详情。 |

---

## 2. UI/UX 现代化与视觉迁移（T5 – T9）

| 任务 | 目标与关键交付 | 当前状态 |
| --- | --- | --- |
| **T5 反馈与可逆操作** | 新增 `State/ToastStore.cs` 与 `MainShell` 底部居中胶囊 Toast 宿主；支持撤销删除应用限额、移除过滤名单项与排除应用（仅回写单项至最新配置）；输入校验改为字段旁提示；切换空白名单前显式确认；同步补齐根 `DESIGN.md` 的 Toast 规范。 | 代码落地并通过自动化门禁 |
| **T6 首次说明与主页精简** | 主页新增可关闭首次说明卡（状态存入 SQLite `meta`，并纳入 `export.rs` 的 `KEPT_META_KEYS`）；按新层次精简主页，移除专注守护快捷开关、主页限额列表与“按分类”切换（保留 Rust `notifications.toggle_quick` 命令兼容）。 | 代码落地并通过自动化门禁 |
| **T7 逐页 Fluent 2 视觉迁移** | 按「设置 → 提醒与通知 → 屏幕使用与应用详情 → 键鼠 → 报告 → 里程碑」逐页迁移；用原生 `SelectorBar` 替换自绘 `SegmentedSwitchControl`；全部沿用经典 `ScrollViewer` / `ListView<T>` / `GridView<T>` 且不嵌套。 | 代码落地并通过自动化门禁 |
| **T8 文档重写与旧残留清理** | 按 FluentTime 定位重写 `docs/`、工作流与源码注释，清理未使用的旧资源与冗余文件，保留 GPL-3.0 许可与上游 `Mystic-Stars/echo` 致谢。 | 代码落地并通过自动化门禁 |
| **T9 无障碍与真机收尾验收** | 补齐填充/线框图标映射、图表读屏 `AutomationProperties`、键盘访问与高对比度适配；隔离数据环境下的纯键盘、200% DPI、高对比度与深浅色全链路真机复核纳入发布前验收。 | 代码已补齐；**待实机验收** |

---

## 3. 演进功能交付（v1.2612.x）

以下特性已在 `1.2612.1` – `1.2612.2` 及小组件分支合入主线并完成代码落地：

| 模块 | 已落地能力摘要 | 验收状态 |
| --- | --- | --- |
| **6 语言零反射国际化** | 完整内置 `zh-CN`、`zh-TW`、`en-US`、`ja-JP`、`ko-KR`、`ru-RU` 6 语言静态词典与 Rust FFI / 后台托盘 / Toast / MSIX `.resw` 本地化资源，支持运行期切换语言。 | 自动化门禁通过；多语言真机布局复核**待实机验收** |
| **窗口材质与 48 色强调色热切换** | 支持用户手动切换窗口背景材质（Mica / Mica Alt / Acrylic / Acrylic Thin / 无材质）与 48 色自定义主题强调色（记录最近使用颜色，高对比度模式始终自动让位系统配色方案）。 | 自动化门禁通过；材质渲染**待实机验收** |
| **JIS 109 键盘布局与启动体验** | 在标准 ANSI 104 布局外新增 **JIS 109** 键盘热力图几何映射，打磨启动闪屏，消除壳层切换与时间轴色带的悬停/滚动抖动。 | 自动化门禁通过；JIS 键位实测**待实机验收** |
| **MSIX Store Framework-Dependent 双架构打包** | 落地 `scripts/package-msix.ps1` 与 `packaging/Package.appxmanifest`，默认采用 Framework-Dependent（声明依赖 `Microsoft.WindowsAppRuntime.2`）产出单架构 `.msix` 与 `x64 + ARM64` 合并 `.msixbundle`，补齐浅色任务栏 `altform-lightunplated` 图标与隐私/合规文档。 | 脚本与清单落地；Store 提审与侧载**待实机验收** |
| **Windows 11 4 款模块化 Bento 小组件（v7）** | 通过 Out-of-Process COM Server 提供 `FluentTimeRing`（今日概览环）、`FluentTimeBars`（应用与分类排行）、`FluentTimeTrends`（7 日/28 日趋势热力图）、`FluentTimeInput`（键鼠与迷你热力图）4 款独立小组件（均支持 Small / Medium / Large），采用 Direct2D WARP 2x Retina 离屏渲染、当日/昨日与视角微控切换，以及子块级 `fluenttime://open/...` 深链直达。 | 代码与预览资源落地；Win11 小组件面板**待实机验收** |

---

## 4. P0 – P3 全栈工程打磨

本轮针对代码健壮性、交互闭环、隐私安全与发布工程完成了系统性打磨：

| 优先级 | 核心改造项 | 说明 |
| --- | --- | --- |
| **P0 — 稳定性与全栈 CI 门禁** | 移除未接线自动更新死代码；全栈 CI 门禁与绑定防漂移 | 彻底删除未使用的 `update.rs` 及 daemon 每 6 小时 `--update-check`（根治非打包版定时弹出主窗问题，保留旧 `config.toml` 字段兼容）；`.github/workflows/ci.yml` 扩展监听 `crates/**`、`src/**`、`assets/**`、`packaging/**`、`scripts/**` 等路径，执行 `cargo fmt` + `scripts/check.ps1`（`cargo test` + `cargo clippy -D warnings` + `.NET 10` win-x64 Native AOT 0 `IL2*/IL3*` 警告 + 产物完整性）并严格执行 `csbindgen` 绑定 `NativeMethods.g.cs` 防漂移检查。 |
| **P1 — 返回链路闭环（R-01~R-05）** | 全应用导航与返回栈一致性 | 根治保活页返回后筛选条件与滚动偏移丢失（R-01）；补齐设置/里程碑全局搜索进应用详情后的侧栏映射（R-02）；理顺二级页点击同源侧栏项的返回/重置语义（R-03）；外部深链热唤醒改为压栈保留返回历史（R-04）；补齐顶部胶囊搜索框与详情页 `Esc` 快捷返回（R-05）。 |
| **P1 — 7 项 UI/UX 缺陷修复（UX-01~UX-07）** | 消除日期错位、误导归零与交互瑕疵 | 单应用详情小时图与日期切换全面改用后端 `day_start_hour` / `range_label` / `can_go_next`（UX-01、UX-02）；已排除应用详情保留历史只读记录并显示中性提示横幅、占比显示 `—`（UX-03）；主页趋势卡与屏幕页对比文案改用后端多语言字段消除中英混排（UX-04）；应用行挂载原生 Fluent `MenuFlyout` 右键菜单支持快捷分类与排除撤销（UX-05）；窗口最小化跳过主页 10 秒轮询空转并在恢复时补刷（UX-06）；底部胶囊 Toast 支持点击 `×` 与 `Esc` 即时关闭（UX-07）。 |
| **P2 — 存储性能、物理擦除与安全加固** | SQLite 索引、隐私清库、原子导出与 IPC 加固 | 在 `Db::setup` 幂等创建 `focus_span` 覆盖索引（不递增 `SCHEMA_VERSION` 保持降级兼容），重构 `stats::daily_totals` 单查询按日累加；清库提交后在事务外执行 `VACUUM` + `PRAGMA wal_checkpoint(TRUNCATE)` 物理擦除残页并收口单写者路径，库体积统计计入 `wal`/`shm`；数据导出改用原子临时目录 + `sync_all()` 替换；全权限级命名管道与单实例 Mutex 安全描述符加固及 `spawn_ui` 参数引号转义；修复命名管道粘包与缓冲区回缩；新增 2000+ 步零依赖确定性 LCG `Recorder` 状态机不变量测试。 |
| **P3 — 双架构分发、确定性供应链与无障碍** | `x64 + ARM64` 安装包、原子发版脚本、无障碍与日志轮转 | `scripts/package.ps1`、`installer/fluenttime.iss` 与 `.github/workflows/release.yml` 全面升级为 `x64 + ARM64` 双架构 Inno Setup 构建并输出统一 `SHA256SUMS.txt`；`ChineseSimplified.isl` 优先复用本机 Inno Setup 自带文件，缺失时按固定 `jrsoftware/issrc` commit（`is-7_2_0_0`）+ SHA-256 校验下载；`scripts/release.ps1` 增强为一键原子同步全仓版本文件；`InteractiveTimelineRibbon` 补齐键盘访问与高对比度适配，补齐 6 语言全局搜索同义词，小组件日志支持 1 MB 自动轮转（`widget.old.log`）。 |

---

## 5. 发布前实机与分发验收（待实机验收）

在标记正式发行版前，需在真实 Windows 10 1903+ / Windows 11 环境（含 x64 与 ARM64 或 Windows Sandbox / 虚拟机）完成以下检查并留存记录：

- [ ] **双架构安装包、自启与协议验收（待实机验收）**：通过 `scripts\package.ps1 -Arch x64` 与 `-Arch arm64` 构建 `FluentTime-Setup-<版本>-x64.exe` / `FluentTime-Setup-<版本>-arm64.exe`，按 [安装清单](../installer/README.md) 逐项验证全新安装、架构拦截、开始菜单 AUMID（`FluentTime.App`）、注销重登自启、`fluenttime://open/...` 与 `fluenttime://snooze/...` 协议唤起、带数据覆盖升级、卸载保留/清除数据与注册表清理。
- [ ] **MSIX 侧载、Store 提审与 Windows 11 小组件验收（待实机验收）**：在 Windows 11 真机验证 `scripts\package-msix.ps1` 产出的 `.msix` / `.msixbundle` 侧载安装、浅色/深色任务栏图标、`StartupTask` 自启、4 款模块化 Bento 小组件（Small / Medium / Large）在深浅色主题下的渲染清晰度、当日/昨日与视角微控交互、子块深链唤起及 `widget.log` 1 MB 轮转。
- [ ] **无障碍与多语言真机复核（待实机验收）**：在隔离演示数据环境下完成纯键盘走查（含时间轴 `←`/`→`/`Enter`、详情页与搜索框 `Esc` 返回、撤销 Toast）、Narrator 读屏、高对比度主题、200% DPI 缩放、减少动画、760px 最小宽度，以及 6 语言界面、搜索同义词与 JIS 109 键盘热力图复核。
- [ ] **后台采集兼容性与稳定性观测（待实机验收）**：按 [手动验收清单](TESTING.md) 实测管理员窗口（UIPI）、UWP 应用、多显示器、锁屏/熄屏/睡眠与媒体播放延长；连续采样 1 小时并开展 7 天日常稳定性观测，将实测工作集（目标 `< 8 MB`）、CPU（目标 `< 0.1%`）、体积与每日写入量记录至 [性能记录](perf.md)。
- [ ] **分发合规与代码签名（待实机验收）**：复核 `LICENSE`（GPL-3.0-only）、`THIRD-PARTY-NOTICES.txt`（含上游 `Mystic-Stars/echo`、`Microsoft.UI.Reactor`、`Microsoft Fluent System Icons`、WinAppSDK/Win2D、SQLite 与 Rust 依赖声明）与 `PRIVACY.md`，完成独立安装包可执行文件代码签名与 Microsoft Partner Center 提审。

---

## 6. 明确不做的项

下列内容按产品定位刻意排除：

| 项 | 决策 |
| --- | --- |
| **独立仪式卡片小窗（`--card`）** | 统一使用 Windows 系统 Toast 通知，不再维护独立浮窗。 |
| **应用内自动更新下载器（`--update-check`）** | 已彻底移除未接线死代码，升级统一交由 Microsoft Store 自动更新或 GitHub Releases 手动下载双架构安装包，保持后台守护零网络请求。 |
| **应用限额智能默认值（近 7 天日均）** | 不做隐式猜测，由用户按需显式设定限额。 |
| **吉祥物插画与拟人化文案** | 永久放弃，严格坚持纯正 Windows 11 Fluent 2 系统工具风格。 |
