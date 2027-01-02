using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using AudioRouter.Core;

namespace AudioRouter.Tray;

/// <summary>
/// BatteryHub 风格的仪表盘主窗口（参考 ferloom/Wireless-Device-Battery-Monitor 的 dashboard 布局）：
/// 左侧导航（应用 / 设置）+ 顶部汇总卡片 + 总电平曲线卡 + 应用列表；设置作为同一窗口内的页面（不再弹独立对话框）。
/// 无边框置顶、圆角（Win11 DWM），明/暗主题跟随设置（themeMode）或系统，支持 WM_SETTINGCHANGE 实时切换。
/// </summary>
internal sealed class FlyoutForm : Form
{
    // ---------- 逻辑尺寸（96dpi 基准） ----------
    private const float WinW = 900, WinH = 640;
    private const float SidebarW = 196;
    private const float ListsTopLogical = 294;
    private const float CardRadius = 14;

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode, EntryPoint = "SetWindowTheme", ExactSpelling = true)]
    private static extern int SetWindowTheme(IntPtr hWnd, string? pszSubAppName, string? pszSubIdList);

    [DllImport("dwmapi.dll", EntryPoint = "DwmSetWindowAttribute", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private readonly EngineHost _host;
    private readonly Icon _icon;
    private readonly string _version = typeof(FlyoutForm).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    private Theme _theme = Theme.Resolve();
    private float _s = 1f;
    private bool _initialized;
    private Panel _scrollHost = null!;
    private AppListPanel _list = null!;
    private System.Windows.Forms.Timer _timer = null!;
    private ContextMenuStrip _deviceMenu = null!;
    private bool _menuOpen;
    private bool _justClicked;
    private DateTime _lastDeactivate = DateTime.MinValue;
    private bool _appClosing;

    // 拖动窗口 & 记住位置（v0.7.2）
    private bool _winDrag;
    private Point _winDragCursor;
    private Point _winDragLoc;

    // 页面与命中区（逻辑坐标）
    private int _page; // 0 = 应用，1 = 设置
    private readonly List<(RectangleF R, Action Act)> _hits = new();
    private RectangleF? _hoverHit;

    // 汇总数据 / 电平历史（每次可见刷新 350ms 采样一次，60 个 ≈ 最近 20 秒）
    private int _epCount, _activeAppCount, _ruleCount;
    private string _defaultName = "—";
    private readonly List<float> _levelHistory = new();

    public bool WasRecentlyDeactivated => (DateTime.UtcNow - _lastDeactivate).TotalMilliseconds < 300;

    /// <summary>点了窗口右上角 ×（只隐藏，程序继续驻留托盘）。</summary>
    public event Action? CloseRequested;

    /// <summary>设置页改动（挂件选项等）后通知宿主刷新。</summary>
    public event Action? SettingsChanged;

    /// <summary>设置页点了「重置挂件位置」。</summary>
    public event Action? ResetWidgetPositionRequested;

    /// <summary>设置页点了「检查更新…」。</summary>
    public event Action? CheckUpdatesRequested;

    public FlyoutForm(EngineHost host, Icon icon)
    {
        _host = host;
        _icon = icon;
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
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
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
        UiLog($"VisibleChanged visible={Visible} menuOpen={_menuOpen} page={_page}");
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
        // 像普通窗口一样：点到别处不自动隐藏；关闭由 × / Esc / 再次切换控制
        _lastDeactivate = DateTime.UtcNow;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            if (_page == 1) { SetPage(0); }
            else { Hide(); }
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

    // ============================================================
    // 初始化
    // ============================================================
    private void EnsureInitialized()
    {
        if (_initialized) return;
        _initialized = true;
        _s = DeviceDpi / 96f;
        UiLog($"Theme init dark={_theme.IsDark} scale={_s:F2}");

        // 固定逻辑尺寸窗口（适配工作区，避免超出屏幕）
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        var s = _s;
        int wpx = Math.Min((int)Math.Round(WinW * s), Math.Max((int)Math.Round(640 * s), wa.Width - (int)Math.Round(24 * s)));
        int hpx = Math.Min((int)Math.Round(WinH * s), Math.Max((int)Math.Round(460 * s), wa.Height - (int)Math.Round(24 * s)));
        ClientSize = new Size(wpx, hpx);

        _scrollHost = new Panel
        {
            AutoScroll = true, BackColor = _theme.Bg, TabStop = false, Location = new Point(0, 0), Size = new Size(100, 100),
        };
        Controls.Add(_scrollHost);

        _list = new AppListPanel(_s, _theme) { Location = new Point(0, 0), Size = new Size(100, 80) };
        _list.DeviceClicked += OnDeviceClicked;
        _list.MuteClicked += OnMuteClicked;
        _list.ClearClicked += OnClearClicked;
        _list.VolumeChanging += OnVolumeChanging;
        _scrollHost.Controls.Add(_list);

        _timer = new System.Windows.Forms.Timer { Interval = 350 };
        _timer.Tick += (_, _) =>
        {
            if (!Visible || _menuOpen || _list.IsDragging) return;
            if (_page == 0)
            {
                _host.Signal(); // 窗口可见时主动刷新快照（峰值条等）
                RefreshFromHost();
            }
            else
            {
                Invalidate();
            }
        };

        _deviceMenu = MenuStyle.Create(_theme);
        _deviceMenu.Opened += (_, _) => _menuOpen = true;
        _deviceMenu.Closed += (_, _) =>
        {
            _menuOpen = false;
            var settle = new System.Windows.Forms.Timer { Interval = 150 };
            settle.Tick += (_, _) =>
            {
                settle.Stop();
                settle.Dispose();
                if (_justClicked) { _justClicked = false; if (Visible) RefreshFromHost(); return; }
                if (!Visible) return;
                // 只收起菜单，不隐藏面板
                RefreshFromHost();
            };
            settle.Start();
        };

        ApplyLayout();
    }

    // ============================================================
    // 主题 / 显示
    // ============================================================
    private void ApplyTheme()
    {
        var t = Theme.Resolve();
        _theme = t;
        BackColor = t.Bg;
        ForeColor = t.Text;
        if (!_initialized) return;
        _scrollHost.BackColor = t.Bg;
        _list.ApplyTheme(t);
        MenuStyle.Apply(_deviceMenu, t);
        ApplyNativeTheme();
        Invalidate(true);
    }

    private void ApplyNativeTheme()
    {
        try
        {
            if (!_scrollHost.IsHandleCreated) return;
            try
            {
                int dark = _theme.IsDark ? 1 : 0;
                DwmSetWindowAttribute(_scrollHost.Handle, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
            }
            catch { }
            SetWindowTheme(_scrollHost.Handle, _theme.IsDark ? "DarkMode_Explorer" : "Explorer", null);
        }
        catch { }
    }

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
            else ApplyNativeTheme();
        }
        catch { }
    }

    /// <summary>显示主窗口；page：0 = 应用，1 = 设置，-1 = 保持当前页。</summary>
    public void ShowAtTray(Rectangle? iconRect, int page = -1)
    {
        _ = Handle;
        EnsureInitialized();
        if (page >= 0) _page = page == 1 ? 1 : 0;
        _scrollHost.Visible = _page == 0;
        if (Theme.Resolve().IsDark != _theme.IsDark) ApplyTheme();
        RefreshFromHost();
        if (_page == 0) _scrollHost.AutoScrollPosition = new Point(0, 0);
        PositionWindow(iconRect); // 有保存的位置就用保存的（固定不变）；首次才按通知区域定位并保存
        Show();
        Activate();
        if (_page == 0) _list.Focus();
        ApplyNativeTheme();
        Invalidate(true);
    }

    private void SetPage(int page)
    {
        _page = page == 1 ? 1 : 0;
        _scrollHost.Visible = _page == 0;
        _hoverHit = null;
        if (_page == 0) RefreshFromHost(); else Invalidate(true);
        UiLog($"page -> {_page}");
    }

    // ============================================================
    // 数据刷新
    // ============================================================
    private void RefreshFromHost()
    {
        var report = _host.GetReport();
        if (report == null)
        {
            _epCount = _activeAppCount = _ruleCount = 0;
            _defaultName = "—";
            if (_page == 0)
            {
                _list.SetEmptyText("等待后台引擎状态…");
                _list.SetRows(new List<AppRow>());
            }
            ApplyLayout();
            Invalidate();
            return;
        }

        _epCount = report.Endpoints.Count;
        _defaultName = report.Endpoints.FirstOrDefault(e => e.IsDefault)?.Name ?? "—";
        int activeApps = 0, rules = 0;
        float maxPeak = 0f;
        var rows = new List<AppRow>();
        foreach (var app in report.Apps)
        {
            if (app.HasRule) rules++;
            bool anyActive = false;
            var row = new AppRow
            {
                Key = app.Key, RuleKey = app.RuleKey, Name = app.Name, ExePath = app.ExePath,
                HasRule = app.HasRule, State = app.State, Detail = app.Detail,
                TargetEndpointName = app.TargetEndpointName, ResolvedEndpointId = app.TargetResolvedEndpointId,
                SessionCount = app.Sessions.Count,
            };
            foreach (var ss in app.Sessions)
            {
                if (ss.SessionState == "Active") { anyActive = true; maxPeak = Math.Max(maxPeak, ss.Peak); }
            }
            if (anyActive) activeApps++;
            var s = app.Sessions.FirstOrDefault(x => x.SessionState == "Active") ?? app.Sessions.FirstOrDefault();
            row.Session = s;
            if (s != null) { row.Volume = s.Volume; row.Mute = s.Mute; row.Peak = s.Peak; }
            rows.Add(row);
        }
        _activeAppCount = activeApps;
        _ruleCount = rules;
        _levelHistory.Add(maxPeak);
        if (_levelHistory.Count > 60) _levelHistory.RemoveRange(0, _levelHistory.Count - 60);

        if (_page == 0)
        {
            int widthPx = (int)Math.Round(ContentW * _s);
            int sb = SystemInformation.VerticalScrollBarWidth;
            _list.SetEmptyText("当前没有应用音频会话");
            _list.Width = widthPx - sb;
            _list.SetRows(rows);
            if (_list.TotalHeight <= (ClientSize.Height - (int)((ListsTopLogical + 20) * _s)))
            {
                _list.Width = widthPx;
                _list.Remeasure();
            }
        }
        ApplyLayout();
        Invalidate();
    }

    private float LogicalW => ClientSize.Width / _s;
    private float LogicalH => ClientSize.Height / _s;
    private float ContentX => SidebarW + 24;
    private float ContentW => LogicalW - ContentX - 24;

    private void ApplyLayout()
    {
        if (!_initialized) return;
        float s = _s;
        int listTop = (int)Math.Round(ListsTopLogical * s);
        int listH = Math.Max((int)Math.Round(60 * s), ClientSize.Height - listTop - (int)Math.Round(20 * s));
        int wPx = (int)Math.Round(ContentW * s);
        var bounds = new Rectangle((int)Math.Round(ContentX * s), listTop, wPx, listH);
        if (_scrollHost.Bounds != bounds) _scrollHost.Bounds = bounds;
        if (_list != null && _list.Height < listH) _list.Height = Math.Max(_list.TotalHeight, listH);
    }

    /// <summary>显示前定位：已保存过位置 → 使用保存的位置（每次打开都固定不变）；首次 → 按通知区域锚点定位并保存。</summary>
    private void PositionWindow(Rectangle? anchor)
    {
        var s = SettingsStore.Load();
        if (s.MainWindowX is int sx && s.MainWindowY is int sy)
        {
            var screen = Screen.FromPoint(new Point(sx + Width / 2, sy + Height / 2));
            var wa = screen.WorkingArea;
            int x = Math.Clamp(sx, wa.Left, Math.Max(wa.Left, wa.Right - 120));
            int y = Math.Clamp(sy, wa.Top, Math.Max(wa.Top, wa.Bottom - 80));
            Location = new Point(x, y);
            return;
        }
        PositionNearTray(anchor);
        SaveWindowPosition();
    }

    private void PositionNearTray(Rectangle? trayAnchor)
    {
        int width = Width;
        int formH = Height;
        Screen screen;
        Rectangle anchor;
        if (trayAnchor is Rectangle r && r.Width > 0 && r.Height > 0)
        {
            anchor = r;
            screen = Screen.FromRectangle(r);
        }
        else
        {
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

    private void SaveWindowPosition()
    {
        try
        {
            var s = SettingsStore.Load();
            s.MainWindowX = Location.X;
            s.MainWindowY = Location.Y;
            SettingsStore.Save(s);
        }
        catch { }
    }

    private void ResetWindowPosition()
    {
        try
        {
            var s = SettingsStore.Load();
            s.MainWindowX = null;
            s.MainWindowY = null;
            SettingsStore.Save(s);
        }
        catch { }
        PositionNearTray(null);
        SaveWindowPosition();
        TrayLog.Write("main window position reset");
        Invalidate(true);
    }

    // ============================================================
    // 绘制辅助
    // ============================================================
    private Font F(float logicalPx, FontStyle style = FontStyle.Regular)
        => new("Microsoft YaHei UI", Math.Max(8f, MathF.Round(logicalPx * _s)), style, GraphicsUnit.Pixel);

    private static string? _iconFamily;
    /// <summary>Win11 用 Segoe Fluent Icons，缺失时回退 Segoe MDL2 Assets。</summary>
    private static string IconFamily()
    {
        if (_iconFamily != null) return _iconFamily;
        try { _iconFamily = FontFamily.Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets"; }
        catch { _iconFamily = "Segoe MDL2 Assets"; }
        return _iconFamily;
    }

    private static GraphicsPath Rounded(float x, float y, float w, float h, float r)
    {
        var p = new GraphicsPath();
        float d = Math.Min(r * 2f, Math.Min(w, h));
        if (d <= 1f) { p.AddRectangle(new RectangleF(x, y, w, h)); return p; }
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /// <summary>用 GDI TextRenderer 绘制文字（ClearType，比 GDI+ AntiAlias 锐利），坐标值为逻辑像素。</summary>
    private void Txt(Graphics g, string text, Font f, Brush b, float x, float y)
    {
        if (string.IsNullOrEmpty(text)) return;
        var color = b is SolidBrush sb ? sb.Color : Color.Black;
        TextRenderer.DrawText(g, text, f, new Point((int)Math.Round(x * _s), (int)Math.Round(y * _s)), color,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }

    /// <summary>测量文字宽度（物理像素）。</summary>
    private float MeasureW(Graphics g, string text, Font f)
        => TextRenderer.MeasureText(g, text, f, new Size(4000, 1000), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;

    private static string Ellipsis(string? s, int max)
    {
        s ??= "";
        return s.Length <= max ? s : s[..(max - 1)] + "…";
    }

    private void DrawCard(Graphics g, Theme t, float x, float y, float w, float h)
    {
        float s = _s;
        using var p = Rounded(x * s, y * s, w * s, h * s, CardRadius * s);
        using var b = new SolidBrush(t.Card);
        using var pen = new Pen(t.Border, 1f);
        g.FillPath(b, p);
        g.DrawPath(pen, p);
    }

    private void DrawCheck(Graphics g, Theme t, RectangleF box, bool on)
    {
        float s = _s;
        using var p = Rounded(box.X * s, box.Y * s, box.Width * s, box.Height * s, 5 * s);
        if (on)
        {
            using var b = new SolidBrush(t.Accent);
            g.FillPath(b, p);
            using var pen = new Pen(Color.White, 2f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(pen, new[]
            {
                new PointF((box.X + 4.4f) * s, (box.Y + 9.6f) * s),
                new PointF((box.X + 7.8f) * s, (box.Y + 12.8f) * s),
                new PointF((box.X + 13.6f) * s, (box.Y + 5.4f) * s),
            });
        }
        else
        {
            using var pen = new Pen(t.ButtonBorder, 1.5f * s);
            g.DrawPath(pen, p);
        }
    }

    private void DrawPill(Graphics g, Theme t, RectangleF r, string label, bool selected, bool filled = false)
    {
        float s = _s;
        bool hovered = _hoverHit is RectangleF hr && hr == r;
        using var p = Rounded(r.X * s, r.Y * s, r.Width * s, r.Height * s, 8 * s);
        var bg = selected ? (filled ? t.Accent : t.AccentSoft) : (hovered ? t.ButtonHover : t.Button);
        var fg = selected ? (filled ? Color.White : t.Accent) : t.TextSecondary;
        using (var b = new SolidBrush(bg)) g.FillPath(b, p);
        using (var pen = new Pen(selected ? t.Accent : t.ButtonBorder, 1f)) g.DrawPath(pen, p);
        using var f = F(9f, selected ? FontStyle.Bold : FontStyle.Regular);
        var sz = TextRenderer.MeasureText(g, label, f, new Size(1000, 1000), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(g, label, f,
            new Point((int)Math.Round(r.X * s + (r.Width * s - sz.Width) / 2f), (int)Math.Round(r.Y * s + (r.Height * s - sz.Height) / 2f)),
            fg, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
    }

    // ============================================================
    // OnPaint：侧栏 + 页面
    // ============================================================
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit; // 残余 GDI+ 文字也走 ClearType
        var t = _theme;
        float s = _s;
        float W = LogicalW, H = LogicalH;
        _hits.Clear();

        using (var bg = new SolidBrush(t.Bg)) g.FillRectangle(bg, 0, 0, ClientSize.Width, ClientSize.Height);

        DrawSidebar(g, t, W, H);

        // 右上角关闭 ×（自绘，悬停高亮）
        var closeR = new RectangleF(W - 46, 14, 30, 30);
        bool closeHover = _hoverHit is RectangleF chr && chr == closeR;
        using (var p = Rounded(closeR.X * s, closeR.Y * s, closeR.Width * s, closeR.Height * s, 8 * s))
        {
            if (closeHover) { using var hb = new SolidBrush(t.ButtonHover); g.FillPath(hb, p); }
        }
        using (var f = F(14f))
        {
            var sz = TextRenderer.MeasureText(g, "×", f, new Size(200, 200), TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            TextRenderer.DrawText(g, "×", f,
                new Point((int)Math.Round(closeR.X * s + (closeR.Width * s - sz.Width) / 2f), (int)Math.Round(closeR.Y * s + (closeR.Height * s - sz.Height) / 2f)),
                closeHover ? t.Text : t.TextSecondary, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        }
        _hits.Add((closeR, () => { Hide(); CloseRequested?.Invoke(); }));

        float cx = ContentX, cw = ContentW, top = 18;
        if (_page == 0) DrawAppsPage(g, t, cx, top, cw, H);
        else DrawSettingsPage(g, t, cx, top, cw, H);
    }

    private void DrawSidebar(Graphics g, Theme t, float W, float H)
    {
        float s = _s, sw = SidebarW;
        using (var line = new Pen(t.Divider, 1f)) g.DrawLine(line, sw * s, 16 * s, sw * s, (H - 16) * s);
        try { g.DrawIcon(_icon, new Rectangle((int)(18 * s), (int)(22 * s), (int)(26 * s), (int)(26 * s))); } catch { }
        using (var f = F(13.5f, FontStyle.Bold)) using (var b = new SolidBrush(t.Text)) Txt(g, "AudioRouter", f, b, 52, 23);
        using (var f = F(8.5f)) using (var b = new SolidBrush(t.TextMuted)) Txt(g, "按应用分配音频输出端点", f, b, 52, 43);

        DrawNav(g, t, 98, "应用", "\uE71D", 0);
        DrawNav(g, t, 140, "设置", "\uE713", 1);

        using (var f = F(8.5f)) using (var b = new SolidBrush(t.TextMuted)) Txt(g, "AudioRouter " + _version, f, b, 20, H - 46);
        using (var f = F(8f)) using (var b = new SolidBrush(t.TextMuted)) Txt(g, "github.com/AdaJyao/AudioRouter", f, b, 20, H - 30);
    }

    private void DrawNav(Graphics g, Theme t, float y, string label, string glyph, int page)
    {
        float s = _s;
        var r = new RectangleF(14, y, SidebarW - 28, 36);
        bool selected = _page == page;
        bool hovered = _hoverHit is RectangleF hr && hr == r;
        using (var p = Rounded(r.X * s, r.Y * s, r.Width * s, r.Height * s, 10 * s))
        {
            if (selected) { using var b = new SolidBrush(t.Card); g.FillPath(b, p); using var pen = new Pen(t.Border, 1f); g.DrawPath(pen, p); }
            else if (hovered) { using var b = new SolidBrush(t.CardHover); g.FillPath(b, p); }
        }
        using (var gf = new Font(IconFamily(), Math.Max(8f, MathF.Round(12.5f * s)), FontStyle.Regular, GraphicsUnit.Pixel))
        using (var gb = new SolidBrush(selected ? t.Accent : t.TextSecondary))
            TextRenderer.DrawText(g, glyph, gf, new Point((int)Math.Round((r.X + 14) * s), (int)Math.Round((r.Y + 9) * s)), gb.Color,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine);
        using (var f = F(10.5f, selected ? FontStyle.Bold : FontStyle.Regular))
        using (var b = new SolidBrush(selected ? t.Text : t.TextSecondary))
            Txt(g, label, f, b, r.X + 42, r.Y + 9);
        _hits.Add((r, () => SetPage(page)));
    }

    // ---------- 页面 0：应用（仪表盘） ----------
    private void DrawAppsPage(Graphics g, Theme t, float cx, float top, float cw, float H)
    {
        using (var f = F(17f, FontStyle.Bold)) using (var b = new SolidBrush(t.Text)) Txt(g, "我的路由", f, b, cx, top);
        using (var f = F(9f)) using (var b = new SolidBrush(t.TextSecondary)) Txt(g, "按应用分配 Windows 音频输出端点 · 卡片式仪表盘", f, b, cx, top + 30);

        float y = top + 52, gap = 12;
        float cw3 = (cw - gap * 2) / 3, ch = 84;
        DrawStatCard(g, t, cx, y, cw3, ch, "输出端点", _epCount.ToString(), "默认：" + Ellipsis(_defaultName, 15));
        DrawStatCard(g, t, cx + cw3 + gap, y, cw3, ch, "正在发声", _activeAppCount.ToString(), "活跃应用");
        DrawStatCard(g, t, cx + (cw3 + gap) * 2, y, cw3, ch, "已固定", _ruleCount.ToString(), "按应用固定输出");
        y += ch + gap;

        DrawLevelCard(g, t, cx, y, cw, 112, H);
    }

    private void DrawStatCard(Graphics g, Theme t, float x, float y, float w, float h, string label, string value, string sub)
    {
        DrawCard(g, t, x, y, w, h);
        using (var f = F(9f)) using (var b = new SolidBrush(t.TextSecondary)) Txt(g, label, f, b, x + 16, y + 12);
        using (var f = F(23f, FontStyle.Bold)) using (var b = new SolidBrush(t.Text)) Txt(g, value, f, b, x + 16, y + 28);
        using (var f = F(8.5f)) using (var b = new SolidBrush(t.TextMuted)) Txt(g, Ellipsis(sub, 20), f, b, x + 16, y + 60);
        // 右上角小圆点装饰
        using var dot = new SolidBrush(t.AccentSoft);
        g.FillEllipse(dot, (x + w - 28) * _s, (y + 14) * _s, 5 * _s, 5 * _s);
    }

    private void DrawLevelCard(Graphics g, Theme t, float x, float y, float w, float h, float H)
    {
        float s = _s;
        DrawCard(g, t, x, y, w, h);
        using (var f = F(9f)) using (var b = new SolidBrush(t.TextSecondary)) Txt(g, "总电平 · 最近 20 秒", f, b, x + 16, y + 12);
        float cur = _levelHistory.Count > 0 ? _levelHistory[^1] : 0f;
        string pctStr = Math.Clamp((int)Math.Round(cur * 100), 0, 100) + "%";
        using (var f = F(15f, FontStyle.Bold)) using (var b = new SolidBrush(t.Text))
        {
            float tw = MeasureW(g, pctStr, f);
            Txt(g, pctStr, f, b, x + w - 16 - tw / s, y + 7);
        }

        var plot = new RectangleF((x + 16) * s, (y + 36) * s, (w - 32) * s, (h - 48) * s);
        using (var grid = new Pen(Color.FromArgb(t.IsDark ? 34 : 26, t.TextSecondary), 1f))
        {
            g.DrawLine(grid, plot.Left, plot.Bottom, plot.Right, plot.Bottom);
            g.DrawLine(grid, plot.Left, plot.Top + plot.Height / 2, plot.Right, plot.Top + plot.Height / 2);
        }
        var hist = _levelHistory;
        if (hist.Count >= 2)
        {
            var pts = new List<PointF>(hist.Count);
            for (int i = 0; i < hist.Count; i++)
            {
                float px = plot.Left + plot.Width * i / 59f;
                float v = MathF.Sqrt(Math.Clamp(hist[i], 0f, 1f));
                pts.Add(new PointF(px, plot.Bottom - plot.Height * v));
            }
            using (var fill = new GraphicsPath())
            {
                fill.AddLines(pts.ToArray());
                fill.AddLine(pts[^1].X, plot.Bottom, pts[0].X, plot.Bottom);
                fill.CloseFigure();
                using var fb = new LinearGradientBrush(new PointF(0, plot.Top), new PointF(0, plot.Bottom),
                    Color.FromArgb(t.IsDark ? 90 : 70, t.Accent), Color.FromArgb(0, t.Accent));
                g.FillPath(fb, fill);
            }
            using (var line = new Pen(t.Accent, 2f * s) { LineJoin = LineJoin.Round })
                g.DrawLines(line, pts.ToArray());
            var last = pts[^1];
            using var dot = new SolidBrush(t.Accent);
            g.FillEllipse(dot, last.X - 3f * s, last.Y - 3f * s, 6f * s, 6f * s);
            using var ring = new Pen(Color.FromArgb(120, t.Accent), 1.2f * s);
            g.DrawEllipse(ring, last.X - 5f * s, last.Y - 5f * s, 10f * s, 10f * s);
        }
        else
        {
            using var f = F(9f); using var b = new SolidBrush(t.TextMuted);
            Txt(g, "等待电平采样…", f, b, x + 16, y + 60);
        }
    }

    // ---------- 页面 1：设置（同一窗口内，不单独弹窗） ----------
    private void DrawSettingsPage(Graphics g, Theme t, float cx, float top, float cw, float H)
    {
        using (var f = F(17f, FontStyle.Bold)) using (var b = new SolidBrush(t.Text)) Txt(g, "设置", f, b, cx, top);
        using (var f = F(9f)) using (var b = new SolidBrush(t.TextSecondary)) Txt(g, "外观、系统与任务栏小组件 · 改动即时生效（参考 BatteryHub 的设置页布局）", f, b, cx, top + 30);

        var s = SettingsStore.Load();
        float y = top + 52, gap = 10;

        // ---------- 外观 ----------
        float h1 = 84;
        DrawCard(g, t, cx, y, cw, h1);
        using (var f = F(11f, FontStyle.Bold)) using (var b = new SolidBrush(t.Text)) Txt(g, "外观", f, b, cx + 18, y + 10);
        using (var f = F(8.5f)) using (var b = new SolidBrush(t.TextMuted)) Txt(g, "主题作用于本窗口与卡片；任务栏小组件跟随任务栏明暗保证可读", f, b, cx + 18, y + 30);
        {
            string[] labels = { "跟随系统", "浅色", "深色" };
            float[] widths = { 92, 70, 70 };
            int sel = s.ThemeMode == "light" ? 1 : s.ThemeMode == "dark" ? 2 : 0;
            float px = cx + 18;
            for (int i = 0; i < 3; i++)
            {
                var rr = new RectangleF(px, y + 50, widths[i], 28);
                DrawPill(g, t, rr, labels[i], i == sel);
                int idx = i;
                _hits.Add((rr, () => { SaveSetting(x => x.ThemeMode = idx == 1 ? "light" : idx == 2 ? "dark" : "system"); ApplyTheme(); }));
                px += widths[i] + 8;
            }
        }
        y += h1 + gap;

        // ---------- 系统 ----------
        float h2 = 112;
        DrawCard(g, t, cx, y, cw, h2);
        using (var f = F(11f, FontStyle.Bold)) using (var b = new SolidBrush(t.Text)) Txt(g, "系统", f, b, cx + 18, y + 10);
        float ry = y + 38;
        AddCheckRow(g, t, cx + 18, ry, cw - 36, "开机自启（当前用户，静默驻留托盘）", Autostart.IsEnabled(), () =>
        {
            try { Autostart.SetEnabled(!Autostart.IsEnabled(), Environment.ProcessPath); SettingsChanged?.Invoke(); }
            catch (Exception ex) { MessageBox.Show(this, "设置开机自启失败：" + ex.Message, "AudioRouter", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            Invalidate(true);
        });
        ry += 34;
        AddCheckRow(g, t, cx + 18, ry, cw - 36, "自动检查更新（启动约 9 秒后检查，每 24 小时一次，只提醒）", s.AutoCheckUpdates,
            () => SaveSetting(x => x.AutoCheckUpdates = !s.AutoCheckUpdates));
        y += h2 + gap;

        // ---------- 任务栏小组件 ----------
        float h3 = 246;
        DrawCard(g, t, cx, y, cw, h3);
        using (var f = F(11f, FontStyle.Bold)) using (var b = new SolidBrush(t.Text)) Txt(g, "任务栏小组件", f, b, cx + 18, y + 10);
        float by = y + 36;
        AddCheckRow(g, t, cx + 18, by, cw - 36, "显示任务栏小组件（通知区域左侧，动态音频图标）", s.ShowTaskbarWidget,
            () => SaveSetting(x => x.ShowTaskbarWidget = !s.ShowTaskbarWidget));
        by += 30;
        AddCheckRow(g, t, cx + 18, by, cw - 36, "在图标旁显示端点短名（会增加小组件宽度）", s.TaskbarWidgetLabels,
            () => SaveSetting(x => x.TaskbarWidgetLabels = !s.TaskbarWidgetLabels));
        by += 30;
        AddCheckRow(g, t, cx + 18, by, cw - 36, "悬停小组件时显示详情卡片（端点、电平、来源应用、30 秒曲线）", s.TaskbarWidgetHoverCard,
            () => SaveSetting(x => x.TaskbarWidgetHoverCard = !s.TaskbarWidgetHoverCard));
        by += 34;
        using (var f = F(9f)) using (var b = new SolidBrush(t.TextSecondary)) Txt(g, "图标大小", f, b, cx + 18, by + 6);
        {
            string[] sLabels = { "小 16", "中 20", "大 24", "特大 28" };
            int[] sizes = { 16, 20, 24, 28 };
            int ssel = 1;
            for (int i = 0; i < sizes.Length; i++) if (sizes[i] == s.TaskbarWidgetSize) ssel = i;
            float px = cx + 96;
            for (int i = 0; i < sizes.Length; i++)
            {
                var rr = new RectangleF(px, by, 76, 28);
                DrawPill(g, t, rr, sLabels[i], i == ssel);
                int idx = i;
                _hits.Add((rr, () => SaveSetting(x => x.TaskbarWidgetSize = sizes[idx])));
                px += 76 + 8;
            }
        }
        by += 36;
        using (var f = F(9f)) using (var b = new SolidBrush(t.TextSecondary)) Txt(g, "悬停延迟", f, b, cx + 18, by + 6);
        {
            int[] delays = { 0, 300, 500, 1000 };
            string[] dLabels = { "立即", "300ms", "500ms", "1s" };
            int dsel = Array.IndexOf(delays, s.TaskbarWidgetHoverDelayMs);
            if (dsel < 0) dsel = 1;
            float px = cx + 96;
            for (int i = 0; i < 4; i++)
            {
                var rr = new RectangleF(px, by, 60, 28);
                DrawPill(g, t, rr, dLabels[i], i == dsel);
                int idx = i;
                _hits.Add((rr, () => SaveSetting(x => x.TaskbarWidgetHoverDelayMs = delays[idx])));
                px += 60 + 8;
            }
        }
        by += 40;
        {
            var rb = new RectangleF(cx + 18, by, 260, 30);
            DrawPill(g, t, rb, "重置小组件位置（回到通知区域左侧）", false);
            _hits.Add((rb, () => { ResetWidgetPositionRequested?.Invoke(); SettingsChanged?.Invoke(); }));
        }
        y += h3 + gap;

        // ---------- 更新与关于 ----------
        float h4 = 78;
        DrawCard(g, t, cx, y, cw, h4);
        using (var f = F(11f, FontStyle.Bold)) using (var b = new SolidBrush(t.Text)) Txt(g, "更新与关于", f, b, cx + 18, y + 10);
        using (var f = F(8.5f)) using (var b = new SolidBrush(t.TextSecondary)) Txt(g, $"AudioRouter {_version}  ·  github.com/AdaJyao/AudioRouter", f, b, cx + 18, y + 40);
        {
            var ub = new RectangleF(cx + cw - 18 - 110, y + 24, 110, 30);
            DrawPill(g, t, ub, "检查更新…", false);
            _hits.Add((ub, () => CheckUpdatesRequested?.Invoke()));
            var wb = new RectangleF(ub.X - 8 - 120, y + 24, 120, 30);
            DrawPill(g, t, wb, "重置窗口位置", false);
            _hits.Add((wb, ResetWindowPosition));
        }
    }

    private void AddCheckRow(Graphics g, Theme t, float x, float y, float w, string label, bool on, Action act)
    {
        var hit = new RectangleF(x - 6, y - 4, w + 12, 26);
        bool hovered = _hoverHit is RectangleF hr && hr == hit;
        if (hovered)
        {
            using var hb = new SolidBrush(t.CardHover);
            using var hp = Rounded(hit.X * _s, hit.Y * _s, hit.Width * _s, hit.Height * _s, 8 * _s);
            g.FillPath(hb, hp);
        }
        DrawCheck(g, t, new RectangleF(x, y + 2, 18, 18), on);
        using (var f = F(9.5f)) using (var b = new SolidBrush(t.Text)) Txt(g, label, f, b, x + 28, y + 1);
        _hits.Add((hit, act));
    }

    private void SaveSetting(Action<AppSettings> mutate)
    {
        try
        {
            var cur = SettingsStore.Load();
            mutate(cur);
            SettingsStore.Save(cur);
            TrayLog.Write("settings changed");
        }
        catch (Exception ex)
        {
            TrayLog.Write("settings save failed: " + ex.Message);
        }
        try { SettingsChanged?.Invoke(); } catch { }
        Invalidate(true);
    }

    // ============================================================
    // 鼠标命中：侧栏 / 设置控件 / 关闭
    // ============================================================
    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        var p = new PointF(e.X / _s, e.Y / _s);
        bool onHit = _hits.Any(h => h.R.Contains(p));
        if (!onHit && IsDragSurface(p.X, p.Y))
        {
            _winDrag = true;
            _winDragCursor = Cursor.Position;
            _winDragLoc = Location;
            Capture = true;
        }
    }

    /// <summary>可拖动窗口的区域：顶部标题带、侧栏顶部 Logo 区、侧栏底部版本区。</summary>
    private bool IsDragSurface(float lx, float ly)
    {
        if (ly < 68 && lx >= ContentX && lx < LogicalW - 56) return true;
        if (lx < SidebarW && ly < 96) return true;
        if (lx < SidebarW && ly > LogicalH - 66) return true;
        return false;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_winDrag)
        {
            var cur = Cursor.Position;
            int nx = _winDragLoc.X + (cur.X - _winDragCursor.X);
            int ny = _winDragLoc.Y + (cur.Y - _winDragCursor.Y);
            var wa = Screen.FromPoint(new Point(nx + Width / 2, ny + Height / 2)).WorkingArea;
            nx = Math.Clamp(nx, wa.Left - Width + 160, wa.Right - 160);
            ny = Math.Clamp(ny, wa.Top, wa.Bottom - 60);
            Location = new Point(nx, ny);
            return;
        }
        RectangleF? hot = null;
        var p = new PointF(e.X / _s, e.Y / _s);
        foreach (var (r, _) in _hits)
        {
            if (r.Contains(p)) { hot = r; break; }
        }
        if (!Nullable.Equals(hot, _hoverHit)) { _hoverHit = hot; Invalidate(); }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverHit != null) { _hoverHit = null; Invalidate(); }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        if (_winDrag)
        {
            _winDrag = false;
            Capture = false;
            SaveWindowPosition();
            TrayLog.Write($"main window moved to {Location.X},{Location.Y}");
            return;
        }
        var p = new PointF(e.X / _s, e.Y / _s);
        foreach (var (r, act) in _hits)
        {
            if (r.Contains(p))
            {
                try { act(); } catch (Exception ex) { TrayLog.Write("ui click error: " + ex.Message); }
                return;
            }
        }
    }

    // ============================================================
    // 应用列表交互（原有）
    // ============================================================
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
        if (!CoreAudio.SetSessionMute(row.Session.InstanceId, newMute)) row.Mute = !newMute;
        _list.Invalidate();
        _host.Signal();
    }

    private void OnVolumeChanging(AppRow row, float value)
    {
        if (row.Session == null) return;
        CoreAudio.SetSessionVolume(row.Session.InstanceId, value);
    }
}
