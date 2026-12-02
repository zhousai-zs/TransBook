using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using TransBook.Platform;

namespace TransBook;

public partial class MainWindow : Window
{
    private HotkeyManager? _hotkeyManager;
    private HwndSource? _windowSource;

    public MainWindow()
    {
        InitializeComponent();
    }

    internal bool AllowClose { get; set; }

    internal event EventHandler? ToggleRequested;

    internal bool InitializeHotkey(out string errorMessage)
    {
        var handle = new WindowInteropHelper(this).Handle;
        _windowSource = HwndSource.FromHwnd(handle);
        _windowSource?.AddHook(WindowMessageHook);

        _hotkeyManager = new HotkeyManager(handle);
        _hotkeyManager.HotkeyPressed += (_, _) => ToggleRequested?.Invoke(this, EventArgs.Empty);
        return _hotkeyManager.TryRegister(out errorMessage);
    }

    private IntPtr WindowMessageHook(
        IntPtr hwnd,
        int message,
        IntPtr wParam,
        IntPtr lParam,
        ref bool handled)
    {
        if (message == NativeMethods.WmHotkey)
        {
            _hotkeyManager?.HandleMessage(message, wParam);
            handled = true;
        }

        return IntPtr.Zero;
    }

    protected override void OnKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Hide();
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);

        if (IsVisible && !AllowClose)
        {
            Hide();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _hotkeyManager?.Dispose();
        _windowSource?.RemoveHook(WindowMessageHook);
        base.OnClosed(e);
    }
}
