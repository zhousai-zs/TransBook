using System.Windows;
using System.Windows.Interop;
using TransBook.Platform;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;

namespace TransBook;

public partial class App : System.Windows.Application
{
    private SingleInstanceService? _singleInstance;
    private TrayIconService? _trayIcon;
    private MainWindow? _mainWindow;
    private bool _isExiting;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        _singleInstance = new SingleInstanceService();
        if (!_singleInstance.TryAcquire())
        {
            Shutdown();
            return;
        }

        _mainWindow = new MainWindow();
        _mainWindow.ToggleRequested += (_, _) => ToggleMainWindow();
        new WindowInteropHelper(_mainWindow).EnsureHandle();

        if (!_mainWindow.InitializeHotkey(out var hotkeyError))
        {
            MessageBox.Show(
                hotkeyError,
                "TransBook 热键",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        _trayIcon = new TrayIconService();
        _trayIcon.OpenRequested += (_, _) => ShowMainWindow();
        _trayIcon.SettingsRequested += (_, _) => ShowSettingsPlaceholder();
        _trayIcon.ExitRequested += (_, _) => ExitApplication();
    }

    private void ToggleMainWindow()
    {
        if (_mainWindow is null)
        {
            return;
        }

        if (_mainWindow.IsVisible)
        {
            _mainWindow.Hide();
            return;
        }

        ShowMainWindow();
    }

    private void ShowMainWindow()
    {
        if (_mainWindow is null)
        {
            return;
        }

        if (!_mainWindow.IsVisible)
        {
            _mainWindow.Show();
        }

        _mainWindow.WindowState = WindowState.Normal;
        _mainWindow.Activate();
    }

    private static void ShowSettingsPlaceholder()
    {
        MessageBox.Show(
            "设置功能将在 M4 提供。",
            "TransBook 设置",
            MessageBoxButton.OK,
            MessageBoxImage.Information);
    }

    private void ExitApplication()
    {
        if (_isExiting)
        {
            return;
        }

        _isExiting = true;
        _trayIcon?.Dispose();

        if (_mainWindow is not null)
        {
            _mainWindow.AllowClose = true;
            _mainWindow.Close();
        }

        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _trayIcon?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
