using System.Drawing;
using System.Windows.Forms;
using AudioRouter.Core;

namespace AudioRouter.Tray;

/// <summary>
/// 设置窗口（BatteryHub 风格设置页）：外观（主题）、系统（开机自启、自动检查更新）、
/// 任务栏挂件（显示、端点短名、悬停卡片、悬停延迟、重置位置）、更新与关于。
/// 改动即时保存并回调宿主刷新。
/// </summary>
internal sealed class SettingsForm : Form
{
    private readonly Action _onChanged;
    private readonly Action _onResetWidget;
    private readonly Action _onCheckUpdates;
    private readonly Theme _t;
    private bool _loading = true;

    private ComboBox _theme = null!, _hoverDelay = null!;
    private CheckBox _autostart = null!, _autoUpdate = null!, _showWidget = null!, _labels = null!, _hoverCard = null!;

    public SettingsForm(Action onChanged, Action onResetWidget, Action onCheckUpdates)
    {
        _onChanged = onChanged;
        _onResetWidget = onResetWidget;
        _onCheckUpdates = onCheckUpdates;
        _t = Theme.Resolve();
        Text = "AudioRouter 设置";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.None;
        ClientSize = new Size(470, 660);
        Font = new Font("Microsoft YaHei UI", 9.5f);
        BackColor = _t.Bg;
        ForeColor = _t.Text;

        var s = SettingsStore.Load();
        var flow = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true,
            Padding = new Padding(22, 16, 22, 16), BackColor = _t.Bg,
        };
        Controls.Add(flow);

        Label Header(string text) => new()
        {
            Text = text, AutoSize = true, Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold), ForeColor = _t.Text,
            Margin = new Padding(0, 16, 0, 2),
        };
        Label Hint(string text) => new()
        {
            Text = text, AutoSize = true, ForeColor = _t.TextSecondary, Font = new Font("Microsoft YaHei UI", 8.5f),
            MaximumSize = new Size(420, 0), Margin = new Padding(0, 0, 0, 4),
        };

        flow.Controls.Add(new Label
        {
            Text = "设置", AutoSize = true, Font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold), ForeColor = _t.Text,
            Margin = new Padding(0, 0, 0, 2),
        });
        flow.Controls.Add(Hint("界面参考 BatteryHub：任务栏挂件可拖动、悬停看详情；这里集中管理外观、系统与挂件选项。"));

        // ---------- 外观 ----------
        flow.Controls.Add(Header("外观"));
        flow.Controls.Add(Hint("主题作用于面板与设置窗口；任务栏挂件始终跟随任务栏本身的明暗，保证可读。"));
        _theme = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, BackColor = _t.Card, ForeColor = _t.Text };
        _theme.Items.AddRange(new object[] { "跟随系统", "浅色", "深色" });
        _theme.SelectedIndex = s.ThemeMode == "light" ? 1 : s.ThemeMode == "dark" ? 2 : 0;
        _theme.SelectedIndexChanged += (_, _) => Save(x => x.ThemeMode = _theme.SelectedIndex == 1 ? "light" : _theme.SelectedIndex == 2 ? "dark" : "system");
        flow.Controls.Add(_theme);

        // ---------- 系统 ----------
        flow.Controls.Add(Header("系统"));
        _autostart = new CheckBox
        {
            Text = "开机自启（当前用户，静默驻留托盘）", AutoSize = true, Checked = Autostart.IsEnabled(),
            ForeColor = _t.Text, BackColor = _t.Bg, Margin = new Padding(0, 4, 0, 2),
        };
        _autostart.CheckedChanged += (_, _) =>
        {
            if (_loading) return;
            try { Autostart.SetEnabled(_autostart.Checked, Environment.ProcessPath); }
            catch (Exception ex)
            {
                MessageBox.Show(this, "设置开机自启失败：" + ex.Message, "AudioRouter", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                _loading = true;
                _autostart.Checked = Autostart.IsEnabled();
                _loading = false;
            }
        };
        flow.Controls.Add(_autostart);
        _autoUpdate = new CheckBox
        {
            Text = "自动检查更新（启动后约 9 秒检查，每 24 小时一次，只提醒）", AutoSize = true, Checked = s.AutoCheckUpdates,
            ForeColor = _t.Text, BackColor = _t.Bg, Margin = new Padding(0, 2, 0, 2),
        };
        _autoUpdate.CheckedChanged += (_, _) => Save(x => x.AutoCheckUpdates = _autoUpdate.Checked);
        flow.Controls.Add(_autoUpdate);

        // ---------- 任务栏挂件 ----------
        flow.Controls.Add(Header("任务栏挂件"));
        flow.Controls.Add(Hint("通知区域左侧每个正在发声的端点一个环形电平；按住挂件左右拖动可调整位置（自动记住），悬停显示详情卡片。"));
        _showWidget = new CheckBox { Text = "显示任务栏挂件", AutoSize = true, Checked = s.ShowTaskbarWidget, ForeColor = _t.Text, BackColor = _t.Bg, Margin = new Padding(0, 2, 0, 2) };
        _showWidget.CheckedChanged += (_, _) => Save(x => x.ShowTaskbarWidget = _showWidget.Checked);
        flow.Controls.Add(_showWidget);
        _labels = new CheckBox { Text = "在环形旁显示端点短名（会增加挂件宽度）", AutoSize = true, Checked = s.TaskbarWidgetLabels, ForeColor = _t.Text, BackColor = _t.Bg, Margin = new Padding(0, 2, 0, 2) };
        _labels.CheckedChanged += (_, _) => Save(x => x.TaskbarWidgetLabels = _labels.Checked);
        flow.Controls.Add(_labels);
        _hoverCard = new CheckBox { Text = "悬停挂件时显示详情卡片（端点、电平、来源应用、30 秒曲线）", AutoSize = true, Checked = s.TaskbarWidgetHoverCard, ForeColor = _t.Text, BackColor = _t.Bg, Margin = new Padding(0, 2, 0, 2) };
        _hoverCard.CheckedChanged += (_, _) => Save(x => x.TaskbarWidgetHoverCard = _hoverCard.Checked);
        flow.Controls.Add(_hoverCard);
        flow.Controls.Add(new Label { Text = "悬停卡片延迟", AutoSize = true, ForeColor = _t.TextSecondary, Margin = new Padding(0, 6, 0, 2) });
        _hoverDelay = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200, BackColor = _t.Card, ForeColor = _t.Text };
        _hoverDelay.Items.AddRange(new object[] { "立即", "300 毫秒", "500 毫秒", "1 秒" });
        int[] delays = { 0, 300, 500, 1000 };
        _hoverDelay.SelectedIndex = Array.IndexOf(delays, s.TaskbarWidgetHoverDelayMs) is int di && di >= 0 ? di : 1;
        _hoverDelay.SelectedIndexChanged += (_, _) => Save(x => x.TaskbarWidgetHoverDelayMs = delays[Math.Max(0, _hoverDelay.SelectedIndex)]);
        flow.Controls.Add(_hoverDelay);
        var reset = MakeButton("重置挂件位置（回到通知区域左侧）", _t, 260);
        reset.Margin = new Padding(0, 8, 0, 2);
        reset.Click += (_, _) => { try { _onResetWidget(); } catch { } };
        flow.Controls.Add(reset);

        // ---------- 更新与关于 ----------
        flow.Controls.Add(Header("更新与关于"));
        string ver = typeof(TrayAppContext).Assembly.GetName().Version?.ToString(3) ?? "?";
        flow.Controls.Add(new Label { Text = $"AudioRouter {ver}  ·  github.com/AdaJyao/AudioRouter", AutoSize = true, ForeColor = _t.TextSecondary, Margin = new Padding(0, 2, 0, 4) });
        var check = MakeButton("检查更新…", _t, 140);
        check.Click += (_, _) => { try { Close(); _onCheckUpdates(); } catch { } };
        flow.Controls.Add(check);

        flow.Controls.Add(new Label { Text = " ", AutoSize = true });
        var close = MakeButton("关闭", _t, 100);
        close.Click += (_, _) => Close();
        flow.Controls.Add(close);

        _loading = false;
    }

    private static Button MakeButton(string text, Theme t, int width) => new()
    {
        Text = text, Width = width, Height = 32, FlatStyle = FlatStyle.Flat, BackColor = t.Button, ForeColor = t.Text, Cursor = Cursors.Hand,
        FlatAppearance = { BorderColor = t.ButtonBorder, BorderSize = 1 },
    };

    private void Save(Action<AppSettings> mutate)
    {
        if (_loading) return;
        try
        {
            var cur = SettingsStore.Load();
            mutate(cur);
            SettingsStore.Save(cur);
            TrayLog.Write("settings changed");
        }
        catch (Exception ex)
        {
            TrayLog.Write("settings save failed: " + ex.Message);
        }
        try { _onChanged(); } catch { }
    }
}
