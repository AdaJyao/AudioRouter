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
        // EnableVisualStyles 会在 %TEMP% 下写临时清单文件；受限环境（沙箱/无写权限的 TEMP）下失败也应能启动，
        // 视觉样式只是外观，失败时退回经典样式即可。
        try { Application.EnableVisualStyles(); } catch { }
        Application.SetCompatibleTextRenderingDefault(false);
        try { Application.SetDefaultFont(new Font("Microsoft YaHei UI", 9f)); } catch { }

        bool showOnStart = args.Any(a => string.Equals(a, "--show", StringComparison.OrdinalIgnoreCase));
        var context = new TrayAppContext(showOnStart, single);
        Application.Run(context);
        try { single.Dispose(); } catch { }
    }
}
