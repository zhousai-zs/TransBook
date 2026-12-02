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
using WpfColor = System.Windows.Media.Color;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace TransBook;

public partial class MainWindow : Window
{
    private static readonly SolidColorBrush AccentBrush = new(WpfColor.FromRgb(0x2F, 0x6F, 0xED));
    private static readonly SolidColorBrush TextBrush = new(WpfColor.FromRgb(0x1F, 0x23, 0x29));
    private static readonly SolidColorBrush MutedBrush = new(WpfColor.FromRgb(0x6B, 0x71, 0x7B));
    private static readonly SolidColorBrush LineBrush = new(WpfColor.FromRgb(0xE3, 0xE6, 0xEB));
    private static readonly SolidColorBrush CardBrush = new(WpfColor.FromRgb(0xF7, 0xF8, 0xFA));

    private HotkeyManager? _hotkeyManager;
    private HwndSource? _windowSource;
    private ConfigStore? _configStore;
    private TranslationService? _translator;
    private VocabStore? _vocabStore;
    private CategoryStore? _categoryStore;
    private MediaPlayer? _player;
    private CancellationTokenSource? _currentQueryCts;
    private int _queryVersion;
    private bool _captureInProgress;

    public MainWindow()
    {
        InitializeComponent();
    }

    internal bool AllowClose { get; set; }

    internal event EventHandler? ToggleRequested;

    internal event EventHandler? VocabManagerRequested;

    internal string LastText { get; private set; } = string.Empty;

    internal bool HasSuccessfulQuery { get; private set; }

    internal string? LastAudioUrl { get; private set; }

    internal string LastSpokenText { get; private set; } = string.Empty;

    internal void InitializeRuntime(
        ConfigStore configStore,
        TranslationService translator,
        VocabStore vocabStore,
        CategoryStore categoryStore)
    {
        _configStore = configStore;
        _translator = translator;
        _vocabStore = vocabStore;
        _categoryStore = categoryStore;
        RefreshCategories();
        RefreshVocabBadge();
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
                if (string.IsNullOrWhiteSpace(QueryInput.Text) && !HasSuccessfulQuery)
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
        _player?.Stop();
        CancelCurrentQuery();
        SetBusy(false);
        if (IsVisible)
        {
            Hide();
        }
    }

    private async Task QueryAsync(string text, CancellationToken cancellationToken)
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
        SaveButton.IsEnabled = true;
        using var queryCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _currentQueryCts = queryCts;
        var version = _queryVersion;
        var kind = TextClassifier.Classify(text);
        HasSuccessfulQuery = false;
        LastText = text;
        LastAudioUrl = null;
        ResetResultArea();
        StatusText.Text = "查询中…";
        SetBusy(true);

        try
        {
            var result = await _translator.TranslateAsync(text, _configStore.Config, queryCts.Token);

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
            HasSuccessfulQuery = kind != TextKind.Sentence;
            UpdateSavedBadge();
            SavePanel.Visibility = kind == TextKind.Sentence
                ? Visibility.Collapsed
                : Visibility.Visible;
            SaveButton.IsEnabled = kind != TextKind.Sentence;
            var statusParts = new List<string>();
            if (result.FromCache)
            {
                statusParts.Add("来自本地缓存");
            }

            var savedEntries = kind == TextKind.Sentence ? new List<VocabEntry>() : _vocabStore?.FindWord(text).ToList() ?? new List<VocabEntry>();
            if (savedEntries.Count > 0)
            {
                statusParts.Add("生词本已收录：" + string.Join("、", savedEntries.Select(entry => $"{entry.Category}×{entry.Hits}")));
            }

            if (kind == TextKind.Sentence)
            {
                statusParts.Add("句子仅翻译，不保存");
            }

            StatusText.Text = string.Join(" · ", statusParts);
            if (kind != TextKind.Sentence)
            {
                SaveButton.Focus();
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
                SensesPanel.Children.Add(CreateText(details.DirectGloss, 21, AccentBrush, FontWeights.SemiBold, new Thickness(0, 4, 0, 2)));
            }

            if (details.Usage.Length > 0)
            {
                SensesPanel.Children.Add(CreateText($"用法：{details.Usage}", 12.5, MutedBrush, FontWeights.Normal, new Thickness(0, 2, 0, 8)));
            }

            foreach (var group in details.Groups)
            {
                SensesPanel.Children.Add(CreateText(group.PartOfSpeech, 12, AccentBrush, FontWeights.SemiBold, new Thickness(0, 10, 0, 4)));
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

    private static TextBlock CreateText(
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

    private static UIElement CreateSenseCard(Sense sense)
    {
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
        panel.Children.Add(CreateText(sense.DefinitionZh, 15, TextBrush, FontWeights.SemiBold, new Thickness(0, 0, 0, 2)));
        panel.Children.Add(CreateText(sense.DefinitionEn, 12.5, MutedBrush, FontWeights.Normal, new Thickness(0, 0, 0, 0)));
        if (sense.ExampleEn.Length > 0)
        {
            panel.Children.Add(CreateText($"{sense.ExampleEn}", 12.5, MutedBrush, FontWeights.Normal, new Thickness(0, 6, 0, 0)));
            if (sense.ExampleZh.Length > 0)
            {
                panel.Children.Add(CreateText(sense.ExampleZh, 12.5, MutedBrush, FontWeights.Normal, new Thickness(0, 1, 0, 0)));
            }
        }

        return new Border
        {
            Background = CardBrush,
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

        SaveButton.IsEnabled = false;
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
            border.BorderBrush = AccentBrush;
        }
    }

    private void Input_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is WpfTextBox { Parent: Border border })
        {
            border.BorderBrush = LineBrush;
        }
    }

    private void HeaderDragThumb_DragDelta(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        if (WindowState != WindowState.Normal)
        {
            return;
        }

        Left += e.HorizontalChange;
        Top += e.VerticalChange;
    }

    private void ResizeLeft(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        var newWidth = Width - e.HorizontalChange;
        if (newWidth < MinWidth)
        {
            return;
        }

        Width = newWidth;
        Left += e.HorizontalChange;
    }

    private void ResizeRight(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        Width = Math.Max(MinWidth, Width + e.HorizontalChange);
    }

    private void ResizeTop(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        var newHeight = Height - e.VerticalChange;
        if (newHeight < MinHeight)
        {
            return;
        }

        Height = newHeight;
        Top += e.VerticalChange;
    }

    private void ResizeBottom(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        Height = Math.Max(MinHeight, Height + e.VerticalChange);
    }

    private void ResizeTopLeft(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        ResizeLeft(sender, e);
        ResizeTop(sender, e);
    }

    private void ResizeTopRight(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        ResizeRight(sender, e);
        ResizeTop(sender, e);
    }

    private void ResizeBottomLeft(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        ResizeLeft(sender, e);
        ResizeBottom(sender, e);
    }

    private void ResizeBottomRight(object sender, System.Windows.Controls.Primitives.DragDeltaEventArgs e)
    {
        ResizeRight(sender, e);
        ResizeBottom(sender, e);
    }

    private void CloseButton_Click(object sender, RoutedEventArgs e)
    {
        HidePopup();
    }

    private void VocabButton_Click(object sender, RoutedEventArgs e)
    {
        VocabManagerRequested?.Invoke(this, EventArgs.Empty);
    }

    private void SpeakButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(LastSpokenText))
        {
            return;
        }

        if (LastAudioUrl is not null)
        {
            try
            {
                _player ??= CreatePlayer();
                _player.Stop();
                _player.Open(new Uri(LastAudioUrl));
                _player.Play();
                return;
            }
            catch (Exception ex) when (ex is UriFormatException or System.IO.IOException)
            {
                // 词典音频不可用时退回系统朗读。
            }
        }

        if (!PronunciationService.TrySpeak(LastSpokenText))
        {
            StatusText.Text = "系统朗读不可用，请检查 Windows 语音组件。";
        }
    }

    private MediaPlayer CreatePlayer()
    {
        var player = new MediaPlayer();
        player.MediaFailed += (_, _) =>
        {
            if (!PronunciationService.TrySpeak(LastSpokenText))
            {
                StatusText.Text = "发音播放失败，系统朗读也不可用。";
            }
        };
        return player;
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
        if (IsVisible && !AllowClose && hideOnLostFocus)
        {
            _player?.Stop();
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
        _player?.Close();
        CancelCurrentQuery();
        _hotkeyManager?.Dispose();
        _windowSource?.RemoveHook(WindowMessageHook);
        base.OnClosed(e);
    }
}
