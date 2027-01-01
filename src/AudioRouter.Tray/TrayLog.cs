using AudioRouter.Core;

namespace AudioRouter.Tray;

internal static class TrayLog
{
    public static void Write(string message)
    {
        try
        {
            File.AppendAllText(Path.Combine(RulesStore.DataDir, "ui.log"), $"{DateTimeOffset.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
        }
        catch { }
    }
}
