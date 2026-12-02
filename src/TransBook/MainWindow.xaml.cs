using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Threading;
using TransBook.Models;
using TransBook.Platform;
using TransBook.Services;
using WpfKeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace TransBook;

public partial class MainWindow : Window
{
    private HotkeyManager? _hotkeyManager;
    private HwndSource? _windowSource;
    private ConfigStore? _configStore;
    private BaiduTranslateService? _translator;
    private VocabStore? _vocabStore;
    private CategoryStore? _categoryStore;
    private DispatcherTimer? _autoCloseTimer;
    private CancellationTokenSource? _currentQueryCts;
    private int _queryVersion;
    private bool _captureInProgress;

    public MainWindow()
    {
        InitializeComponent();
    }

    internal bool AllowClose { get; set; }

    internal event EventHandler? ToggleRequested;

    internal TextKind LastTextKind { get; private set; }

    internal string LastText { get; private set; } = string.Empty;

    internal string LastMeaning { get; private set; } = string.Empty;

    internal bool HasSuccessfulQuery { get; private set; }

    internal void InitializeRuntime(
        ConfigStore configStore,
        BaiduTranslateService translator,
        VocabStore vocabStore,
        CategoryStore categoryStore)
    {
        _configStore = configStore;
        _translator = translator;
        _vocabStore = vocabStore;
        _categoryStore = categoryStore;
        RefreshCategories();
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
            var text = await SelectionCaptureService.CaptureAsync(CancellationToken.None);
            ShowAndActivate();

            QueryInput.Text = text ?? string.Empty;
            QueryInput.SelectAll();
            if (!string.IsNullOrWhiteSpace(text))
            {
                await QueryAsync(text, CancellationToken.None);
            }
            else
            {
                QueryInput.Focus();
                StatusText.Text = "未检测到选中文本，请输入要翻译的内容。";
            }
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
        _autoCloseTimer?.Stop();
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
        _autoCloseTimer?.Stop();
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
        _autoCloseTimer?.Stop();
        SavePanel.Visibility = Visibility.Collapsed;
        SaveButton.IsEnabled = true;
        using var queryCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _currentQueryCts = queryCts;
        var version = _queryVersion;
        var kind = TextClassifier.Classify(text);
        HasSuccessfulQuery = false;
        LastText = text;
        LastMeaning = string.Empty;
        LastTextKind = kind;
        ResultText.Text = string.Empty;
        StatusText.Text = "查询中…";
        SetBusy(true);

        try
        {
            var result = await _translator.TranslateAsync(
                text,
                _configStore.Config.BaiduAppId,
                _configStore.Config.BaiduAppKey,
                queryCts.Token);

            if (version != _queryVersion)
            {
                return;
            }

            if (!result.Succeeded)
            {
                StatusText.Text = result.ErrorMessage;
                return;
            }

            ResultText.Text = result.Text;
            LastMeaning = result.Text;
            HasSuccessfulQuery = true;
            StatusText.Text = string.Empty;
            SavePanel.Visibility = kind == TextKind.Sentence
                ? Visibility.Collapsed
                : Visibility.Visible;
            SaveButton.IsEnabled = kind != TextKind.Sentence;
            if (kind != TextKind.Sentence)
            {
                SaveButton.Focus();
            }
            if (kind == TextKind.Sentence)
            {
                StatusText.Text = "句子仅翻译，不保存。";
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
            LastMeaning,
            CategoryBox.SelectedItem?.ToString() ?? CategoryStore.DefaultCategory);
        StatusText.Text = result.Message;

        if (result.Status == VocabSaveStatus.Failed)
        {
            return;
        }

        SaveButton.IsEnabled = false;
        _autoCloseTimer ??= new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(500)
        };
        _autoCloseTimer.Tick -= AutoCloseTimer_Tick;
        _autoCloseTimer.Tick += AutoCloseTimer_Tick;
        _autoCloseTimer.Stop();
        _autoCloseTimer.Start();
    }

    private void AutoCloseTimer_Tick(object? sender, EventArgs e)
    {
        _autoCloseTimer?.Stop();
        HidePopup();
    }

    private void CategoryBox_SelectionChanged(
        object sender,
        System.Windows.Controls.SelectionChangedEventArgs e)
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

        base.OnKeyDown(e);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);

        var hideOnLostFocus = _configStore?.Config.HideOnLostFocus ?? true;
        if (IsVisible && !AllowClose && hideOnLostFocus)
        {
            _autoCloseTimer?.Stop();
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
        _autoCloseTimer?.Stop();
        CancelCurrentQuery();
        _hotkeyManager?.Dispose();
        _windowSource?.RemoveHook(WindowMessageHook);
        base.OnClosed(e);
    }
}
