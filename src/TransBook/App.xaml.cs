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

        // 只验证窗口 XAML 能正常加载，不显示窗口、不抢热键。
        if (e.Args.Contains("--check-ui", StringComparer.OrdinalIgnoreCase))
        {
            RunUiSelfCheck();
            Shutdown();
            return;
        }

        // 发音链路自检：下载音频 → 本地播放 → 失败回退系统朗读，全程写入日志。
        if (e.Args.Contains("--check-audio", StringComparer.OrdinalIgnoreCase))
        {
            RunAudioSelfCheck(e.Args);
            Shutdown();
            return;
        }

        // UI 截图自检：把三个窗口离屏渲染成 PNG，用于确认布局没有被改坏。
        if (e.Args.Contains("--check-shot", StringComparer.OrdinalIgnoreCase))
        {
            RunScreenshotSelfCheck(e.Args);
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
        _mainWindow.InitializeRuntime(_configStore, _translationService, _vocabStore, _categoryStore, _dataDirectory);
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

    /// <summary>三个窗口逐个实例化但不显示，确认 XAML、样式资源和事件绑定都能正常加载。</summary>
    private void RunUiSelfCheck()
    {
        TranslationCacheStore? cache = null;
        try
        {
            var configStore = ConfigStore.Load(Path.Combine(_dataDirectory!, "config.json"));
            var vocabStore = VocabStore.Load(Path.Combine(_dataDirectory!, "vocab.jsonl"));
            var categoryStore = CategoryStore.Load(Path.Combine(_dataDirectory!, "categories.json"));
            cache = TranslationCacheStore.Load(Path.Combine(Path.GetTempPath(), $"transbook-check-{Guid.NewGuid():N}.json"));
            using var dictionary = new DictionaryService();
            using var baidu = new BaiduTranslateService();
            using var llm = new OpenAiCompatibleClient();
            var translation = new TranslationService(dictionary, baidu, llm, cache, new OfflineDictionaryService());

            var main = new MainWindow();
            main.InitializeRuntime(configStore, translation, vocabStore, categoryStore, _dataDirectory!);
            new WindowInteropHelper(main).EnsureHandle();
            main.AllowClose = true;
            main.Close();
            LogService.Info("自检：主窗口 XAML 加载成功。");

            var settings = new SettingsWindow(
                configStore,
                categoryStore,
                vocabStore,
                llm,
                translation,
                _ => (true, string.Empty),
                () => { });
            new WindowInteropHelper(settings).EnsureHandle();
            settings.Close();
            LogService.Info("自检：设置窗口 XAML 加载成功。");

            var vocab = new VocabWindow(vocabStore, categoryStore);
            new WindowInteropHelper(vocab).EnsureHandle();
            vocab.Close();
            LogService.Info($"自检：生词本窗口 XAML 加载成功（{vocabStore.Entries.Count} 个词条）。");
        }
        catch (Exception ex)
        {
            LogService.Error("自检：窗口 XAML 加载失败。", ex);
        }
        finally
        {
            cache?.Dispose();
        }
    }

    /// <summary>把三个窗口离屏渲染成 PNG，用于快速确认布局没有被改坏。</summary>
    private void RunScreenshotSelfCheck(string[] args)
    {
        var index = Array.FindIndex(args, arg => string.Equals(arg, "--check-shot", StringComparison.OrdinalIgnoreCase));
        var outputDirectory = index >= 0 && index + 1 < args.Length && !args[index + 1].StartsWith("--", StringComparison.Ordinal)
            ? args[index + 1]
            : Path.Combine(Path.GetTempPath(), "TransBook-shots");

        TranslationCacheStore? cache = null;
        var windows = new List<Window>();
        try
        {
            Directory.CreateDirectory(outputDirectory);
            var configStore = ConfigStore.Load(Path.Combine(_dataDirectory!, "config.json"));
            var vocabStore = VocabStore.Load(Path.Combine(_dataDirectory!, "vocab.jsonl"));
            var categoryStore = CategoryStore.Load(Path.Combine(_dataDirectory!, "categories.json"));
            cache = TranslationCacheStore.Load(Path.Combine(Path.GetTempPath(), $"transbook-shot-{Guid.NewGuid():N}.json"));
            using var dictionary = new DictionaryService();
            using var baidu = new BaiduTranslateService();
            using var llm = new OpenAiCompatibleClient();
            var translation = new TranslationService(dictionary, baidu, llm, cache, new OfflineDictionaryService());

            var main = new MainWindow();
            main.InitializeRuntime(configStore, translation, vocabStore, categoryStore, _dataDirectory!);
            var settings = new SettingsWindow(
                configStore, categoryStore, vocabStore, llm, translation,
                _ => (true, string.Empty), () => { });
            var vocab = new VocabWindow(vocabStore, categoryStore);
            windows.AddRange(new Window[] { main, settings, vocab });

            var names = new[] { "main", "settings", "vocab" };
            for (var i = 0; i < windows.Count; i++)
            {
                var window = windows[i];
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.ShowInTaskbar = false;
                window.Left = -20000;
                window.Top = -20000;
                window.Show();
                window.UpdateLayout();

                // 窗口 Show 之后还要等一次布局和渲染，否则截到的是布局前的尺寸。
                for (var pass = 0; pass < 3; pass++)
                {
                    Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                    Thread.Sleep(120);
                    window.UpdateLayout();
                }

                var path = Path.Combine(outputDirectory, names[i] + ".png");
                SaveWindowSnapshot(window, path);
                LogService.Info($"自检：{names[i]} 截图已保存到 {path}");
                window.Close();
            }
        }
        catch (Exception ex)
        {
            LogService.Error("自检：截图失败。", ex);
        }
        finally
        {
            foreach (var window in windows)
            {
                try
                {
                    window.Close();
                }
                catch (Exception ex) when (ex is InvalidOperationException)
                {
                    // 已关闭。
                }
            }

            cache?.Dispose();
        }
    }

    private static void SaveWindowSnapshot(Window window, string path)
    {
        if (window.Content is not FrameworkElement content)
        {
            LogService.Error($"自检：窗口没有内容，跳过截图 {window.GetType().Name}。");
            return;
        }

        // 直接把根元素渲染到 (0,0) 会带上它的 Margin 偏移，右侧被裁掉一条；
        // 截图前临时清零，让整块内容落在位图范围内。
        var margin = content.Margin;
        content.Margin = new Thickness(0);
        window.UpdateLayout();

        var width = (int)Math.Ceiling(content.ActualWidth);
        var height = (int)Math.Ceiling(content.ActualHeight);
        if (width < 1 || height < 1)
        {
            content.Margin = margin;
            LogService.Error($"自检：窗口内容尺寸异常，跳过截图 {window.GetType().Name}。");
            return;
        }

        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(
            width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(content);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using (var stream = File.Create(path))
        {
            encoder.Save(stream);
        }

        content.Margin = margin;
        window.UpdateLayout();
    }

    /// <summary>发音链路自检：真的下载一次音频并尝试本地播放，结果写进日志。</summary>
    private void RunAudioSelfCheck(string[] args)
    {
        var index = Array.FindIndex(args, arg => string.Equals(arg, "--check-audio", StringComparison.OrdinalIgnoreCase));
        var word = index >= 0 && index + 1 < args.Length && !args[index + 1].StartsWith("--", StringComparison.Ordinal)
            ? args[index + 1]
            : "hello";

        var audio = new AudioPlaybackService(Path.Combine(_dataDirectory!, "audio"));
        var frame = new DispatcherFrame();
        var finished = false;
        var timer = new DispatcherTimer(
            TimeSpan.FromSeconds(20),
            DispatcherPriority.Normal,
            (_, _) => frame.Continue = false,
            Dispatcher.CurrentDispatcher);

        Dispatcher.InvokeAsync(async () =>
        {
            try
            {
                var result = await audio.PlayAsync(word, null);
                LogService.Info($"自检：发音 {word} → {result.Outcome} {result.Message}");
            }
            catch (Exception ex)
            {
                LogService.Error("自检：发音失败。", ex);
            }
            finally
            {
                finished = true;
                timer.Stop();
                frame.Continue = false;
            }
        });

        timer.Start();
        Dispatcher.PushFrame(frame);
        if (!finished)
        {
            LogService.Error("自检：发音超时（20 秒）。");
        }

        audio.Dispose();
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
