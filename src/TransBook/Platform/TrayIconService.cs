using System.Drawing;
using System.Windows.Forms;

namespace TransBook.Platform;

internal sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly Icon _icon;
    private readonly bool _ownsIcon;

    internal TrayIconService()
    {
        _menu = new ContextMenuStrip();
        _menu.Items.Add("打开", null, (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty));
        _menu.Items.Add("生词本", null, (_, _) => VocabRequested?.Invoke(this, EventArgs.Empty));
        _menu.Items.Add("强制刷新缓存", null, (_, _) => RefreshCacheRequested?.Invoke(this, EventArgs.Empty));
        _menu.Items.Add("设置", null, (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty));
        _menu.Items.Add("退出", null, (_, _) => ExitRequested?.Invoke(this, EventArgs.Empty));

        _icon = TryLoadAppIcon(out var ownsIcon);
        _ownsIcon = ownsIcon;
        _notifyIcon = new NotifyIcon
        {
            Icon = _icon,
            Text = "TransBook",
            ContextMenuStrip = _menu,
            Visible = true
        };
        _notifyIcon.DoubleClick += (_, _) => OpenRequested?.Invoke(this, EventArgs.Empty);
    }

    private static Icon TryLoadAppIcon(out bool ownsIcon)
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(path))
            {
                var icon = Icon.ExtractAssociatedIcon(path);
                if (icon is not null)
                {
                    ownsIcon = true;
                    return icon;
                }
            }
        }
        catch
        {
            // 开发环境下可能拿不到 exe 图标，退回系统图标。
        }

        ownsIcon = false;
        return SystemIcons.Application;
    }

    internal event EventHandler? OpenRequested;
    internal event EventHandler? VocabRequested;
    internal event EventHandler? RefreshCacheRequested;
    internal event EventHandler? SettingsRequested;
    internal event EventHandler? ExitRequested;

    internal void ShowInfo(string message)
    {
        _notifyIcon.ShowBalloonTip(3000, "TransBook", message, ToolTipIcon.Info);
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        if (_ownsIcon)
        {
            _icon.Dispose();
        }
    }
}
