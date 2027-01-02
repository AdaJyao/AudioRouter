using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using AudioRouter.Core;

namespace AudioRouter.Tray;

internal sealed class TrayAppContext : ApplicationContext
{
    private const uint TrayId = 0x4155; // 'AU'
    private readonly Mutex _singleMutex;
    private readonly Mutex _engineMutex;
    private readonly EngineHost _host;
    private readonly Icon _icon;
    private readonly TrayHostForm _trayHost;
    private readonly ContextMenuStrip _menu;
    private readonly ContextMenuStrip _widgetMenu;
    private readonly ToolStripMenuItem _autostartItem;
    private readonly ToolStripMenuItem _autoUpdateItem;
    private readonly ToolStripMenuItem _stripItem;
    private readonly FlyoutForm _flyout;
    private readonly TaskbarStrip _strip;
    private readonly System.Windows.Forms.Timer _stripTimer;
    private bool _iconAdded;
    private bool _updateBusy;
    private bool _updating;
    private string _stripState = ""; // 上次记录的小组件状态（只在变化时写日志，避免刷屏）
    private bool _stripDiagDock;
    private readonly EventWaitHandle _showEvent;
    private RegisteredWaitHandle? _showWait;
    private volatile bool _exiting;
    private bool _closeHintShown;
    private System.Windows.Forms.Timer? _iconRetryTimer;
    private int _iconAddRetries;
    private readonly WidgetHoverCard _hoverCard;
    private readonly System.Windows.Forms.Timer _hoverShowTimer, _hoverHideTimer;
    private readonly System.Windows.Forms.Timer _stripAnimTimer;
    private readonly Dictionary<string, List<float>> _peakHistory = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _stripKeys = new();
    private readonly List<TaskbarStrip.Widget> _stripWidgets = new();
    private readonly Dictionary<string, string> _stripNames = new(StringComparer.OrdinalIgnoreCase);
    private bool _cardPointerInside;
    private readonly string _currentVersion = typeof(TrayAppContext).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";

    public TrayAppContext(bool showOnStart, Mutex singleMutex)
    {
        _singleMutex = singleMutex;
        TryCleanupOldExe();
        Autostart.EnsureSilentFlag();

        _engineMutex = new Mutex(true, @"Local\AudioRouter.Daemon", out bool owner);
        _host = new EngineHost(_engineMutex, owner);
        _icon = TrayIconFactory.Create();
        _trayHost = new TrayHostForm(); // 仅作隐藏消息窗口（BeginInvoke 用）；v0.8.1 起不再向系统托盘添加图标

        var theme = Theme.Resolve();
        _menu = MenuStyle.Create(theme);
        _widgetMenu = MenuStyle.CreateRounded(theme);
        var open = MenuStyle.Item("打开面板", theme);
        open.Click += (_, _) => ShowFlyout();

        var settingsItem = MenuStyle.Item("设置…", theme);
        settingsItem.Click += (_, _) => OpenSettings();

        var checkUpdate = MenuStyle.Item("检查更新…", theme);
        checkUpdate.Click += (_, _) => CheckForUpdatesAsync(manual: true);

        _autoUpdateItem = MenuStyle.Item("自动检查更新", theme);
        _autoUpdateItem.Click += (_, _) => ToggleAutoCheckUpdates();

        _stripItem = MenuStyle.Item("任务栏挂件", theme);
        _stripItem.Click += (_, _) => ToggleTaskbarWidget();

        _autostartItem = MenuStyle.Item("开机自启（当前用户）", theme);
        _autostartItem.Click += (_, _) => ToggleAutostart();

        var guide = MenuStyle.Item("如何显示任务栏图标…", theme);
        guide.Click += (_, _) => ShowTrayGuide();

        var dataDir = MenuStyle.Item("打开数据目录", theme);
        dataDir.Click += (_, _) => OpenDataDir();

        var about = MenuStyle.Item("关于 AudioRouter…", theme);
        about.Click += (_, _) => ShowAbout();

        var exit = MenuStyle.Item("退出 AudioRouter", theme);
        exit.Click += (_, _) => ExitApp();

        _menu.Items.Add(open);
        _menu.Items.Add(settingsItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(checkUpdate);
        _menu.Items.Add(_autoUpdateItem);
        _menu.Items.Add(_stripItem);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(_autostartItem);
        _menu.Items.Add(guide);
        _menu.Items.Add(dataDir);
        _menu.Items.Add(about);
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add(exit);

        _ = _trayHost.Handle; // ensure the hidden host window exists（不再调用 AddIcon：v0.8.1 起不显示托盘图标）

        _flyout = new FlyoutForm(_host, _icon);
        _flyout.CloseRequested += OnFlyoutCloseRequested;
        _flyout.SettingsChanged += OnFlyoutSettingsChanged;
        _flyout.ResetWidgetPositionRequested += ResetWidgetPosition;
        _flyout.CheckUpdatesRequested += () => CheckForUpdatesAsync(manual: true);

        // 再次启动 exe（单实例）：新实例 Set 这个命名事件 → 本实例弹出现有浮窗
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Program.ShowEventName);
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showEvent, OnShowSignal, null, Timeout.Infinite, executeOnlyOnce: false);

        _strip = new TaskbarStrip(ToggleFlyoutFromStrip, ShowWidgetMenu, OnStripHover, OnWidgetOffsetChanged);

        // 悬停卡片（BatteryHub 风格）：悬停挂件延迟后显示，鼠标可移入卡片保持
        _hoverCard = new WidgetHoverCard();
        _hoverCard.HoverEnter += () => { _hoverHideTimer.Stop(); _cardPointerInside = true; };
        _hoverCard.HoverLeave += () => { _cardPointerInside = false; ScheduleHoverCardHide(); };
        _hoverShowTimer = new System.Windows.Forms.Timer();
        _hoverShowTimer.Tick += (_, _) => ShowHoverCardNow();
        _hoverHideTimer = new System.Windows.Forms.Timer { Interval = 220 };
        _hoverHideTimer.Tick += (_, _) =>
        {
            _hoverHideTimer.Stop();
            if (!_cardPointerInside && !_strip.IsHover) _hoverCard.Hide();
        };
        // 调试/截图用：AUDIOROUTER_HOVER_PREVIEW=1 时启动后直接展示一次悬停卡片（无法移动鼠标的环境也能验证绘制）
        if (Environment.GetEnvironmentVariable("AUDIOROUTER_HOVER_PREVIEW") == "1")
        {
            var previewTimer = new System.Windows.Forms.Timer { Interval = 1500 };
            previewTimer.Tick += (_, _) =>
            {
                previewTimer.Stop();
                previewTimer.Dispose();
                try
                {
                    var wa = Screen.PrimaryScreen!.WorkingArea;
                    var b = _strip.CurrentBounds ?? new Rectangle(wa.Right - 160, wa.Bottom - 60, 26, 30);
                    _hoverCard.UpdateData(BuildHoverCardData());
                    _hoverCard.ShowNear(b);
                    TrayLog.Write("hovercard: preview shown");
                }
                catch (Exception ex) { TrayLog.Write("hoverpreview: " + ex.Message); }
            };
            previewTimer.Start();
        }

        _stripTimer = new System.Windows.Forms.Timer { Interval = 500 };
        _stripTimer.Tick += (_, _) => UpdateTaskbarStrip();
        _stripTimer.Start();

        // 动态音频图标动画（约 60ms 一帧推进相位并重绘；数据电平仍由 500ms 采样刷新）
        _stripAnimTimer = new System.Windows.Forms.Timer { Interval = 60 };
        _stripAnimTimer.Tick += (_, _) => { if (!_updating) _strip.TickAnimation(); };
        _stripAnimTimer.Start();

        StartAutoUpdateCheck();

        if (showOnStart)
        {
            var t = new System.Windows.Forms.Timer { Interval = 350 };
            t.Tick += (_, _) =>
            {
                t.Stop();
                t.Dispose();
                ShowFlyout();
            };
            t.Start();
        }
    }

    // ---------- 更新后清理旧 exe ----------
    private static void TryCleanupOldExe()
    {
        try
        {
            string? exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            string old = exe + ".old";
            if (File.Exists(old)) File.Delete(old);
        }
        catch
        {
            // 旧实例刚退出时可能仍被占用：稍后重试一次
            var t = new System.Windows.Forms.Timer { Interval = 1500 };
            t.Tick += (_, _) =>
            {
                t.Stop();
                t.Dispose();
                try
                {
                    string? exe = Environment.ProcessPath;
                    if (!string.IsNullOrEmpty(exe))
                    {
                        string old = exe + ".old";
                        if (File.Exists(old)) File.Delete(old);
                    }
                }
                catch { }
            };
            t.Start();
        }
    }

    // ---------- 更新检查 / 下载 / 应用 ----------
    private void StartAutoUpdateCheck()
    {
        var t = new System.Windows.Forms.Timer { Interval = 9000 };
        t.Tick += (_, _) =>
        {
            t.Stop();
            t.Dispose();
            try
            {
                var s = SettingsStore.Load();
                if (!s.AutoCheckUpdates) return;
                if (!string.IsNullOrEmpty(s.LastUpdateCheck) &&
                    DateTimeOffset.TryParse(s.LastUpdateCheck, out var last) &&
                    (DateTimeOffset.Now - last).TotalHours < 24) return;
                CheckForUpdatesAsync(manual: false);
            }
            catch { }
        };
        t.Start();
    }

    private void CheckForUpdatesAsync(bool manual)
    {
        if (_updating) return;
        if (_updateBusy)
        {
            if (manual) MessageBox.Show("正在检查更新，请稍候…", "AudioRouter", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        _updateBusy = true;
        Task.Run(async () =>
        {
            var (manifest, error) = await UpdateService.FetchManifestAsync().ConfigureAwait(false);
            void Finish()
            {
                _updateBusy = false;
                try
                {
                    var s = SettingsStore.Load();
                    s.LastUpdateCheck = DateTimeOffset.Now.ToString("o");
                    SettingsStore.Save(s);
                }
                catch { }
                TrayLog.Write($"Update check manual={manual} latest={(manifest?.Version ?? "<null>")} current={_currentVersion} error={error ?? "-"}");
                try
                {
                    if (manual) OnManualUpdateResult(manifest, error);
                    else OnAutoUpdateResult(manifest, error);
                }
                catch { }
            }
            try
            {
                if (_trayHost.IsHandleCreated) _trayHost.BeginInvoke((Action)Finish);
                else _updateBusy = false;
            }
            catch
            {
                _updateBusy = false;
            }
        });
    }

    private void OnAutoUpdateResult(UpdateManifest? manifest, string? error)
    {
        if (error != null || manifest == null) return;
        if (!UpdateService.IsNewer(_currentVersion, manifest.Version)) return;
        TrayLog.Write($"Update available latest={manifest.Version} current={_currentVersion}");
        ShowBalloon("发现新版本 v" + UpdateService.NormalizeVersion(manifest.Version), "右键托盘图标 → 检查更新… 下载并更新");
    }

    private void OnManualUpdateResult(UpdateManifest? manifest, string? error)
    {
        if (error != null || manifest == null)
        {
            MessageBox.Show("检查更新失败：" + (error ?? "未知错误"), "AudioRouter", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (!UpdateService.IsNewer(_currentVersion, manifest.Version))
        {
            MessageBox.Show($"当前已是最新版本（v{_currentVersion}）。", "检查更新", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        string ver = UpdateService.NormalizeVersion(manifest.Version);
        string notes = string.IsNullOrWhiteSpace(manifest.Notes) ? "" : "\n\n更新说明：\n" + manifest.Notes!.Trim();
        TrayLog.Write($"Update available latest={manifest.Version} current={_currentVersion} manual=True");
        var r = MessageBox.Show($"发现新版本 v{ver}（当前 v{_currentVersion}）。{notes}\n\n是否立即下载并更新？", "检查更新", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
        if (r == DialogResult.Yes) StartDownloadAndApply(manifest);
    }

    private void StartDownloadAndApply(UpdateManifest manifest)
    {
        var asset = manifest.Portable;
        if (asset == null || string.IsNullOrWhiteSpace(asset.Url))
        {
            MessageBox.Show("该版本未提供便携更新包（portable.url 缺失）。", "检查更新", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        string ver = UpdateService.NormalizeVersion(manifest.Version);
        string dest;
        try
        {
            Directory.CreateDirectory(UpdateService.UpdatesDir);
            dest = Path.Combine(UpdateService.UpdatesDir, $"AudioRouter-{ver}.exe");
            if (File.Exists(dest)) File.Delete(dest);
        }
        catch (Exception ex)
        {
            MessageBox.Show("无法准备更新目录：" + ex.Message, "检查更新", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var dlg = new UpdateProgressForm(ver, asset, dest);
        var res = dlg.ShowDialog();
        if (res == DialogResult.Abort)
        {
            MessageBox.Show("下载更新失败：" + (dlg.ErrorMessage ?? "未知错误"), "检查更新", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (res != DialogResult.OK) return;

        var (ok, err) = UpdateService.VerifyAsset(dest, asset);
        if (!ok)
        {
            try { File.Delete(dest); } catch { }
            MessageBox.Show("更新包校验失败：" + err, "检查更新", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        ApplyUpdate(dest);
    }

    private void ApplyUpdate(string newExePath)
    {
        try
        {
            string exe = Environment.ProcessPath ?? throw new InvalidOperationException("无法确定当前程序路径");
            string oldExe = exe + ".old";
            try { if (File.Exists(oldExe)) File.Delete(oldExe); } catch { }
            File.Move(exe, oldExe);
            try
            {
                File.Copy(newExePath, exe, overwrite: true);
            }
            catch
            {
                try { if (!File.Exists(exe) && File.Exists(oldExe)) File.Move(oldExe, exe); } catch { }
                throw;
            }
            TrayLog.Write($"Update applied newExe={newExePath} target={exe}");

            _updating = true;
            _flyout.Hide();
            StopHoverUi();
            try { _stripTimer.Stop(); _strip.Dispose(); } catch { }
            RemoveIcon();
            _host.Dispose();
            StopShowSignal();
            try { _engineMutex.Dispose(); } catch { }
            try { _singleMutex.Dispose(); } catch { }

            // 直接启动新版本（GUI 进程，不经过 cmd）；新实例启动后会清理 .old，并默认弹出面板
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! });
            Application.Exit();
        }
        catch (Exception ex)
        {
            TrayLog.Write("Update apply failed: " + ex.Message);
            MessageBox.Show("应用更新失败：" + ex.Message + "\n\n可手动运行已下载的更新文件：\n" + newExePath, "AudioRouter", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void ToggleAutoCheckUpdates()
    {
        try
        {
            var s = SettingsStore.Load();
            s.AutoCheckUpdates = !s.AutoCheckUpdates;
            SettingsStore.Save(s);
            TrayLog.Write($"AutoCheckUpdates -> {s.AutoCheckUpdates}");
        }
        catch { }
    }

    // ---------- 任务栏挂件（设计借鉴 BatteryHub：挂件直接画在任务栏通知区域左侧） ----------
    private void ToggleTaskbarWidget()
    {
        try
        {
            var s = SettingsStore.Load();
            s.ShowTaskbarWidget = !s.ShowTaskbarWidget;
            SettingsStore.Save(s);
            TrayLog.Write($"ShowTaskbarWidget -> {s.ShowTaskbarWidget}");
            if (!s.ShowTaskbarWidget) _strip.Hide();
            else UpdateTaskbarStrip();
        }
        catch { }
    }

    /// <summary>记录小组件可见状态（只在状态变化时写日志，便于事后定位“为什么不显示”）。</summary>
    private void LogStripState(string state)
    {
        if (state == _stripState) return;
        _stripState = state;
        TrayLog.Write("strip: state " + state);
    }

    private void UpdateTaskbarStrip()
    {
        try
        {
            if (_updating) return;
            var s = SettingsStore.Load();
            if (!s.ShowTaskbarWidget) { LogStripState("hidden (setting off)"); _strip.Hide(); return; }
            // v0.8.1：小组件回到任务栏（通知区域左侧），跟随任务栏停靠/自动隐藏/全屏隐藏
            if (!TaskbarStrip.TryGetDock(out IntPtr tb, out var taskbar, out var tray, out float scale, out string dockReason))
            {
                LogStripState("hidden (" + dockReason + ")");
                _strip.Hide();
                return;
            }
            var report = _host.GetReport();
            if (report == null) { LogStripState("hidden (no engine report)"); _strip.Hide(); return; }

            // 每个正在发声的输出端点一个挂件：环形电平 + 端点短名（最多 3 个 + “+N”）
            var order = new List<string>();
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var peaks = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            foreach (var app in report.Apps)
            {
                foreach (var ss in app.Sessions)
                {
                    if (ss.SessionState != "Active") continue;
                    string key = string.IsNullOrEmpty(ss.EndpointId) ? ss.EndpointName : ss.EndpointId;
                    if (!names.ContainsKey(key))
                    {
                        names[key] = ss.EndpointName;
                        peaks[key] = 0f;
                        order.Add(key);
                    }
                    peaks[key] = Math.Max(peaks[key], ss.Peak);
                }
            }
            bool labels = s.TaskbarWidgetLabels;
            var widgets = new List<TaskbarStrip.Widget>();
            var widgetKeys = new List<string>();
            if (order.Count > 0)
            {
                foreach (var key in order.OrderByDescending(k => peaks[k]).Take(3))
                {
                    widgetKeys.Add(key);
                    widgets.Add(new TaskbarStrip.Widget(labels ? TaskbarStrip.ShortName(names[key]) : "", peaks[key]));
                }
                if (order.Count > 3) widgets.Add(new TaskbarStrip.Widget($"+{order.Count - 3}", 0f));
                _host.Signal(); // 条带可见期间每 500ms 刷新一轮峰值
            }
            else
            {
                var def = report.Endpoints.FirstOrDefault(e => e.IsDefault) ?? report.Endpoints.FirstOrDefault();
                if (def == null) { LogStripState("hidden (no output endpoint)"); _strip.Hide(); return; }
                string dk = def.Id;
                names[dk] = def.Name;
                peaks[dk] = 0f;
                widgetKeys.Add(dk);
                widgets.Add(new TaskbarStrip.Widget(labels ? TaskbarStrip.ShortName(def.Name) : "", 0f));
            }

            // 记录挂件数据供悬停卡片使用；更新每个端点的电平历史（60 × 500ms = 最近 30 秒）
            _stripWidgets.Clear(); _stripWidgets.AddRange(widgets);
            _stripKeys.Clear(); _stripKeys.AddRange(widgetKeys);
            _stripNames.Clear();
            foreach (var kv in names) _stripNames[kv.Key] = kv.Value;
            foreach (var key in widgetKeys)
            {
                if (!_peakHistory.TryGetValue(key, out var hist)) { hist = new List<float>(60); _peakHistory[key] = hist; }
                hist.Add(peaks.TryGetValue(key, out var pk) ? pk : 0f);
                if (hist.Count > 60) hist.RemoveRange(0, hist.Count - 60);
            }

            _strip.SetOffset(s.TaskbarWidgetOffset);
            _strip.SetIconSize(s.TaskbarWidgetSize);
            _strip.Render(widgets, tb, taskbar, tray, scale, Theme.TaskbarPrefersLight());
            LogStripState("shown (widgets=" + widgets.Count + ", size=" + s.TaskbarWidgetSize + ", labels=" + s.TaskbarWidgetLabels + ", offset=" + s.TaskbarWidgetOffset + ")");
            if (_hoverCard.Visible) _hoverCard.UpdateData(BuildHoverCardData());
        }
        catch (Exception ex)
        {
            TrayLog.Write("strip: update error: " + ex.Message);
            LogStripState("hidden (update error: " + ex.Message + ")");
            try { _strip.Hide(); } catch { }
        }
    }

    // ---------- 悬停卡片 / 挂件拖动 / 设置（v0.7.0，参考 BatteryHub） ----------
    private void OnStripHover(bool hover)
    {
        try
        {
            var s = SettingsStore.Load();
            TrayLog.Write($"hover: {hover} cardOpt={s.TaskbarWidgetHoverCard} delay={s.TaskbarWidgetHoverDelayMs}");
            if (hover)
            {
                if (!s.TaskbarWidgetHoverCard) return;
                _hoverHideTimer.Stop();
                _cardPointerInside = false;
                _hoverShowTimer.Interval = Math.Clamp(s.TaskbarWidgetHoverDelayMs, 1, 5000);
                _hoverShowTimer.Stop();
                _hoverShowTimer.Start();
            }
            else
            {
                _hoverShowTimer.Stop();
                ScheduleHoverCardHide();
            }
        }
        catch { }
    }

    private void ShowHoverCardNow()
    {
        _hoverShowTimer.Stop();
        try
        {
            var s = SettingsStore.Load();
            if (!s.TaskbarWidgetHoverCard || !_strip.IsHover) { TrayLog.Write($"hovercard: skip opt={s.TaskbarWidgetHoverCard} stripHover={_strip.IsHover}"); return; }
            var bounds = _strip.CurrentBounds;
            if (bounds == null) { TrayLog.Write("hovercard: skip bounds=null"); return; }
            _hoverCard.UpdateData(BuildHoverCardData());
            _hoverCard.ShowNear(bounds.Value);
            TrayLog.Write($"hovercard: shown near {bounds.Value}");
        }
        catch (Exception ex) { TrayLog.Write("hovercard: " + ex.Message); }
    }

    private void ScheduleHoverCardHide()
    {
        if (!_hoverCard.Visible) return;
        _hoverHideTimer.Stop();
        _hoverHideTimer.Start();
    }

    private WidgetHoverCard.Data BuildHoverCardData()
    {
        var d = new WidgetHoverCard.Data();
        string key = _stripKeys.FirstOrDefault() ?? "";
        int idx = 0;
        TaskbarStrip.Widget? w = _stripWidgets.Count > 0 ? _stripWidgets[0] : null;
        d.Level = w?.Level ?? 0f;
        if (string.IsNullOrEmpty(key))
        {
            d.EndpointName = "音频输出";
            return d;
        }
        d.EndpointName = _stripNames.TryGetValue(key, out var n) ? n : key;
        var report = _host.GetReport();
        if (report != null)
        {
            d.IsDefault = report.Endpoints.Any(e => e.IsDefault && string.Equals(e.Id, key, StringComparison.OrdinalIgnoreCase));
            var src = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            foreach (var app in report.Apps)
            {
                foreach (var ss in app.Sessions)
                {
                    if (ss.SessionState != "Active") continue;
                    string k2 = string.IsNullOrEmpty(ss.EndpointId) ? ss.EndpointName : ss.EndpointId;
                    if (!string.Equals(k2, key, StringComparison.OrdinalIgnoreCase)) continue;
                    src[app.Name] = Math.Max(src.TryGetValue(app.Name, out var p) ? p : 0f, ss.Peak);
                }
            }
            d.Sources = src.OrderByDescending(kv => kv.Value).Take(3).Select(kv => new WidgetHoverCard.Source(kv.Key, kv.Value)).ToList();
        }
        if (_peakHistory.TryGetValue(key, out var hist)) d.History = hist.ToArray();
        return d;
    }

    private void OnWidgetOffsetChanged(int logicalPx)
    {
        try
        {
            var s = SettingsStore.Load();
            s.TaskbarWidgetOffset = Math.Max(0, logicalPx);
            SettingsStore.Save(s);
            TrayLog.Write($"strip: dragged offsetLogical={s.TaskbarWidgetOffset}");
        }
        catch { }
    }

    /// <summary>小组件右键菜单（BatteryHub 风格）：仪表板… / 设备 ▸ / 刷新 ▸ / 设置 / 帮助 ▸ / 退出。</summary>
    private void ShowWidgetMenu()
    {
        try
        {
            RebuildWidgetMenu();
            _widgetMenu.Show(Cursor.Position);
        }
        catch (Exception ex) { TrayLog.Write("widget menu error: " + ex.Message); }
    }

    private void RebuildWidgetMenu()
    {
        var t = Theme.Resolve();
        _widgetMenu.Items.Clear();
        var report = _host.GetReport();

        ToolStripMenuItem Add(string text, string glyph, Action onClick)
        {
            var it = MenuStyle.Item(text, t);
            it.Image = MenuStyle.Icon(glyph, t.Text);
            it.Click += (_, _) => { try { onClick(); } catch (Exception ex) { TrayLog.Write("widget menu click: " + ex.Message); } };
            return it;
        }

        _widgetMenu.Items.Add(Add("仪表板…", "\uE71D", ShowFlyout));
        _widgetMenu.Items.Add(new ToolStripSeparator());

        // 设备 ▸：当前活跃的输出端点（默认端点带标记），点击打开主窗口
        var dev = MenuStyle.Item("设备", t);
        dev.Image = MenuStyle.Icon("\uE772", t.Text);
        var eps = report?.Endpoints ?? new List<EndpointStatus>();
        if (eps.Count == 0) dev.DropDownItems.Add(MenuStyle.Item("（没有活跃的输出端点）", t, false));
        foreach (var ep in eps)
        {
            var captured = ep;
            string label = (captured.IsDefault ? "默认 · " : "") + captured.Name;
            var it = MenuStyle.Item(label, t);
            it.Click += (_, _) => { try { ShowFlyout(); } catch { } };
            dev.DropDownItems.Add(it);
        }
        _widgetMenu.Items.Add(dev);

        // 刷新 ▸
        var refresh = MenuStyle.Item("刷新", t);
        refresh.Image = MenuStyle.Icon("\uE72C", t.Text);
        var r1 = MenuStyle.Item("刷新端点与状态", t);
        r1.Click += (_, _) => { try { _host.Signal(); UpdateTaskbarStrip(); } catch { } };
        var r2 = MenuStyle.Item("刷新电平", t);
        r2.Click += (_, _) => { try { _host.Signal(); UpdateTaskbarStrip(); } catch { } };
        refresh.DropDownItems.Add(r1);
        refresh.DropDownItems.Add(r2);
        _widgetMenu.Items.Add(refresh);
        _widgetMenu.Items.Add(new ToolStripSeparator());

        _widgetMenu.Items.Add(Add("设置", "\uE713", OpenSettings));

        // 帮助 ▸
        var help = MenuStyle.Item("帮助", t);
        help.Image = MenuStyle.Icon("\uE897", t.Text);
        var h1 = MenuStyle.Item("关于 AudioRouter…", t);
        h1.Click += (_, _) => ShowAbout();
        var h3 = MenuStyle.Item("打开数据目录", t);
        h3.Click += (_, _) => OpenDataDir();
        var h4 = MenuStyle.Item("GitHub 项目页", t);
        h4.Click += (_, _) => { try { Process.Start(new ProcessStartInfo("https://github.com/AdaJyao/AudioRouter") { UseShellExecute = true }); } catch { } };
        help.DropDownItems.Add(h1); help.DropDownItems.Add(h3); help.DropDownItems.Add(h4);
        _widgetMenu.Items.Add(help);
        _widgetMenu.Items.Add(new ToolStripSeparator());

        _widgetMenu.Items.Add(Add("退出", "\uE8BB", ExitApp));

        MenuStyle.ApplyRounded(_widgetMenu, t);
    }

    /// <summary>打开主窗口并切到「设置」页（同一窗口内页面，不再弹独立设置对话框）。</summary>
    private void OpenSettings()
    {
        try
        {
            _hoverShowTimer.Stop(); _hoverHideTimer.Stop(); _hoverCard.Hide();
            _flyout.ShowAtTray(GetFlyoutAnchor(), 1);
            TrayLog.Write("settings page opened");
        }
        catch (Exception ex)
        {
            TrayLog.Write("settings error: " + ex.Message);
        }
    }

    private void ResetWidgetPosition()
    {
        try
        {
            var s = SettingsStore.Load();
            s.TaskbarWidgetOffset = 0;
            SettingsStore.Save(s);
            _strip.SetOffset(0f);
            UpdateTaskbarStrip();
            TrayLog.Write("strip: position reset");
        }
        catch { }
    }

    /// <summary>主窗口设置页改动后：刷新挂件与悬停卡片（主题由窗口自己应用）。</summary>
    private void OnFlyoutSettingsChanged()
    {
        try
        {
            if (!SettingsStore.Load().TaskbarWidgetHoverCard) _hoverCard.Hide();
            UpdateTaskbarStrip();
        }
        catch { }
    }

    private void StopHoverUi()
    {
        try { _stripAnimTimer.Stop(); _stripAnimTimer.Dispose(); } catch { }
        try { _hoverShowTimer.Stop(); _hoverShowTimer.Dispose(); } catch { }
        try { _hoverHideTimer.Stop(); _hoverHideTimer.Dispose(); } catch { }
        try { _hoverCard.Dispose(); } catch { }
    }

    // ---------- 托盘基础 ----------
    private void AddIcon()
    {
        var data = new NativeMethods.NOTIFYICONDATAW
        {
            cbSize = Marshal.SizeOf<NativeMethods.NOTIFYICONDATAW>(),
            hWnd = _trayHost.Handle,
            uID = TrayId,
            uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP,
            uCallbackMessage = NativeMethods.CallbackMessage,
            hIcon = _icon.Handle,
            szTip = "AudioRouter — 按应用分配音频输出",
            szInfo = "",
            szInfoTitle = "",
        };
        _iconAdded = NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_ADD, ref data);
        int err = Marshal.GetLastWin32Error();
        if (!_iconAdded) { _iconAdded = NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_ADD, ref data); err = Marshal.GetLastWin32Error(); }
        TrayLog.Write($"tray: AddIcon ok={_iconAdded} err={err} hwnd=0x{_trayHost.Handle.ToInt64():X} icon=0x{_icon.Handle.ToInt64():X} iconSize={_icon.Size.Width} cbSize={data.cbSize} flags=0x{data.uFlags:X} msg=0x{data.uCallbackMessage:X} isWindow={NativeMethods.IsWindow(_trayHost.Handle)}");
    }

    private void ReaddIcon()
    {
        _iconAdded = false;
        AddIcon();
        if (!_iconAdded) StartIconRetry();
        TrayLog.Write($"tray: ReaddIcon ok={_iconAdded} (TaskbarCreated)");
    }

    /// <summary>托盘图标注册失败（如登录初期 Explorer 未就绪、或从受限目录/沙箱启动被拒绝）：每 700ms 重试，共 6 次；仍失败给一次性提示。</summary>
    private void StartIconRetry()
    {
        if (_iconRetryTimer != null) return;
        _iconRetryTimer = new System.Windows.Forms.Timer { Interval = 700 };
        _iconRetryTimer.Tick += (_, _) =>
        {
            if (_iconAdded || _iconRetryTimer == null) { StopIconRetry(); return; }
            if (++_iconAddRetries >= 6)
            {
                StopIconRetry();
                TrayLog.Write("tray: AddIcon failed after retries — showing hint");
                try
                {
                    MessageBox.Show(
                        "托盘图标注册失败（可能被受限运行环境或安全软件拦截）。\n\n" +
                        "程序仍在运行，但关闭面板后不会出现托盘图标。建议：\n" +
                        "1) 把 AudioRouter.Tray.exe 复制到桌面/下载等普通文件夹，或用安装包安装后再运行——不要直接在受限目录（如工作区/沙箱目录）里启动；\n" +
                        "2) 重启资源管理器（任务管理器 → Windows 资源管理器 → 重新启动）后再次运行。",
                        "AudioRouter", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                catch { }
                return;
            }
            TrayLog.Write($"tray: AddIcon retry {_iconAddRetries}");
            AddIcon();
            if (_iconAdded) StopIconRetry();
        };
        _iconRetryTimer.Start();
    }

    private void StopIconRetry()
    {
        try { _iconRetryTimer?.Stop(); _iconRetryTimer?.Dispose(); } catch { }
        _iconRetryTimer = null;
    }

    private void RemoveIcon()
    {
        if (!_iconAdded) return;
        var data = new NativeMethods.NOTIFYICONDATAW
        {
            cbSize = Marshal.SizeOf<NativeMethods.NOTIFYICONDATAW>(),
            hWnd = _trayHost.Handle,
            uID = TrayId,
            szTip = "",
            szInfo = "",
            szInfoTitle = "",
        };
        NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_DELETE, ref data);
        _iconAdded = false;
    }

    private Rectangle? GetIconRect()
    {
        var id = new NativeMethods.NOTIFYICONIDENTIFIER
        {
            cbSize = Marshal.SizeOf<NativeMethods.NOTIFYICONIDENTIFIER>(),
            hWnd = _trayHost.Handle,
            uID = TrayId,
        };
        int hr = NativeMethods.Shell_NotifyIconGetRect(ref id, out var r);
        if (hr == 0 && r.Right > r.Left && r.Bottom > r.Top)
            return new Rectangle(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        return null;
    }

    /// <summary>托盘图标左键：切换面板显示/隐藏（不退出后台）。打开时始终使用固定的窗口位置（不再按图标位置/通知区域分别定位）。</summary>
    private void ToggleFlyout()
    {
        if (_flyout.Visible)
        {
            _flyout.Hide();
            return;
        }
        ShowFlyout();
    }

    /// <summary>任务栏挂件左键：点一下打开、再点一下关闭（只隐藏面板，进程继续驻留后台）。</summary>
    private void ToggleFlyoutFromStrip()
    {
        if (_flyout.Visible)
        {
            _flyout.Hide();
            TrayLog.Write("strip: click -> hide flyout (app stays running)");
            return;
        }
        ShowFlyout();
        TrayLog.Write("strip: click -> show flyout");
    }

    private Rectangle? GetFlyoutAnchor()
    {
        // Win11 把托盘图标收进溢出区时 Shell_NotifyIconGetRect 会失败（hr=E_FAIL）：不能退回鼠标位置，
        // 统一锚定到任务栏通知区域（TrayNotifyWnd）→ 窗口贴着右下角、在任务栏上方弹出。
        try
        {
            if (TaskbarStrip.TryGetDock(out _, out var taskbar, out var tray, out _))
                return tray.Width > 0 && tray.Height > 0 ? tray : taskbar;
        }
        catch { }
        return null;
    }

    private void ShowFlyout()
    {
        // 打开主窗口（应用页）时收起悬停卡片（避免和卡片重叠）
        try { _hoverShowTimer.Stop(); _hoverHideTimer.Stop(); _hoverCard.Hide(); } catch { }
        _flyout.ShowAtTray(GetFlyoutAnchor(), 0);
    }

    /// <summary>托盘图标矩形是否可信（位于任务栏右端 / 其上方溢出弹窗区域）；隐藏/溢出时 Shell 可能给出无效或屏幕中间的矩形。</summary>
    private static bool LooksLikeTrayAnchor(Rectangle r)
    {
        try
        {
            if (r.Width <= 0 || r.Height <= 0) return false;
            if (!TaskbarStrip.TryGetDock(out _, out var taskbar, out _, out _)) return false;
            if (!Screen.FromRectangle(r).Bounds.Contains(r)) return false;
            int rightStart = taskbar.Left + (int)(taskbar.Width * 0.70);
            var zone = new Rectangle(rightStart, taskbar.Top - taskbar.Height * 8, taskbar.Right - rightStart, taskbar.Height * 9);
            return zone.Contains(r);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>点了主窗口右上角 ×：只是隐藏窗口（进程继续在后台运行；v0.8.1 起无托盘图标，不再用托盘气泡提示）。</summary>
    private void OnFlyoutCloseRequested()
    {
        TrayLog.Write("Flyout closed by user (hidden, app still running)");
    }

    /// <summary>另一个 AudioRouter.Tray.exe 启动后发出的“显示面板”信号（线程池线程回调）。</summary>
    private void OnShowSignal(object? state, bool timedOut)
    {
        if (timedOut || _exiting) return;
        try
        {
            if (_trayHost.IsHandleCreated)
                _trayHost.BeginInvoke(new Action(() => { if (!_exiting) ShowFlyout(); }));
        }
        catch { }
    }

    private void StopShowSignal()
    {
        _exiting = true;
        try { _showWait?.Unregister(null); } catch { }
        try { _showEvent.Dispose(); } catch { }
    }

    private void ShowTrayMenu()
    {
        try
        {
            var autoCheck = SettingsStore.Load().AutoCheckUpdates;
            _autoUpdateItem.Text = (autoCheck ? "✓ " : "    ") + "自动检查更新";
            _stripItem.Text = (SettingsStore.Load().ShowTaskbarWidget ? "✓ " : "    ") + "任务栏挂件";
            var autoStart = Autostart.IsEnabled();
            _autostartItem.Text = (autoStart ? "✓ " : "    ") + "开机自启（当前用户）";
        }
        catch { }
        try { MenuStyle.Apply(_menu, Theme.Resolve()); } catch { }
        _menu.Show(Cursor.Position);
    }

    private void ToggleAutostart()
    {
        try
        {
            bool target = !Autostart.IsEnabled();
            string? exe = Environment.ProcessPath;
            Autostart.SetEnabled(target, exe);
            TrayLog.Write($"Autostart toggled target={target} now={Autostart.IsEnabled()} exe={exe}");
        }
        catch (Exception ex)
        {
            MessageBox.Show("设置开机自启失败：" + ex.Message, "AudioRouter", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void ScheduleFirstRunHint()
    {
        try
        {
            if (SettingsStore.Load().HintShown) return;
            var timer = new System.Windows.Forms.Timer { Interval = 1800 };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                timer.Dispose();
                bool ok = ShowBalloon("AudioRouter 已启动",
                    "没看到图标？点任务栏右下角 ^，在「其他系统托盘图标」里把 AudioRouter 拖到任务栏；或到 设置 → 个性化 → 任务栏 → 其他系统托盘图标 打开。");
                TrayLog.Write($"FirstRunHint sent ok={ok}");
                try
                {
                    var s = SettingsStore.Load();
                    s.HintShown = true;
                    SettingsStore.Save(s);
                }
                catch { }
            };
            timer.Start();
        }
        catch { }
    }

    private bool ShowBalloon(string title, string text)
    {
        try
        {
            var data = new NativeMethods.NOTIFYICONDATAW
            {
                cbSize = Marshal.SizeOf<NativeMethods.NOTIFYICONDATAW>(),
                hWnd = _trayHost.Handle,
                uID = TrayId,
                uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP | NativeMethods.NIF_INFO,
                uCallbackMessage = NativeMethods.CallbackMessage,
                hIcon = _icon.Handle,
                szTip = "AudioRouter — 按应用分配音频输出",
                szInfo = text,
                szInfoTitle = title,
                dwInfoFlags = 0x1, // NIIF_INFO
            };
            return NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_MODIFY, ref data);
        }
        catch
        {
            return false;
        }
    }

    private void ShowTrayGuide()
    {
        var r = MessageBox.Show(
            "Windows 11 默认会把新托盘图标放进「其他系统托盘图标」。\n\n" +
            "1. 点击任务栏右下角的 ^（显示隐藏的图标）\n" +
            "2. 找到 AudioRouter 图标，把它拖到任务栏上即可常驻\n\n" +
            "也可以到 设置 → 个性化 → 任务栏 → 其他系统托盘图标 里打开。\n\n" +
            "现在打开任务栏设置吗？",
            "如何显示任务栏图标", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
        if (r == DialogResult.Yes)
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:taskbar") { UseShellExecute = true }); } catch { }
        }
    }

    private static void OpenDataDir()
    {
        try
        {
            Directory.CreateDirectory(RulesStore.DataDir);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + RulesStore.DataDir + "\"") { UseShellExecute = true });
        }
        catch { }
    }

    private void ShowAbout()
    {
        string autostart = Autostart.IsEnabled() ? "已启用" : "未启用";
        string autoUpdate = SettingsStore.Load().AutoCheckUpdates ? "已启用（每 24 小时检查一次）" : "未启用";
        string text =
            $"AudioRouter {_currentVersion}\n" +
            "按应用分配 Windows 音频输出端点（常驻托盘 + 浮窗）\n\n" +
            $"数据目录：{RulesStore.DataDir}\n" +
            $"引擎：{(_host.IsOwner ? "本进程内嵌（常驻协调）" : "外部 daemon（本进程仅 UI）")}\n" +
            $"开机自启：{autostart}\n" +
            $"自动更新检查：{autoUpdate}\n\n" +
            "状态说明：\n" +
            "  生效中 = 正在播放的音频流就在目标端点\n" +
            "  已固定 = 已固定到目标端点，当前没有正在播放的流；下次发声直接生效，无需重启\n" +
            "  待生效 = 当前仍有正在播放的音频流在其它端点；重开音频或重启应用后会切到目标端点\n" +
            "  高权限 = 以管理员运行的应用无法分配\n" +
            "  端点缺失 = 目标设备当前不可用，插回后自动恢复\n\n" +
            $"GitHub：https://github.com/AdaJyao/AudioRouter";
        MessageBox.Show(text, "关于 AudioRouter", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    private void ExitApp()
    {
        _flyout.Hide();
        StopHoverUi();
        try { _stripTimer.Stop(); _strip.Dispose(); } catch { }
        RemoveIcon();
        _host.Dispose();
        StopShowSignal();
        try { _engineMutex.Dispose(); } catch { }
        try { _singleMutex.Dispose(); } catch { }
        Application.Exit();
    }
}
