using System.ComponentModel;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Input;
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

    internal void InitializeRuntime(ConfigStore configStore, BaiduTranslateService translator)
    {
        _configStore = configStore;
        _translator = translator;
    }

    internal bool InitializeHotkey(out string errorMessage)
    {
        var handle = new WindowInteropHelper(this).Handle;
        _windowSource = HwndSource.FromHwnd(handle);
        _windowSource?.AddHook(WindowMessageHook);

        _hotkeyManager = new HotkeyManager(handle);
        _hotkeyManager.HotkeyPressed += (_, _) => ToggleRequested?.Invoke(this, EventArgs.Empty);
        return _hotkeyManager.TryRegister(out errorMessage);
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
            StatusText.Text = kind == TextKind.Sentence
                ? "句子仅翻译，不保存。"
                : string.Empty;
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
        CancelCurrentQuery();
        _hotkeyManager?.Dispose();
        _windowSource?.RemoveHook(WindowMessageHook);
        base.OnClosed(e);
    }
}
