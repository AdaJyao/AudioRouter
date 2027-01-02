using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace AudioRouter.Tray;

/// <summary>BatteryHub 风格的圆角菜单渲染：圆角背景 + 细边框、圆角悬停高亮、内缩分隔线、Segoe Fluent 箭头。</summary>
internal sealed class RoundMenuRenderer : ToolStripProfessionalRenderer
{
    private readonly Theme _t;

    public RoundMenuRenderer(Theme theme) : base(new ThemedColorTable(theme))
    {
        _t = theme;
        RoundedEdges = false;
    }

    private static float S(ToolStrip ts) => Math.Max(1f, ts.DeviceDpi / 96f);

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(_t.Card);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = S(e.ToolStrip);
        using var pen = new Pen(_t.Border, 1f);
        using var p = Rounded(0.5f, 0.5f, e.ToolStrip.Width - 1f, e.ToolStrip.Height - 1f, 10f * s);
        g.DrawPath(pen, p);
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        if (!e.Item.Selected || !e.Item.Enabled) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        float s = S(e.ToolStrip);
        float pad = (e.Item is ToolStripMenuItem ? 3f : 1.5f) * s;
        var r = new RectangleF(pad, 1f, Math.Max(1f, e.Item.Width - pad * 2f), Math.Max(1f, e.Item.Height - 2f));
        using var p = Rounded(r.X, r.Y, r.Width, r.Height, 6f * s);
        using var b = new SolidBrush(_t.IsDark ? Color.FromArgb(0x31, 0x34, 0x3E) : Color.FromArgb(0xE7, 0xEB, 0xF1));
        g.FillPath(b, p);
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        var g = e.Graphics;
        float s = S(e.ToolStrip);
        using var pen = new Pen(_t.Divider, 1f);
        int y = e.Item.Height / 2;
        g.DrawLine(pen, (int)(11 * s), y, e.Item.Width - (int)(11 * s), y);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        float s = 1f;
        try { s = Math.Max(1f, e.Graphics.DpiX / 96f); } catch { }
        using var f = new Font(MenuStyle.IconFamily(), MathF.Max(8f, MathF.Round(9f * s)), FontStyle.Regular, GraphicsUnit.Pixel);
        bool enabled = e.Item?.Enabled ?? true;
        TextRenderer.DrawText(e.Graphics, "\uE76C", f, e.ArrowRectangle, enabled ? _t.TextSecondary : _t.TextMuted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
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
}

internal sealed class ThemedMenuRenderer : ToolStripProfessionalRenderer
{
    public ThemedMenuRenderer(ProfessionalColorTable table) : base(table)
    {
        RoundedEdges = false;
    }
}

internal sealed class ThemedColorTable : ProfessionalColorTable
{
    private readonly Theme _t;

    public ThemedColorTable(Theme theme) { _t = theme; }

    public override Color MenuItemSelected => _t.IsDark ? Color.FromArgb(0x30, 0x33, 0x3D) : Color.FromArgb(0xE7, 0xEB, 0xF1);
    public override Color MenuItemBorder => _t.Card;
    public override Color MenuBorder => _t.Border;
    public override Color ToolStripDropDownBackground => _t.Card;
    public override Color ImageMarginGradientBegin => _t.Card;
    public override Color ImageMarginGradientMiddle => _t.Card;
    public override Color ImageMarginGradientEnd => _t.Card;
    public override Color SeparatorDark => _t.Divider;
    public override Color SeparatorLight => _t.Card;
    public override Color CheckBackground => _t.Accent;
    public override Color CheckSelectedBackground => _t.Accent;
}

internal static class MenuStyle
{
    private static string? _iconFamily;

    public static string IconFamily()
    {
        if (_iconFamily != null) return _iconFamily;
        try { _iconFamily = FontFamily.Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets"; }
        catch { _iconFamily = "Segoe MDL2 Assets"; }
        return _iconFamily;
    }

    private static float Scale()
    {
        try { using var g = Graphics.FromHwnd(IntPtr.Zero); return Math.Max(1f, g.DpiX / 96f); } catch { return 1f; }
    }

    private static int Px(float logical) => (int)Math.Round(logical * Scale());

    public static ContextMenuStrip Create(Theme theme)
    {
        var menu = new ContextMenuStrip
        {
            ShowCheckMargin = false,
            ShowImageMargin = false,
            BackColor = theme.Card,
            ForeColor = theme.Text,
        };
        Apply(menu, theme);
        return menu;
    }

    public static void Apply(ContextMenuStrip menu, Theme theme)
    {
        menu.Renderer = new ThemedMenuRenderer(new ThemedColorTable(theme));
        menu.BackColor = theme.Card;
        menu.ForeColor = theme.Text;
        foreach (ToolStripItem item in menu.Items)
        {
            item.ForeColor = item.Enabled ? theme.Text : theme.TextMuted;
        }
    }

    public static ToolStripMenuItem Item(string text, Theme theme, bool enabled = true)
        => new(text) { ForeColor = enabled ? theme.Text : theme.TextMuted, Enabled = enabled };

    /// <summary>BatteryHub 风格圆角菜单（带图标栏）：图标列 + 圆角高亮 + 内缩分隔线 + Fluent 子菜单箭头。</summary>
    public static ContextMenuStrip CreateRounded(Theme theme)
    {
        float s = Scale();
        int icon = Px(18);
        var menu = new ContextMenuStrip
        {
            ShowCheckMargin = false,
            ShowImageMargin = true,
            BackColor = theme.Card,
            ForeColor = theme.Text,
            ImageScalingSize = new Size(icon, icon),
            Padding = new Padding(Px(6), Px(6), Px(6), Px(6)),
            DropShadowEnabled = true,
            AutoSize = true,
        };
        ApplyRounded(menu, theme);
        return menu;
    }

    public static void ApplyRounded(ContextMenuStrip menu, Theme theme)
    {
        var renderer = new RoundMenuRenderer(theme);
        StyleDropDown(menu, theme, renderer);
        StyleItems(menu.Items, theme, renderer);
    }

    private static void StyleItems(ToolStripItemCollection items, Theme theme, ToolStripRenderer renderer)
    {
        foreach (ToolStripItem item in items)
        {
            item.ForeColor = item.Enabled ? theme.Text : theme.TextMuted;
            if (item is ToolStripMenuItem mi)
            {
                mi.Padding = new Padding(Px(3), Px(6), Px(3), Px(6));
                mi.Font = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Regular);
                if (mi.DropDownItems.Count > 0)
                {
                    StyleDropDown(mi.DropDown, theme, renderer);
                    StyleItems(mi.DropDownItems, theme, renderer);
                }
            }
        }
    }

    private static void StyleDropDown(ToolStripDropDown dd, Theme theme, ToolStripRenderer renderer)
    {
        dd.Renderer = renderer;
        dd.BackColor = theme.Card;
        dd.ForeColor = theme.Text;
        if (dd is ToolStripDropDownMenu dm)
        {
            dm.ShowCheckMargin = false;
            dm.ShowImageMargin = true;
            dm.ImageScalingSize = new Size(Px(18), Px(18));
            dm.Padding = new Padding(Px(6), Px(6), Px(6), Px(6));
        }
        void Round()
        {
            try
            {
                if (dd.Width <= 2 || dd.Height <= 2) return;
                float s = Math.Max(1f, dd.DeviceDpi / 96f);
                using var p = RoundedPath(0, 0, dd.Width, dd.Height, 10f * s);
                dd.Region = new Region(p);
            }
            catch { }
        }
        dd.SizeChanged += (_, _) => Round();
        dd.Opened += (_, _) => Round();
    }

    /// <summary>用 Segoe Fluent Icons（回退 MDL2）生成透明底菜单图标位图。</summary>
    public static Bitmap? Icon(string glyph, Color color)
    {
        try
        {
            float s = Scale();
            int size = Px(18);
            var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            using var f = new Font(IconFamily(), MathF.Max(8f, MathF.Round(11.5f * s)), FontStyle.Regular, GraphicsUnit.Pixel);
            using var b = new SolidBrush(color);
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(glyph, f, b, new RectangleF(0, 0, size, size), sf);
            return bmp;
        }
        catch { return null; }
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
