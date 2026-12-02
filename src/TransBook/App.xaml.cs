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
    private DictionaryService? _dictionary;
    private BaiduTranslateService? _translator;
    private OpenAiCompatibleClient? _llmClient;
    private TranslationCacheStore? _cacheStore;
    private TranslationService? _translationService;
    private VocabStore? _vocabStore;
    private CategoryStore? _categoryStore;
    private string? _dataDirectory;
    private SettingsWindow? _settingsWindow;
    private VocabWindow? _vocabWindow;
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
            _cacheStore = TranslationCacheStore.Load(Path.Combine(dataDirectory, "cache.json"));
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
        _dictionary = new DictionaryService();
        _llmClient = new OpenAiCompatibleClient();
        _translationService = new TranslationService(_dictionary, _translator, _llmClient, _cacheStore!);
        _mainWindow = new MainWindow();
        _mainWindow.InitializeRuntime(_configStore, _translationService, _vocabStore, _categoryStore);
        _mainWindow.ToggleRequested += (_, _) => _ = ToggleMainWindowAsync();
        _mainWindow.VocabManagerRequested += (_, _) => ShowVocabManager();
        new WindowInteropHelper(_mainWindow).EnsureHandle();

        if (!_mainWindow.InitializeHotkey(_configStore.Config.Hotkey, out var hotkeyError))
        {
            MessageBox.Show(
                hotkeyError,
                "TransBook 热键",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        _trayIcon = new TrayIconService();
        _trayIcon.OpenRequested += (_, _) => _mainWindow.ShowAndActivate();
        _trayIcon.VocabRequested += (_, _) => ShowVocabManager();
        _trayIcon.RefreshCacheRequested += (_, _) => RefreshCache();
        _trayIcon.SettingsRequested += (_, _) => ShowSettings();
        _trayIcon.ExitRequested += (_, _) => ExitApplication();

        if (_configStore.Config.AutoStart)
        {
            try
            {
                AutoStartService.SetEnabled(true);
            }
            catch (Exception)
            {
                // 开机启动失败不阻止翻译和生词记录，用户可在设置页重试。
            }
        }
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

    private void ShowSettings()
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }

        if (_configStore is null || _categoryStore is null || _vocabStore is null || _llmClient is null)
        {
            return;
        }

        _mainWindow?.HidePopup();
        _settingsWindow = new SettingsWindow(
            _configStore,
            _categoryStore,
            _vocabStore,
            _llmClient,
            TryUpdateHotkey,
            () => _mainWindow?.RefreshCategories());
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
    }

    private void ShowVocabManager()
    {
        if (_vocabWindow is not null)
        {
            _vocabWindow.Activate();
            return;
        }

        if (_vocabStore is null || _categoryStore is null)
        {
            return;
        }

        _mainWindow?.HidePopup();
        _vocabWindow = new VocabWindow(_vocabStore, _categoryStore);
        _vocabWindow.Closed += (_, _) =>
        {
            _vocabWindow = null;
            _mainWindow?.RefreshVocabBadge();
        };
        _vocabWindow.Show();
    }

    private void RefreshCache()
    {
        if (_cacheStore is null)
        {
            return;
        }

        try
        {
            var backupPath = _cacheStore.ArchiveAndReset();
            var message = backupPath.Length > 0
                ? $"缓存已备份为 {Path.GetFileName(backupPath)}，并重建为空缓存。"
                : "缓存文件不存在，已新建空缓存。";
            _trayIcon?.ShowInfo(message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(
                "刷新缓存失败，请检查数据目录是否被占用。",
                "TransBook",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private (bool Succeeded, string Error) TryUpdateHotkey(string hotkey)
    {
        var error = string.Empty;
        var succeeded = _mainWindow?.UpdateHotkey(hotkey, out error) ?? false;
        return (succeeded, error);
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
        _dictionary?.Dispose();
        _llmClient?.Dispose();
        _trayIcon?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
