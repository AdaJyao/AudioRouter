using System.Drawing;
using System.Windows.Forms;

namespace AudioRouter.Tray;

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

    public override Color MenuItemSelected => _t.IsDark ? Color.FromArgb(0x3C, 0x3E, 0x4A) : Color.FromArgb(0xE3, 0xEC, 0xFE);
    public override Color MenuItemBorder => _t.Accent;
    public override Color MenuBorder => _t.IsDark ? Color.FromArgb(0x3C, 0x3E, 0x48) : _t.Border;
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
}
