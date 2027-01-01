using System.Drawing;
using System.Windows.Forms;

namespace AudioRouter.Tray;

internal static class Program
{
    /// <summary>再次启动时用来通知已有实例「把浮窗弹出来」的命名事件（每会话）。</summary>
    public const string ShowEventName = @"Local\AudioRouter.Tray.Show";

    [STAThread]
    private static void Main(string[] args)
    {
        var single = new Mutex(true, @"Local\AudioRouter.Tray", out bool first);
        if (!first)
        {
            // 已有实例在运行：通知它弹出现有浮窗，而不是静默退出（否则再次双击 exe 看起来毫无反应）
            for (int i = 0; i < 25; i++)
            {
                try
                {
                    using var show = EventWaitHandle.OpenExisting(ShowEventName);
                    show.Set();
                    break;
                }
                catch (WaitHandleCannotBeOpenedException)
                {
                    Thread.Sleep(100); // 首个实例可能还在启动，稍等重试
                }
                catch
                {
                    break;
                }
            }
            single.Dispose();
            return;
        }

        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        // EnableVisualStyles 会在 %TEMP% 下写临时清单文件；受限环境（沙箱/无写权限的 TEMP）下失败也应能启动，
        // 视觉样式只是外观，失败时退回经典样式即可。
        try { Application.EnableVisualStyles(); } catch { }
        Application.SetCompatibleTextRenderingDefault(false);
        try { Application.SetDefaultFont(new Font("Microsoft YaHei UI", 9f)); } catch { }

        // 双击 exe（无参数）默认弹出面板：Win11 会把新托盘图标收进溢出区，只驻留托盘会让人以为没打开。
        // --autostart（开机自启写入的）/ --silent / --no-show 只驻留托盘，不弹面板。--show 保留（与默认相同）。
        bool silent = args.Any(a => string.Equals(a, "--autostart", StringComparison.OrdinalIgnoreCase)
                                 || string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase)
                                 || string.Equals(a, "--no-show", StringComparison.OrdinalIgnoreCase));
        bool showOnStart = !silent;
        var context = new TrayAppContext(showOnStart, single);
        Application.Run(context);
        try { single.Dispose(); } catch { }
    }
}
