using System.Drawing;
using System.Windows.Forms;

namespace AudioRouter.Tray;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        var single = new Mutex(true, @"Local\AudioRouter.Tray", out bool first);
        if (!first)
        {
            single.Dispose();
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try { Application.SetDefaultFont(new Font("Microsoft YaHei UI", 9f)); } catch { }

        bool showOnStart = args.Any(a => string.Equals(a, "--show", StringComparison.OrdinalIgnoreCase));
        var context = new TrayAppContext(showOnStart, single);
        Application.Run(context);
        try { single.Dispose(); } catch { }
    }
}
