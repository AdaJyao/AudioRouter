using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;
using AudioRouter.Core;

namespace AudioRouter.Tray;

/// <summary>
/// BatteryHub 风格的悬停卡片：鼠标停在任务栏挂件上（延迟后）显示端点名、电平、来源应用与最近 30 秒电平曲线。
/// 无边框、不抢焦点（WS_EX_NOACTIVATE）；鼠标移入卡片保持显示，移出后由宿主安排隐藏。
/// </summary>
internal sealed class WidgetHoverCard : Form
{
    public sealed record Source(string Name, float Level);

    public sealed class Data
    {
        public string EndpointName = "";
        public float Level;
        public bool IsDefault;
        public List<Source> Sources = new();
        public float[] History = Array.Empty<float>();
    }

    private const int WidthLogical = 300, HeightLogical = 190;

    private Data _data = new();
    private Theme _t = Theme.Resolve();

    public event Action? HoverEnter;
    public event Action? HoverLeave;

    public WidgetHoverCard()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        Text = "AudioRouterWidgetCard";
        BackColor = _t.Card;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        MouseEnter += (_, _) => HoverEnter?.Invoke();
        MouseLeave += (_, _) =>
        {
            if (!ClientRectangle.Contains(PointToClient(Cursor.Position))) HoverLeave?.Invoke();
        };
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= 0x08000000 /* WS_EX_NOACTIVATE */ | 0x00000080 /* WS_EX_TOOLWINDOW */ | 0x00000008 /* WS_EX_TOPMOST */;
            return cp;
        }
    }

    public void UpdateData(Data data)
    {
        _data = data ?? new Data();
        if (Visible) Invalidate();
    }

    /// <summary>显示在挂件上方（空间不足则下方），并限制在挂件所在屏幕的工作区内。</summary>
    public void ShowNear(Rectangle anchor)
    {
        _t = Theme.Resolve();
        float s = Math.Max(0.9f, DeviceDpi / 96f);
        int w = (int)Math.Round(WidthLogical * s), h = (int)Math.Round(HeightLogical * s);
        Size = new Size(w, h);
        var screen = Screen.FromRectangle(anchor);
        var wa = screen.WorkingArea;
        int x = anchor.Left + (anchor.Width - w) / 2;
        int y = anchor.Top - h - (int)Math.Round(8 * s);
        if (y < wa.Top + 4) y = anchor.Bottom + (int)Math.Round(8 * s);
        x = Math.Clamp(x, wa.Left + 4, Math.Max(wa.Left + 4, wa.Right - w - 4));
        y = Math.Clamp(y, wa.Top + 4, Math.Max(wa.Top + 4, wa.Bottom - h - 4));
        Location = new Point(x, y);
        using (var path = RoundedPath(0, 0, w, h, 12f * s)) Region = new Region(path);
        if (!Visible) Show();
        else { TopMost = true; Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        float s = Math.Max(0.9f, DeviceDpi / 96f);
        int w = Width, h = Height;
        var t = _t;
        using (var bg = new SolidBrush(t.Card)) g.FillRectangle(bg, 0, 0, w, h);
        using (var border = new Pen(t.Border, 1f))
        using (var path = RoundedPath(0.5f, 0.5f, w - 1, h - 1, 12f * s))
            g.DrawPath(border, path);

        float pad = 16 * s;
        float x = pad, y = pad;
        using var fSmall = new Font("Microsoft YaHei UI", MathF.Max(9f, MathF.Round(9f * s)), FontStyle.Regular, GraphicsUnit.Pixel);
        using var fTitle = new Font("Microsoft YaHei UI", MathF.Max(12f, MathF.Round(12.5f * s)), FontStyle.Bold, GraphicsUnit.Pixel);
        using var fBig = new Font("Microsoft YaHei UI", MathF.Max(22f, MathF.Round(24f * s)), FontStyle.Bold, GraphicsUnit.Pixel);
        using var muted = new SolidBrush(t.TextSecondary);
        using var text = new SolidBrush(t.Text);

        // 顶端：小标签 + 系统默认 chip
        g.DrawString("任务栏小组件 · 音频电平", fSmall, muted, x, y);
        if (_data.IsDefault)
        {
            string chip = "系统默认";
            var cs = g.MeasureString(chip, fSmall);
            var cr = new RectangleF(w - pad - cs.Width - 12 * s, y - 2 * s, cs.Width + 12 * s, cs.Height + 2 * s);
            using (var cp = RoundedPath(cr.X, cr.Y, cr.Width, cr.Height, cr.Height / 2))
            using (var cb = new SolidBrush(t.AccentSoft)) g.FillPath(cb, cp);
            using (var ab = new SolidBrush(t.Accent)) g.DrawString(chip, fSmall, ab, cr.X + 6 * s, cr.Y + 1 * s);
        }
        y += 20 * s;

        // 大号百分比 + 端点名
        int pct = (int)Math.Round(Math.Clamp(_data.Level, 0f, 1f) * 100);
        string big = pct + "%";
        var bigSize = g.MeasureString(big, fBig);
        g.DrawString(big, fBig, text, x, y - 4 * s);
        string ep = Ellipsis(_data.EndpointName, 16);
        g.DrawString(ep, fTitle, text, x + bigSize.Width + 10 * s, y + 2 * s);
        y += bigSize.Height + 4 * s;

        // 电平条
        float barH = 5 * s;
        using (var track = RoundedPath(x, y, w - pad * 2, barH, barH / 2))
        using (var tb = new SolidBrush(t.Track)) g.FillPath(tb, track);
        float fillW = (w - pad * 2) * Math.Clamp((float)Math.Sqrt(Math.Clamp(_data.Level, 0f, 1f)), 0f, 1f);
        if (fillW > 1f)
        {
            using var fp = RoundedPath(x, y, Math.Max(barH, fillW), barH, barH / 2);
            using var fb = new SolidBrush(t.PeakFill);
            g.FillPath(fb, fp);
        }
        y += barH + 12 * s;

        // 折线图（最近 30 秒）
        float chartH = 46 * s;
        g.DrawString("最近 30 秒电平", fSmall, muted, x, y - 2 * s);
        var plot = new RectangleF(x, y + 16 * s, w - pad * 2, chartH - 16 * s);
        using (var gridPen = new Pen(Color.FromArgb(t.IsDark ? 40 : 30, t.TextSecondary), 1f))
        {
            g.DrawLine(gridPen, plot.Left, plot.Bottom, plot.Right, plot.Bottom);
            g.DrawLine(gridPen, plot.Left, plot.Top + plot.Height / 2, plot.Right, plot.Top + plot.Height / 2);
        }
        var hist = _data.History ?? Array.Empty<float>();
        if (hist.Length >= 2)
        {
            const int slots = 60;
            var pts = new List<PointF>(hist.Length);
            for (int i = 0; i < hist.Length; i++)
            {
                float px = plot.Left + plot.Width * i / (slots - 1);
                float v = MathF.Sqrt(Math.Clamp(hist[i], 0f, 1f));
                float py = plot.Bottom - plot.Height * v;
                pts.Add(new PointF(px, py));
            }
            using (var fillPath = new GraphicsPath())
            {
                fillPath.AddLines(pts.ToArray());
                fillPath.AddLine(pts[^1].X, plot.Bottom, pts[0].X, plot.Bottom);
                fillPath.CloseFigure();
                using var fb = new LinearGradientBrush(new PointF(0, plot.Top), new PointF(0, plot.Bottom),
                    Color.FromArgb(t.IsDark ? 80 : 60, t.Accent), Color.FromArgb(0, t.Accent));
                g.FillPath(fb, fillPath);
            }
            using (var line = new Pen(t.Accent, 1.8f * s) { LineJoin = LineJoin.Round })
                g.DrawLines(line, pts.ToArray());
            var last = pts[^1];
            using var dot = new SolidBrush(t.Accent);
            g.FillEllipse(dot, last.X - 2.5f * s, last.Y - 2.5f * s, 5 * s, 5 * s);
        }
        else
        {
            g.DrawString("等待电平采样…", fSmall, muted, plot.Left, plot.Top + plot.Height / 2 - 8 * s);
        }
        y += chartH + 6 * s;

        // 来源应用
        if (_data.Sources.Count > 0)
        {
            var parts = _data.Sources.Take(3).Select(src => $"{src.Name} {Math.Clamp((int)Math.Round(src.Level * 100), 0, 100)}%");
            g.DrawString("来源：" + Ellipsis(string.Join("  ·  ", parts), 30), fSmall, text, x, y);
        }
        else
        {
            g.DrawString("当前没有正在发声的应用", fSmall, muted, x, y);
        }
        y += 18 * s;
        g.DrawString("左键打开 / 关闭面板  ·  按住左右拖动挂件  ·  右键菜单", fSmall, muted, x, y);
    }

    private static string Ellipsis(string? s, int max)
    {
        s ??= "";
        return s.Length <= max ? s : s[..(max - 1)] + "…";
    }

    private static GraphicsPath RoundedPath(float x, float y, float w, float h, float radius)
    {
        var p = new GraphicsPath();
        float d = Math.Min(radius * 2f, Math.Min(w, h));
        if (d <= 1f) { p.AddRectangle(new RectangleF(x, y, w, h)); return p; }
        p.AddArc(x, y, d, d, 180, 90);
        p.AddArc(x + w - d, y, d, d, 270, 90);
        p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
        p.AddArc(x, y + h - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
