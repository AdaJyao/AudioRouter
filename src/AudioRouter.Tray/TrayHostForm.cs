using System.Windows.Forms;

namespace AudioRouter.Tray;

/// <summary>隐藏窗口：接收托盘回调消息与 TaskbarCreated 广播。</summary>
internal sealed class TrayHostForm : Form
{
    private readonly int _taskbarCreatedMessage;

    public event Action? LeftClick;
    public event Action? RightClick;
    public event Action? TaskbarRestarted;

    public TrayHostForm()
    {
        _taskbarCreatedMessage = NativeMethods.RegisterWindowMessageW("TaskbarCreated");
        ShowInTaskbar = false;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Location = new Point(-32000, -32000);
        Size = new Size(1, 1);
        Text = "AudioRouterTrayHost";
    }

    protected override void WndProc(ref Message m)
    {
        if (_taskbarCreatedMessage != 0 && m.Msg == _taskbarCreatedMessage)
        {
            TaskbarRestarted?.Invoke();
        }
        else if (m.Msg == NativeMethods.CallbackMessage)
        {
            int mouse = (int)(m.LParam.ToInt64() & 0xFFFF);
            if (mouse == NativeMethods.WM_LBUTTONUP) LeftClick?.Invoke();
            else if (mouse == NativeMethods.WM_RBUTTONUP) RightClick?.Invoke();
        }
        base.WndProc(ref m);
    }
}
