using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TransBook.Models;
using TransBook.Platform;
using TransBook.Services;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace TransBook;

public partial class MainWindow : Window
{
    private readonly System.Windows.Media.Brush _accentBrush;
    private readonly System.Windows.Media.Brush _textBrush;
    private readonly System.Windows.Media.Brush _mutedBrush;
    private readonly System.Windows.Media.Brush _lineBrush;
    private readonly System.Windows.Media.Brush _cardBrush;

    private HotkeyManager? _hotkeyManager;
    private HwndSource? _windowSource;
    private ConfigStore? _configStore;
    private TranslationService? _translator;
    private VocabStore? _vocabStore;
    private CategoryStore? _categoryStore;
    private AudioPlaybackService? _audio;
    private CancellationTokenSource? _currentQueryCts;
    private int _queryVersion;
    private bool _captureInProgress;
    private bool _suppressAutoHide;
    private TranslationSource _lastSource = TranslationSource.Auto;

    public MainWindow()
    {
        InitializeComponent();

        // 颜色只以 XAML 资源为准，避免代码与样式各写一份后慢慢漂移。
        _accentBrush = (System.Windows.Media.Brush)FindResource("AccentBrush");
        _textBrush = (System.Windows.Media.Brush)FindResource("TextBrush");
        _mutedBrush = (System.Windows.Media.Brush)FindResource("MutedBrush");
        _lineBrush = (System.Windows.Media.Brush)FindResource("LineBrush");
        _cardBrush = (System.Windows.Media.Brush)FindResource("CardBrush");
    }

    internal bool AllowClose { get; set; }

    internal event EventHandler? ToggleRequested;

    internal event EventHandler? VocabManagerRequested;

    internal event EventHandler? SettingsRequested;

    internal string LastText { get; private set; } = string.Empty;

    internal bool HasSuccessfulQuery { get; private set; }

    internal string? LastAudioUrl { get; private set; }

    internal string LastSpokenText { get; private set; } = string.Empty;

    internal void InitializeRuntime(
        ConfigStore configStore,
        TranslationService translator,
        VocabStore vocabStore,
        CategoryStore categoryStore,
        string dataDirectory)
    {
        _configStore = configStore;
        _translator = translator;
        _vocabStore = vocabStore;
        _categoryStore = categoryStore;
        _audio = new AudioPlaybackService(Path.Combine(dataDirectory, "audio"));
        RestoreWindowBounds();
        RefreshCategories();
        RefreshVocabBadge();

        if (vocabStore.Warning is { Length: > 0 } warning)
        {
            StatusText.Text = warning;
        }
    }

    /// <summary>恢复上次的位置和尺寸；超出当前屏幕范围时回退到居中，避免窗口出现在已拔掉的显示器上。</summary>
    private void RestoreWindowBounds()
    {
        var config = _configStore?.Config;
        if (config is null ||
            config.WindowWidth < MinWidth ||
            config.WindowHeight < MinHeight)
        {
            return;
        }

        var left = config.WindowLeft;
        var top = config.WindowTop;
        var width = config.WindowWidth;
        var height = config.WindowHeight;

        var visible = left < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth
                      && left + width > SystemParameters.VirtualScreenLeft
                      && top < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight
                      && top + height > SystemParameters.VirtualScreenTop;
        if (!visible)
        {
            return;
        }

        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = left;
        Top = top;
        Width = width;
        Height = height;
    }

    private void SaveWindowBounds()
    {
        var config = _configStore?.Config;
        if (config is null || WindowState != WindowState.Normal || !IsVisible)
        {
            return;
        }

        if (Math.Abs(config.WindowLeft - Left) < 0.5 &&
            Math.Abs(config.WindowTop - Top) < 0.5 &&
            Math.Abs(config.WindowWidth - Width) < 0.5 &&
            Math.Abs(config.WindowHeight - Height) < 0.5)
        {
            return;
        }

        config.WindowLeft = Left;
        config.WindowTop = Top;
        config.WindowWidth = Width;
        config.WindowHeight = Height;
        try
        {
            _configStore!.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 位置保存失败不影响使用。
        }
    }

    internal void RefreshVocabBadge()
    {
        VocabButton.Content = $"生词本 · {_vocabStore?.Entries.Count ?? 0}";
        UpdateSavedBadge();
    }

    private void UpdateSavedBadge()
    {
        if (_vocabStore is null || !HasSuccessfulQuery || string.IsNullOrWhiteSpace(LastText))
        {
            SavedBadge.Visibility = Visibility.Collapsed;
            return;
        }

        var entries = _vocabStore.FindWord(LastText);
        if (entries.Count == 0)
        {
            SavedBadge.Visibility = Visibility.Collapsed;
            return;
        }

        SavedBadgeText.Text = "已收录 · " + string.Join("、", entries.Select(entry => entry.Category).Distinct());
        SavedBadge.Visibility = Visibility.Visible;
    }

    internal void RefreshCategories()
    {
        if (_categoryStore is null)
        {
            return;
        }

        CategoryBox.ItemsSource = _categoryStore.Categories;
        var selected = _configStore?.Config.LastSelectedCategory ?? CategoryStore.DefaultCategory;
        CategoryBox.SelectedItem = _categoryStore.Categories.Contains(selected)
            ? selected
            : CategoryStore.DefaultCategory;
    }

    internal bool InitializeHotkey(string hotkey, out string errorMessage)
    {
        var handle = new WindowInteropHelper(this).Handle;
        _windowSource = HwndSource.FromHwnd(handle);
        _windowSource?.AddHook(WindowMessageHook);

        _hotkeyManager = new HotkeyManager(handle);
        _hotkeyManager.HotkeyPressed += (_, _) => ToggleRequested?.Invoke(this, EventArgs.Empty);
        return _hotkeyManager.TryRegister(hotkey, out errorMessage);
    }

    internal bool UpdateHotkey(string hotkey, out string errorMessage)
    {
        if (_hotkeyManager is null)
        {
            errorMessage = "热键服务尚未初始化。";
            return false;
        }

        return _hotkeyManager.TryRegister(hotkey, out errorMessage);
    }

    internal async Task ShowAndCaptureAsync()
    {
        if (_captureInProgress)
        {
            return;
        }

        _captureInProgress = true;
        try
        {
            var capture = await SelectionCaptureService.CaptureAsync(CancellationToken.None);
            ShowAndActivate();

            if (!capture.HasSelection)
            {
                // 没有选中内容时只唤醒窗口，保留上一次的输入、译文和释义。
                if (capture.SkipReason.Length > 0)
                {
                    StatusText.Text = capture.SkipReason;
                }
                else if (string.IsNullOrWhiteSpace(QueryInput.Text) && !HasSuccessfulQuery)
                {
                    StatusText.Text = "未检测到选中文本，请输入要翻译的内容。";
                }

                QueryInput.Focus();
                return;
            }

            QueryInput.Text = capture.Text;
            QueryInput.SelectAll();
            await QueryAsync(capture.Text, CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
            // 隐藏或退出时取消抓取，不显示错误。
        }
        finally
        {
            _captureInProgress = false;
        }
    }

    internal void ShowAndActivate()
    {
        RefreshVocabBadge();
        if (!IsVisible)
        {
            Show();
        }

        WindowState = WindowState.Normal;
        Activate();
        QueryInput.Focus();
    }

    internal void HidePopup()
    {
        SaveWindowBounds();
        _suppressAutoHide = false;
        _audio?.Stop();
        CancelCurrentQuery();
        SetBusy(false);
        if (IsVisible)
        {
            Hide();
        }
    }

    private async Task QueryAsync(
        string text,
        CancellationToken cancellationToken,
        TranslationSource requestedSource = TranslationSource.Auto)
    {
        if (_configStore is null || _translator is null)
        {
            return;
        }

        text = text.Trim();
        if (text.Length == 0)
        {
            StatusText.Text = "请输入需要翻译的内容。";
            return;
        }

        CancelCurrentQuery();
        SavePanel.Visibility = Visibility.Collapsed;
        var kind = TextClassifier.Classify(text);
        if (kind == TextKind.Unsupported)
        {
            ResetResultArea();
            HasSuccessfulQuery = false;
            LastText = text;
            StatusText.Text = "目前只支持英文内容，选中中文、日文等文本时不会翻译。";
            return;
        }

        SaveButton.IsEnabled = false;
        using var queryCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _currentQueryCts = queryCts;
        var version = _queryVersion;
        HasSuccessfulQuery = false;
        LastText = text;
        LastAudioUrl = null;
        ResetResultArea();
        StatusText.Text = "查询中…";
        SetBusy(true);

        try
        {
            var result = await _translator.TranslateAsync(text, _configStore.Config, queryCts.Token, requestedSource);

            if (version != _queryVersion)
            {
                return;
            }

            if (!result.Succeeded)
            {
                StatusText.Text = result.ErrorMessage;
                return;
            }

            RenderResult(text, result);
            _lastSource = result.Source;
            SourceText.Text = DescribeSource(result.Source);
            SourceBar.Visibility = Visibility.Visible;
            var canSave = kind is TextKind.Word or TextKind.Phrase;
            HasSuccessfulQuery = canSave;
            UpdateSavedBadge();
            SavePanel.Visibility = canSave ? Visibility.Visible : Visibility.Collapsed;
            SaveButton.IsEnabled = canSave;
            var statusParts = new List<string>();
            if (result.Warning.Length > 0)
            {
                statusParts.Add(result.Warning);
            }

            if (result.FromCache)
            {
                statusParts.Add("来自本地缓存");
            }

            var savedEntries = canSave ? _vocabStore?.FindWord(text).ToList() ?? new List<VocabEntry>() : new List<VocabEntry>();
            if (savedEntries.Count > 0)
            {
                statusParts.Add("生词本已收录：" + string.Join("、", savedEntries.Select(entry => $"{entry.Category}×{entry.Hits}")));
            }

            if (!canSave)
            {
                statusParts.Add("句子仅翻译，不保存");
            }

            StatusText.Text = string.Join(" · ", statusParts);
            if (canSave)
            {
                SaveButton.Focus();
            }
        }
        catch (OperationCanceledException) when (queryCts.IsCancellationRequested)
        {
            // 用户切换了查询或隐藏了窗口，属于正常流程。
        }
        catch (Exception ex)
        {
            // 任何意外都不能让 async void 把进程带崩，只提示并记日志。
            LogService.Error("查询过程发生异常。", ex);
            if (version == _queryVersion)
            {
                StatusText.Text = $"查询失败：{ex.Message}";
            }
        }
        finally
        {
            if (ReferenceEquals(_currentQueryCts, queryCts))
            {
                _currentQueryCts = null;
            }

            if (version == _queryVersion)
            {
                SetBusy(false);
            }
        }
    }

    private void ResetResultArea()
    {
        EmptyHint.Visibility = Visibility.Visible;
        SavedBadge.Visibility = Visibility.Collapsed;
        WordHeaderPanel.Visibility = Visibility.Collapsed;
        SensesPanel.Children.Clear();
        ResultText.Text = string.Empty;
        ResultText.Visibility = Visibility.Collapsed;
        MeaningPanel.Visibility = Visibility.Collapsed;
        MeaningBox.Text = string.Empty;
        SourceBar.Visibility = Visibility.Collapsed;
        _lastSource = TranslationSource.Auto;
    }

    private void RenderResult(string text, TranslationResult result)
    {
        EmptyHint.Visibility = Visibility.Collapsed;
        if (result.Details is { } details)
        {
            WordText.Text = details.Word;
            PhoneticText.Text = details.Phonetic;
            LastSpokenText = details.Word;
            LastAudioUrl = details.AudioUrl.Length > 0 ? details.AudioUrl : null;
            SpeakButton.Visibility = Visibility.Visible;
            WordHeaderPanel.Visibility = Visibility.Visible;
            if (details.DirectGloss.Length > 0)
            {
                SensesPanel.Children.Add(CreateText(details.DirectGloss, 21, _accentBrush, FontWeights.SemiBold, new Thickness(0, 4, 0, 2)));
            }

            if (details.Usage.Length > 0)
            {
                SensesPanel.Children.Add(CreateText($"用法：{details.Usage}", 12.5, _mutedBrush, FontWeights.Normal, new Thickness(0, 2, 0, 8)));
            }

            foreach (var group in details.Groups)
            {
                SensesPanel.Children.Add(CreateText(group.PartOfSpeech, 12, _accentBrush, FontWeights.SemiBold, new Thickness(0, 10, 0, 4)));
                foreach (var sense in group.Senses)
                {
                    SensesPanel.Children.Add(CreateSenseCard(sense));
                }
            }
        }
        else
        {
            ResultText.Text = result.Text;
            ResultText.Visibility = Visibility.Visible;
        }

        MeaningBox.Text = result.Text;
        MeaningPanel.Visibility = Visibility.Visible;
    }

    private TextBlock CreateText(
        string text,
        double fontSize,
        System.Windows.Media.Brush foreground,
        FontWeight weight,
        Thickness margin)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            Foreground = foreground,
            FontWeight = weight,
            Margin = margin,
            TextWrapping = TextWrapping.Wrap
        };
    }

    private UIElement CreateSenseCard(Sense sense)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        panel.Children.Add(CreateText(sense.DefinitionZh, 15, _textBrush, FontWeights.SemiBold, new Thickness(0, 0, 0, 2)));
        panel.Children.Add(CreateText(sense.DefinitionEn, 12.5, _mutedBrush, FontWeights.Normal, new Thickness(0, 0, 0, 0)));
        if (sense.ExampleEn.Length > 0)
        {
            panel.Children.Add(CreateText($"{sense.ExampleEn}", 12.5, _mutedBrush, FontWeights.Normal, new Thickness(0, 6, 0, 0)));
            if (sense.ExampleZh.Length > 0)
            {
                panel.Children.Add(CreateText(sense.ExampleZh, 12.5, _mutedBrush, FontWeights.Normal, new Thickness(0, 1, 0, 0)));
            }
        }

        return new Border
        {
            Background = _cardBrush,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 8),
            Child = panel
        };
    }

    private void CancelCurrentQuery()
    {
        _queryVersion++;
        _currentQueryCts?.Cancel();
    }

    private void SetBusy(bool isBusy)
    {
        QueryButton.IsEnabled = !isBusy;
        QueryButton.Content = isBusy ? "查询中" : "翻译";
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        SaveCurrentWord();
    }

    private void SaveCurrentWord()
    {
        if (_vocabStore is null || !HasSuccessfulQuery)
        {
            return;
        }

        var result = _vocabStore.Save(
            LastText,
            MeaningBox.Text,
            CategoryBox.SelectedItem?.ToString() ?? CategoryStore.DefaultCategory);
        StatusText.Text = result.Message;

        if (result.Status == VocabSaveStatus.Failed)
        {
            return;
        }

        // 保存后不禁用按钮：用户可以继续修改释义或换分类再保存一次（会覆盖释义并累加次数）。
        StatusText.Text = result.Status == VocabSaveStatus.Added
            ? "已保存 ✓ 窗口保持打开，按 Esc 隐藏"
            : "已更新为最新释义 ✓（次数 +1），按 Esc 隐藏";
        HasSuccessfulQuery = true;
        UpdateSavedBadge();
        RefreshVocabBadge();
    }

    private void CategoryBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_configStore is null || CategoryBox.SelectedItem is null)
        {
            return;
        }

        _configStore.Config.LastSelectedCategory = CategoryBox.SelectedItem.ToString()!;
        try
        {
            _configStore.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = "无法保存默认分类选择。";
        }
    }

    private void Input_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is WpfTextBox { Parent: Border border })
        {
            border.BorderBrush = _accentBrush;
        }
    }

    private void Input_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is WpfTextBox { Parent: Border border })
        {
            border.BorderBrush = _lineBrush;
        }
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        HidePopup();
    }

    private void VocabButton_Click(object sender, RoutedEventArgs e)
    {
        VocabManagerRequested?.Invoke(this, EventArgs.Empty);
    }

    private async void SpeakButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(LastSpokenText))
        {
            StatusText.Text = "没有可朗读的内容。";
            return;
        }

        if (_audio is null)
        {
            StatusText.Text = "发音服务尚未初始化。";
            return;
        }

        var button = SpeakButton;
        var originalContent = button.Content;
        button.IsEnabled = false;
        button.Content = "🔊 播放中…";
        try
        {
            var result = await _audio.PlayAsync(LastSpokenText, LastAudioUrl);
            if (result.Outcome == AudioOutcome.Failed)
            {
                StatusText.Text = result.Message;
            }
            else if (result.Outcome == AudioOutcome.SystemSpeech)
            {
                StatusText.Text = "在线音频不可用，已改用系统朗读。";
            }
        }
        catch (Exception ex)
        {
            LogService.Error("发音失败。", ex);
            StatusText.Text = $"发音失败：{ex.Message}";
        }
        finally
        {
            button.Content = originalContent;
            button.IsEnabled = true;
        }
    }

    private void ReswitchButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = BuildSourceMenu();
        menu.PlacementTarget = ReswitchButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.HorizontalOffset = -120;

        // 菜单是独立窗口，弹出时主窗口会触发 Deactivated。若不拦住自动隐藏，
        // 菜单会连同窗口一起消失，表现为「点换源没反应」。
        _suppressAutoHide = true;
        menu.Closed += (_, _) => _suppressAutoHide = false;
        menu.IsOpen = true;
    }

    /// <summary>换源菜单：列出四种来源，当前来源打勾，未配置凭据的引擎置灰。</summary>
    private ContextMenu BuildSourceMenu()
    {
        var menu = new ContextMenu { MinWidth = 250, FontSize = 13 };
        var config = _configStore?.Config;
        if (config is null)
        {
            return menu;
        }

        var offlineCount = _translator?.OfflineEntryCount ?? 0;
        AddSourceItem(
            menu,
            "内置离线词典",
            "本地 · 零延迟",
            TranslationSource.Offline,
            offlineCount > 0);
        AddSourceItem(
            menu,
            "百度翻译",
            "在线 · 按字符计费",
            TranslationSource.Baidu,
            config.BaiduAppId.Length > 0 && (config.BaiduApiKey.Length > 0 || config.BaiduAppKey.Length > 0));
        AddSourceItem(
            menu,
            $"PackyAPI · {config.PackyModel}",
            "在线 · 按 token 计费",
            TranslationSource.PackyApi,
            config.PackyApiKey.Length > 0);
        AddSourceItem(
            menu,
            $"DeepSeek · {config.DeepSeekModel}",
            "在线 · 按 token 计费",
            TranslationSource.DeepSeek,
            config.DeepSeekApiKey.Length > 0);

        menu.Items.Add(new Separator());

        var setDefault = new MenuItem
        {
            Header = "把当前来源设为默认",
            ToolTip = "写入设置，下次翻译默认使用该来源",
            IsEnabled = _lastSource != TranslationSource.Auto
        };
        setDefault.Click += (_, _) => SetCurrentSourceAsDefault();
        menu.Items.Add(setDefault);

        var openSettings = new MenuItem { Header = "打开设置…" };
        openSettings.Click += (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty);
        menu.Items.Add(openSettings);

        return menu;
    }

    private void AddSourceItem(
        ContextMenu menu,
        string title,
        string hint,
        TranslationSource source,
        bool enabled)
    {
        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = title, FontSize = 13 });
        header.Children.Add(new TextBlock
        {
            Text = enabled ? hint : "未配置，去设置里填写",
            FontSize = 11,
            Foreground = _mutedBrush,
            Margin = new Thickness(0, 2, 0, 0)
        });

        var item = new MenuItem
        {
            Header = header,
            IsCheckable = true,
            IsChecked = _lastSource == source,
            IsEnabled = enabled
        };
        item.Click += async (_, _) => await RetranslateWithAsync(source);
        menu.Items.Add(item);
    }

    /// <summary>用指定来源重译当前内容，不改变全局设置。</summary>
    private async Task RetranslateWithAsync(TranslationSource source)
    {
        var text = QueryInput.Text.Trim();
        if (text.Length == 0)
        {
            text = LastText;
        }

        if (text.Length == 0)
        {
            return;
        }

        if (source == TranslationSource.Offline && _translator is not null &&
            !_translator.HasOfflineEntry(text))
        {
            StatusText.Text = TextClassifier.Classify(text) == TextKind.Word
                ? $"内置离线词典没有收录 “{text}”，换在线来源试试。"
                : "内置离线词典只收录单词，短语和句子需要在线翻译。";
            return;
        }

        await QueryAsync(text, CancellationToken.None, source);
    }

    private void SetCurrentSourceAsDefault()
    {
        if (_configStore is null)
        {
            return;
        }

        var config = _configStore.Config;
        switch (_lastSource)
        {
            case TranslationSource.Offline:
                config.PreferOfflineDictionary = true;
                break;
            case TranslationSource.Baidu:
            case TranslationSource.PackyApi:
            case TranslationSource.DeepSeek:
                config.PreferOfflineDictionary = false;
                config.TranslationEngine = _lastSource switch
                {
                    TranslationSource.PackyApi => "packy",
                    TranslationSource.DeepSeek => "deepseek",
                    _ => "baidu"
                };
                break;
            default:
                return;
        }

        try
        {
            _configStore.Save();
            StatusText.Text = $"已把「{DescribeSource(_lastSource)}」设为默认翻译来源。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = "设置保存失败，请检查配置文件是否被占用。";
        }
    }

    private string DescribeSource(TranslationSource source)
    {
        var config = _configStore?.Config;
        return source switch
        {
            TranslationSource.Offline => "内置离线词典",
            TranslationSource.Baidu => "百度翻译",
            TranslationSource.PackyApi => config is null ? "PackyAPI" : $"PackyAPI · {config.PackyModel}",
            TranslationSource.DeepSeek => config is null ? "DeepSeek" : $"DeepSeek · {config.DeepSeekModel}",
            _ => "按设置"
        };
    }

    private IntPtr WindowMessageHook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == NativeMethods.WmHotkey)
        {
            _hotkeyManager?.HandleMessage(message, wParam);
            handled = true;
        }

        return IntPtr.Zero;
    }

    private async void QueryButton_Click(object sender, RoutedEventArgs e)
    {
        await QueryAsync(QueryInput.Text, CancellationToken.None);
    }

    private async void QueryInput_KeyDown(object sender, WpfKeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await QueryAsync(QueryInput.Text, CancellationToken.None);
        }
    }

    protected override void OnKeyDown(WpfKeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            HidePopup();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control && HasSuccessfulQuery && SavePanel.Visibility == Visibility.Visible)
        {
            SaveCurrentWord();
            e.Handled = true;
            return;
        }

        base.OnKeyDown(e);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);

        var hideOnLostFocus = _configStore?.Config.HideOnLostFocus ?? true;
        if (IsVisible && !AllowClose && hideOnLostFocus && !_suppressAutoHide)
        {
            SaveWindowBounds();
            CancelCurrentQuery();
            SetBusy(false);
            Hide();
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            HidePopup();
            return;
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        _audio?.Dispose();
        _audio = null;
        CancelCurrentQuery();
        _hotkeyManager?.Dispose();
        _windowSource?.RemoveHook(WindowMessageHook);
        base.OnClosed(e);
    }
}
