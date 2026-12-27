# FluentTime 隐私政策 / Privacy Policy

最后更新 / Last updated: 2026-12-27

---

## 中文版

FluentTime 是一款**完全离线、隐私优先**的 Windows 原生屏幕使用时间与键鼠活跃统计工具，以 [GNU GPL-3.0-only](LICENSE) 协议开源。

### 1. 我们不会收集、存储或上传的数据
- **绝不记录按键内容或按键顺序**：不会记录你输入过的任何文字、密码、聊天内容或输入序列。
- **绝不记录窗口标题、网页 URL 或屏幕截图**：仅通过进程可执行文件识别应用，不采集文档名、标签页标题或画面内容。
- **无账号、无云同步、无遥测**：不会向开发者或任何第三方服务器发送使用数据、崩溃日志、设备指纹或统计埋点。

### 2. 仅保存在你本机设备上的统计数据
为实现屏幕使用时间与输入活跃统计功能，FluentTime 后台服务（`FluentTimeDaemon.exe`）会在**你的本机硬盘**（本地 SQLite 数据库）中记录以下聚合统计数据：
- 前台应用程序的可执行文件名称、应用显示名与图标缓存，以及各应用的活跃使用时间段；
- 按时间桶与虚拟键码汇总的**按键次数计数**、常用系统快捷键触发次数、鼠标点击/滚轮次数与鼠标移动估算里程；
- 系统锁屏、解锁、息屏、睡眠与唤醒时间点（用于扣除离开时长）；
- 你自行配置的提醒、应用过滤名单与外观偏好。

### 3. 网络访问说明
- **Microsoft Store 商店版**：**零主动网络请求**。更新完全由 Microsoft Store 统一管理；仅当你手动点击「设置 → 关于」中的外部链接（如源码仓库或本隐私政策）时，才会由系统默认浏览器打开对应页面。
- **独立安装包版**：默认仅在启用更新检查时向 GitHub Releases 查询是否存在新版本，不附带任何个人或设备标识信息。

### 4. 你的数据控制权
- **随时暂停或停止**：可通过系统托盘菜单或设置页随时暂停记录或完全退出后台服务。
- **过滤名单**：可在设置页通过排除名单或白名单排除任意应用。
- **导出与永久清除**：可在「设置 → 隐私与数据」中一键导出全部本地数据（CSV / JSON），或永久删除全部记录；卸载商店应用时，Windows 也会自动清理应用包目录内的本地数据。

### 5. 开源可审计与联系方式
FluentTime 全部源代码公开托管于 <https://github.com/diave971/FluentTime>，欢迎随时审计。如有任何隐私相关问题，请通过 GitHub Issues 联系我们：<https://github.com/diave971/FluentTime/issues>。

---

## English Version

FluentTime is a **100% offline, privacy-first** native screen time and input activity tracker for Windows, open-sourced under [GNU GPL-3.0-only](LICENSE).

### 1. What We Never Collect, Store, or Transmit
- **No keystroke content or keystroke sequences**: FluentTime never logs typed text, passwords, messages, or input order.
- **No window titles, URLs, or screenshots**: Applications are identified by executable metadata only; document names, browser tabs, and screen contents are never captured.
- **No accounts, no cloud sync, no telemetry**: Zero usage statistics, diagnostics, identifiers, or analytics are ever transmitted to the developer or any third party.

### 2. Data Stored Strictly Locally on Your Device
To provide screen time and input statistics, the local background daemon (`FluentTimeDaemon.exe`) stores aggregated metrics solely in a local SQLite database on **your own PC**:
- Foreground application executable identity, display name, cached icon, and active focus intervals;
- Aggregated **counts** of key presses (by virtual key code and time bucket), whitelisted shortcut counts, mouse clicks/scrolls, and estimated mouse travel distance;
- Session lock/unlock, display off/on, and sleep/wake timestamps (to exclude away time);
- Your local preferences, reminders, and app exclusion/allowlist rules.

### 3. Network Access
- **Microsoft Store Edition**: Makes **no background network requests**. Updates are delivered exclusively through the Microsoft Store. External web pages are opened only when you explicitly click documentation/source links in Settings → About.
- **Standalone Installer Edition**: Optionally queries GitHub Releases to check for newer versions without uploading any personal or device data.

### 4. Your Control Over Your Data
- **Pause or quit anytime** from the system tray or Settings.
- **Exclude specific apps** using the exclusion list or allowlist mode.
- **Export or permanently delete all data** at any time in Settings → Privacy & Data. Uninstalling the Microsoft Store package removes its isolated local data folder automatically.

### 5. Open Source & Contact
The complete source code is publicly available for audit at <https://github.com/diave971/FluentTime>. For privacy questions, please open an issue at <https://github.com/diave971/FluentTime/issues>.
