# 安装包

FluentTime 使用 [Inno Setup](https://jrsoftware.org/isinfo.php)（6.3+ / 7.x）打包为单用户安装程序，支持 `x64` 与 `ARM64` 双架构独立安装包，安装到当前用户目录，不需要管理员权限。

| 文件 | 说明 |
| --- | --- |
| `fluenttime.iss` | 安装脚本（UTF-8 带 BOM，CRLF；改动时请保持编码），通过 `TargetArch`（`x64` / `arm64`）切换架构约束与输出文件名，打包时自动引用根目录 `LICENSE` 与 `THIRD-PARTY-NOTICES.txt` |

## 打包

前置条件：

- Rust 工具链（`x86_64-pc-windows-msvc`；打包 ARM64 时额外执行 `rustup target add aarch64-pc-windows-msvc`）与 `.NET 10 SDK`（WinUI 3 / Native AOT；跨编译 ARM64 需已安装 Visual Studio MSVC ARM64 工具集）。
- **Inno Setup 6.3 或更高（含 7.x）**（脚本使用了 `x64compatible` / `arm64`）：`winget install JRSoftware.InnoSetup`。
  `package.ps1` 会依次在 `Inno Setup 7`、`Inno Setup 6` 的 `%ProgramFiles%`、`%ProgramFiles(x86)%`、`%LOCALAPPDATA%\Programs` 和 `PATH` 中查找 `ISCC.exe`。

```powershell
# 默认打包 x64 → dist\FluentTime-Setup-<版本>-x64.exe
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\package.ps1

# 显式指定 x64 或 ARM64 架构
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\package.ps1 -Arch x64
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\package.ps1 -Arch arm64
```

流程：优先读取 `src\FluentTime.App\FluentTime.App.csproj` 的四段 `<Version>`（遵循 `大版本.年份|月份.递增版本.递增小版本`，如 `1.2701.1.0`）→ 执行 `dotnet publish`（按 `-Arch` 切换 `win-x64` / `win-arm64` Release Native AOT，校验 0 条 `IL2*`/`IL3*` 警告且不含 `fluenttime_ffi.pdb`）→ 调用 `ISCC.exe /DAppVersion=<版本> /DTargetArch=<x64|arm64> /DPublishDir=<发布目录> installer\fluenttime.iss` → 输出 `dist\FluentTime-Setup-<版本>-x64.exe` 或 `dist\FluentTime-Setup-<版本>-arm64.exe`。

> 若需直接手动调用编译器，也可显式传入架构宏：
> `ISCC.exe /DAppVersion=1.2701.1.0 /DTargetArch=arm64 installer\fluenttime.iss`

### 简体中文向导

Inno Setup 7.1+ 已内置官方简体中文语言文件；较早的 Inno Setup 6.x 可能未内置 `Languages\ChineseSimplified.isl`。脚本按以下顺序查找：

1. 编译器目录的 `Languages\ChineseSimplified.isl`（优先）；
2. 本目录的 `ChineseSimplified.isl`；
3. 均不存在时回退至默认英文向导，但 `[CustomMessages]` 中的中文任务与卸载提示仍会生效。

GitHub Actions 发布工作流（`.github/workflows/release.yml`）同样优先复用本机 Inno Setup 自带文件；缺失时仅从固定 `jrsoftware/issrc` 发行提交（`is-7_2_0_0`）下载并强制校验 SHA-256，不直接无校验拉取 `main` 分支。

## 安装程序行为

- 架构约束：`x64` 包设置 `ArchitecturesAllowed=x64compatible`（兼容 x64 与 Windows on ARM 仿真）；`arm64` 包设置 `ArchitecturesAllowed=arm64`（仅允许原生 ARM64 设备安装，避免在 x64 机器上误装）。
- 安装目录：`%LOCALAPPDATA%\Programs\FluentTime`。递归复制整个 WinAppSDK 自包含 publish 目录（排除 `*.pdb`），并附带 `LICENSE` 与 `THIRD-PARTY-NOTICES.txt`。
- 开始菜单快捷方式与 AUMID：`FluentTime` → `FluentTime.exe`，绑定 AUMID `FluentTime.App`，并同步写入 `HKCU\Software\Classes\AppUserModelId\FluentTime.App`（`DisplayName` = `FluentTime`、`IconUri` = `{app}\Assets\logo-256.png`），供 Windows 11 系统 Toast 显示应用名称与图标。
- 可选任务：创建桌面快捷方式（默认不勾选）；开机自动启动（默认勾选）→ `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 下写入 `FluentTime` = `"<安装目录>\FluentTimeDaemon.exe"`。
- 协议注册：`HKCU\Software\Classes\fluenttime`（含 `URL Protocol` 与 `shell\open\command` = `"<安装目录>\FluentTime.exe" "%1"`），卸载时整个键清除。
- 覆盖安装：复制文件前执行旧版 `FluentTimeDaemon.exe --quit`；运行中的 `FluentTime.exe` 由 Restart Manager（`CloseApplications`）关闭。保留 `%LOCALAPPDATA%\FluentTime` 数据目录。
- 安装完成：自动启动 `FluentTimeDaemon.exe`；向导完成页可勾选「立即打开 FluentTime」。
- 卸载：先执行 `FluentTimeDaemon.exe --quit` → 删除程序文件、快捷方式、`Run\FluentTime`、`fluenttime` URL 协议键、`AppUserModelId\FluentTime.App` → 询问「是否同时删除 FluentTime 的记录数据？」（默认「否」；静默卸载不询问并保留数据）。

## 手动验证清单（虚拟机或 Windows Sandbox，待实机验收）

**安装**
- [ ] 双击 `FluentTime-Setup-<版本>-x64.exe`（或 ARM64 真机上的 `FluentTime-Setup-<版本>-arm64.exe`），不弹 UAC，默认安装到 `%LOCALAPPDATA%\Programs\FluentTime`。
- [ ] 核对架构拦截：在 x64 设备上尝试运行 `FluentTime-Setup-<版本>-arm64.exe` 应被 Inno Setup 正确拒绝。
- [ ] 安装完成后托盘出现图标，`FluentTimeDaemon.exe` 已在后台运行；勾选「立即打开 FluentTime」时主窗口正常启动。
- [ ] PowerShell 中 `Get-StartApps | Where-Object Name -eq 'FluentTime'` 的 AppID 为 `FluentTime.App`。
- [ ] `reg query HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v FluentTime` 值为带引号的 `FluentTimeDaemon.exe` 路径。
- [ ] 运行 `start fluenttime://open/reports` 能正常唤起主程序并直达周期报告页。

**重启与覆盖升级**
- [ ] 注销并重新登录后，`FluentTimeDaemon.exe` 自动在后台启动。
- [ ] 保持后台与主窗口运行时再次覆盖安装：无文件占用错误，装完后台恢复运行，原有 `%LOCALAPPDATA%\FluentTime` 数据不丢失。

**卸载**
- [ ] 卸载时后台退出、无文件占用提示；默认保留数据，选「是」后 `%LOCALAPPDATA%\FluentTime` 被清除。
- [ ] 卸载后确认注册表项 `Run\FluentTime`、`HKCU\Software\Classes\fluenttime`、`HKCU\Software\Classes\AppUserModelId\FluentTime.App` 均已清除。
