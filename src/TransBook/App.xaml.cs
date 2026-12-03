using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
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
    private OfflineDictionaryService? _offlineDictionary;
    private VocabStore? _vocabStore;
    private CategoryStore? _categoryStore;
    private string? _dataDirectory;
    private SettingsWindow? _settingsWindow;
    private VocabWindow? _vocabWindow;
    private bool _isExiting;
    private bool _crashReported;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;

        _dataDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TransBook");
        LogService.Initialize(_dataDirectory);
        LogService.Info($"TransBook {typeof(App).Assembly.GetName().Version} 启动");
        RegisterGlobalHandlers();

        // 构建/发布后的自检入口：TransBook.exe --check-dict 只验证内置词典是否可用。
        if (e.Args.Contains("--check-dict", StringComparer.OrdinalIgnoreCase))
        {
            var offline = new OfflineDictionaryService();
            var sample = offline.Lookup("significant");
            LogService.Info(
                $"自检：离线词典 {offline.Count} 条；significant={(sample is null ? "未命中" : sample.DirectGloss)}");
            Shutdown();
            return;
        }

        // 只验证主窗口 XAML 能正常加载，不显示窗口、不抢热键。
        if (e.Args.Contains("--check-ui", StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var probe = new MainWindow();
                new WindowInteropHelper(probe).EnsureHandle();
                probe.AllowClose = true;
                probe.Close();
                LogService.Info("自检：主窗口 XAML 加载成功。");
            }
            catch (Exception ex)
            {
                LogService.Error("自检：主窗口 XAML 加载失败。", ex);
            }

            Shutdown();
            return;
        }

        _singleInstance = new SingleInstanceService();
        if (!_singleInstance.TryAcquire())
        {
            Shutdown();
            return;
        }

        _singleInstance.ActivationRequested += (_, _) =>
            Dispatcher.BeginInvoke(() => _mainWindow?.ShowAndActivate(), DispatcherPriority.Normal);

        try
        {
            _configStore = ConfigStore.Load(Path.Combine(_dataDirectory, "config.json"));
            _vocabStore = VocabStore.Load(Path.Combine(_dataDirectory, "vocab.jsonl"));
            _categoryStore = CategoryStore.Load(Path.Combine(_dataDirectory, "categories.json"));
            _cacheStore = TranslationCacheStore.Load(Path.Combine(_dataDirectory, "cache.json"));
        }
        catch (Exception ex)
        {
            LogService.Error("读取本地配置失败", ex);
            MessageBox.Show(
                $"无法读取本地配置。\n{ex.Message}\n\n日志：{LogService.DirectoryPath}",
                "TransBook 配置错误",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown();
            return;
        }

        if (_vocabStore.Warning is { Length: > 0 } vocabWarning)
        {
            LogService.Info(vocabWarning);
        }

        _translator = new BaiduTranslateService();
        _dictionary = new DictionaryService();
        _llmClient = new OpenAiCompatibleClient();
        _offlineDictionary = new OfflineDictionaryService();
        _translationService = new TranslationService(
            _dictionary, _translator, _llmClient, _cacheStore!, _offlineDictionary);
        _mainWindow = new MainWindow();
        _mainWindow.InitializeRuntime(_configStore, _translationService, _vocabStore, _categoryStore);
        _mainWindow.ToggleRequested += (_, _) => _ = ToggleMainWindowAsync();
        _mainWindow.VocabManagerRequested += (_, _) => ShowVocabManager();
        _mainWindow.SettingsRequested += (_, _) => ShowSettings();
        new WindowInteropHelper(_mainWindow).EnsureHandle();

        if (!_mainWindow.InitializeHotkey(_configStore.Config.Hotkey, out var hotkeyError))
        {
            LogService.Error($"热键注册失败：{hotkeyError}");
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
            catch (Exception ex)
            {
                LogService.Error("开机启动设置失败", ex);
                // 开机启动失败不阻止翻译和生词记录，用户可在设置页重试。
            }
        }
    }

    /// <summary>兜住所有未处理异常：写日志、提示一次，避免托盘图标无声消失。</summary>
    private void RegisterGlobalHandlers()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            LogService.Error("UI 线程未处理异常", args.Exception);
            args.Handled = true;
            ReportCrash(args.Exception);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception exception)
            {
                LogService.Error("后台线程未处理异常", exception);
            }
            else
            {
                LogService.Error($"后台线程未处理异常：{args.ExceptionObject}");
            }
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogService.Error("未观察的任务异常", args.Exception);
            args.SetObserved();
        };
    }

    private void ReportCrash(Exception exception)
    {
        if (_crashReported)
        {
            return;
        }

        _crashReported = true;
        MessageBox.Show(
            $"发生了一个未预期的错误，应用会继续运行。\n\n{exception.Message}\n\n详细日志：{LogService.DirectoryPath}",
            "TransBook",
            MessageBoxButton.OK,
            MessageBoxImage.Warning);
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

        if (_configStore is null || _categoryStore is null || _vocabStore is null || _llmClient is null || _translationService is null)
        {
            return;
        }

        _mainWindow?.HidePopup();
        _settingsWindow = new SettingsWindow(
            _configStore,
            _categoryStore,
            _vocabStore,
            _llmClient,
            _translationService,
            TryUpdateHotkey,
            () => _mainWindow?.RefreshCategories());
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            _mainWindow?.RefreshVocabBadge();
        };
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
            LogService.Error("刷新缓存失败", ex);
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
        LogService.Info("退出");
        _cacheStore?.Dispose();
        _translator?.Dispose();
        _dictionary?.Dispose();
        _llmClient?.Dispose();
        _trayIcon?.Dispose();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
