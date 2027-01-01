<p align="center">
  <img src="assets/logo.svg" width="84" height="84" alt="FluentTime" />
</p>

<h1 align="center">FluentTime</h1>

<p align="center">
  Windows 11 本地屏幕使用时间与键鼠统计工具。
</p>

<p align="center">
  <a href="https://apps.microsoft.com/detail/9P89SFC9F6VB">Microsoft Store 下载</a> ·
  <a href="https://github.com/diave971/FluentTime/releases">GitHub Releases</a>
</p>

<p align="center">
  <img src="assets/showcase/hero-overview.png" width="100%" alt="FluentTime 浅色与深色双主题主页" />
</p>

基于 [Mystic-Stars/echo](https://github.com/Mystic-Stars/echo) 重构，保留了 Rust 后台采集与统计核心，界面换成纯 C# 写的 WinUI 3（`Microsoft.UI.Reactor` + `.NET 10 Native AOT` + Win2D），样式跟着 Windows 11 的 Mica 和系统主题色走。

## 下载与安装

| 渠道 | 地址 | 说明 |
| :--- | :--- | :--- |
| **Microsoft Store（推荐）** | [前往 Microsoft Store 获取 FluentTime](https://apps.microsoft.com/detail/9P89SFC9F6VB) | 支持 Windows 11 桌面小组件、自动更新，采用系统托管运行时（Store ID：`9P89SFC9F6VB`） |
| **GitHub Releases** | [下载单用户安装包（x64 / ARM64）](https://github.com/diave971/FluentTime/releases) | 提供免管理员权限的 Inno Setup 安装程序与 `SHA256SUMS.txt` 校验文件（不含 Windows 11 桌面小组件） |

## 能做什么

- **屏幕使用时间**：按日、周、月看前台应用时长、24 小时时间轴、日历热力图和应用详情。
- **键鼠统计**：104 / 87 键位热力图、常用快捷键（`Ctrl+C`/`V`/`Z`/`S` 等白名单组合）、点击、滚轮和鼠标移动距离。
- **提醒与报告**：久坐、护眼（20-20-20）、深夜、应用每日限额，以及周报 / 月报 / 年报导出图片（支持隐藏应用名脱敏）。
- **多语言**：支持简体中文、繁體中文、English、日本語、한국어、Русский。
- **后台轻、界面按需开**：后台采集进程 `FluentTimeDaemon.exe` 是纯 Win32 单线程 Rust 程序（不带 Tokio 和 UI）；主窗口 `FluentTime.exe` 关闭即退出。

## 界面与小组件预览

### 键鼠热力图、周期报告与外观设置

<p align="center">
  <img src="assets/showcase/features-ui.png" width="100%" alt="FluentTime 键鼠热力图、周期报告与深色外观设置" />
</p>

### Windows 11 桌面小组件（浅色 / 深色）

> 桌面小组件需通过 [Microsoft Store](https://apps.microsoft.com/detail/9P89SFC9F6VB) / MSIX 版本安装体验。

<p align="center">
  <img src="assets/showcase/widgets-showcase.png" width="100%" alt="FluentTime 四款 Windows 11 桌面小组件浅色与深色对比" />
</p>

## 隐私

数据全部存在本机 SQLite（`%LOCALAPPDATA%\FluentTime\fluenttime.db`），没有账号，也不上传任何使用记录。

只做计数和时长统计，不记录按键内容、输入顺序、窗口标题、网页 URL 或截屏。具体说明见 [PRIVACY.md](PRIVACY.md)。

## 目录结构

- `crates/fluenttime-core`：SQLite 存储、统计聚合、配置、导出、多语言逻辑
- `crates/fluenttime-daemon`：后台采集、托盘和系统通知守护进程（`FluentTimeDaemon.exe`）
- `crates/fluenttime-ffi`：给 C# 调的 FFI 桥接库（`fluenttime_ffi.dll`，用 `csbindgen` 生成绑定）
- `src/FluentTime.App`：WinUI 3 / Reactor 桌面界面（`FluentTime.exe`）
- `packaging/`、`installer/`：MSIX 商店打包与 Inno Setup 单用户安装脚本
- `docs/`：[产品说明](docs/PRODUCT.md)、[架构文档](docs/ARCHITECTURE.md)

## 从源码构建

需要 Windows 10 1903+ / Windows 11、Rust 1.101+（`msvc` 工具链）和 .NET 10 SDK（含 Native AOT 所需的 VC++ 工具链）。

开发运行不要直接 `dotnet run`，用 `scripts/` 下的脚本会自动隔离开正式数据目录（`FLUENTTIME_DATA_DIR`）：

```powershell
# 隔离开发启动（加 -WithDaemon 会一并拉起后台）
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\Run-Dev.ps1

# 生成 200 天演示数据看看效果
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\demo.ps1

# 跑单测、clippy 和 Native AOT 零警告检查
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\check.ps1
```

打包：

```powershell
# MSIX（需 winapp CLI；默认依赖商店 WindowsAppRuntime 框架包，本地测用 -GenerateDevCert，上架用 -Store）
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\package-msix.ps1 -GenerateDevCert

# 传统单用户安装包（需 Inno Setup 6.3+）
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\package.ps1
```

商店提审和安装器细节分别在 [packaging/STORE_SUBMISSION.md](packaging/STORE_SUBMISSION.md) 和 [installer/README.md](installer/README.md)。

## 开源协议

本项目按 [GNU GPL-3.0](LICENSE) 开源，不提供任何担保。

FluentTime 由 `diave971` 基于 [Mystic-Stars/echo](https://github.com/Mystic-Stars/echo)（Copyright © Mystic-Stars and contributors，GPL-3.0）于 2026 年修改派生，保留并改动了其 Rust 后台采集与统计核心，重写了桌面界面与 FFI 层。完整第三方依赖声明见 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)。

## 社区与友链

- 在 [LINUX DO](https://linux.do/) 开源推广，欢迎各位佬友来交流、提 Issue 和 PR。
