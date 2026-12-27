# 安装包

FluentTime 使用 [Inno Setup](https://jrsoftware.org/isinfo.php) 6 打包为单用户安装程序，安装到当前用户目录，不需要管理员权限。

| 文件 | 说明 |
| --- | --- |
| `fluenttime.iss` | 安装脚本（UTF-8 带 BOM，CRLF；改动时请保持编码），打包时自动引用根目录 `LICENSE` 与 `THIRD-PARTY-NOTICES.txt` |

## 打包

前置条件：

- Rust 工具链（`x86_64-pc-windows-msvc`）与 `.NET 10 SDK`（WinUI 3 / Native AOT）。
- **Inno Setup 6.3 或更高**（脚本使用了 `x64compatible`）：`winget install JRSoftware.InnoSetup`。
  `package.ps1` 会依次在 `%ProgramFiles(x86)%\Inno Setup 6`、`%ProgramFiles%\Inno Setup 6`、`%LOCALAPPDATA%\Programs\Inno Setup 6` 和 `PATH` 中查找 `ISCC.exe`。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\package.ps1
```

流程：读取根目录 `Cargo.toml` 的 `[workspace.package].version` → 执行 `dotnet publish`（win-x64 Release Native AOT，联动编译并带上 Rust 产物）→ 调用 `ISCC.exe /DAppVersion=<版本> /DPublishDir=<发布目录> installer\fluenttime.iss` → 输出 `dist\FluentTime-Setup-<版本>.exe`。

### 简体中文向导

并非每个 Inno Setup 6 安装包都内置 `Languages\ChineseSimplified.isl`。脚本按以下顺序查找：

1. 编译器目录的 `Languages\ChineseSimplified.isl`；
2. 本目录的 `ChineseSimplified.isl`（可从 Inno Setup 官方 Translations 页面获取后放入）；
3. 均不存在时回退至默认英文向导，但 `[CustomMessages]` 中的中文任务与卸载提示仍会生效。

## 安装程序行为

- 安装目录：`%LOCALAPPDATA%\Programs\FluentTime`。递归复制整个 WinAppSDK 自包含 publish 目录（排除 `*.pdb`），并附带 `LICENSE` 与 `THIRD-PARTY-NOTICES.txt`。
- 开始菜单快捷方式与 AUMID：`FluentTime` → `FluentTime.exe`，绑定 AUMID `FluentTime.App`，并同步写入 `HKCU\Software\Classes\AppUserModelId\FluentTime.App`（`DisplayName` = `FluentTime`、`IconUri` = `{app}\Assets\logo-256.png`），供 Windows 11 系统 Toast 显示应用名称与图标。
- 可选任务：创建桌面快捷方式（默认不勾选）；开机自动启动（默认勾选）→ `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 下写入 `FluentTime` = `"<安装目录>\FluentTimeDaemon.exe"`。
- 协议注册：`HKCU\Software\Classes\fluenttime`（含 `URL Protocol` 与 `shell\open\command` = `"<安装目录>\FluentTime.exe" "%1"`），卸载时整个键清除。
- 覆盖安装：复制文件前执行旧版 `FluentTimeDaemon.exe --quit`；运行中的 `FluentTime.exe` 由 Restart Manager（`CloseApplications`）关闭。保留 `%LOCALAPPDATA%\FluentTime` 数据目录。
- 安装完成：自动启动 `FluentTimeDaemon.exe`；向导完成页可勾选「立即打开 FluentTime」。
- 卸载：先执行 `FluentTimeDaemon.exe --quit` → 删除程序文件、快捷方式、`Run\FluentTime`、`fluenttime` URL 协议键、`AppUserModelId\FluentTime.App` → 询问「是否同时删除 FluentTime 的记录数据？」（默认「否」；静默卸载不询问并保留数据）。

## 手动验证清单（虚拟机或 Windows Sandbox）

**安装**
- [ ] 双击 `FluentTime-Setup-<版本>.exe`，不弹 UAC，默认安装到 `%LOCALAPPDATA%\Programs\FluentTime`。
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
