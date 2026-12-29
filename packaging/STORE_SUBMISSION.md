# FluentTime Microsoft Store（MSIX）上架指南

本文档汇总了在 **Microsoft Partner Center** 保留名称、填表、打包并提交审核所需的完整步骤与可直接复用的合规文案。

---

## 1. 在 Partner Center 保留应用名称并回填产品标识

1. 登录 [Microsoft Partner Center](https://partner.microsoft.com/dashboard) → **Apps and games** → **New product** → **MSIX or PWA app**。
2. 保留名称 `FluentTime`（若名称已被占用，可选择 `FluentTime - Screen Time` 等区分名称）。
3. 进入该产品的 **Product management → Product identity（产品标识）**，复制以下 3 项官方分配值：
   - `Package/Identity/Name`
   - `Package/Identity/Publisher`（格式如 `CN=XXXXXXXX-XXXX-XXXX-XXXX-XXXXXXXXXXXX`）
   - `Package/Properties/PublisherDisplayName`
4. 将上述值填入 [`packaging/store.config.json`](store.config.json)。

---

## 2. 生成商店提交包（.msix / .msixbundle）

在 `FluentTime` 仓库根目录打开 Windows PowerShell 5.1：

```powershell
# 1. 提交前先过全仓质量门禁（Rust test + clippy -D warnings + C# Native AOT 0 警告）
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\check.ps1

# 2. 本地侧载验收（可选：管理员身份先信任测试证书）
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\package-msix.ps1 -GenerateDevCert
# 首次侧载如提示证书不受信任，用管理员 PowerShell 运行一次：
#   winapp cert install packaging\devcert.pfx
# 然后安装测试：
#   Add-AppxPackage dist\FluentTime-1.2612.2.0-x64.msix

# 3. 产出正式提交 Microsoft Store 的无签名 MSIX 包（默认 Framework-Dependent 依赖 Microsoft.WindowsAppRuntime.2，微软认证通过后免费自动签名）
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\package-msix.ps1 -Store
```

> - 默认 MSIX 打包采用 **Framework-Dependent** 模式（声明依赖微软商店官方托管的 `Microsoft.WindowsAppRuntime.2`），不随应用包自包含分发 Windows App SDK 专有运行时 DLL，大幅减小包体并降低 GPL-3.0 专有二进制分发合规风险。
> - 已内置 6 种语言支持（简体中文 `zh-CN`、繁體中文 `zh-TW`、English `en-US`、日本語 `ja-JP`、한국어 `ko-KR`、Русский `ru-RU`），包含主界面、后台托盘/Toast 与 MSIX 清单 `.resw` 资源。
> - 如需同时覆盖 `x64` 与 `ARM64` 设备，先执行 `rustup target add aarch64-pc-windows-msvc`，再运行：
>   `powershell -NoProfile -ExecutionPolicy Bypass -File scripts\package-msix.ps1 -Store -Arch x64,arm64`

---

## 3. 准备商店截图与视觉素材

- **推荐快速截高清图**：运行 `powershell -NoProfile -ExecutionPolicy Bypass -File scripts\demo.ps1` 生成 200 天逼真演示数据，在 Windows 11 浅色/深色主题下截取 4–6 张 `1920×1080` PNG 截图：
  1. 主页概览（今日屏幕时长、24 小时时间色带、Top 应用、7 日趋势）
  2. 屏幕使用（周/月视图与日历热力图）
  3. 键盘与鼠标（ANSI 键盘热力图与常用快捷键统计）
  4. 提醒与通知 / 报告或设置页
- **商店列表图标**：使用 `src\FluentTime.App\Assets\logo-256.png`（512×512 PNG）或 `packaging\Assets\StoreLogo.scale-400.png`。
- **隐私政策 URL**：将本仓 [`PRIVACY.md`](../PRIVACY.md) 推送至 GitHub `main` 分支后，直接填写：
  `https://github.com/diave971/FluentTime/blob/main/PRIVACY.md`

---

## 4. Partner Center 合规文案模板（可直接复制）

### 4.1 Additional license terms（附加许可条款 —— GPL-3.0 合规声明）

在 **Store listings → Additional license terms** 中填入：

```text
Open Source Software License Notice (GNU GPL-3.0-only):

FluentTime is free and open-source software licensed under the GNU General Public License, version 3 (GPL-3.0-only).

To the extent that any provision of the Microsoft Standard Application License Terms conflicts with the GNU General Public License v3.0, the terms of the GNU General Public License v3.0 shall prevail. Nothing in these terms limits your rights under the GPL-3.0-only, including the right to run, study, copy, modify, and redistribute the software and its corresponding source code.

Complete corresponding source code and the full license text are included in the package (LICENSE, THIRD-PARTY-NOTICES.txt) and publicly available at:
https://github.com/diave971/FluentTime
```

### 4.2 Notes for Certification（认证说明 —— 降低 `runFullTrust` / `Raw Input` 审核误判风险）

在 **Submission options → Notes for Certification** 中填入：

```text
1. Purpose of runFullTrust & Dual-Process Architecture:
FluentTime is a local, offline screen-time and input-activity statistics utility for Windows 11.
It consists of a WinUI 3 (.NET 10 Native AOT) UI process (FluentTime.exe) and a lightweight Rust background daemon (FluentTimeDaemon.exe, registered via desktop:StartupTask) that communicates over a per-user local named pipe and shares a local SQLite database.

2. Transparency on SetWinEventHook & Raw Input (RIDEV_INPUTSINK):
- SetWinEventHook (EVENT_SYSTEM_FOREGROUND) is used strictly to measure foreground focus duration per application executable. Window titles, browser URLs, and screen contents are NEVER read or stored.
- Raw Input (RIDEV_INPUTSINK) is used strictly to increment aggregate counts (key press count per virtual key, whitelisted modifier shortcuts like Ctrl+C/Ctrl+V, mouse click/scroll counts, and estimated cursor travel distance). Typed text, keystroke order, and passwords are NEVER recorded.
- All data stays 100% locally on the user's device (zero accounts, zero cloud sync, zero telemetry, zero background network requests in the Store build). Full source code is publicly auditable at https://github.com/diave971/FluentTime.

3. Verification Steps for Testers:
- Launch FluentTime from Start Menu. The UI opens and automatically starts FluentTimeDaemon.exe (visible in the system tray).
- Switch between a few apps and type/click normally, then refresh or revisit Home / Screen Time / Keyboard & Mouse pages to see local statistics update.
- Right-click the system tray icon to pause/resume recording or quit the daemon cleanly.
- Open Settings to toggle StartupTask, export local data (CSV/JSON), or permanently clear all local records.
```

---

## 5. 上架前本地自检清单

- [ ] `scripts\check.ps1` 全绿（Rust 单测 + clippy 0 警告 + Native AOT 0 条 `IL2*`/`IL3*` 警告）
- [ ] `PRIVACY.md` 已推送至 GitHub 且外网可正常打开
- [ ] `packaging\store.config.json` 已填入 Partner Center 真实产品标识
- [ ] 本地侧载实测通过：冷启动自动拉起后台、托盘图标与菜单正常（不显示管理员提权项）、Toast 通知与「稍后提醒」协议激活正常、设置页开机自启（StartupTask）切换正常、「打开数据目录」正常打开真实物理目录、Win2D 图表正常渲染
- [ ] （可选推荐）使用 Windows App Certification Kit (WACK) 对本地 `.msix` 跑完认证测试并全部通过
