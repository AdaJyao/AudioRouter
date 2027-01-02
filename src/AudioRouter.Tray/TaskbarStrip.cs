using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace AudioRouter.Tray;

/// <summary>
/// 任务栏挂件条带（设计借鉴 BatteryHub：小挂件直接画在任务栏上、通知区域左侧）：
/// 顶置分层弹窗（WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST，owner = Shell_TrayWnd），
/// UpdateLayeredWindow 逐像素 alpha：每个正在发声的输出端点 = 细环形电平 + 短名，直接透明叠加在任务栏上
/// （默认无任何底框/背景，仅悬停时显示淡高亮）；左键开浮窗、右键托盘菜单；自动避让其他任务栏挂件；
/// 任务栏自动隐藏 / 全屏应用 / 竖排任务栏时隐藏。
/// </summary>
internal sealed class TaskbarStrip : IDisposable
{
    public sealed record Widget(string Label, float Level);

    private readonly record struct TaskbarDock(IntPtr TaskbarHwnd, Rectangle TaskbarRect, Rectangle TrayRect);

    private const string ClassName = "AudioRouter.TaskbarStrip";
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_EX_LAYERED = 0x00080000, WS_EX_TOOLWINDOW = 0x00000080, WS_EX_TOPMOST = 0x00000008, WS_EX_NOACTIVATE = 0x08000000;
    private const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010, SWP_SHOWWINDOW = 0x0040;
    private const int SW_HIDE = 0;
    private const uint WM_DESTROY = 0x0002, WM_MOUSEMOVE = 0x0200, WM_LBUTTONDOWN = 0x0201, WM_LBUTTONUP = 0x0202, WM_RBUTTONUP = 0x0205;
    private const uint WM_MOUSELEAVE = 0x02A3, WM_MOUSEACTIVATE = 0x0021, WM_NCDESTROY = 0x0082;
    private const uint TME_LEAVE = 0x00000002;
    private const uint ULW_ALPHA = 2;
    private static readonly IntPtr HwndTopmost = new(-1);

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize, style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra, cbWndExtra;
        public IntPtr hInstance, hIcon, hCursor, hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int Cx, Cy; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACKMOUSEEVENT
    {
        public uint cbSize, dwFlags;
        public IntPtr hwndTrack;
        public uint dwHoverTime;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW wc);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(uint exStyle, string className, string? windowName, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr hInstance, IntPtr lpParam);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProcW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? className, string? windowName);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string? className, string? windowName);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("user32.dll")] private static extern IntPtr SetCapture(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, uint dwFlags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadCursorW(IntPtr hInstance, IntPtr cursor);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandleW(string? name);
    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT tme);

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc cb, IntPtr lParam);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);

    private static readonly HashSet<string> SystemTrayClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "TrayNotifyWnd", "ReBarWindow32", "Start", "SearchBox", "TrayClockWClass", "ClockButton",
        "Windows.UI.Core.CoreWindow", "Windows.UI.Composition.DesktopWindowContentBridge",
        "ShellExperienceHost", "InputSwitchWnd", "MSCTFIME UI", "IME", "ForegroundStaging",
        "ShellHandwritingCanvas", "CEF-OSC-WIDGET", "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd",
        "ApplicationManager_DesktopShellWindow", "XamlExplorerHostIslandWindow", "SysShadow",
    };

    private static readonly object ClassGate = new();
    private static bool _classRegistered;
    private static WndProcDelegate? _staticProc;
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<IntPtr, TaskbarStrip> Instances = new();

    private readonly Action _leftClick;
    private readonly Action _rightClick;
    private readonly Action<bool>? _hoverChanged;
    private readonly Action<int, int>? _positionChanged;
    private IntPtr _hwnd;
    private bool _disposed;
    private bool _loggedShown;
    private bool _hover;

    // 拖动 & 自由位置（屏幕物理像素；v0.8.0 起小组件浮在桌面，不再贴任务栏）
    private bool _dragging;
    private bool _dragMoved;
    private POINT _dragStartCursor;
    private int _dragStartWindowX, _dragStartWindowY;
    private Point? _dragOverride;
    private int? _savedX, _savedY;

    // 最近一次渲染参数（悬停状态变化时用同样参数立即重绘）
    private List<Widget>? _lastWidgets;
    private float _lastScale;
    private bool _lastLight;
    private bool _hasLast;
    private int _lastWindowX, _lastWindowY, _windowWidth = 1, _windowHeight = 1;

    public TaskbarStrip(Action leftClick, Action rightClick, Action<bool>? hoverChanged = null, Action<int, int>? positionChanged = null)
    {
        _leftClick = leftClick;
        _rightClick = rightClick;
        _hoverChanged = hoverChanged;
        _positionChanged = positionChanged;
    }

    /// <summary>是否正在悬停（供悬停卡片判断）。</summary>
    public bool IsHover => _hover;

    /// <summary>当前挂件窗口矩形（供悬停卡片定位）；不可见时返回 null。</summary>
    public Rectangle? CurrentBounds
    {
        get
        {
            try
            {
                if (_hwnd == IntPtr.Zero || !IsWindow(_hwnd) || !IsWindowVisible(_hwnd)) return null;
                return GetWindowRect(_hwnd, out RECT r) ? Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) : null;
            }
            catch { return null; }
        }
    }

    /// <summary>设置保存的自由位置（屏幕物理像素）；null = 使用默认位置（通知区域上方桌面区域）。</summary>
    public void SetPosition(int? x, int? y)
    {
        _savedX = x;
        _savedY = y;
    }

    /// <summary>拖动中的新坐标：起始位置 + 光标位移，并限制在给定范围内（纯函数，便于单测）。</summary>
    internal static int DragX(int startWindowX, int cursorDx, int minX, int maxX) => Math.Clamp(startWindowX + cursorDx, minX, maxX);

    /// <summary>前台窗口是否为全屏应用（此时隐藏桌面小组件）。</summary>
    public static bool IsFullscreenAppForeground()
    {
        try
        {
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            if (!GetWindowRect(fg, out RECT fr)) return false;
            var r = Rectangle.FromLTRB(fr.Left, fr.Top, fr.Right, fr.Bottom);
            var screen = Screen.FromRectangle(r);
            if (!r.Contains(screen.Bounds)) return false;
            GetWindowThreadProcessId(fg, out uint pid);
            if (pid == (uint)Environment.ProcessId) return false;
            var sb = new StringBuilder(64);
            GetClassNameW(fg, sb, sb.Capacity);
            string cls = sb.ToString();
            bool shell = cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "ApplicationManager_DesktopShellWindow" or "ForegroundStaging";
            return !shell;
        }
        catch { return false; }
    }

    private static void EnsureClass()
    {
        lock (ClassGate)
        {
            if (_classRegistered) return;
            _staticProc = StaticWndProc;
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
                style = 0,
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_staticProc),
                hInstance = GetModuleHandleW(null),
                hCursor = LoadCursorW(IntPtr.Zero, new IntPtr(32649)), // IDC_HAND
                lpszClassName = ClassName,
            };
            ushort atom = RegisterClassExW(ref wc);
            if (atom == 0 && Marshal.GetLastWin32Error() != 1410 /* ERROR_CLASS_ALREADY_EXISTS */) return;
            _classRegistered = true;
        }
    }

    private static IntPtr StaticWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (Instances.TryGetValue(hWnd, out var self)) return self.WndProc(hWnd, msg, wParam, lParam);
        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        switch (msg)
        {
            case WM_MOUSEACTIVATE:
                return new IntPtr(3); // MA_NOACTIVATE
            case WM_LBUTTONDOWN:
                // 按住挂件开始拖动（桌面任意位置）；松开时位移很小则按“左键点击”处理
                if (_hwnd != IntPtr.Zero && _hasLast)
                {
                    _dragging = true;
                    _dragMoved = false;
                    _dragOverride = null;
                    GetCursorPos(out _dragStartCursor);
                    _dragStartWindowX = _lastWindowX;
                    _dragStartWindowY = _lastWindowY;
                    SetCapture(hWnd);
                    TrayLog.Write($"strip: down x={_lastWindowX} y={_lastWindowY} cur={_dragStartCursor.X},{_dragStartCursor.Y}");
                }
                return IntPtr.Zero;
            case WM_MOUSEMOVE:
                if (_dragging)
                {
                    GetCursorPos(out POINT cur);
                    int dx = cur.X - _dragStartCursor.X;
                    int dy = cur.Y - _dragStartCursor.Y;
                    if (Math.Abs(dx) > 2 || Math.Abs(dy) > 2) _dragMoved = true;
                    var area = Screen.FromPoint(new Point(_dragStartWindowX + _windowWidth / 2, _dragStartWindowY + _windowHeight / 2)).WorkingArea;
                    int nx = DragX(_dragStartWindowX, dx, area.Left, Math.Max(area.Left, area.Right - _windowWidth));
                    int ny = DragX(_dragStartWindowY, dy, area.Top, Math.Max(area.Top, area.Bottom - _windowHeight));
                    _dragOverride = new Point(nx, ny);
                    Repaint();
                    return IntPtr.Zero;
                }
                if (!_hover)
                {
                    _hover = true;
                    var tme = new TRACKMOUSEEVENT { cbSize = (uint)Marshal.SizeOf<TRACKMOUSEEVENT>(), dwFlags = TME_LEAVE, hwndTrack = hWnd };
                    TrackMouseEvent(ref tme);
                    try { _hoverChanged?.Invoke(true); } catch { }
                    Repaint();
                }
                return IntPtr.Zero;
            case WM_MOUSELEAVE:
                if (_dragging) return IntPtr.Zero;
                if (_hover)
                {
                    _hover = false;
                    try { _hoverChanged?.Invoke(false); } catch { }
                    Repaint();
                }
                return IntPtr.Zero;
            case WM_LBUTTONUP:
                if (_dragging)
                {
                    _dragging = false;
                    try { ReleaseCapture(); } catch { }
                    var finalPos = _dragOverride ?? new Point(_lastWindowX, _lastWindowY);
                    _dragOverride = null;
                    TrayLog.Write($"strip: up moved={_dragMoved} final={finalPos.X},{finalPos.Y}");
                    if (_dragMoved)
                    {
                        // 拖动结束：保存自由位置（屏幕物理像素）到宿主
                        _savedX = finalPos.X;
                        _savedY = finalPos.Y;
                        try { _positionChanged?.Invoke(finalPos.X, finalPos.Y); } catch { }
                        Repaint();
                        return IntPtr.Zero;
                    }
                }
                try { _leftClick(); } catch { }
                return IntPtr.Zero;
            case WM_RBUTTONUP:
                try { _rightClick(); } catch { }
                return IntPtr.Zero;
            case WM_DESTROY:
                break;
            case WM_NCDESTROY:
                Instances.TryRemove(hWnd, out _);
                if (_hwnd == hWnd) _hwnd = IntPtr.Zero;
                break;
        }
        return DefWindowProcW(hWnd, msg, wParam, lParam);
    }

    private void EnsureWindow()
    {
        if (_hwnd != IntPtr.Zero && IsWindow(_hwnd)) return;
        DestroyWindowSafe();
        EnsureClass();
        if (!_classRegistered) return;
        // v0.8.0：不再以 Shell_TrayWnd 为 owner，独立浮在桌面（无父窗口）
        _hwnd = CreateWindowExW(WS_EX_LAYERED | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST, ClassName, "", WS_POPUP, 0, 0, 1, 1, IntPtr.Zero, IntPtr.Zero, GetModuleHandleW(null), IntPtr.Zero);
        if (_hwnd != IntPtr.Zero) Instances[_hwnd] = this;
    }

    private void DestroyWindowSafe()
    {
        if (_hwnd != IntPtr.Zero)
        {
            try { if (IsWindow(_hwnd)) DestroyWindow(_hwnd); } catch { }
            Instances.TryRemove(_hwnd, out _);
            _hwnd = IntPtr.Zero;
        }
    }

    public void Hide()
    {
        try
        {
            if (_dragging) { _dragging = false; try { ReleaseCapture(); } catch { } }
            if (_hover)
            {
                _hover = false;
                try { _hoverChanged?.Invoke(false); } catch { }
            }
            _dragOverride = null;
            if (_hwnd != IntPtr.Zero && IsWindow(_hwnd) && IsWindowVisible(_hwnd)) ShowWindow(_hwnd, SW_HIDE);
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { DestroyWindowSafe(); } catch { }
    }

    /// <summary>端点短名：去掉「扬声器 (…)/Speaker (…)/Headphone (…)」前缀；超过 9 字截成 8 字 + …</summary>
    public static string ShortName(string? fullName)
    {
        string s = (fullName ?? "").Trim();
        if (s.Length == 0) return "音频";
        int p = s.IndexOf('(');
        if (p > 0)
        {
            string head = s[..p].Trim();
            if (head is "扬声器" or "Speaker" or "Headphone" or "耳机" or "显示器" or "扬声器（")
                s = s[(p + 1)..].TrimEnd(')', ' ', '）');
        }
        if (string.IsNullOrWhiteSpace(s)) s = (fullName ?? "音频").Trim();
        if (s.Length > 9) s = s[..8] + "…";
        return s;
    }

    /// <summary>获取任务栏停靠几何；任务栏不可用（竖排/自动隐藏/全屏应用）时返回 false。</summary>
    public static bool TryGetDock(out IntPtr taskbarHwnd, out Rectangle taskbar, out Rectangle tray, out float scale)
    {
        taskbarHwnd = IntPtr.Zero;
        taskbar = Rectangle.Empty;
        tray = Rectangle.Empty;
        scale = 1f;
        try
        {
            IntPtr tb = FindWindowW("Shell_TrayWnd", null);
            if (tb == IntPtr.Zero || !IsWindowVisible(tb)) return false;
            if (!GetWindowRect(tb, out RECT r)) return false;
            var rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            if (rect.Width <= 0 || rect.Height <= 0 || rect.Height > rect.Width) return false; // 仅横向任务栏

            var screen = Screen.FromRectangle(rect);
            if (rect.IntersectsWith(screen.WorkingArea)) return false; // 自动隐藏 / 滑出屏幕

            IntPtr fg = GetForegroundWindow();
            if (fg != IntPtr.Zero && GetWindowRect(fg, out RECT fr))
            {
                var fgRect = Rectangle.FromLTRB(fr.Left, fr.Top, fr.Right, fr.Bottom);
                if (fgRect.Contains(screen.Bounds))
                {
                    GetWindowThreadProcessId(fg, out uint fgPid);
                    bool ours = fgPid == (uint)Environment.ProcessId;
                    var sb = new StringBuilder(64);
                    GetClassNameW(fg, sb, sb.Capacity);
                    string cls = sb.ToString();
                    bool shell = cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "ApplicationManager_DesktopShellWindow" or "ForegroundStaging";
                    if (!ours && !shell) return false;
                }
            }

            IntPtr trayHwnd = FindWindowExW(tb, IntPtr.Zero, "TrayNotifyWnd", null);
            if (trayHwnd != IntPtr.Zero && GetWindowRect(trayHwnd, out RECT tr) && tr.Right > tr.Left && tr.Bottom > tr.Top)
                tray = Rectangle.FromLTRB(tr.Left, tr.Top, tr.Right, tr.Bottom);

            uint dpi = GetDpiForWindow(tb);
            scale = dpi > 0 ? dpi / 96f : 1f;
            taskbarHwnd = tb;
            taskbar = rect;
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void Repaint()
    {
        if (!_hasLast || _lastWidgets == null) return;
        Render(_lastWidgets, _lastScale, _lastLight);
    }

    /// <summary>绘制桌面小组件（v0.8.0：自由浮动，默认在通知区域上方，可拖到桌面任意位置并记住）。</summary>
    public void Render(IReadOnlyList<Widget> widgets, float scale, bool light)
    {
        _lastWidgets = widgets.ToList();
        _lastScale = scale;
        _lastLight = light;
        _hasLast = true;

        if (_disposed || widgets.Count == 0) { Hide(); return; }
        EnsureWindow();
        if (_hwnd == IntPtr.Zero) return;

        float s = Math.Max(0.75f, scale);
        var t = Theme.Build(light);

        // 极简尺寸：默认只画小环形（端点名可选才显示文字），直接透明叠加在任务栏上
        float fsPx = MathF.Max(9f, MathF.Round(10.5f * s));
        using var font = new Font("Microsoft YaHei UI", fsPx, FontStyle.Bold, GraphicsUnit.Pixel);
        using var sf = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.None };
        int padX = (int)Math.Round(3 * s);
        int ringD = (int)Math.Round(12 * s);
        int ringGap = (int)Math.Round(3 * s);
        int itemGap = (int)Math.Round(5 * s);
        float ringTh = MathF.Max(1.5f, 1.7f * s);

        var hasText = new bool[widgets.Count];
        var widths = new float[widgets.Count];
        using (var mb = new Bitmap(1, 1))
        using (var mg = Graphics.FromImage(mb))
        {
            for (int i = 0; i < widgets.Count; i++)
            {
                hasText[i] = !string.IsNullOrEmpty(widgets[i].Label);
                if (hasText[i]) widths[i] = mg.MeasureString(widgets[i].Label, font, 2000, sf).Width;
            }
        }
        int width = padX * 2 + widgets.Count * ringD + (widgets.Count - 1) * itemGap;
        for (int i = 0; i < widgets.Count; i++)
            if (hasText[i]) width += ringGap + (int)Math.Ceiling(widths[i]);
        int height = (int)Math.Round(20 * s);
        _windowWidth = width;
        _windowHeight = height;

        // 默认位置：通知区域上方（浮在桌面）；没有任务栏信息时用主屏工作区右下角
        int baseX, baseY;
        if (TryGetDock(out _, out var taskbar, out var tray, out _))
        {
            baseX = (tray.Width > 0 ? tray.Left : taskbar.Right - (int)Math.Round(240 * s)) - width - (int)Math.Round(8 * s);
            baseY = taskbar.Top - height - (int)Math.Round(10 * s);
        }
        else
        {
            var wa0 = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1040);
            baseX = wa0.Right - width - (int)Math.Round(24 * s);
            baseY = wa0.Bottom - height - (int)Math.Round(12 * s);
        }
        int x = _savedX ?? baseX;
        int y = _savedY ?? baseY;
        if (_dragOverride is Point dp) { x = dp.X; y = dp.Y; } // 拖动中的实时位置
        var area = Screen.FromPoint(new Point(x + width / 2, y + height / 2)).WorkingArea;
        x = Math.Clamp(x, area.Left, Math.Max(area.Left, area.Right - width));
        y = Math.Clamp(y, area.Top, Math.Max(area.Top, area.Bottom - height));
        _lastWindowX = x;
        _lastWindowY = y;

        using var bmp = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.Transparent);

        // 平时完全透明（无底框）；仅悬停时显示一层淡高亮，提示可点击
        if (_hover)
        {
            using var path = RoundedPath(0, 0, width, height, height / 2f);
            var hi = light ? Color.FromArgb(30, 0, 0, 0) : Color.FromArgb(48, 255, 255, 255);
            using var bg = new SolidBrush(hi);
            g.FillPath(bg, path);
        }

        int cx = padX;
        var trackColor = light ? Color.FromArgb(0xA3, 0xA9, 0xB4) : Color.FromArgb(0x80, 0x86, 0x92);
        for (int i = 0; i < widgets.Count; i++)
        {
            var w = widgets[i];
            float ringTop = (height - ringD) / 2f;
            var ringRect = new RectangleF(cx, ringTop, ringD, ringD);
            using (var trackPen = new Pen(trackColor, ringTh))
                g.DrawEllipse(trackPen, ringRect.X + ringTh / 2, ringRect.Y + ringTh / 2, ringD - ringTh, ringD - ringTh);
            float lvl = Math.Clamp(w.Level, 0f, 1f);
            if (lvl > 0.004f)
            {
                float vis = MathF.Sqrt(lvl);
                using var fillPen = new Pen(t.PeakFill, ringTh) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawArc(fillPen, ringRect.X + ringTh / 2, ringRect.Y + ringTh / 2, ringD - ringTh, ringD - ringTh, -90f, 359.9f * vis);
            }
            if (hasText[i])
            {
                float textH = g.MeasureString(w.Label, font, 2000, sf).Height;
                using var tb = new SolidBrush(t.Text);
                g.DrawString(w.Label, font, tb, cx + ringD + ringGap, (height - textH) / 2f, sf);
            }
            cx += ringD + (hasText[i] ? ringGap + (int)Math.Ceiling(widths[i]) : 0) + itemGap;
        }

        Push(bmp, x, y, width, height);
    }

    private void Push(Bitmap bmp, int x, int y, int width, int height)
    {
        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr hBmp = IntPtr.Zero;
        IntPtr old = IntPtr.Zero;
        bool ulwOk = false;
        try
        {
            hBmp = bmp.GetHbitmap(Color.FromArgb(0));
            old = SelectObject(memDc, hBmp);
            var ptDst = new POINT { X = x, Y = y };
            var ptSrc = new POINT { X = 0, Y = 0 };
            var size = new SIZE { Cx = width, Cy = height };
            var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            ulwOk = UpdateLayeredWindow(_hwnd, screenDc, ref ptDst, ref size, memDc, ref ptSrc, 0, ref blend, ULW_ALPHA);
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(memDc, old);
            if (hBmp != IntPtr.Zero) DeleteObject(hBmp);
            if (memDc != IntPtr.Zero) DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
        if (!IsWindowVisible(_hwnd))
            SetWindowPos(_hwnd, HwndTopmost, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        if (!_loggedShown)
        {
            _loggedShown = true;
            TrayLog.Write($"strip: first show ulwOk={ulwOk} visible={IsWindowVisible(_hwnd)} pos={x},{y} size={width}x{height}");
        }
    }

    /// <summary>避开任务栏上已有的其他挂件（BatteryHub 等：任务栏子窗口 / 其他置顶窗口），向左顺延。</summary>
    private static int AvoidOverlap(IntPtr taskbarHwnd, Rectangle taskbar, int x, int y, int width, int height, int gap)
    {
        var occupied = new List<Rectangle>();
        uint myPid = (uint)Environment.ProcessId;
        try
        {
            EnumWindows((h, _) =>
            {
                try
                {
                    if (!IsWindowVisible(h)) return true;
                    GetWindowThreadProcessId(h, out uint pid);
                    if (pid == myPid) return true;
                    var sb = new StringBuilder(64); GetClassNameW(h, sb, sb.Capacity); string cls = sb.ToString();
                    if (SystemTrayClasses.Contains(cls)) return true;
                    if (!GetWindowRect(h, out RECT r)) return true;
                    var rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                    if (rect.Bottom <= taskbar.Top || rect.Top >= taskbar.Bottom) return true;
                    if (rect.Width < 24 || rect.Height < 12 || rect.Width >= taskbar.Width) return true;
                    occupied.Add(rect);
                }
                catch { }
                return true;
            }, IntPtr.Zero);

            EnumChildWindows(taskbarHwnd, (h, _) =>
            {
                try
                {
                    if (!IsWindowVisible(h)) return true;
                    var sb = new StringBuilder(64); GetClassNameW(h, sb, sb.Capacity); string cls = sb.ToString();
                    if (SystemTrayClasses.Contains(cls)) return true;
                    if (!GetWindowRect(h, out RECT r)) return true;
                    var rect = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                    if (rect.Bottom <= taskbar.Top || rect.Top >= taskbar.Bottom) return true;
                    if (rect.Width < 40 || rect.Height < taskbar.Height * 0.5 || rect.Width > taskbar.Width * 0.8) return true;
                    occupied.Add(rect);
                }
                catch { }
                return true;
            }, IntPtr.Zero);
        }
        catch
        {
            return x;
        }

        for (int iter = 0; iter < 4 && occupied.Count > 0; iter++)
        {
            var cand = new Rectangle(x, y, width, height);
            Rectangle? hit = null;
            foreach (var o in occupied)
            {
                if (!o.IntersectsWith(cand)) continue;
                if (hit == null || o.Left < hit.Value.Left) hit = o;
            }
            if (hit == null) break;
            x = hit.Value.Left - gap - width;
            if (x < taskbar.Left + 2) break;
        }
        return x;
    }

    private static GraphicsPath RoundedPath(float x, float y, float w, float h, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2f, Math.Min(w, h));
        if (d <= 1f)
        {
            p.AddRectangle(new RectangleF(x, y, w, h));
            return p;
        }
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
