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
    /// <summary>主题：system（跟随系统）/ light / dark。</summary>
    public string ThemeMode { get; set; } = "system";
    /// <summary>任务栏挂件相对默认位置（通知区域左侧）向左的偏移，逻辑像素；由拖动保存，0 = 默认。</summary>
    public int TaskbarWidgetOffset { get; set; }
    /// <summary>鼠标悬停挂件时显示详情卡片（借鉴 BatteryHub 的 hover card）。</summary>
    public bool TaskbarWidgetHoverCard { get; set; } = true;
    /// <summary>悬停卡片延迟毫秒（0 = 立即）。</summary>
    public int TaskbarWidgetHoverDelayMs { get; set; } = 300;
    /// <summary>任务栏小组件动态音频图标大小（逻辑像素，默认 20，范围 12–40；设置页可选 16/20/24/28）。v0.8.1</summary>
    public int TaskbarWidgetSize { get; set; } = 20;
    /// <summary>主窗口上次位置（屏幕物理像素）；null = 尚未保存过，首次打开默认贴通知区域。</summary>
    public int? MainWindowX { get; set; }
    public int? MainWindowY { get; set; }
    /// <summary>桌面小组件位置（屏幕物理像素）；null = 默认（通知区域上方，浮在桌面）。v0.8.0</summary>
    public int? WidgetX { get; set; }
    public int? WidgetY { get; set; }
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
    /// <summary>写入 Run 的静默启动参数：开机自启时不弹出面板（默认双击启动会弹出）。</summary>
    public const string SilentArgument = "--autostart";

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
            key.SetValue(ValueName, "\"" + exe + "\" " + SilentArgument, RegistryValueKind.String);
        }
        else
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    /// <summary>
    /// 旧版本（≤0.6.3）写入的 Run 值是 "exe"（无参数）。升级后首次启动时给指向当前 exe 的旧条目补上 --autostart，
    /// 避免下次开机自启时弹出面板。只迁移指向当前 exe 的条目，不动用户自定义的其他目标。
    /// </summary>
    public static void EnsureSilentFlag(string? currentExe = null)
    {
        try
        {
            string? cmd = GetCommand();
            if (string.IsNullOrWhiteSpace(cmd)) return;
            if (cmd.Contains(SilentArgument, StringComparison.OrdinalIgnoreCase)) return;
            string? exe = string.IsNullOrEmpty(currentExe) ? Environment.ProcessPath : currentExe;
            if (string.IsNullOrEmpty(exe)) return;
            if (!string.Equals(cmd.Trim(), "\"" + exe + "\"", StringComparison.OrdinalIgnoreCase)) return;
            SetEnabled(true, exe);
        }
        catch
        {
            // 迁移失败不影响使用（最坏情况是开机时多弹一次面板）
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
