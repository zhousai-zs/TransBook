using System.Drawing;
using System.Windows.Forms;

namespace TransBook.Platform;

internal sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;

    internal TrayIconService()
    {
        _menu = new ContextMenuStrip();
        _menu.Items.Add("打开", null, (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty));
        _menu.Items.Add("生词本", null, (_, _) => VocabRequested?.Invoke(this, EventArgs.Empty));
        _menu.Items.Add("设置", null, (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty));
        _menu.Items.Add("退出", null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));

        _notifyIcon = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "TransBook",
            ContextMenuStrip = _menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);
    }

    internal event EventHandler? OpenRequested;
    internal event EventHandler? VocabRequested;
    internal event EventHandler? SettingsRequested;
    internal event EventHandler? ExitRequested;

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
    }
}
