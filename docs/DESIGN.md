# FluentTime 视觉与交互设计规范说明

> 本文件原为上游 Echo（Slint 自绘界面）的旧版设计文档，现已废止。

FluentTime 的视觉与交互设计规范以**外层工作区根目录的 `DESIGN.md`**（即代码仓库上级目录 `../DESIGN.md`，不受本 Git 仓库版本控制）为**唯一真源**，配套技术边界与开发约束见外层根目录的 `../TECH_SPEC.md` 与 `../AGENTS.md`。

---

## 现行设计基线摘要

| 维度 | FluentTime 现行约定（以根目录 `DESIGN.md` 为准） |
| --- | --- |
| **设计体系** | **Microsoft Fluent 2 for Windows 11 / WinUI 3**（通过 `Microsoft.UI.Reactor` 纯 C# 原生渲染，零 XAML、零 WebView2）。 |
| **色彩与材质** | 完全跟随 Windows 11 系统强调色与 `Theme.*` 语义画刷（Light / Dark / High Contrast `SystemColor*`），主窗口使用 Mica / MicaAlt 背景材质，严禁硬编码主题表面色值。 |
| **字体与排版** | `Segoe UI Variable`（CJK 自动回退 Microsoft YaHei UI）9 级官方字阶，仅用 Regular（400）与 SemiBold（600），4 epx 空间栅格。 |
| **圆角与例外** | 遵循 WinUI 3 标准 `4px`（控件）/ `8px`（卡片与浮层）圆角体系；已登记两项明确例外：**标题栏全局胶囊搜索框**（高 32 epx、圆角 16 epx）与**底部居中胶囊 Toast**（距底 24 epx、高 36 epx、全圆角）。 |
| **图标与动效** | 单色 **Microsoft Fluent System Icons**（未选 Regular，选中 Filled + 系统强调色）；遵从系统「动画效果」开关与减少动画设置。 |
| **数据可视化与文案** | 多应用图表按 `app_id` 稳定映射 8 色低饱和色板；热力图由系统强调色推导 5 档透明度；环比变化一律采用中性标签（不用红绿评判好坏）；无吉祥物插画、无拟人说教文案。 |

修改任何视觉 token、组件规范或例外条款时，请直接更新外层根目录的 `DESIGN.md`，避免在 `docs/` 中维护重复副本。
