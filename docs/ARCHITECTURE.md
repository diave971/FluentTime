# FluentTime 技术架构

> 产品方案见 [PRODUCT.md](PRODUCT.md)，开发路线见 [ROADMAP.md](ROADMAP.md)，手动验收清单见 [TESTING.md](TESTING.md)，隐私说明见 [PRIVACY.md](../PRIVACY.md)。

---

## 1. 总体：双进程与三域边界

```text
┌────────────────────────────────────┐        ┌───────────────────────────────────────────┐
│ FluentTimeDaemon.exe (纯 Rust 常驻) │        │ FluentTime.exe (Reactor C# AOT 按需启停)  │
│  单线程 Win32 消息循环（无 Tokio）  │  命名  │  Microsoft.UI.Reactor (.NET 10 Native AOT)│
│  ├─ 隐藏的普通顶层窗口              │ 管道   │  ├─ 纯 C# Fluent 2 原生壳层 + Win2D 图表  │
│  │   ├─ WM_INPUT (Raw Input 键鼠)  │◀──────▶│  ├─ 零 XAML / 零 WebView2 / 关闭即退出    │
│  │   ├─ SetWinEventHook 前台追踪   │  IPC   │  └─ csbindgen FFI ──▶ fluenttime_ffi.dll  │
│  │   ├─ 会话 / 电源 / 熄屏事件     │        │       ├─ SQLite WAL 读快照 & 聚合统计     │
│  │   └─ 系统托盘图标与原生菜单     │        │       ├─ 命名管道客户端 & LiveDelta 合并  │
│  ├─ 定时落盘 (60s) & 空闲回溯      │        │       └─ 配置原子写 / 清库协调 / 导出     │
│  ├─ 提醒调度 / 里程碑评估 / Toast  │        └──────────────────────┬────────────────────┘
│  └─ 常驻目标：< 8 MB RAM / < 0.1%  │                               │
└─────────────────┬──────────────────┘                               │
                  ▼                                                  ▼
        %LOCALAPPDATA%\FluentTime\fluenttime.db (SQLite, WAL 模式)
```

- **后台守护（`crates/fluenttime-daemon`）**：纯 Win32（`windows-sys`）+ 极简 WinRT（Toast / 媒体会话）单线程消息循环；**严禁引入 Tokio / HTTP 客户端 / UI 框架**。计数先在内存累加，每 60 秒以及锁屏、睡眠、退出时以单事务批量落盘。
- **核心逻辑与 FFI（`crates/fluenttime-core` + `crates/fluenttime-ffi`）**：SQLite schema 与迁移、聚合统计、换算、里程碑评估、报告数据、TOML 配置、命名管道协议与客户端、实时 `LiveDelta` 合并、安全清库（`DataReset` 协调）、过滤规则同步、CSV/JSON 导出均收口于 Rust，不碰 WinUI 界面类型，保证 100% 脱机 `cargo test`。
- **原生界面壳层（`src/FluentTime.App`）**：纯 C# `Microsoft.UI.Reactor` 声明式 UI + Win2D 硬件加速图表与 PNG 导出，严禁 C# 直接操作 SQLite、命名管道或业务统计聚合。
- **路径与隔离**：默认数据目录 `%LOCALAPPDATA%\FluentTime\`（含 `fluenttime.db`、`config.toml`、`logs\`、`reactor-windows.json`）。设置环境变量 `FLUENTTIME_DATA_DIR` 时，数据目录、命名管道（`\\.\pipe\FluentTime.<sanitized_user>[.<dir_hash>]`）、单实例 Mutex 与窗口持久化文件均按目录哈希自动隔离，避免开发/测试污染本机正式记录。

---

## 2. 界面技术与跨语言 FFI

### 2.1 界面技术栈

- **框架**：`Microsoft.UI.Reactor`（`0.1.0-preview.18`）+ `Microsoft.WindowsAppSDK`（`2.7.0`，商店 MSIX 默认采用 Framework-Dependent 依赖 `Microsoft.WindowsAppRuntime.2`，独立安装包采用自包含部署）+ `Microsoft.Graphics.Win2D`（`1.4.0`）。
- **零 XAML / 零反射 / 零 WebView2**：页面全部用 C# 组件与 Hooks 声明式构建；JSON 序列化统一走 `System.Text.Json` Source Generator（`AppJsonContext.cs`）；Native AOT 运行时投影保活声明于 `ILLink.Descriptors.xml`。
- **经典原生滚动体系**：统一使用 `ScrollViewer` / `ListView<T>` / `GridView<T>`，禁止使用 WinUI 3 `ScrollView` / `ItemsView`，禁止在 `ScrollViewer` 内嵌套 `ListView` / `GridView`。
- **主题与视觉**：完全跟随 Windows 11 系统强调色、Mica/MicaAlt 材质与 `Theme.*` 语义画刷；界面图标使用 Microsoft Fluent System Icons 字体（`Assets/Fonts/FluentSystemIcons-{Regular,Filled}.ttf`）。
- **图表与报告导出**：时间轴、趋势柱图、日历热力图、ANSI 键盘热力图与周期报告分享 PNG 导出由 Reactor 与 Win2D 在进程内直接绘制，无需独立离屏渲染子进程。

### 2.2 FFI 契约（`csbindgen` + UTF-8 JSON）

`crates/fluenttime-ffi` 编译为 `cdylib`（`fluenttime_ffi.dll`）与 `rlib`，并在 `build.rs` 中通过 `csbindgen` 自动生成 `src/FluentTime.App/Interop/NativeMethods.g.cs`（严禁手工修改）：

| 导出函数 | 规则与职责 |
| --- | --- |
| `fluenttime_init_core(data_dir, out_buf) -> i32` | 幂等初始化并缓存数据目录路径，校验 SQLite schema。 |
| `fluenttime_invoke(cmd, payload_ptr, payload_len, out_buf) -> i32` | 唯一结构化命令分发入口；输入/输出均为 UTF-8 JSON（统一封装 `FfiEnvelope<T>`）；C# 侧由 `CoreBridge.cs` 在 `Task.Run` 后台线程调用。 |
| `fluenttime_free_buffer(buf)` | 释放 Rust 分配的 `FfiBuffer`（谁分配谁释放，C# 在 `finally` 中调用）。 |

所有 `extern "C"` 导出函数均使用 Rust 2024 `#[unsafe(no_mangle)]` 并在顶层包裹 `std::panic::catch_unwind`，防止 Panic 跨 FFI 边界展开。

---

## 3. 工作区与目录结构

```text
FluentTime/
├── Cargo.toml                       # Rust workspace（edition 2024，rust-version 1.101）
├── LICENSE                          # GNU GPL-3.0-only
├── THIRD-PARTY-NOTICES.txt          # 第三方组件与开源许可声明
├── crates/
│   ├── fluenttime-core/src/         # 纯逻辑层（无 Win32 依赖，可全量脱机单测）
│   │   ├── db.rs                    # SQLite schema、迁移、WAL 读写与快照
│   │   ├── model.rs                 # 核心数据结构
│   │   ├── stats.rs                 # 日 / 周 / 月 / 单应用聚合查询
│   │   ├── daytime.rs               # 逻辑日起点与时区偏移换算
│   │   ├── config.rs                # TOML 配置、原子写入与默认应用分类
│   │   ├── ipc.rs / ipc/uri.rs      # 命名管道协议与 fluenttime:// URI 解析
│   │   ├── convert/                 # 客观数值换算与时段摘要文案
│   │   ├── achievements/            # 20 项里程碑定义与增量评估
│   │   ├── reminder/                # 提醒状态机、日常节点、稍后提醒与文案
│   │   ├── report/                  # 周报 / 月报 / 年度回响数据汇总
│   │   ├── export.rs                # CSV / JSON 一致性导出、清库与排除同步
│   │   ├── festival.rs              # 节日与周年日期判定
│   │   ├── notifications.rs         # 通知历史读写（保留最近 500 条）
│   │   ├── paths.rs                 # 数据目录与 FLUENTTIME_DATA_DIR 哈希隔离
│   │   └── update.rs                # GitHub Releases 版本解析纯逻辑
│   ├── fluenttime-daemon/src/       # FluentTimeDaemon.exe（#![windows_subsystem = "windows"]）
│   │   ├── main.rs / app.rs / events.rs  # 消息循环、定时落盘、会话与电源事件
│   │   ├── foreground.rs / appinfo.rs    # 前台窗口、UWP 解析、应用元数据与图标
│   │   ├── input.rs / keys.rs / idle.rs  # Raw Input 键鼠计数、空闲与媒体延长
│   │   ├── recorder.rs                   # 内存状态机与未落盘 LiveDelta 管理
│   │   ├── scheduler.rs / rituals.rs / dnd.rs  # 提醒调度、日常节点与免打扰
│   │   ├── tray.rs / toast.rs            # 系统托盘与 WinRT Toast（AUMID FluentTime.App）
│   │   ├── pipe.rs / client.rs / security.rs   # 命名管道服务端、--quit 与安全描述符
│   │   └── tz.rs / win.rs                # Win32 动态时区与句柄封装
│   └── fluenttime-ffi/              # fluenttime_ffi.dll + csbindgen 绑定生成
│       ├── build.rs                 # 自动生成 src/FluentTime.App/Interop/NativeMethods.g.cs
│       └── src/                     # ffi.rs / commands.rs / l10n.rs / envelope.rs / pipe_client.rs / autostart.rs
├── src/FluentTime.App/              # FluentTime.exe（.NET 10 Native AOT + Reactor）
│   ├── FluentTime.App.csproj        # 联动构建 Rust 产物、WinRT Manifest 与 Win2D 拷贝钩子
│   ├── App.cs / app.manifest / ILLink.Descriptors.xml
│   ├── Interop/                     # NativeMethods.g.cs / CoreBridge.cs / AppJsonContext.cs / Dtos.cs
│   ├── Localization/                # AppLanguageStore / L10n / 6 语言零反射静态词典
│   ├── Navigation/                  # AppRoute.cs / NavigationInputBridge.cs
│   ├── Platform/                    # AppDataPaths / BackdropPolicy / PackageIdentity / SingleInstanceGuard
│   ├── State/                       # AppThemeStore / ToastStore 等全局订阅状态
│   ├── Styling/                     # DataVizPalette / FluentSystemIcons / FluentThemeResources / NavIconDecorator
│   └── Components/                  # MainShell / Common / Charts / Home / Screen / Keyboard / Reports / Achievements / Notifications / Settings
├── assets/                          # 应用矢量 Logo（logo.svg）与 daemon 嵌入图标（app.ico、tray/*.ico）
├── packaging/                       # MSIX 清单、商店多缩放图标、6 语言 Resources.resw 与提审指南
├── scripts/                         # Run-Dev.ps1 / demo.ps1 / check.ps1 / package-msix.ps1 / package.ps1 / release.ps1
├── installer/                       # Inno Setup 脚本（fluenttime.iss）与安装清单
└── docs/                            # 产品方案、架构、路线图、手动验收、性能记录与技术验证
```

**核心 Rust 依赖（刻意保持精简）**

| Crate | 用途 |
| --- | --- |
| `windows-sys` | daemon 与 FFI 管道客户端的 Win32 API 调用 |
| `windows` | 仅 daemon 用于 WinRT Toast 通知（`UI_Notifications`、`Data_Xml_Dom`）与媒体会话 |
| `rusqlite`（`bundled`） | 本地 SQLite WAL 数据库（静态链接） |
| `serde` / `serde_json` / `toml` | 配置、IPC 与 FFI JSON 编解码 |
| `time` | 逻辑日与时区偏移计算 |
| `csbindgen`（build） | 自动生成 C# P/Invoke 绑定代码 |

严禁引入 `tokio`、`reqwest`、`slint` 或 WebView2。

---

## 4. 数据模型（SQLite）

下方为结构摘要；完整字段约束、索引与升级顺序以 [crates/fluenttime-core/src/db.rs](../crates/fluenttime-core/src/db.rs) 中的 `MIGRATIONS`（当前 schema v2）为准。

```sql
CREATE TABLE app (
  id           INTEGER PRIMARY KEY,
  exe_path     TEXT NOT NULL UNIQUE COLLATE NOCASE,
  exe_name     TEXT NOT NULL,
  display_name TEXT,              -- 从文件版本信息读取 FileDescription
  icon         BLOB,              -- 32px PNG，首次记录时提取
  excluded     INTEGER NOT NULL DEFAULT 0,
  first_seen   INTEGER NOT NULL
);

-- 前台区间（相邻且同一应用的区间在落盘时合并）
CREATE TABLE focus_span (
  app_id   INTEGER NOT NULL REFERENCES app(id),
  start_ts INTEGER NOT NULL,      -- Unix 秒
  end_ts   INTEGER NOT NULL
);
CREATE INDEX idx_focus_start ON focus_span(start_ts);

-- 活跃 / 离开区间
CREATE TABLE presence_span (
  start_ts INTEGER NOT NULL,
  end_ts   INTEGER NOT NULL,
  state    INTEGER NOT NULL
);
CREATE INDEX idx_presence_start ON presence_span(start_ts);

-- 键鼠计数：分钟 × 应用
CREATE TABLE input_minute (
  minute_ts INTEGER NOT NULL,
  app_id    INTEGER NOT NULL,
  keys      INTEGER NOT NULL DEFAULT 0,
  lclick    INTEGER NOT NULL DEFAULT 0,
  rclick    INTEGER NOT NULL DEFAULT 0,
  mclick    INTEGER NOT NULL DEFAULT 0,
  scroll    INTEGER NOT NULL DEFAULT 0,
  mouse_mm  INTEGER NOT NULL DEFAULT 0,
  PRIMARY KEY (minute_ts, app_id)
) WITHOUT ROWID;

-- 键位分布：小时 × 键码（无顺序，不可还原输入内容）
CREATE TABLE key_hour (
  hour_ts INTEGER NOT NULL,
  vk      INTEGER NOT NULL,
  count   INTEGER NOT NULL,
  PRIMARY KEY (hour_ts, vk)
) WITHOUT ROWID;

CREATE TABLE shortcut_day (
  day   TEXT NOT NULL,
  combo TEXT NOT NULL,
  count INTEGER NOT NULL,
  PRIMARY KEY (day, combo)
) WITHOUT ROWID;

CREATE TABLE sys_event        (ts INTEGER NOT NULL, kind INTEGER NOT NULL);
CREATE TABLE achievement      (id TEXT PRIMARY KEY, progress INTEGER, unlocked_at INTEGER);
CREATE TABLE ritual_log       (day TEXT NOT NULL, kind TEXT NOT NULL, PRIMARY KEY (day, kind));
CREATE TABLE notification_log (ts INTEGER NOT NULL, kind TEXT NOT NULL, title TEXT NOT NULL, body TEXT NOT NULL);
CREATE TABLE meta             (key TEXT PRIMARY KEY, value TEXT);
```

- **WAL 并发模型**：daemon 持有唯一读写连接；UI 与导出通过只读连接/只读事务快照查询，并在展示实时数据时合并来自命名管道的 `LiveDelta`。
- **安全清库（`DataReset`）**：清空全部数据表但保留 `KEPT_META_KEYS`（`schema_version`、`installed_at`、`welcome_at` 及新增的持久化 UI 标记），并在后台在线时严格执行「确认暂停 → 事务清库 → 确认 `DataReset` 清除内存 `app_id` 缓存 → 恢复原状态」。

---

## 5. 性能预算与质量门禁

| 指标 | 目标 |
| --- | --- |
| `FluentTimeDaemon.exe` 常驻内存（工作集） | `< 8 MB` |
| `FluentTimeDaemon.exe` 平均 CPU | `< 0.1%` |
| `FluentTimeDaemon.exe` 二进制体积 | `< 3 MB` |
| 每日磁盘写入 | `< 2 MB` |
| `FluentTime.exe` 冷启动（Native AOT） | `< 400 ms` |
| `FluentTime.exe` 打开时内存（关闭即退出） | `< 60 MB` |

**提交前强制门禁（`scripts\check.ps1`）**：
1. `cargo test --workspace`（0 失败）
2. `cargo clippy --workspace --all-targets -- -D warnings`（0 警告）
3. `dotnet publish src\FluentTime.App\FluentTime.App.csproj -c Release -r win-x64 -p:Platform=x64 -p:PublishAot=true -p:DebugType=none -p:DebugSymbols=false`
   - 硬断言 **0 条 `IL2*` / `IL3*`** AOT 裁剪警告；
   - 硬断言发布目录包含 `FluentTime.exe`、`FluentTime.exe.manifest`、`fluenttime_ffi.dll`、`FluentTimeDaemon.exe`、`Microsoft.Graphics.Canvas.dll`；
   - 硬断言发布目录不含 `fluenttime_ffi.pdb`。

---

## 6. 安装与系统集成

安装包使用 **Inno Setup 6.3+** 构建（脚本位于 [installer/fluenttime.iss](../installer/fluenttime.iss)，由 `scripts\package.ps1` 驱动）：

- **单用户安装**：默认安装至 `%LOCALAPPDATA%\Programs\FluentTime`（无需管理员权限），递归打包整个 WinAppSDK 自包含 Native AOT publish 目录（排除 `*.pdb`），随包附带 `LICENSE` 与 `THIRD-PARTY-NOTICES.txt`。
- **AUMID 与系统通知**：为开始菜单快捷方式写入 `AppUserModelID = FluentTime.App`，daemon 启动时同样设置进程 AUMID，并通过 WinRT MTA 线程发送原生 Toast。
- **自定义 URL 协议**：在 `HKCU\Software\Classes\fluenttime` 注册 `"{app}\FluentTime.exe" "%1"`。`fluenttime://snooze/...` 由 `FluentTime.exe` 同步通过 FFI 管道转发 `Request::Snooze` 后立即退出（不占单实例锁、不弹窗口）；`fluenttime://open/...` 打开主窗口或激活已有实例并路由至目标页面。
- **开机自启**：按用户勾选在 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 写入 `FluentTime` 指向带引号的 `FluentTimeDaemon.exe` 路径。
- **单实例与权限通信**：daemon 使用 `Local\FluentTime.Daemon` Mutex，UI 使用 `SingleInstanceGuard`（均按 `FLUENTTIME_DATA_DIR` 自动附加哈希后缀）；若用户选择以管理员身份重启 daemon，管道与 Mutex 使用 `current_user_medium` 安全描述符确保标准权限的 `FluentTime.exe` 与 `--quit` 仍可正常通信，同时拒绝远程客户端（`PIPE_REJECT_REMOTE_CLIENTS`）。
- **升级与卸载**：升级和卸载前先执行 `FluentTimeDaemon.exe --quit`（最多等待 5 秒优雅落盘退出）；卸载时清理快捷方式、自启项、`fluenttime` 协议键与 AUMID 键，默认保留 `%LOCALAPPDATA%\FluentTime` 数据目录并由用户确认是否删除。
- **发版流水线**：通过 `scripts\release.ps1 <版本>` 统一更新 `Cargo.toml` / `Cargo.lock` 并打 `v*` 标签，推送后由 `.github/workflows/release.yml` 校验版本、调用 `scripts\package.ps1` 构建安装包并生成 `SHA256SUMS.txt` 发布至 GitHub Releases。
