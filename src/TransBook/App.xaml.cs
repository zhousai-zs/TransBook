using System.IO;
using System.Windows;
using System.Windows.Interop;
using TransBook.Platform;
using TransBook.Services;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;

namespace TransBook;

public partial class App : System.Windows.Application
{
    private SingleInstanceService? _singleInstance;
    private TrayIconService? _trayIcon;
    private MainWindow? _mainWindow;
    private ConfigStore? _configStore;
    private BaiduTranslateService? _translator;
    private VocabStore? _vocabStore;
    private CategoryStore? _categoryStore;
    private string? _dataDirectory;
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

        try
        {
            var dataDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "TransBook");
            _dataDirectory = dataDirectory;
            _configStore = ConfigStore.Load(Path.Combine(dataDirectory, "config.json"));
            _vocabStore = VocabStore.Load(Path.Combine(dataDirectory, "vocab.jsonl"));
            _categoryStore = CategoryStore.Load(Path.Combine(dataDirectory, "categories.json"));
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"无法读取本地配置。\n{ex.Message}",
                "TransBook 配置错误",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown();
            return;
        }

        _translator = new BaiduTranslateService();
        _mainWindow = new MainWindow();
        _mainWindow.InitializeRuntime(_configStore, _translator, _vocabStore, _categoryStore);
        _mainWindow.ToggleRequested += (_, _) => _ = ToggleMainWindowAsync();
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
        _trayIcon.OpenRequested += (_, _) => _mainWindow.ShowAndActivate();
        _trayIcon.SettingsRequested += (_, _) => ShowSettingsPlaceholder();
        _trayIcon.ExitRequested += (_, _) => ExitApplication();
    }

    private async Task ToggleMainWindowAsync()
    {
        if (_mainWindow is null)
        {
            return;
        }

        if (_mainWindow.IsVisible)
        {
            _mainWindow.HidePopup();
            return;
        }

        await _mainWindow.ShowAndCaptureAsync();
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
        _translator?.Dispose();
        _trayIcon?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
