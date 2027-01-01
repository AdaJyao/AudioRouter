using System.Drawing;
using System.Windows.Forms;
using AudioRouter.Core;

namespace AudioRouter.Tray;

/// <summary>更新下载进度窗口（模态）：显示百分比，可取消；下载结束返回 OK/Cancel/Abort。</summary>
internal sealed class UpdateProgressForm : Form
{
    private readonly string _version;
    private readonly UpdateAsset _asset;
    private readonly string _dest;
    private readonly CancellationTokenSource _cts = new();
    private readonly Label _label;
    private readonly ProgressBar _bar;
    private readonly Button _cancel;
    private bool _done;

    public string? ErrorMessage { get; private set; }

    public UpdateProgressForm(string version, UpdateAsset asset, string dest)
    {
        _version = version;
        _asset = asset;
        _dest = dest;
        var t = Theme.Resolve();

        Text = "AudioRouter 更新";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(400, 128);
        BackColor = t.Bg;
        ForeColor = t.Text;
        Font = new Font("Microsoft YaHei UI", 9f);

        _label = new Label
        {
            Text = $"正在下载更新 v{version}… 0%",
            AutoSize = false,
            Location = new Point(18, 16),
            Size = new Size(364, 22),
            ForeColor = t.Text,
            BackColor = t.Bg,
        };
        _bar = new ProgressBar
        {
            Location = new Point(18, 46),
            Size = new Size(364, 22),
            Minimum = 0,
            Maximum = 100,
            Style = ProgressBarStyle.Continuous,
            Value = 0,
        };
        _cancel = new Button
        {
            Text = "取消",
            Location = new Point(306, 84),
            Size = new Size(76, 30),
            FlatStyle = FlatStyle.Flat,
            BackColor = t.Button,
            ForeColor = t.Text,
        };
        _cancel.FlatAppearance.BorderColor = t.ButtonBorder;
        _cancel.Click += (_, _) => { _cts.Cancel(); };

        Controls.Add(_label);
        Controls.Add(_bar);
        Controls.Add(_cancel);

        FormClosing += (_, e) =>
        {
            if (_done) return;
            e.Cancel = true;
            _cts.Cancel();
        };
        Shown += async (_, _) => await RunAsync();
    }

    private async Task RunAsync()
    {
        try
        {
            var progress = new Progress<int>(p =>
            {
                _bar.Value = Math.Clamp(p, 0, 100);
                _label.Text = $"正在下载更新 v{_version}… {p}%";
            });
            await UpdateService.DownloadAsync(_asset.Url!, _dest, _asset.Size, progress, _cts.Token);
            _done = true;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (OperationCanceledException)
        {
            _done = true;
            DialogResult = DialogResult.Cancel;
            Close();
        }
        catch (Exception ex)
        {
            ErrorMessage = ex.Message;
            _done = true;
            DialogResult = DialogResult.Abort;
            Close();
        }
    }
}
