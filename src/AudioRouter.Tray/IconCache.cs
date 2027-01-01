using System.Drawing;
using System.Windows.Forms;

namespace AudioRouter.Tray;

internal static class IconCache
{
    private static readonly Dictionary<string, Icon> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static Icon Get(string? exePath, string name)
    {
        string key = !string.IsNullOrEmpty(exePath) ? exePath! : "name:" + name;
        lock (Cache)
        {
            if (Cache.TryGetValue(key, out var cached)) return cached;
            Icon? icon = null;
            try
            {
                if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
                    icon = Icon.ExtractAssociatedIcon(exePath);
            }
            catch { }
            icon ??= SystemIcons.Application;
            Cache[key] = icon;
            return icon;
        }
    }
}
