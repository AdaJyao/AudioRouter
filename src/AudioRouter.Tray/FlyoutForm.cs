using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using AudioRouter.Core;

namespace AudioRouter.Tray;

/// <summary>托盘浮窗：无边框置顶、圆角（Win11 DWM），失焦自动隐藏；明/暗主题跟随系统（AppsUseLightTheme），支持 WM_SETTINGCHANGE 实时切换。</summary>
internal sealed class FlyoutForm : Form
{
    private const int WidthLogical = 420;
    private const int HeaderLogical = 64;
    private const int MaxListLogical = 600;
    private const int MinListLogical = 64;

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, EntryPoint = "SetWindowTheme", ExactSpelling = true)]
    private static extern int SetWindowTheme(IntPtr hWnd, string? pszSubAppName, string? pszSubIdList);

    [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly EngineHost _host;
    private Theme _theme = Theme.Resolve();
    private float _s = 1f;
    private bool _initialized;
    private Panel _scrollHost = null!;
    private Panel _divider = null!;
    private AppListPanel _list = null!;
    private Label _title = null!;
    private Label _subtitle = null!;
    private Button _close = null!;
    private Button _settings = null!;
    private System.Windows.Forms.Timer _timer = null!;
    private ContextMenuStrip _deviceMenu = null!;
    private Rectangle? _iconRect;
    private bool _menuOpen;
    private bool _justClicked;
    private DateTime _lastDeactivate = DateTime.MinValue;
    private bool _appClosing;

    public bool WasRecentlyDeactivated => (DateTime.UtcNow - _lastDeactivate).TotalMilliseconds < 300;

    /// <summary>用户点了面板右上角的 ×（只隐藏面板，程序继续驻留托盘）。</summary>
    public event Action? CloseRequested;

    /// <summary>点了标题栏的齿轮：打开设置窗口。</summary>
    public event Action? SettingsRequested;

    public FlyoutForm(EngineHost host, Icon icon)
    {
        _host = host;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = _theme.Bg;
        ForeColor = _theme.Text;
        Text = "AudioRouter";
        Icon = icon;
        KeyPreview = true;
        DoubleBuffered = true;
        Padding = Padding.Empty;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x80;       // WS_EX_TOOLWINDOW
            cp.ClassStyle |= 0x20000; // CS_DROPSHADOW
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int pref = 2; // DWMWCP_ROUND
            DwmSetWindowAttribute(Handle, 33, ref pref, sizeof(int));
        }
        catch { }
        EnsureInitialized();
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg == 0x001A && _initialized) // WM_SETTINGCHANGE：系统主题可能变了
        {
            var preferred = Theme.Resolve();
            if (preferred.IsDark != _theme.IsDark)
            {
                ApplyTheme();
                UiLog($"Theme changed dark={preferred.IsDark}");
                if (Visible)
                {
                    _host.Signal();
                    RefreshFromHost();
                }
            }
        }
    }

    private static void UiLog(string message) => TrayLog.Write(message);

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        UiLog($"VisibleChanged visible={Visible} menuOpen={_menuOpen}");
        if (!_initialized) return;
        if (Visible)
        {
            _host.Signal();
            _timer.Start();
            RefreshFromHost();
            ApplyNativeTheme();
        }
        else
        {
            _timer.Stop();
        }
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        UiLog($"Deactivate menuOpen={_menuOpen} appClosing={_appClosing}");
        // 面板像普通窗口一样：点到别处不自动隐藏（只记录时间用于托盘图标切换判断）。
        // 关闭方式：右上角 ×、Esc、再次点托盘图标/再次启动 exe（用 x 会隐藏并提示仍在后台运行）。
        _lastDeactivate = DateTime.UtcNow;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            Hide();
            e.Handled = true;
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_appClosing && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            _lastDeactivate = DateTime.UtcNow;
            Hide();
            return;
        }
        base.OnFormClosing(e);
    }

    public void CloseForApp()
    {
        _appClosing = true;
        Close();
    }

    private void EnsureInitialized()
    {
        if (_initialized) return;
        _initialized = true;
        _s = DeviceDpi / 96f;
        var t = _theme;
        UiLog($"Theme init dark={t.IsDark}");
        int width = (int)Math.Round(WidthLogical * _s);
        int listWidth = width - SystemInformation.VerticalScrollBarWidth;

        _scrollHost = new Panel
        {
            AutoScroll = true, BackColor = t.Bg, TabStop = false, Location = new Point(0, 0), Size = new Size(width, 100),
        };
        Controls.Add(_scrollHost);

        _divider = new Panel { BackColor = t.Divider, TabStop = false };
        Controls.Add(_divider);

        _title = new Label
        {
            Text = "AudioRouter", AutoSize = true, ForeColor = t.Text, BackColor = t.Bg,
            Font = new Font("Microsoft YaHei UI", 11.5f, FontStyle.Bold),
        };
        _subtitle = new Label
        {
            Text = "按应用分配音频输出端点", AutoSize = true, ForeColor = t.TextSecondary, BackColor = t.Bg,
            Font = new Font("Microsoft YaHei UI", 8.5f),
        };
        _close = new Button
        {
            Text = "×", FlatStyle = FlatStyle.Flat, TabStop = false, ForeColor = t.TextSecondary,
            BackColor = t.Bg, Font = new Font("Microsoft YaHei UI", 12.5f), Cursor = Cursors.Hand,
        };
        _close.FlatAppearance.BorderSize = 0;
        _close.FlatAppearance.MouseOverBackColor = t.ButtonHover;
        _close.FlatAppearance.MouseDownBackColor = t.Button;
        _close.Click += (_, _) => { Hide(); CloseRequested?.Invoke(); };
        _settings = new Button
        {
            Text = "⚙", FlatStyle = FlatStyle.Flat, TabStop = false, ForeColor = t.TextSecondary,
            BackColor = t.Bg, Font = new Font("Segoe UI Symbol", 12.5f), Cursor = Cursors.Hand,
        };
        _settings.FlatAppearance.BorderSize = 0;
        _settings.FlatAppearance.MouseOverBackColor = t.ButtonHover;
        _settings.FlatAppearance.MouseDownBackColor = t.Button;
        _settings.Click += (_, _) => SettingsRequested?.Invoke();
        Controls.Add(_title);
        Controls.Add(_subtitle);
        Controls.Add(_settings);
        Controls.Add(_close);

        _list = new AppListPanel(_s, t) { Location = new Point(0, 0), Size = new Size(listWidth, 80) };
        _list.DeviceClicked += OnDeviceClicked;
        _list.MuteClicked += OnMuteClicked;
        _list.ClearClicked += OnClearClicked;
        _list.VolumeChanging += OnVolumeChanging;
        _scrollHost.Controls.Add(_list);

        _timer = new System.Windows.Forms.Timer { Interval = 350 };
        _timer.Tick += (_, _) =>
        {
            if (Visible && !_menuOpen && !_list.IsDragging)
            {
                _host.Signal(); // 浮窗可见时主动刷新快照（峰值条等）
                RefreshFromHost();
            }
        };

        _deviceMenu = MenuStyle.Create(t);
        _deviceMenu.Opened += (_, _) => _menuOpen = true;
        _deviceMenu.Closed += (_, _) =>
        {
            // ToolStripDropDown 有时先触发 Closed 再派发菜单项 Click，这里延迟 150ms 再判定：
            // 点了菜单项 → 保持面板并刷新；点在面板外 → 视为点外部关闭面板；否则只刷新。
            _menuOpen = false;
            var settle = new System.Windows.Forms.Timer { Interval = 150 };
            settle.Tick += (_, _) =>
            {
                settle.Stop();
                settle.Dispose();
                if (_justClicked)
                {
                    UiLog("DeviceMenu settle: item click handled");
                    _justClicked = false;
                    if (Visible) RefreshFromHost();
                    return;
                }
                if (!Visible) return;
                // 点到面板外导致端点下拉菜单收起时：只收起菜单，不隐藏面板（面板只在 × / Esc 时隐藏）
                RefreshFromHost();
            };
            settle.Start();
        };
    }

    private void ApplyTheme()
    {
        var t = Theme.Resolve();
        _theme = t;
        BackColor = t.Bg;
        ForeColor = t.Text;
        if (!_initialized) return;
        _title.ForeColor = t.Text;
        _title.BackColor = t.Bg;
        _subtitle.ForeColor = t.TextSecondary;
        _subtitle.BackColor = t.Bg;
        _close.ForeColor = t.TextSecondary;
        _close.BackColor = t.Bg;
        _close.FlatAppearance.MouseOverBackColor = t.ButtonHover;
        _close.FlatAppearance.MouseDownBackColor = t.Button;
        _settings.ForeColor = t.TextSecondary;
        _settings.BackColor = t.Bg;
        _settings.FlatAppearance.MouseOverBackColor = t.ButtonHover;
        _settings.FlatAppearance.MouseDownBackColor = t.Button;
        _divider.BackColor = t.Divider;
        _scrollHost.BackColor = t.Bg;
        _list.ApplyTheme(t);
        MenuStyle.Apply(_deviceMenu, t);
        Invalidate(true);
    }

    private void ApplyNativeTheme()
    {
        try
        {
            if (_scrollHost.IsHandleCreated) SetWindowTheme(_scrollHost.Handle, _theme.IsDark ? "DarkMode_Explorer" : "Explorer", null);
        }
        catch { }
    }

    /// <summary>设置窗口修改了主题/挂件选项后调用：立即重新应用主题并刷新（v0.7.0）。</summary>
    public void RefreshThemeFromSettings()
    {
        try
        {
            var preferred = Theme.Resolve();
            if (preferred.IsDark != _theme.IsDark)
            {
                ApplyTheme();
                _host.Signal();
                if (Visible) RefreshFromHost();
            }
            else
            {
                ApplyNativeTheme();
            }
        }
        catch { }
    }

    public void ShowAtTray(Rectangle? iconRect)
    {
        _ = Handle;
        EnsureInitialized();
        _iconRect = iconRect;
        if (Theme.Resolve().IsDark != _theme.IsDark) ApplyTheme();
        RefreshFromHost();
        _scrollHost.AutoScrollPosition = new Point(0, 0);
        PositionNearTray();
        Show();
        Activate();
        _list.Focus();
        ApplyNativeTheme();
    }

    private void RefreshFromHost()
    {
        var report = _host.GetReport();
        int width = (int)Math.Round(WidthLogical * _s);
        int sb = SystemInformation.VerticalScrollBarWidth;
        int maxList = (int)Math.Round(MaxListLogical * _s);

        if (report == null)
        {
            _list.Width = width - sb;
            _list.SetEmptyText("等待后台引擎状态…");
            _list.SetRows(new List<AppRow>());
            ApplyLayout();
            return;
        }

        var rows = new List<AppRow>();
        foreach (var app in report.Apps)
        {
            var row = new AppRow
            {
                Key = app.Key,
                RuleKey = app.RuleKey,
                Name = app.Name,
                ExePath = app.ExePath,
                HasRule = app.HasRule,
                State = app.State,
                Detail = app.Detail,
                TargetEndpointName = app.TargetEndpointName,
                ResolvedEndpointId = app.TargetResolvedEndpointId,
                SessionCount = app.Sessions.Count,
            };
            var s = app.Sessions.FirstOrDefault(x => x.SessionState == "Active") ?? app.Sessions.FirstOrDefault();
            row.Session = s;
            if (s != null)
            {
                row.Volume = s.Volume;
                row.Mute = s.Mute;
                row.Peak = s.Peak;
            }
            rows.Add(row);
        }
        _list.SetEmptyText("当前没有应用音频会话");

        // 先按“需要滚动条”的宽度测量；不超出最大高度时改用全宽（避免没有滚动条时右侧多留一条空白）
        _list.Width = width - sb;
        _list.SetRows(rows);
        if (_list.TotalHeight <= maxList)
        {
            _list.Width = width;
            _list.Remeasure();
        }
        ApplyLayout();
    }

    private void ApplyLayout()
    {
        int width = (int)Math.Round(WidthLogical * _s);
        int headerH = (int)Math.Round(HeaderLogical * _s);
        int maxList = (int)Math.Round(MaxListLogical * _s);
        int minList = (int)Math.Round(MinListLogical * _s);
        int content = _list.TotalHeight;
        int listH = Math.Max(minList, Math.Min(content, maxList));
        int formH = headerH + listH;

        if (ClientSize.Width != width || ClientSize.Height != formH) ClientSize = new Size(width, formH);
        _scrollHost.Bounds = new Rectangle(0, headerH, width, listH);
        _list.Height = Math.Max(content, listH);
        _divider.Bounds = new Rectangle(0, headerH - 1, width, 1);
        _title.Location = new Point((int)Math.Round(16 * _s), (int)Math.Round(11 * _s));
        _subtitle.Location = new Point((int)Math.Round(16 * _s), (int)Math.Round(37 * _s));
        int cs = (int)Math.Round(30 * _s);
        _close.Size = new Size(cs, cs);
        _close.Location = new Point(width - cs - (int)Math.Round(10 * _s), (int)Math.Round(15 * _s));
        _settings.Size = new Size(cs, cs);
        _settings.Location = new Point(width - cs * 2 - (int)Math.Round(14 * _s), (int)Math.Round(15 * _s));
    }

    private void PositionNearTray()
    {
        int width = Width;
        int formH = Height;
        Rectangle anchor;
        Screen screen;
        if (_iconRect is Rectangle r && r.Width > 0 && r.Height > 0)
        {
            anchor = r;
            screen = Screen.FromRectangle(r);
        }
        else
        {
            // 没有可用的托盘图标矩形（如 Win11 把图标收进溢出区，Shell_NotifyIconGetRect 会失败）：
            // 不要退回“鼠标位置”（双击 exe 时鼠标在资源管理器里，面板会跑到屏幕中间），而是贴工作区右下角。
            screen = Screen.PrimaryScreen ?? Screen.FromPoint(Cursor.Position);
            anchor = screen.WorkingArea;
        }
        var wa = screen.WorkingArea;
        int x = anchor.Right - width + (int)Math.Round(28 * _s);
        int above = anchor.Top - formH - (int)Math.Round(8 * _s);
        int below = anchor.Bottom + (int)Math.Round(8 * _s);
        int y;
        if (above >= wa.Top + 4) y = above;
        else if (below + formH <= wa.Bottom - 4) y = below;
        else y = wa.Bottom - formH - 4;

        x = Math.Clamp(x, wa.Left + 4, Math.Max(wa.Left + 4, wa.Right - width - 4));
        y = Math.Clamp(y, wa.Top + 4, Math.Max(wa.Top + 4, wa.Bottom - formH - 4));
        Location = new Point(x, y);
    }

    private void OnDeviceClicked(AppRow row)
    {
        UiLog($"DeviceClicked key={row.Key} hasRule={row.HasRule}");
        var report = _host.GetReport();
        var t = _theme;
        _deviceMenu.Items.Clear();
        if (row.HasRule)
        {
            var follow = MenuStyle.Item("跟随系统默认（清除固定）", t);
            follow.Click += (_, _) => { _justClicked = true; DoUnassign(row); };
            _deviceMenu.Items.Add(follow);
            _deviceMenu.Items.Add(new ToolStripSeparator());
        }

        var endpoints = report?.Endpoints ?? new List<EndpointStatus>();
        if (endpoints.Count == 0)
        {
            _deviceMenu.Items.Add(MenuStyle.Item("（没有活跃的音频输出端点）", t, false));
        }
        foreach (var ep in endpoints)
        {
            bool current = row.HasRule && string.Equals(ep.Id, row.ResolvedEndpointId ?? "", StringComparison.OrdinalIgnoreCase);
            var item = MenuStyle.Item((current ? "● " : "      ") + ep.Name + (ep.IsDefault ? "  （系统默认）" : ""), t);
            var captured = ep;
            item.Click += (_, _) => { _justClicked = true; DoAssign(row, captured); };
            _deviceMenu.Items.Add(item);
        }

        MenuStyle.Apply(_deviceMenu, t);
        _menuOpen = true;
        var loc = _list.PointToScreen(new Point(row.R_Device.Left, row.R_Device.Bottom + (int)Math.Round(4 * _s)));
        _deviceMenu.Show(loc);
    }

    private void DoAssign(AppRow row, EndpointStatus ep)
    {
        try
        {
            RuleActions.Assign(row.Key, row.Name, ep.Id, ep.Name);
            _host.Signal();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "保存规则失败：" + ex.Message, "AudioRouter", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void DoUnassign(AppRow row)
    {
        try
        {
            RuleActions.Unassign(row.RuleKey ?? row.Key);
            _host.Signal();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "清除规则失败：" + ex.Message, "AudioRouter", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OnClearClicked(AppRow row)
    {
        UiLog($"ClearClicked key={row.Key} hasRule={row.HasRule}");
        if (row.HasRule) DoUnassign(row);
    }

    private void OnMuteClicked(AppRow row)
    {
        if (row.Session == null) return;
        bool newMute = !row.Mute;
        UiLog($"MuteClicked pid={row.Session.Pid} from={row.Mute} to={newMute}");
        row.Mute = newMute;
        if (!CoreAudio.SetSessionMute(row.Session.InstanceId, newMute))
        {
            row.Mute = !newMute;
        }
        _list.Invalidate();
        _host.Signal();
    }

    private void OnVolumeChanging(AppRow row, float value)
    {
        if (row.Session == null) return;
        CoreAudio.SetSessionVolume(row.Session.InstanceId, value);
    }
}
