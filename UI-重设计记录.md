# AudioRouter UI 重设计记录（v0.4.0）

- 日期：2027-01-01
- 起因：旧浮窗列表滚动偏移导致**首行被截断**、表单感重、只有暗色、按钮/滑块样式不统一
- 结果：卡片式重构 + 明/暗双主题跟随系统 + 菜单/滚动条主题化

---

## 1. 新视觉结构

- **卡片式应用列表**：每个应用一张圆角卡片（radius 12，内边距 12，卡片间距 8），底部分隔线 + 窗口整体圆角（Win11 DWM `DWMWA_WINDOW_CORNER_PREFERENCE=ROUND`）。
- **每个卡片三层信息架构**：
  1. 头部：应用图标（22px）+ 应用名（粗体 9.75pt）+ 右侧**状态胶囊**（圆角底 + 语义色：生效中=绿、待生效/待写入=琥珀、高权限/端点缺失/错误=红、无音频会话=蓝、未分配=灰）。
  2. 操作行：**端点选择器**（圆角 8、chevron 箭头；目标不可用时文字变琥珀色）+ **清除**按钮（仅已固定时显示；悬停变红）+ **静音图标按钮**（矢量喇叭/声波；静音时为琥珀色带叉）。
  3. 音量行（仅有会话时）：**滑块**（4px 轨道、12px 白色圆形滑块带主题色描边，悬停/拖动放大到 14px）+ **百分比** + **峰值条**（56px 圆角条，sqrt 视觉缩放，静音时不显示填充）。
  4. 可选**提示行**（按状态着色）：pending「已固定；重启该应用或重开音频后生效」、denied「以管理员身份运行，无法分配」、endpoint_missing「目标端点不可用；插回设备后自动恢复」等。
- **悬停/光标**：卡片、按钮、滑块有悬停背景变化与手型光标；滑块支持按下拖动。
- **头部**：标题 11.5pt 粗体 + 副标题 8.5pt 次要色 + 右上角 × 关闭（悬停高亮），底部 1px 分隔线；窗体宽 420 逻辑像素（150% DPI 下 630 物理像素）。
- **滚动**：仅当内容超过最大高度（600 逻辑像素）才出现垂直滚动条；每次打开浮窗重置到顶部（修正旧版首行被截断）；无需滚动时卡片自动占满全宽；滚动条用 `SetWindowTheme(DarkMode_Explorer / Explorer)` 适配主题。

## 2. 主题（跟随系统）

- **来源**：`HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme`（1=浅色，0=暗色；缺失按浅色）。
- **覆盖**：环境变量 `AUDIOROUTER_THEME=light|dark`（测试/截图用）。
- **调色板**（见 `Theme.cs`）：
  - 暗色：背景 `#17181C`、卡片 `#202127`、文字 `#F1F2F4`、强调蓝 `#5B8DEF`、按钮 `#2A2C33` …
  - 浅色：背景 `#F3F4F6`、卡片 `#FFFFFF`、文字 `#1B1D22`、强调蓝 `#2563EB`、按钮 `#F1F3F7` …
  - 语义色（绿/琥珀/红/蓝/灰）两套主题各带「前景色 + soft 背景色」，用于状态胶囊与提示文字。
- **作用范围**：浮窗背景、标题/副标题、关闭按钮、分隔线、卡片、状态胶囊、按钮/悬停、滑块/滑块环、峰值条、提示行、设备下拉菜单（`ThemedMenuRenderer`）、托盘右键菜单（每次弹出前按当前主题重涂）。
- **实时切换**：`FlyoutForm.WndProc` 监听 `WM_SETTINGCHANGE (0x001A)` → 重新解析主题；有变化则 `ApplyTheme()` 重涂并刷新（写 `ui.log` 的 `Theme changed dark=…`）。每次 `ShowAtTray` 也会重新读取（兜底）。
- 启动时写 `Theme init dark=…` 到 `ui.log` 便于核对。

## 3. 修改文件

| 文件 | 说明 |
|---|---|
| `src\AudioRouter.Tray\Theme.cs`（新增） | 明/暗调色板、系统主题读取、`AUDIOROUTER_THEME` 覆盖 |
| `src\AudioRouter.Tray\DarkMenu.cs`（重写） | `ThemedMenuRenderer / ThemedColorTable` + `MenuStyle.Create/Apply/Item(theme)` |
| `src\AudioRouter.Tray\AppListPanel.cs`（重写） | 卡片式自绘列表、状态胶囊、矢量图标按钮、悬停/滑块拖动 |
| `src\AudioRouter.Tray\FlyoutForm.cs`（重写） | 新头部/圆角/滚动策略、主题重涂、`WM_SETTINGCHANGE` 实时切换、DWM 圆角、滚动条主题化 |
| `src\AudioRouter.Tray\TrayAppContext.cs` | 托盘菜单按主题创建/重涂 |
| csproj / installer.iss | 版本 0.3.0 → 0.4.0 |

发布产物：`dist\win-x64\AudioRouter.Tray.exe`、`dist\installer\AudioRouter-Setup-0.4.0.exe`。

---

## 4. 实测结果

| 项 | 结果 |
|---|---|
| 解决方案构建 | 0 错误 0 警告 |
| 暗色截图 | `docs/ui-dark.png`（630×996 @150%）：卡片/胶囊/按钮/滑块/百分比/峰值条/提示行渲染正常；**首行完整不再被截断** |
| 浅色截图 | `docs/ui-light.png`（630×996）：同上，白卡片 + 浅灰背景 + 蓝色强调 |
| 强制主题 | `AUDIOROUTER_THEME=dark/light` → `ui.log`：`Theme init dark=True` / `Theme init dark=False`，截图对应 |
| 跟随系统（启动） | 不设覆盖：本机 `AppsUseLightTheme=1` → `Theme init dark=False`（浅色），与系统一致 |
| 实时切换 | 改注册表 `AppsUseLightTheme` 0 → `SendMessageTimeout(flyout, WM_SETTINGCHANGE)` → `Theme changed dark=True`；改回 1 再发 → `Theme changed dark=False`；随后注册表恢复原值 1（已核对） |
| 旧功能回归 | 事件注册正常（`EngineHost events active=True`）；自启/菜单/首次提示逻辑未改动 |

说明：自动测试里 `PostMessage(WM_SETTINGCHANGE)` 返回错误 1159（该消息需同步发送），改用 `SendMessageTimeout` 后正常触发——这只是测试手段的差异；Windows 系统自身的主题切换广播走的就是同步发送路径。

---

## 5. 已知限制

- DPI 仍为 SystemAware（按启动时系统 DPI 缩放），跨显示器不同缩放不动态重排。
- Win11 下窗口圆角由 DWM 提供；Win10 会保持直角（API 不支持时自动忽略）。
- 主题实时切换依赖收到 `WM_SETTINGCHANGE`；若个别环境未广播，重新打开浮窗也会重新读取并应用。
- 滚动条为系统主题滚动条（`SetWindowTheme`），未自绘；浅色/暗色分别显示。
- 多会话应用仍只控制主会话（优先 Active，其次第一个）。
- 托盘右键菜单项样式保持简洁文本项，当前端点用前置 `●` 标记。
