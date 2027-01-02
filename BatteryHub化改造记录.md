# AudioRouter 参考 BatteryHub 的界面与功能改造记录（v0.7.0）

- 日期：2027-01-02
- 版本：0.7.0
- 参考：[ferloom/Wireless-Device-Battery-Monitor](https://github.com/ferloom/Wireless-Device-Battery-Monitor)（BatteryHub，Rust 桌面应用）

---

## 1. 参考分析（BatteryHub）

看了仓库 README、`docs/GUIDE.md`、截图（`res/screenshot-dashboard.png`、`res/screenshot-cards.png`）与 `src/bin/taskbar/*` 结构，BatteryHub 的核心设计要素：

| BatteryHub 要素 | 做法 |
|---|---|
| 任务栏挂件 | 每个设备一个小挂件（环/条/百分比），透明叠加在任务栏，可**按住拖动**到任意位置/任意显示器，位置记住；空间不够自动换窄样式或隐藏；避开其他挂件 |
| 悬停卡片 | 鼠标悬停显示详情卡片（名称、大号数值、进度条、12h 历史 + 12h 预测图、连接方式、快捷操作）；可移入卡片保持；有悬停延迟设置（立即/300ms/500ms/1s）或点击打开 |
| 仪表盘窗口 | 顶部设备卡片（图标、百分比、迷你图）+ 选中设备的大图表 + 统计卡片；左侧导航（Battery/History/Configure） |
| 设置 | 独立设置窗口/页面：外观、任务栏、挂件样式、系统、更新、语言等，改动即时生效 |
| 主题 | 明暗多套配色；挂件跟随任务栏明暗 |
| 其他功能 | 提醒阈值、历史统计、设备专属设置、加载项（音乐/监控/麦克风/Ping）、更新与版本回退 |

对 AudioRouter 的映射：设备→**输出端点**，电量→**实时电平（峰值）**，连接方式→**正在发声的应用**；历史曲线→**最近 30 秒电平**。

## 2. 本次落地（v0.7.0）

| 能力 | 实现 |
|---|---|
| **挂件可拖动** | `TaskbarStrip` 新增 `WM_LBUTTONDOWN / WM_MOUSEMOVE / WM_LBUTTONUP` 拖动逻辑：按下时 `GetCursorPos` 记录起点 + `SetCapture`；移动时按光标水平位移移动挂件（限制在任务栏内）；位移 ≤2px 视为点击（切面板），>2px 视为拖动（不触发点击）。松开后把新位置换算为相对默认位置向左的**逻辑像素偏移**（`LogicalOffsetFromDrag`），回调宿主保存到 `settings.json` 的 `taskbarWidgetOffset`；`Render` 先应用偏移再做 `AvoidOverlap`。设置里可「重置挂件位置」。拖动/计算纯函数 `DragX`、`LogicalOffsetFromDrag` 便于单测。 |
| **悬停卡片** | 新文件 `WidgetHoverCard.cs`：无边框置顶、不抢焦点（`ShowWithoutActivation` + `WS_EX_NOACTIVATE \| TOOLWINDOW \| TOPMOST`）。内容：顶栏小标签 +「系统默认」chip、大号电平百分比 + 端点名、电平条（sqrt 映射）、**最近 30 秒电平曲线**（60 个采样 × 500ms，来自 `TrayAppContext._peakHistory`）、来源应用前 3（名称 + 峰值%）、底部操作提示。鼠标可移入卡片保持：`HoverEnter` 取消隐藏、`HoverLeave` 触发 220ms 后隐藏。默认延迟 300ms（可选 立即/300/500/1000ms），可在设置关闭；打开面板时自动收起卡片。定位在挂件上方（空间不足则下方、限制在屏幕工作区）。 |
| **设置窗口** | 新文件 `SettingsForm.cs`：面板标题栏新增 **⚙** 按钮（`FlyoutForm.SettingsRequested`），托盘菜单新增「设置…」。分组：**外观**（主题：跟随系统 / 浅色 / 深色，`Theme.PreferLight` 读取 `settings.themeMode`，`FlyoutForm.RefreshThemeFromSettings` 即时换肤；任务栏挂件仍跟随任务栏明暗保证可读）；**系统**（开机自启、自动检查更新）；**任务栏挂件**（显示挂件、端点短名、悬停卡片、悬停延迟、重置挂件位置）；**更新与关于**（版本、GitHub、检查更新…）。改动即时保存并回调宿主 `RefreshAfterSettings`。 |
| 其他 | 托盘菜单「设置…」；`AUDIOROUTER_HOVER_PREVIEW=1` 启动约 1.5s 后直接展示一次悬停卡片（调试/截图用）；`Settings.cs` 新增 `themeMode`、`taskbarWidgetOffset`、`taskbarWidgetHoverCard`、`taskbarWidgetHoverDelayMs`。 |

## 3. 验证

- 编译：`dotnet build -c Release` 0 错误（2 个无害警告：CS8602/未使用变量 idx）。
- **设置窗口**：点击浮窗齿轮（`⚙`，按钮 hwnd 找到并 `BM_CLICK`）后出现标题为「AudioRouter 设置」的模态窗口，子控件文本包含全部分组与选项；`WM_CLOSE` 关闭后进程存活、浮窗仍可见；日志 `settings opened`。
- **悬停卡片绘制**（`AUDIOROUTER_HOVER_PREVIEW=1`）：卡片可见，物理矩形 `2945,1799 – 3395,2084`（450×285 = 300×190 逻辑像素 @150% DPI）；截图 [docs/v070-hover-card.png](docs/v070-hover-card.png)：显示「任务栏挂件 · 音频电平 / 系统默认 / 25% / 扬声器（REDMI 电脑音箱…）/ 电平条 / 最近 30 秒电平曲线 / 来源：QQ音乐 25% / 操作提示」。
- **拖动纯函数**（加载 Tray 程序集反射调用）：
  - `DragX(3205, -150, 2, 3212) = 3055`；`DragX(3205, 500, 2, 3212) = 3212`（限制在任务栏内）
  - `LogicalOffsetFromDrag(3205, 3055, 1.5) = 100`；`LogicalOffsetFromDrag(3205, 3300, 1.5) = 0`（不会产生负偏移）
- **签名版 0.7.0 冒烟**（复制到 TEMP 普通位置运行）：进程存活、版本 `0.7.0`、`tray: AddIcon ok=True err=0`、悬停卡片预览可见、齿轮打开设置可见、关闭设置后浮窗仍在、stderr 为空。
- **未能在自动化中验证的部分**：当前会话的 `SetCursorPos` 返回 `False`（不能移动真实系统光标），因此“真实鼠标悬停触发卡片”与“按住拖动”的完整交互只能靠上面的组件级验证 + 逻辑单测覆盖；请在桌面上手动体验确认。

## 4. 发布（v0.7.0）

- 便携单文件：`dist\win-x64\AudioRouter.Tray.exe` — 68,154,152 字节，sha256 `DE5F15D57B98891DA6E697CE636A02BC7BD29834EEC3036424C806EE670EBDD6`，Authenticode **Valid**（`CN=AudioRouter Dev, O=AdaJyao`）
- 安装包：`dist\installer\AudioRouter-Setup-0.7.0.exe` — 63,172,608 字节，sha256 `DAF7FEEF0E3F0F5CB2CA2DD503A467E775F7880C558267DD806527DDBC54800B`，Authenticode **Valid**
- `dist\latest.json`：version 0.7.0（URL/说明已校验）
- GitHub Release：<https://github.com/AdaJyao/AudioRouter/releases/tag/v0.7.0>
- 旧版可在应用内「检查更新…」升级（先退出旧实例）；便携版请放在桌面/下载等普通文件夹运行

### 文件变更

- 修改：`src\AudioRouter.Core\Settings.cs`、`src\AudioRouter.Tray\Theme.cs`、`src\AudioRouter.Tray\TaskbarStrip.cs`、`src\AudioRouter.Tray\TrayAppContext.cs`、`src\AudioRouter.Tray\FlyoutForm.cs`、`src\AudioRouter.Tray\AudioRouter.Tray.csproj`（0.7.0）、`installer\AudioRouter.iss`、`README.md`
- 新增：`src\AudioRouter.Tray\WidgetHoverCard.cs`、`src\AudioRouter.Tray\SettingsForm.cs`、`docs\v070-hover-card.png`、本记录

## 5. BatteryHub 有而本次尚未做（后续可选）

- 仪表盘大窗口：顶部端点/应用卡片 + 选中项大图（电平历史）+ 统计卡片 + 左侧导航（可做成无边框大窗口，含应用分组/端点/历史/设置 Tab）
- 挂件跨显示器 / 副任务栏 / 拖到桌面 / 合并多个挂件 / 挂件样式（环/条/百分比切换）
- 更长的电平历史（持久化 30 天 + 图表）与提醒（如某应用持续静音/路由失败提示）
- 更多主题（28 套）与语言
- 加载项式扩展（音乐/系统监控等）与自动更新通道选择

## 6. 已知限制

- 挂件仅在**主显示器横向任务栏**上显示与拖动（与 v0.6 起的挂件范围一致）；偏移以当前 DPI 的逻辑像素保存，换 DPI 后按比例换算。
- 拖动时若与 BatteryHub 等其他挂件重叠会按避让规则左移；重置位置后回到默认（通知区域左侧）。
- 悬停卡片为无焦点窗口，不会抢键盘焦点；显示/隐藏完全由挂件悬停与卡片悬停驱动。
