using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using AudioRouter.Core;

namespace AudioRouter.Tray;

internal sealed class AppRow
{
    public string Key = "";
    public string? RuleKey;
    public string Name = "";
    public string? ExePath;
    public bool HasRule;
    public string State = "";
    public string? Detail;
    public string? TargetEndpointName;
    public string? ResolvedEndpointId;
    public SessionStatus? Session;
    public int SessionCount;
    public Rectangle R_Card, R_StatusPill, R_Device, R_Mute, R_Clear, R_SliderArea, R_PeakBar, R_Percent, R_Hint;
    public float Volume = 1f;
    public bool Mute;
    public float Peak;
    public string? Hint;
    public int RowTop, RowBottom;
}

/// <summary>卡片式自绘应用列表（明/暗主题）。每个应用一张圆角卡片：图标+名称+状态胶囊 → 端点选择器+操作按钮 → 音量滑块+峰值条。</summary>
internal sealed class AppListPanel : Control
{
    private float _s = 1f;
    private Theme _t = Theme.Build(false);
    private readonly Font _fontName = new("Microsoft YaHei UI", 9.75f, FontStyle.Bold);
    private readonly Font _fontBtn = new("Microsoft YaHei UI", 9f);
    private readonly Font _fontSmall = new("Microsoft YaHei UI", 8.25f);
    private readonly Font _fontTiny = new("Microsoft YaHei UI", 7.75f);
    private List<AppRow> _rows = new();
    private AppRow? _dragRow;
    private AppRow? _hoverRow;
    private int _hoverPart; // 0 none, 1 device, 2 mute, 3 clear, 4 slider
    private string _emptyText = "没有可显示的应用";

    public bool IsDragging => _dragRow != null;
    public int TotalHeight { get; private set; }

    public event Action<AppRow>? DeviceClicked;
    public event Action<AppRow>? MuteClicked;
    public event Action<AppRow>? ClearClicked;
    public event Action<AppRow, float>? VolumeChanging;

    // logical metrics (px @96dpi)
    private const float CardPadX = 12f;
    private const float CardPadY = 12f;
    private const float CardGap = 8f;
    private const float OuterPadX = 12f;
    private const float HeaderH = 24f;
    private const float CtrlH = 32f;
    private const float VolH = 22f;
    private const float MuteW = 34f;
    private const float ClearW = 50f;
    private const float PeakW = 56f;
    private const float PctW = 36f;

    public AppListPanel(float scale, Theme theme)
    {
        _s = scale;
        _t = theme;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        BackColor = _t.Bg;
        TabStop = false;
        Font = _fontBtn;
    }

    public void ApplyTheme(Theme theme)
    {
        _t = theme;
        BackColor = theme.Bg;
        Invalidate();
    }

    public void SetEmptyText(string text)
    {
        _emptyText = text;
        if (_rows.Count == 0) Invalidate();
    }

    public void SetRows(List<AppRow> rows)
    {
        _rows = rows;
        if (_hoverRow != null && !_rows.Contains(_hoverRow))
        {
            _hoverRow = null;
            _hoverPart = 0;
        }
        MeasureRows();
        Invalidate();
    }

    public void Remeasure()
    {
        MeasureRows();
        Invalidate();
    }

    private int Px(float v) => (int)Math.Round(v * _s);

    public int MeasureRows()
    {
        int y = Px(8);
        int w = Math.Max(Width, 260);
        foreach (var row in _rows)
        {
            int cardX = Px(OuterPadX);
            int cardW = w - Px(OuterPadX * 2);
            int top = y;
            int x0 = cardX + Px(CardPadX);
            int x1 = cardX + cardW - Px(CardPadX);
            row.RowTop = top;

            // line 1: icon + name + state pill
            int hy = top + Px(CardPadY);
            var (label, _, _) = StateStyle(row.State);
            var ts = TextRenderer.MeasureText(label, _fontSmall, new Size(400, 100), TextFormatFlags.NoPadding);
            int pillW = ts.Width + Px(16);
            int pillH = Px(20);
            row.R_StatusPill = new Rectangle(x1 - pillW, hy + Px(1), pillW, pillH);

            // line 2: device selector + clear + mute
            int cy = hy + Px(HeaderH) + Px(8);
            bool hasVol = row.Session != null;
            int xRight = x1;
            if (hasVol)
            {
                row.R_Mute = new Rectangle(xRight - Px(MuteW), cy, Px(MuteW), Px(CtrlH));
                xRight = row.R_Mute.Left - Px(6);
            }
            else row.R_Mute = Rectangle.Empty;
            if (row.HasRule)
            {
                row.R_Clear = new Rectangle(xRight - Px(ClearW), cy, Px(ClearW), Px(CtrlH));
                xRight = row.R_Clear.Left - Px(6);
            }
            else row.R_Clear = Rectangle.Empty;
            row.R_Device = new Rectangle(x0, cy, Math.Max(Px(90), xRight - x0), Px(CtrlH));
            int bottom = cy + Px(CtrlH);

            // line 3: volume slider + percent + peak meter
            if (hasVol)
            {
                int vy = bottom + Px(8);
                row.R_PeakBar = new Rectangle(x1 - Px(PeakW), vy + (Px(VolH) - Px(8)) / 2, Px(PeakW), Px(8));
                row.R_Percent = new Rectangle(row.R_PeakBar.Left - Px(6) - Px(PctW), vy, Px(PctW), Px(VolH));
                int sliderRight = row.R_Percent.Left - Px(8);
                row.R_SliderArea = new Rectangle(x0, vy, Math.Max(Px(60), sliderRight - x0), Px(VolH));
                bottom = vy + Px(VolH);
            }
            else
            {
                row.R_SliderArea = Rectangle.Empty;
                row.R_PeakBar = Rectangle.Empty;
                row.R_Percent = Rectangle.Empty;
            }

            // hint line (only when needed)
            row.Hint = HintFor(row);
            if (!string.IsNullOrEmpty(row.Hint))
            {
                int hintY = bottom + Px(5);
                row.R_Hint = new Rectangle(x0, hintY, Math.Max(Px(60), x1 - x0), Px(16));
                bottom = hintY + Px(16);
            }
            else row.R_Hint = Rectangle.Empty;

            row.R_Card = new Rectangle(cardX, top, cardW, bottom + Px(CardPadY) - top);
            row.RowBottom = row.R_Card.Bottom;
            y = row.RowBottom + Px(CardGap);
        }
        TotalHeight = Math.Max(y + Px(2), Px(64));
        return TotalHeight;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(_t.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = Width;
        if (_rows.Count == 0)
        {
            TextRenderer.DrawText(g, _emptyText, _fontBtn, new Rectangle(0, (Height - Px(30)) / 2, w, Px(30)), _t.TextMuted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            return;
        }

        foreach (var row in _rows)
        {
            bool cardHover = ReferenceEquals(_hoverRow, row) && _hoverPart == 0;
            using (var path = Rounded(row.R_Card, Px(12)))
            {
                using (var bg = new SolidBrush(cardHover ? _t.CardHover : _t.Card)) g.FillPath(bg, path);
                using (var pen = new Pen(_t.Border)) g.DrawPath(pen, path);
            }

            int x0 = row.R_Card.Left + Px(CardPadX);
            int x1 = row.R_Card.Right - Px(CardPadX);
            int hy = row.RowTop + Px(CardPadY);

            // app icon + name
            Icon icon = IconCache.Get(row.ExePath, row.Name);
            int isz = Px(22);
            g.DrawIcon(icon, new Rectangle(x0, hy, isz, isz));
            int nameLeft = x0 + isz + Px(10);
            int nameRight = row.R_StatusPill.Left - Px(8);
            TextRenderer.DrawText(g, row.Name, _fontName, new Rectangle(nameLeft, hy - Px(1), Math.Max(Px(40), nameRight - nameLeft), Px(24)), _t.Text,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

            // state pill
            var (label, fg, soft) = StateStyle(row.State);
            using (var p = Rounded(row.R_StatusPill, Px(10)))
            using (var b = new SolidBrush(soft))
                g.FillPath(b, p);
            TextRenderer.DrawText(g, label, _fontSmall, row.R_StatusPill, fg,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

            // device selector
            bool unresolved = row.HasRule && string.IsNullOrEmpty(row.ResolvedEndpointId) && !string.IsNullOrWhiteSpace(row.TargetEndpointName);
            bool devHover = ReferenceEquals(_hoverRow, row) && _hoverPart == 1;
            DrawButton(g, row.R_Device, DeviceText(row), unresolved ? _t.Amber : _t.Text, devHover, arrow: true, center: false);

            // clear button
            if (!row.R_Clear.IsEmpty)
            {
                bool clrHover = ReferenceEquals(_hoverRow, row) && _hoverPart == 3;
                DrawButton(g, row.R_Clear, "清除", clrHover ? _t.Red : _t.TextSecondary, clrHover, arrow: false, center: true, redHover: true);
            }

            // mute icon button
            if (!row.R_Mute.IsEmpty)
            {
                bool muteHover = ReferenceEquals(_hoverRow, row) && _hoverPart == 2;
                DrawMuteButton(g, row.R_Mute, row.Mute, muteHover);
            }

            // volume row
            if (!row.R_SliderArea.IsEmpty)
            {
                var area = row.R_SliderArea;
                int trackH = Math.Max(Px(3), Px(4));
                int ty = area.Top + (area.Height - trackH) / 2;
                using (var track = new SolidBrush(_t.Track))
                    FillRounded(g, track, new Rectangle(area.Left, ty, area.Width, trackH), trackH / 2f);

                float v = Math.Clamp(row.Volume, 0f, 1f);
                int fillW = (int)Math.Round(area.Width * v);
                if (fillW > 0)
                {
                    using var fill = new SolidBrush(row.Mute ? _t.TextMuted : _t.Accent);
                    FillRounded(g, fill, new Rectangle(area.Left, ty, Math.Max(trackH, fillW), trackH), trackH / 2f);
                }

                bool active = _dragRow == row || (ReferenceEquals(_hoverRow, row) && _hoverPart == 4);
                int kn = Px(active ? 14 : 12);
                int kx = Math.Clamp(area.Left + fillW - kn / 2, area.Left - kn / 2, area.Right - kn / 2);
                int ky = area.Top + (area.Height - kn) / 2;
                using (var kb = new SolidBrush(_t.Knob)) g.FillEllipse(kb, kx, ky, kn, kn);
                float pw = Math.Max(1.5f, Px(2));
                using (var kp = new Pen(_t.Accent, pw))
                    g.DrawEllipse(kp, kx + pw / 2, ky + pw / 2, kn - pw, kn - pw);

                TextRenderer.DrawText(g, $"{Math.Round(v * 100)}%", _fontTiny, row.R_Percent, _t.TextSecondary,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                // peak meter
                var br = row.R_PeakBar;
                using (var track = new SolidBrush(_t.PeakTrack))
                    FillRounded(g, track, br, br.Height / 2f);
                float p = Math.Clamp(row.Peak, 0f, 1f);
                if (p > 0.005f && !row.Mute)
                {
                    float vis = (float)Math.Sqrt(p);
                    int w2 = Math.Max(Px(2), (int)Math.Round(br.Width * vis));
                    using var fill = new SolidBrush(_t.PeakFill);
                    FillRounded(g, fill, new Rectangle(br.X, br.Y, w2, br.Height), br.Height / 2f);
                }
            }

            // hint line
            if (!string.IsNullOrEmpty(row.Hint))
            {
                TextRenderer.DrawText(g, row.Hint, _fontSmall, row.R_Hint, StateFg(row.State),
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
        }
    }

    private void DrawButton(Graphics g, Rectangle r, string text, Color textColor, bool hover, bool arrow, bool center, bool redHover = false)
    {
        if (r.IsEmpty) return;
        using (var path = Rounded(r, Px(8)))
        {
            using var bg = new SolidBrush(hover ? (redHover ? _t.RedSoft : _t.ButtonHover) : _t.Button);
            g.FillPath(bg, path);
            using var pen = new Pen(_t.ButtonBorder);
            g.DrawPath(pen, path);
        }

        int left = r.X + Px(10);
        int right = r.Right - (arrow ? Px(26) : Px(8));
        var rect = new Rectangle(left, r.Y, Math.Max(Px(16), right - left), r.Height);
        var color = redHover && hover ? _t.Red : textColor;
        if (center)
        {
            TextRenderer.DrawText(g, text, _fontBtn, r, color,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
        else
        {
            TextRenderer.DrawText(g, text, _fontBtn, rect, color,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }

        if (arrow)
        {
            int cx = r.Right - Px(16), cy = r.Y + r.Height / 2;
            using var tri = new SolidBrush(_t.TextSecondary);
            g.FillPolygon(tri, new[]
            {
                new Point(cx - Px(4), cy - Px(2)),
                new Point(cx + Px(4), cy - Px(2)),
                new Point(cx, cy + Px(3)),
            });
        }
    }

    private void DrawMuteButton(Graphics g, Rectangle r, bool muted, bool hover)
    {
        using (var path = Rounded(r, Px(8)))
        {
            using var bg = new SolidBrush(hover ? _t.ButtonHover : _t.Button);
            g.FillPath(bg, path);
            using var pen = new Pen(_t.ButtonBorder);
            g.DrawPath(pen, path);
        }

        var col = muted ? _t.Amber : _t.Text;
        using var fill = new SolidBrush(col);
        using var stroke = new Pen(col, Math.Max(1.4f, Px(1.6f))) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        int ox = cx - Px(8), oy = cy - Px(7);
        g.FillPolygon(fill, new[]
        {
            new Point(ox, oy + Px(4)), new Point(ox + Px(3), oy + Px(4)), new Point(ox + Px(7), oy),
            new Point(ox + Px(7), oy + Px(14)), new Point(ox + Px(3), oy + Px(10)), new Point(ox, oy + Px(10)),
        });
        if (!muted)
        {
            g.DrawArc(stroke, ox + Px(8), oy + Px(2), Px(7), Px(10), -55, 110);
            g.DrawArc(stroke, ox + Px(9), oy - Px(1), Px(12), Px(16), -50, 100);
        }
        else
        {
            g.DrawLine(stroke, cx + Px(1), cy - Px(4), cx + Px(8), cy + Px(4));
            g.DrawLine(stroke, cx + Px(8), cy - Px(4), cx + Px(1), cy + Px(4));
        }
    }

    private static GraphicsPath Rounded(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        if (r.Width <= 2 || r.Height <= 2)
        {
            p.AddRectangle(r);
            return p;
        }
        int d = Math.Min(Math.Max(2, radius * 2), Math.Min(r.Width, r.Height));
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    private static void FillRounded(Graphics g, Brush b, Rectangle r, float radius)
    {
        if (r.Width <= 0 || r.Height <= 0) return;
        using var p = Rounded(r, (int)Math.Round(radius));
        g.FillPath(b, p);
    }

    private string DeviceText(AppRow row)
    {
        if (!row.HasRule) return "跟随系统默认";
        if (string.IsNullOrWhiteSpace(row.TargetEndpointName)) return "（已固定）";
        if (string.IsNullOrEmpty(row.ResolvedEndpointId)) return row.TargetEndpointName + "（不可用）";
        return row.TargetEndpointName!;
    }

    private (string label, Color fg, Color soft) StateStyle(string state) => state switch
    {
        "active" => ("生效中", _t.Green, _t.GreenSoft),
        "pinned" => ("已固定", _t.Blue, _t.BlueSoft),
        "pending" => ("待生效", _t.Amber, _t.AmberSoft),
        "denied" => ("高权限", _t.Red, _t.RedSoft),
        "endpoint_missing" => ("端点缺失", _t.Red, _t.RedSoft),
        "error" => ("错误", _t.Red, _t.RedSoft),
        "idle" => ("无音频会话", _t.Blue, _t.BlueSoft),
        "unapplied" => ("待写入", _t.Amber, _t.AmberSoft),
        _ => ("未分配", _t.Gray, _t.GraySoft),
    };

    private Color StateFg(string state) => StateStyle(state).fg;

    private static string? HintFor(AppRow row) => row.State switch
    {
        "pending" => "已固定；当前播放流仍在其它端点，重开音频或重启应用后切换",
        "pinned" => "已固定到目标端点；无需重启，下次发声直接生效",
        "denied" => "以管理员身份运行，无法分配",
        "endpoint_missing" => "目标端点不可用；插回设备后自动恢复",
        "error" => string.IsNullOrEmpty(row.Detail) ? "写入或回读失败" : row.Detail,
        "idle" => "规则已保存；应用发声时自动处理",
        "unapplied" => "尚未写入该进程；稍候自动处理",
        _ => null,
    };

    private (AppRow? row, int part) HitTest(Point p)
    {
        foreach (var row in _rows)
        {
            if (row.HasRule && row.R_Clear.Contains(p)) return (row, 3);
            if (row.Session != null && row.R_Mute.Contains(p)) return (row, 2);
            if (row.R_Device.Contains(p)) return (row, 1);
            if (row.Session != null && !row.R_SliderArea.IsEmpty)
            {
                var hit = Rectangle.Inflate(row.R_SliderArea, 0, Px(5));
                if (hit.Contains(p)) return (row, 4);
            }
            if (row.R_Card.Contains(p)) return (row, 0);
        }
        return (null, 0);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragRow != null)
        {
            ApplySlider(e.X, _dragRow);
            return;
        }
        var (row, part) = HitTest(e.Location);
        bool changed = !ReferenceEquals(row, _hoverRow) || part != _hoverPart;
        if (changed)
        {
            _hoverRow = row;
            _hoverPart = part;
            Cursor = part is 1 or 2 or 3 or 4 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverRow != null && _dragRow == null)
        {
            _hoverRow = null;
            _hoverPart = 0;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        var (row, part) = HitTest(e.Location);
        if (row == null) return;
        switch (part)
        {
            case 1: DeviceClicked?.Invoke(row); break;
            case 2: MuteClicked?.Invoke(row); break;
            case 3: ClearClicked?.Invoke(row); break;
            case 4:
                _dragRow = row;
                Capture = true;
                ApplySlider(e.X, row);
                break;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_dragRow != null)
        {
            _dragRow = null;
            Capture = false;
            Invalidate();
        }
    }

    private void ApplySlider(int x, AppRow row)
    {
        var area = row.R_SliderArea;
        if (area.Width <= 0) return;
        float v = Math.Clamp((x - area.Left) / (float)area.Width, 0f, 1f);
        row.Volume = v;
        VolumeChanging?.Invoke(row, v);
        Invalidate();
    }
}
