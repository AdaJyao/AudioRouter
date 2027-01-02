# AudioRouter

> GitHub 仓库：<https://github.com/AdaJyao/AudioRouter> · 最新版本与更新包见 [Releases](https://github.com/AdaJyao/AudioRouter/releases)

Windows 轻量常驻后台的「按应用分配音频输出端点」工具。

当前进度：

- ✅ M0 技术验证（未公开接口、权限、生效时机）——见 [M0-验证记录.md](M0-验证记录.md)
- ✅ M1 核心库 + 协调引擎 + daemon + CLI——见 [M1-验证记录.md](M1-验证记录.md)
- ✅ M2 托盘图标 + 浮窗——见 [M2-验证记录.md](M2-验证记录.md)
- ✅ M3 自启/托盘菜单/首次提示、事件驱动唤醒、自包含发布与 Inno 安装包——见 [M3-验证记录.md](M3-验证记录.md)
- ✅ UI 重设计（卡片式布局、明/暗双主题并跟随系统，v0.4.0 起）——见 [UI-重设计记录.md](UI-重设计记录.md)
- ✅ v0.5.0 内置更新（检查更新 / 自动检查 / 下载校验 / 自替换重启）并发布到 GitHub Releases——见 [更新功能与发布记录.md](更新功能与发布记录.md)
- ✅ v0.6.0 任务栏挂件（借鉴 BatteryHub：通知区域左侧小挂件，自动避让）+ 代码签名（自签名证书）；v0.6.1 挂件透明紧凑化（无底框、悬停高亮）；v0.6.2 默认极简仅环形（端点名可选）——见 [任务栏挂件与代码签名记录.md](任务栏挂件与代码签名记录.md)
- ✅ v0.6.3 修复单文件打不开（不再依赖 `%TEMP%\.net` 自解压，`EnableVisualStyles` 失败可降级）、设计多尺寸应用图标（exe/托盘/浮窗/安装包）——见 [单文件启动修复与应用图标记录.md](单文件启动修复与应用图标记录.md)
- ✅ v0.6.4 修复双击后“看不出打开”：默认启动弹出面板，已在运行时再次启动会唤醒已有实例弹出面板；开机自启改用 `--autostart` 静默驻留——见 [双击启动无窗口修复记录.md](双击启动无窗口修复记录.md)
- ✅ v0.6.5 修复面板位置（始终锚定任务栏通知区域上方，不再跑到屏幕中间/鼠标处）；点 × 仅隐藏面板并在首次给出“仍在后台运行”提示——见 [浮窗定位与关闭行为修复记录.md](浮窗定位与关闭行为修复记录.md)
- ✅ v0.6.6 面板点击别处不再自动隐藏（只由 × / Esc / 再次双击切换）；托盘图标注册失败时自动重试并给出诊断日志、失败提示；查明“托盘里没有图标”的原因：从受限目录（沙箱工作区）运行时 `Shell_NotifyIcon` 被拒 `err=5`——见 [面板常驻与托盘注册修复记录.md](面板常驻与托盘注册修复记录.md)
- ✅ v0.6.7 任务栏挂件左键点一下打开、再点一下关闭（只隐藏面板，进程继续驻留后台）；托盘图标左键同样是开关切换——见 [任务栏挂件点击切换记录.md](任务栏挂件点击切换记录.md)
- ✅ v0.6.8 修复状态显示滞后/误导：旧端点上残留的 Inactive 会话不再让应用被判成“待生效”；写入后立即重新枚举会话、引擎进入快速复查（350ms）；新增“已固定”状态（已固定但当前没有播放流，下次发声直接生效）；“待生效”只在确实还有正在播放的 Activity 流在其它端点时出现——见 [状态显示滞后修复记录.md](状态显示滞后修复记录.md)
- ✅ v0.7.0 参考 BatteryHub 全面改造：**任务栏挂件可拖动**（位置记住，重置位置）；**悬停卡片**（端点名、大号电平、电平条、最近 30 秒电平曲线、来源应用）；**设置窗口**（面板标题栏齿轮 / 托盘菜单「设置…」：主题 跟随系统/浅色/深色、开机自启、自动检查更新、挂件显示、端点短名、悬停卡片与延迟、重置挂件位置、检查更新）；主题设置即时生效——见 [BatteryHub化改造记录.md](BatteryHub化改造记录.md)
- ✅ v0.7.1 界面重构为 BatteryHub 风格**单窗口仪表盘**：左侧导航（应用 / 设置）+ 顶部汇总卡片 + 总电平曲线卡 + 应用卡片列表；**设置不再是独立弹窗**，而是同一窗口内的「设置」页面（自绘卡片、分段按钮、复选框，无截断/无横向滚动条）；深色主题滚动条同步适配——见 [主窗口仪表盘化改造记录.md](主窗口仪表盘化改造记录.md)
- ✅ v0.7.2 窗口位置固定 + 清晰度：主窗口**可拖动并记住位置**（`mainWindowX/mainWindowY`，每次打开都用同一位置，不再按打开方式跳到不同位置；设置页「重置窗口位置」）；自绘文字全部改用 GDI `TextRenderer`（**ClearType**）、字号取整像素、图标字体改用 **Segoe Fluent Icons**（回退 MDL2），页面/字体/图标更清晰——见 [窗口位置固定与清晰度修复记录.md](窗口位置固定与清晰度修复记录.md)
- ✅ v0.8.0 小组件改为**桌面自由浮动**（不再贴任务栏/通知区域；可拖到桌面任意位置并记住 `widgetX/widgetY`；全屏应用时自动隐藏）；**右键菜单按 BatteryHub 重做**：圆角卡片 + Segoe Fluent 图标 + 子菜单箭头——仪表板… / 设备 ▸ / 刷新 ▸ / 设置 / 帮助 ▸ / 退出——见 [桌面小组件与右键菜单改造记录.md](桌面小组件与右键菜单改造记录.md)
- ✅ v0.8.1 纠正 v0.8.0 的误解：**不再显示的是托盘图标**（程序不再向系统托盘添加图标），**任务栏小组件继续显示**在通知区域左侧（自动避让、全屏/自动隐藏时隐藏）；小组件图标重做为**动态音频图标**（4 根圆角竖条约 60ms 一帧随实时电平跳动，静音时低幅静息）；图标大小与 BatteryHub 小挂件相当（默认 20 逻辑像素）并**可设置**：小 16 / 中 20 / 大 24 / 特大 28（`taskbarWidgetSize`）——见 [动态音频小组件与无托盘改造记录.md](动态音频小组件与无托盘改造记录.md)
- ✅ v0.8.2 排查“小组件不显示”并加固：修复任务栏小组件**透明区域鼠标穿透**（原来只有音频条与文字笔画能命中，悬停高亮/悬停卡片/左键/拖动经常没反应），改为整块圆角区域可命中；`ui.log` 新增 `strip: state shown/hidden (原因)`（设置关闭 / 任务栏不可用 / 前景全屏应用 / 引擎无报告 / 无输出端点 / 更新异常）、`UpdateLayeredWindow` 失败、隐藏与重新显示日志；实测隐藏后 106ms 自动恢复显示——见 [小组件显示修复与命中改造记录.md](小组件显示修复与命中改造记录.md)
- ⏳ 后续（可选）：贴边迷你条、逐会话事件、中文安装向导、代码签名、虚拟音频设备（强制路由/多路输出/通道拆分）

| 暗色主题 | 浅色主题 |
|---|---|
| ![暗色](docs/ui-dark.png) | ![浅色](docs/ui-light.png) |

（旧版界面截图：docs/m2-flyout-pending.png / m2-flyout-active.png）

**任务栏小组件**（v0.6.0 起引入；v0.8.0 曾移到桌面浮动，**v0.8.1 起回到任务栏通知区域左侧**；设计借鉴 [BatteryHub](https://github.com/ferloom/Wireless-Device-Battery-Monitor)）：透明叠加在任务栏上（整块圆角区域可悬停/点击/拖动，悬停时淡高亮），每个正在发声的输出端点一个**动态音频图标**（4 根圆角竖条，约 60ms 一帧随实时电平跳动，静音时低幅静息），默认不带文字，`taskbarWidgetLabels` 可在旁显示端点短名（最多 3 个 + `+N`）。**图标大小可设置**：小 16 / 中 20（默认）/ 大 24 / 特大 28 逻辑像素（`taskbarWidgetSize`），与 BatteryHub 小挂件尺寸相当。**左键点一下打开主窗口、再点一下关闭**（只隐藏，主程序继续后台运行）；**按住左右拖动**调整任务栏上的位置（保存 `taskbarWidgetOffset`，设置里可重置）；**悬停显示详情卡片**；**右键打开 BatteryHub 风格菜单**（v0.8.0，见下）；自动避开其他任务栏挂件；任务栏自动隐藏 / 全屏应用 / 竖排任务栏时隐藏。**v0.8.1 起不再显示托盘图标**（程序不再调用 Shell_NotifyIcon）。

![任务栏小组件（动态音频图标）](docs/v081-widget-zoom.png)

![设置页 · 任务栏小组件与图标大小](docs/v081-settings.png)

**小组件右键菜单**（v0.8.0，按 BatteryHub 截图重做）：圆角卡片、左侧图标列（Segoe Fluent Icons）、子菜单箭头；分组：`仪表板…` / `设备 ▸`（活跃输出端点列表，默认端点标记）/ `刷新 ▸`（刷新端点与状态、刷新电平）/ `设置` / `帮助 ▸`（关于、打开数据目录、GitHub 项目页）/ `退出`。

![小组件右键菜单](docs/v080-widget-menu.png)

**悬停卡片**（v0.7.0，参考 BatteryHub 的 hover card）：鼠标停在挂件上（默认延迟 300ms）弹出，显示端点名、大号电平百分比、电平条、最近 30 秒电平曲线和来源应用；鼠标可移入卡片保持，移开后收起。可由 `AUDIOROUTER_HOVER_PREVIEW=1` 启动时直接预览一次（截图/调试用）。

![悬停卡片](docs/v070-hover-card.png)

**主窗口仪表盘**（v0.7.1，布局参考 BatteryHub dashboard）：左侧导航（应用 / 设置），应用页为「三张汇总卡片 + 总电平曲线卡 + 应用卡片列表」，设置页内嵌在同一窗口（外观 / 系统 / 任务栏挂件 / 更新与关于四张卡片），不再弹出独立设置窗口。

| 应用页（浅色） | 设置页（浅色） |
|---|---|
| ![主窗口应用页](docs/v071-main-apps.png) | ![主窗口设置页](docs/v071-main-settings.png) |

![主窗口应用页（深色）](docs/v071-main-apps-dark.png)

**应用图标**（v0.6.3 起，`assets\AudioRouter.ico`，16/20/24/32/40/48/64/128/256 多尺寸）：蓝色圆角方形渐变底 + 白色喇叭与声波，外弧两端各一个青色节点（声音被「路由」到两个输出端点）。用于 exe 文件、托盘图标（按 DPI 取尺寸）、开始菜单/桌面快捷方式、安装向导与卸载项。重新生成：`pwsh -File scripts\make-icon.ps1`。

![应用图标预览](docs/app-icon-preview.png)

## 快速开始

**方式一：安装包（推荐）**

```text
dist\installer\AudioRouter-Setup-0.8.2.exe
```

- 按当前用户安装到 `%LOCALAPPDATA%\Programs\AudioRouter`，不需要管理员权限。
- 安装时默认勾选「开机自启动」（写入 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\AudioRouter`，命令带 `--autostart`，开机时只驻留后台、不弹出窗口）；可在安装向导里取消，或之后在小组件右键菜单「设置」/ 主窗口设置页里切换。
- 静默安装：`AudioRouter-Setup-0.8.2.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /TASKS=""`（`/TASKS=""` 关闭自启任务）。
- 卸载：Windows 设置 → 应用，或运行安装目录下的 `unins000.exe`。卸载会移除程序、开始菜单快捷方式和自启项；**用户规则/数据（`%LOCALAPPDATA%\AudioRouter`）默认保留**。

**方式二：直接运行发布单文件**

```powershell
# 双击或直接运行：默认弹出主窗口（v0.8.1 起程序不再显示托盘图标）
dist\win-x64\AudioRouter.Tray.exe
# 只想静默驻留托盘（不弹面板）：加 --silent；开机自启写入的命令带 --autostart
dist\win-x64\AudioRouter.Tray.exe --silent
```

> **重要（便携版运行位置）**：不要直接在受限目录（例如 DeepSeek Harness 会话的工作区目录 `…\AudioRouter\dist\win-x64\`、沙箱目录）里运行 exe——这类环境会拒绝写入数据目录（`settings.json`/`rules.json` 无法保存）并可能拦截系统调用。请把 `AudioRouter.Tray.exe` 复制到桌面/下载等普通文件夹再双击运行，或用安装包安装到 `%LOCALAPPDATA%\Programs\AudioRouter` 后运行。
>
> 已经有一个实例在运行时，再次运行 `AudioRouter.Tray.exe`（即再次双击）会直接弹出**现有实例**的面板，不会重复启动。`--show` 仍然兼容（与默认相同）。
>
> 主窗口（仪表盘）首次默认出现在任务栏通知区域上方右下角，之后固定在保存的位置（可拖动，见下）。点右上角 × 只是**隐藏窗口**，程序继续在后台运行（v0.8.1 起无托盘图标）；点任务栏小组件左键、小组件右键菜单「仪表板…」或再次双击 `AudioRouter.Tray.exe` 即可重新打开。

**方式三：从源码构建**

```powershell
dotnet build '05-项目\AudioRouter\AudioRouter.sln' -c Release
# 自包含单文件发布（约 68 MB）→ dist\win-x64\AudioRouter.Tray.exe
05-项目\AudioRouter\scripts\publish.ps1
# 编译 Inno Setup 安装包（需要 ISCC.exe）→ dist\installer\AudioRouter-Setup-0.8.2.exe
& 'C:\Program Files (x86)\Inno Setup 6\ISCC.exe' '05-项目\AudioRouter\installer\AudioRouter.iss'
```

## 使用

> **启动不会弹控制台（cmd）窗口**：`AudioRouter.Tray.exe` 是 GUI 子系统程序（WinExe）。双击 exe、安装包创建的开始菜单快捷方式、安装时勾选的开机自启、托盘菜单里的「开机自启」都是直接启动它，不经过 cmd。请**不要**用 `.cmd/.bat` 包一层启动（cmd 窗口会一直挂着）；`AudioRouter.Cli.exe` 是命令行调试工具（控制台程序），只在终端里使用。`autostart` 会检查 PE 子系统，拒绝把 `dotnet.exe`、CLI 等控制台程序写进开机自启。

- **无托盘图标**（v0.8.1 起）：程序不再向系统托盘添加图标（不调用 `Shell_NotifyIcon`）。操作入口：任务栏小组件（左键切换主窗口 / 右键 BatteryHub 风格菜单）、主窗口内导航、再次双击 `AudioRouter.Tray.exe`（唤醒已有实例显示主窗口）。
- **主窗口定位**（v0.7.2 起）：首次打开默认锚定任务栏通知区域上方右下角；之后**始终使用保存的位置**（`mainWindowX/mainWindowY`），与打开入口无关（小组件 / 再次双击均相同）；可拖动并自动记住，设置页「重置窗口位置」恢复默认。
- **关闭主窗口**：点右上角 × 或按 Esc 只隐藏窗口，**程序继续在后台运行**，不会退出（v0.8.1 起无托盘气泡提示）。**点击窗口以外的其他地方不会再自动隐藏窗口**（v0.6.6 起像普通窗口一样保持打开）。收起方式：点 ×、按 Esc、**再点一下任务栏小组件（点一下打开、再点一下关闭）**、再次双击 exe 切换；只有小组件右键菜单「退出」才会真正退出后台进程。
- **托盘图标注册已停用**（v0.8.1）：不再调用 `AddIcon`/`Shell_NotifyIcon`，原先的注册重试与气泡提示不再出现（`ui.log` 中无 `tray: AddIcon` 行）。
- **不再有托盘图标**（v0.8.1）：首次运行不再弹托盘气泡；所有入口集中在任务栏小组件与主窗口。
- **浮窗**（卡片式）：每个应用一张圆角卡片 —— 应用图标 + 名称 + 状态胶囊；**端点选择器**（点开选择目标端点，或「跟随系统默认」）；**清除**（删除规则并取消固定）；**静音图标按钮**（矢量喇叭/静音叉）；**音量滑块** + 百分比；**峰值条**；需要时的状态提示行。失焦 / Esc / 右上角 × 自动隐藏。
- **主题跟随系统**：按 `HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme` 自动选择明/暗配色；系统切换主题时浮窗、设备菜单、托盘菜单实时重涂（监听 `WM_SETTINGCHANGE`）。测试/截图可用环境变量 `AUDIOROUTER_THEME=light|dark` 强制主题。
- **更新**：右键托盘 →「检查更新…」。应用从 GitHub Releases 的最新 `latest.json` 清单比较版本；有新版时弹出说明并确认 → 显示下载进度窗口 → 下载完成后校验 SHA-256 与 PE 子系统 → 自替换 `AudioRouter.Tray.exe` 并自动重启（无需管理员、不弹 cmd）。「自动检查更新」默认开启：启动约 9 秒后检查一次、每 24 小时最多一次，发现新版仅弹托盘气泡提醒（不会自动安装）；可在右键菜单切换开关。
- **任务栏小组件**（v0.8.1 起回到任务栏，不再桌面浮动）：透明叠加在任务栏通知区域左侧（无底框，悬停时淡高亮），每个正在发声的输出端点一个**动态音频图标**（4 根圆角竖条，约 60ms 一帧随实时电平跳动，静音时低幅静息；最多 3 个 + `+N`），默认不显示文字；`taskbarWidgetLabels: true` 可显示端点短名。颜色跟随任务栏明暗；自动避开其他任务栏挂件；任务栏自动隐藏 / 全屏应用 / 竖排任务栏时隐藏。**左键点小组件 = 切换主窗口开关**（点一下打开、再点一下关闭，只隐藏不退出后台）；**按住左右拖动 = 调整任务栏上的位置**（保存 `taskbarWidgetOffset`，设置里可重置）；**悬停 = 详情卡片**（默认延迟 300ms，可设 立即/300/500/1000ms，可关闭）；**右键 = BatteryHub 风格菜单**（仪表板… / 设备 ▸ / 刷新 ▸ / 设置 / 帮助 ▸ / 退出）。**图标大小可设置**：设置页「图标大小」小 16 / 中 20（默认）/ 大 24 / 特大 28（`taskbarWidgetSize`）。显示开关：`showTaskbarWidget`（默认 `true`）。
- **主窗口仪表盘与设置页**（v0.7.1，参考 BatteryHub dashboard）：主窗口 = 左侧导航（**应用 / 设置**）+ 应用页（输出端点 / 正在发声 / 已固定 三张汇总卡、总电平·最近 20 秒曲线、应用卡片列表）。**设置不再是独立弹窗**：点左侧导航「设置」（或小组件右键菜单「设置」直接进入；右上角 × 只关闭窗口）。设置页四张卡片：**外观**（主题：跟随系统 / 浅色 / 深色，整窗口即时换肤，深色滚动条同步适配；任务栏小组件始终跟随任务栏明暗）、**系统**（开机自启、自动检查更新）、**任务栏小组件**（显示、端点短名、悬停卡片、图标大小 16/20/24/28、悬停延迟、重置小组件位置）、**更新与关于**（重置窗口位置、检查更新…）。改动即时保存生效。**窗口可拖动**：按住顶部标题带或左侧栏顶部/底部空白处拖动（自动记住位置，`mainWindowX/mainWindowY`）；设置页「更新与关于」里的「重置窗口位置」可回到默认（通知区域上方右下角）。v0.7.2 起自绘文字与图标改用 ClearType + Segoe Fluent Icons，显示更清晰。
- 浮窗可见时每 350ms 主动刷新快照（峰值条、状态）；隐藏时由事件唤醒 + 兜底轮询。

## 目录结构

```
05-项目\AudioRouter\
├─ README.md
├─ M0-验证记录.md / M1-验证记录.md / M2-验证记录.md / M3-验证记录.md
├─ AudioRouter.sln
├─ docs\                         界面截图与图标预览（app-icon-preview.png）
├─ assets\                       应用图标：AudioRouter.ico（多尺寸）、AudioRouter-256.png / -48.png
├─ dist\                         发布产物（win-x64\AudioRouter.Tray.exe、installer\AudioRouter-Setup-0.8.2.exe）
├─ scripts\make-icon.ps1         生成多尺寸应用图标（ICO/PNG/预览表）
├─ scripts\publish.ps1           自包含单文件发布脚本（发布时移除未使用的 WPF 原生库，避免 %TEMP% 自解压）
├─ scripts\release.ps1           发布：构建 + 代码签名 + 安装包 + dist\latest.json（含 sha256/size/URL）
├─ scripts\sign.ps1              Authenticode 签名（SHA-256 + 时间戳）并校验 Valid
├─ scripts\create-signing-cert.ps1  创建/复用自签名代码签名证书、导出公钥 .cer、加入本机信任
├─ installer\AudioRouter.iss     Inno Setup 6 安装脚本（按当前用户）
├─ M0-Spike\                     M0 验证用控制台程序（保留用于复现/试验）
├─ src\
│  ├─ AudioRouter.Core\          核心库
│  │   ├─ Interop.cs             COM 接口、PROPVARIANT、WinRT P/Invoke
│  │   ├─ CoreAudio.cs           端点/会话枚举、mix format、进程信息、会话音量/静音
│  │   ├─ PolicyConfig.cs        未公开工厂、IID 选择、槽位调用、设备 id 打包
│  │   ├─ AppIdentity.cs         应用身份键（exe: 路径 / proc: 名字）与匹配
│  │   ├─ Rules.cs               规则模型、rules.json 原子读写、数据目录
│  │   ├─ RuleActions.cs         Assign / Unassign（托盘与 CLI 共用的写操作）
│  │   ├─ RouterEngine.cs        协调引擎、状态机、状态报告模型
│  │   ├─ AudioEventWatcher.cs   IMMNotificationClient + IAudioSessionNotification 事件唤醒
│  │   ├─ Settings.cs            设置存储（settings.json）与开机自启（HKCU Run）
│  │   ├─ UpdateService.cs       更新清单拉取、版本比较、下载、SHA-256 / PE 校验
│  │   └─ Elevation.cs           提权检测
│  ├─ AudioRouter.Cli\           命令行 + 无界面 daemon
│  └─ AudioRouter.Tray\          后台常驻 + 主窗口仪表盘 + 内嵌引擎宿主（WinForms；Theme.cs 明/暗主题，AppListPanel 卡片列表，UpdateProgressForm 更新进度，FlyoutForm.cs 单窗口仪表盘（内嵌设置页），TaskbarStrip.cs 任务栏小组件（动态音频图标），WidgetHoverCard.cs 悬停卡片，DarkMenu.cs 圆角菜单样式；v0.8.1 起不显示托盘图标）
└─ .ref\src\winappaudiorouter\   参考实现源码副本（MIT）
```

## 架构要点

- **Tray 即引擎**：托盘进程先抢命名互斥体 `Local\AudioRouter.Daemon`，抢到则自带后台引擎线程；若 CLI daemon 已在运行（未抢到），托盘只作为 UI 读取 `status.json`。所有 COM 调用都在引擎线程完成，UI 只读不可变报告快照。
- **事件驱动**：`AudioEventWatcher` 注册 `IMMNotificationClient`（设备增删/状态/默认设备变化）与每个活动端点的 `IAudioSessionNotification`（新会话创建）；回调只做 `Set()` 唤醒引擎线程，实际枚举/注册同步由引擎线程 `SyncEndpoints()` 串行处理。事件注册失败时自动退回纯轮询。事件生效时兜底轮询 2s，否则 1s；浮窗可见时 350ms 主动 `Signal()` 刷新快照。
- **托盘**：隐藏窗口接收 `Shell_NotifyIconW` 回调（左键切换、右键菜单、`TaskbarCreated` 重建图标）；`Shell_NotifyIconGetRect` 取图标矩形定位浮窗。
- **浮窗**：WinForms 无边框 + `CS_DROPSHADOW` + `WS_EX_TOOLWINDOW`；自绘列表（`AppListPanel`）按 `DeviceDpi/96` 缩放；`ui.log` 记录 UI 与引擎事件（排错用）。
- **写入规则**：命中规则的活会话调 `SetPersistedDefaultAudioEndpoint` 写 `eConsole/eMultimedia/eCommunications`，再 `Get(eMultimedia)` 回读比对；端点解析先按保存的 id、再按名称唯一匹配，否则 `endpoint_missing` 不写系统。

## CLI（调试/脚本/无界面场景）

```powershell
$cli = '05-项目\AudioRouter\src\AudioRouter.Cli\bin\Release\net8.0\AudioRouter.Cli.exe'
& $cli endpoints                         # 活跃渲染端点
& $cli sessions                          # 端点 + 全部音频会话（含音量/静音/峰值）
& $cli rules                             # 已保存规则
& $cli assign Chrome.exe 6               # 新增/更新规则（索引/设备 id/名称片段）
& $cli unassign Chrome.exe               # 删除规则并清除活会话上的固定
& $cli status [--show-unmanaged]         # 只读状态快照（不写系统）
& $cli reconcile                         # 单次写入/校验并写 status.json
& $cli daemon --interval 1500 --verbose  # 无界面常驻协调（事件唤醒；与 Tray 互斥）
& $cli daemon --once                     # 单轮
& $cli autostart status                  # 查看 HKCU Run 自启值
& $cli autostart on <AudioRouter.Tray.exe>   # 启用自启（显式传 Tray exe 路径）
& $cli autostart off                     # 关闭自启
```

所有命令支持 `--json`。

### 数据文件

目录默认 `%LOCALAPPDATA%\AudioRouter\`，可用环境变量 `AUDIOROUTER_DATA` 重定向（测试/便携）。

| 文件 | 说明 |
|---|---|
| `rules.json` | 规则表：`appKey -> { endpointId, endpointName, displayName, updatedAt }`，原子写 |
| `settings.json` | 应用设置：`hintShown`、`autoCheckUpdates`（默认 true）、`lastUpdateCheck`、`showTaskbarWidget`（默认 true）、`taskbarWidgetLabels`（默认 false，是否在挂件旁显示端点短名）、`themeMode`（`system`/`light`/`dark`，v0.7.0）、`taskbarWidgetOffset`（任务栏小组件相对默认位置的水平偏移，逻辑像素；v0.8.1 拖动保存）、`taskbarWidgetSize`（动态音频图标大小，逻辑像素，默认 20，可选 16/20/24/28，范围 12–40；v0.8.1）、`widgetX` / `widgetY`（v0.8.0 桌面浮动位置，v0.8.1 起已不再使用）、`taskbarWidgetHoverCard`（默认 true，悬停卡片）、`taskbarWidgetHoverDelayMs`（默认 300）、`mainWindowX` / `mainWindowY`（主窗口位置，屏幕物理像素；拖动后自动保存） |
| `updates\` | 更新下载目录（`AudioRouter-<版本>.exe`，替换前校验 SHA-256；更新后可删） |
| `status.json` | 引擎每轮协调后的 `ReconcileReport` 快照（UI 数据源） |
| `daemon.pid` | 当前引擎进程 pid（Tray 或 CLI daemon；强杀可能残留，下次启动覆盖） |
| `engine.log` | daemon 错误日志（>1MB 轮转为 `.1`） |
| `ui.log` | 托盘/浮窗 UI 埋点与引擎事件状态（排错用） |

## 状态机

| state | 含义 |
|---|---|
| `unmanaged` | 无规则，跟随系统默认 |
| `idle` | 有规则，但当前没有该应用的音频会话（无法写入/校验，规则已保存） |
| `unapplied` | 只读 `status` 时：规则有、尚未写入该进程（`reconcile`/daemon 后变 `pending` 或 `active`） |
| `pending` | 已固定且回读一致，但**当前正在播放（Active）的音频流仍在其它端点**；Windows 不迁移正在播放的流，重开音频或重启应用后会切到目标端点 |
| `pinned` | 已固定且回读一致，当前没有正在播放的流（只剩旧端点上的 Inactive 残留或会话在目标端点但未播放）；**下次发声直接生效，无需重启** |
| `active` | 正在播放的音频流就在目标端点 |
| `denied` | 目标进程以管理员/高权限运行，系统拒绝路由（`E_ACCESSDENIED`） |
| `endpoint_missing` | 目标端点不在活跃列表（id 不匹配且名称找不到/不唯一）；不写系统，设备回来自动恢复 |
| `error` | 其他错误（会话消失、写入/回读失败、策略接口不可用等） |

聚合优先级（v0.6.8 起）：`denied > error > unapplied > pending（仍有 Active 流在其它端点）> active（有流已在目标端点）> pinned（只剩非活动残留/无播放）`。切换后旧端点上的旧会话会以 Inactive 状态残留一段时间，不再被误判为“待生效”。

## 关键行为（M0 实测结论）

- **提权目标不可路由**：对高完整性进程 `Set` 得 `0x80070005`；普通应用（Medium IL）正常；引擎应以**普通权限**常驻。
- **写入需要活跃音频会话（活 pid）**：无会话进程返回 `0x80070057`，不能预绑定；`idle` 规则等应用发声时再处理。
- **运行中的流不迁移**：切换后当前流仍在原端点（状态 `pending`）；应用重建音频流/重启后落到固定端点（`active`）。
- **按 exe 身份跨进程持久化**：写一次 pid，Windows 记住该 exe；`clear` 后新流回到系统默认。
- 接口未公开：按 build 选 IID（<21390 downlevel，≥21390 21H2+）。

## 性能与响应（M3 实测）

- 新音频会话出现 → 状态变 `active`：**19ms**（事件唤醒，原轮询最坏约 1s）。
- 会话消失 → 状态识别：约 **1.9s**（无逐会话事件，走兜底轮询）。
- `events active=True` 在本机（Win11 26300）实测通过。

## 已知限制

- 事件覆盖：设备变更、新会话创建；会话消失/转为 Inactive、音量改变等依赖兜底轮询（≤2s）或浮窗可见时的 350ms 刷新。未订阅 `IAudioSessionEvents` 逐会话事件。
- 独占模式、DRM/受保护音频、多声道设备、蓝牙/物理热插拔、Win10 downlevel IID、系统重启后的持久化**尚未实测**。
- `proc:` 规则按进程名匹配（拿不到 exe 路径或应用未运行时的兜底），同名不同路径 exe 会被一并匹配；运行中的应用 `assign` 生成精确 `exe:` 键。
- 未运行且从未发声的应用无法预绑定（OS 限制）。
- 不再显示托盘图标（v0.8.1 起），无需处理 Win11 托盘溢出区；入口为任务栏小组件与主窗口。
- 多会话应用：浮窗的音量/静音/峰值只控制主会话（优先 Active，否则第一个）。
- 浮窗 SystemAware DPI（按启动时系统 DPI 缩放），跨显示器不同缩放不动态重排；Win11 下窗口圆角由 DWM 提供（Win10 为直角）。
- 主题实时切换依赖收到 `WM_SETTINGCHANGE`；若个别环境未广播，重新打开浮窗时也会重新读取并应用。
- 安装向导目前是英文（Inno `Default.isl`）。安装包与单文件 exe 已用**自签名代码签名证书**（`CN=AudioRouter Dev, O=AdaJyao`，公钥证书 `installer\AudioRouter-CodeSign.cer`，同时随安装包放到安装目录）签名，本机信任后签名状态 Valid；但该证书不在其他机器的受信任根中，SmartScreen 仍可能提示“未知发布者”——需先信任 `.cer`（`certutil -user -addstore Root AudioRouter-CodeSign.cer` 与 `certutil -user -addstore TrustedPublisher AudioRouter-CodeSign.cer`，或双击 → 安装证书 → 受信任的根证书颁发机构 / 受信任的发布者）。更新包完整性另有清单 SHA-256 校验（清单经 HTTPS 从 GitHub Releases 获取）。
- 任务栏小组件为一个整体窗口（多个端点的动态音频图标并排，最多 3 个 + `+N`），停靠在主显示器横向任务栏通知区域左侧并自动避让其他任务栏挂件；任务栏自动隐藏 / 全屏应用 / 竖排任务栏时隐藏；尚未实现“每个端点一个独立小组件 / 多显示器任务栏 / 挂件样式切换（音频条/条形/百分比）”等 BatteryHub 进阶能力。
- 自包含单文件约 65 MB；可 `scripts\publish.ps1 -FrameworkDependent` 减小体积但需已安装 .NET 8 Desktop Runtime。
- 单文件启动（v0.6.3 修复）：发布时移除了 5 个未用到的 WPF 原生库（`wpfgfx_cor3` / `PresentationNative_cor3` / `PenImc_cor3` / `D3DCompiler_47_cor3` / `vcruntime140_cor3`），单文件启动不再把原生 DLL 解压到 `%TEMP%\.net\AudioRouter.Tray\<hash>`（解压目录建不出来就会 `Failure processing application bundle` 直接退出）；`Application.EnableVisualStyles()` 在 `%TEMP%` 不可写时会失败，现已容错（退回经典样式），不会再导致打不开。
- 更新需要当前 exe 所在目录可写（按用户安装的 `%LOCALAPPDATA%\Programs\AudioRouter` 可写；若便携版放在只读目录会提示手动运行已下载的更新文件）。更新清单地址可用环境变量 `AUDIOROUTER_UPDATE_URL` 覆盖（自建源/测试）。
- 自动检查只提醒不自动安装；旧版（≤0.4.x）没有更新功能，需手动安装一次 0.5.0+，之后可应用内更新（0.6.0 起自带任务栏挂件与代码签名）。
- 小组件右键菜单各项（仪表板/设备/刷新/设置/帮助/退出）未逐项自动点击验证（菜单窗口出现、图标与分组已截图验证；设置页控件点击与主题切换已自动化验证）。
- daemon 默认轮询间隔可调（事件生效时至少 2s 兜底）。
- 会话沙箱下直接运行工作区路径 exe 时，写 `%TEMP%`、写 HKCU 注册表等可能被拒绝（环境机制）；v0.6.3 起单文件启动不再需要写 `%TEMP%`，v0.8.1 起也不再注册托盘图标，但**数据目录写入仍需要普通用户环境**。请把便携 exe 放到桌面/下载等普通文件夹或使用安装包，再运行。
- 若已有实例是 **≤0.6.3 的旧版本**（未实现“再次启动唤醒面板”的命名事件），新版本再次双击时等约 2.5 秒仍找不到事件后会静默退出，此时请先退出旧实例或重启后再试（应用内更新重启后即为新版本）。开机自启的旧 Run 条目（无 `--autostart`）会在新版本首次启动时自动补上参数（仅限指向当前 exe 的条目）。

## 路线图

- 每个端点独立小组件 / 多显示器重复显示 / 挂件样式切换（环/条/百分比）、`IAudioSessionEvents` 逐会话事件、中文安装向导。
- 虚拟音频设备 + 用户态转发（强制路由、多路同时输出、单端点多声道拆分）。
