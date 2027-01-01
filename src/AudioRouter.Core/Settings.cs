using System.Text.Json;
using Microsoft.Win32;

namespace AudioRouter.Core;

public sealed class AppSettings
{
    public int Version { get; set; } = 1;
    public bool HintShown { get; set; }
    public bool AutoCheckUpdates { get; set; } = true;
    public string? LastUpdateCheck { get; set; }
    public bool ShowTaskbarWidget { get; set; } = true;
    public bool TaskbarWidgetLabels { get; set; }
}

public static class SettingsStore
{
    public static string SettingsPath => Path.Combine(RulesStore.DataDir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath)) return new AppSettings();
            return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), RulesStore.JsonOptions) ?? new AppSettings();
        }
        catch
        {
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings) => RulesStore.WriteJsonAtomic(SettingsPath, settings);
}

/// <summary>开机自启：当前用户 HKCU Run 键（普通权限，无需管理员）。</summary>
public static class Autostart
{
    public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "AudioRouter";

    public static bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) is string s && !string.IsNullOrWhiteSpace(s);
        }
        catch
        {
            return false;
        }
    }

    public static string? GetCommand()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) as string;
        }
        catch
        {
            return null;
        }
    }

    public static void SetEnabled(bool enabled, string? exePath = null)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                        ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        if (key == null) throw new InvalidOperationException("无法打开 HKCU Run 注册表键");
        if (enabled)
        {
            string exe = string.IsNullOrWhiteSpace(exePath)
                ? (Environment.ProcessPath ?? throw new InvalidOperationException("无法确定当前可执行文件路径"))
                : exePath!;
            if (!File.Exists(exe)) throw new FileNotFoundException("自启目标不存在：" + exe, exe);
            if (!IsGuiSubsystem(exe))
                throw new InvalidOperationException("目标程序不是 GUI 程序（会在启动时弹出控制台窗口），已拒绝写入自启：" + exe);
            key.SetValue(ValueName, "\"" + exe + "\"", RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    /// <summary>检查目标 exe 是否为 GUI 子系统（WinExe）。控制台程序（dotnet.exe、CLI 等）写进 Run 会在开机时弹出控制台窗口。</summary>
    public static bool IsGuiSubsystem(string exePath)
    {
        try
        {
            using var fs = new FileStream(exePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var br = new BinaryReader(fs);
            fs.Position = 0x3C;
            int peOffset = br.ReadInt32();
            fs.Position = peOffset + 24 + 68;
            ushort subsystem = br.ReadUInt16();
            return subsystem == 2; // IMAGE_SUBSYSTEM_WINDOWS_GUI
        }
        catch
        {
            return false;
        }
    }
}
