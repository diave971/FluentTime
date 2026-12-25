# FluentTime

**Windows 11 原生屏幕使用时间工具** —— 基于 **Rust 双进程内核** 与 **Microsoft.UI.Reactor（.NET 10 Native AOT）** 构建，纯正 **Fluent 2** 视觉语言，完全离线、隐私优先，以 **GPL-3.0-only** 开源。

---

## 核心特性

- **原生轻量化双进程**：后台采集进程 `FluentTimeDaemon.exe` 采用纯单线程 Win32 消息循环（零 Tokio、零 UI 框架，常驻内存目标 `< 8 MB`）；界面进程 `FluentTime.exe` 按需启动、关闭即退出，采用 `.NET 10 Native AOT` 编译，零 XAML、零 WebView2。
- **纯正 Fluent 2 体验**：完整跟随 Windows 11 系统强调色、Mica 背景材质与浅/深色主题，搭配 Microsoft Fluent System Icons 与 Win2D 硬件加速图表。
- **清晰数据洞察**：今日 24 小时时间色带、屏幕使用日/周/月视图、应用排行与单应用详情、键鼠活跃统计、排除名单 / 白名单规则、CSV / JSON 只读快照导出与安全清库。
- **离线隐私底线**：只计数，绝不记录按键内容、按键顺序或窗口标题；数据仅存于本机 SQLite WAL（`%LOCALAPPDATA%\FluentTime\fluenttime.db`），无账号、无遥测。

---

## 架构总览

| 模块 | 路径 | 职责与技术栈 |
| :--- | :--- | :--- |
| **Rust 核心库** | `crates/fluenttime-core` | SQLite WAL 存储与迁移、统计聚合、日期换算、TOML 配置、命名管道协议、导出（100% 脱机单测） |
| **Rust 后台守护** | `crates/fluenttime-daemon` | `FluentTimeDaemon.exe`：单线程 Win32 前台窗口追踪、Raw Input 键鼠计数、空闲/电源/锁屏处理、托盘与提醒、命名管道服务端 |
| **Rust FFI 桥接** | `crates/fluenttime-ffi` | `fluenttime_ffi.dll`：UTF-8 JSON 命令分发、`csbindgen` 自动生成 C# P/Invoke 绑定（`NativeMethods.g.cs`） |
| **Reactor 原生壳层** | `src/FluentTime.App` | `FluentTime.exe`：Microsoft.UI.Reactor + WinAppSDK 2.7 + Win2D，System.Text.Json Source Generator 零反射 Native AOT |
| **工程脚本** | `scripts/` | `Run-Dev.ps1`（隔离开发启动）、`demo.ps1`（200 天演示数据）、`check.ps1`（全仓质量门禁） |

更多技术边界与设计规范见 [TECH_SPEC.md](TECH_SPEC.md) 与 [DESIGN.md](DESIGN.md)。

---

## 环境准备

- **Windows 10 1903+ / Windows 11**（`x64` 或 `ARM64`）
- **Rust 1.95+**（`msvc` 工具链，支持 edition 2024）
- **.NET 10 SDK**（含 Native AOT 编译所需的 Visual Studio C++ 构建工具）

---

## 开发、演示与验收命令

> **重要**：开发与联调请统一使用 `scripts/` 下的 Windows PowerShell 5.1 脚本，**不要直接执行裸 `dotnet run`**。默认通过 `FLUENTTIME_DATA_DIR` 自动隔离数据目录、命名管道与单实例锁，避免污染本机正式记录。

| 场景 | 命令（Windows PowerShell 5.1） | 说明 |
| :--- | :--- | :--- |
| **隔离开发启动** | `powershell -NoProfile -ExecutionPolicy Bypass -File scripts\Run-Dev.ps1` | 默认使用 `%LOCALAPPDATA%\FluentTime-dev`，自动构建 Rust + C# 并清理同路径旧实例 |
| **开发启动 + 后台守护** | `powershell -NoProfile -ExecutionPolicy Bypass -File scripts\Run-Dev.ps1 -WithDaemon` | 同时拉起同目录 `FluentTimeDaemon.exe` 与 `FluentTime.exe` |
| **仅重编 C#（跳过 Rust）** | `powershell -NoProfile -ExecutionPolicy Bypass -File scripts\Run-Dev.ps1 -SkipRust` | Rust 未改动时加速增量启动；亦支持 `-NoBuild` / `-Release` / `-Platform ARM64` / `-UseProdData` |
| **200 天演示数据一键体验** | `powershell -NoProfile -ExecutionPolicy Bypass -File scripts\demo.ps1` | 在 `%LOCALAPPDATA%\FluentTime-demo` 生成 200 天逼真演示库并隔离启动界面（可加 `-NoSeed` / `-WithDaemon` / `-NoLaunch`） |
| **全仓提交门禁** | `powershell -NoProfile -ExecutionPolicy Bypass -File scripts\check.ps1` | 依次执行 `cargo test`、`cargo clippy -D warnings`、`dotnet publish`（win-x64 Native AOT），硬断言 0 条 `IL2*/IL3*` 警告且无 `fluenttime_ffi.pdb` |

---

## 开源许可与致谢

FluentTime 依据 [GNU General Public License v3.0 (GPL-3.0-only)](LICENSE) 开源。

- 核心采集与统计逻辑承继自 [Mystic-Stars/echo](https://github.com/Mystic-Stars/echo)（GPL-3.0-only）
- 界面框架：[Microsoft.UI.Reactor](https://github.com/microsoft/microsoft-ui-reactor)（MIT）
- 界面图标：[Microsoft Fluent System Icons](https://github.com/microsoft/fluentui-system-icons)（MIT）
- 嵌入式数据库：[SQLite](https://sqlite.org)（Public Domain）

完整第三方组件与许可声明请见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)。
