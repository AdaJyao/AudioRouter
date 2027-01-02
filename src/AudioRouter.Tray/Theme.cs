using System.Drawing;
using AudioRouter.Core;
using Microsoft.Win32;

namespace AudioRouter.Tray;

/// <summary>明/暗两套配色；默认跟随系统（AppsUseLightTheme），可用环境变量 AUDIOROUTER_THEME=light|dark 强制（测试/截图用）。</summary>
internal sealed class Theme
{
    public bool IsDark;
    public Color Bg, Card, CardHover, Border, Divider, Text, TextSecondary, TextMuted;
    public Color Accent, AccentSoft, Track, Button, ButtonHover, ButtonBorder, Knob;
    public Color Green, GreenSoft, Amber, AmberSoft, Red, RedSoft, Gray, GraySoft, Blue, BlueSoft;
    public Color PeakTrack, PeakFill;

    private static Color C(uint rgb) => Color.FromArgb(255, (int)((rgb >> 16) & 0xFF), (int)((rgb >> 8) & 0xFF), (int)(rgb & 0xFF));

    public static bool SystemPrefersLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", writable: false);
            if (key?.GetValue("AppsUseLightTheme") is int v) return v != 0;
            return true;
        }
        catch
        {
            return true;
        }
    }

    public static bool PreferLight()
    {
        string? forced = Environment.GetEnvironmentVariable("AUDIOROUTER_THEME");
        if (string.Equals(forced, "light", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(forced, "dark", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            string mode = SettingsStore.Load().ThemeMode ?? "system";
            if (string.Equals(mode, "light", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(mode, "dark", StringComparison.OrdinalIgnoreCase)) return false;
        }
        catch { }
        return SystemPrefersLight();
    }

    /// <summary>任务栏挂件配色跟随“Windows 模式”（SystemUsesLightTheme），与任务栏本身颜色一致。</summary>
    public static bool TaskbarPrefersLight()
    {
        string? forced = Environment.GetEnvironmentVariable("AUDIOROUTER_THEME");
        if (string.Equals(forced, "light", StringComparison.OrdinalIgnoreCase)) return true;
        if (string.Equals(forced, "dark", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", writable: false);
            if (key?.GetValue("SystemUsesLightTheme") is int v) return v != 0;
        }
        catch { }
        return SystemPrefersLight();
    }

    public static Theme Resolve() => Build(PreferLight());

    public static Theme Build(bool light)
    {
        if (light)
        {
            return new Theme
            {
                IsDark = false,
                Bg = C(0xF3F4F6), Card = C(0xFFFFFF), CardHover = C(0xF8F9FB), Border = C(0xE3E6EC), Divider = C(0xE8EAEF),
                Text = C(0x1B1D22), TextSecondary = C(0x5B6170), TextMuted = C(0x8A90A0),
                Accent = C(0x2563EB), AccentSoft = C(0xE3ECFE), Track = C(0xDCE0E7),
                Button = C(0xF1F3F7), ButtonHover = C(0xE7EBF1), ButtonBorder = C(0xDDE1E8), Knob = C(0xFFFFFF),
                Green = C(0x15803D), GreenSoft = C(0xE6F6EC), Amber = C(0xB45309), AmberSoft = C(0xFEF1DD),
                Red = C(0xDC2626), RedSoft = C(0xFDECEC), Gray = C(0x6B7280), GraySoft = C(0xEDEFF3),
                Blue = C(0x2563EB), BlueSoft = C(0xE3ECFE), PeakTrack = C(0xE2E6EC), PeakFill = C(0x16A34A),
            };
        }

        return new Theme
        {
            IsDark = true,
            Bg = C(0x17181C), Card = C(0x202127), CardHover = C(0x25262D), Border = C(0x2C2E36), Divider = C(0x23242B),
            Text = C(0xF1F2F4), TextSecondary = C(0xA2A7B3), TextMuted = C(0x7C8190),
            Accent = C(0x5B8DEF), AccentSoft = C(0x263448), Track = C(0x34363F),
            Button = C(0x2A2C33), ButtonHover = C(0x34363F), ButtonBorder = C(0x3A3D47), Knob = C(0xFFFFFF),
            Green = C(0x4CD07D), GreenSoft = C(0x1E3A2B), Amber = C(0xF2A93B), AmberSoft = C(0x3D2F19),
            Red = C(0xFF6B6B), RedSoft = C(0x3F2224), Gray = C(0x9AA0AC), GraySoft = C(0x2A2C33),
            Blue = C(0x8AB4F8), BlueSoft = C(0x243247), PeakTrack = C(0x34363F), PeakFill = C(0x4CD07D),
        };
    }
}
