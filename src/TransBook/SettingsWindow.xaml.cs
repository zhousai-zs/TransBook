using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using TransBook.Platform;
using TransBook.Services;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using WpfButton = System.Windows.Controls.Button;
using WpfComboBox = System.Windows.Controls.ComboBox;

namespace TransBook;

public partial class SettingsWindow : Window
{
    private readonly ConfigStore _configStore;
    private readonly CategoryStore _categoryStore;
    private readonly VocabStore _vocabStore;
    private readonly OpenAiCompatibleClient _llmClient;
    private readonly Func<string, (bool Succeeded, string Error)> _tryUpdateHotkey;
    private readonly Action _categoriesChanged;
    private bool _initializing = true;

    internal SettingsWindow(
        ConfigStore configStore,
        CategoryStore categoryStore,
        VocabStore vocabStore,
        OpenAiCompatibleClient llmClient,
        Func<string, (bool Succeeded, string Error)> tryUpdateHotkey,
        Action categoriesChanged)
    {
        _configStore = configStore;
        _categoryStore = categoryStore;
        _vocabStore = vocabStore;
        _llmClient = llmClient;
        _tryUpdateHotkey = tryUpdateHotkey;
        _categoriesChanged = categoriesChanged;
        InitializeComponent();
        LoadConfig();
        _initializing = false;
        UpdateEngineHint();
    }

    private void LoadConfig()
    {
        var config = _configStore.Config;
        SelectByTag(EngineBox, config.TranslationEngine);
        AppIdBox.Text = config.BaiduAppId;
        AppKeyBox.Password = config.BaiduAppKey;
        ApiKeyBox.Password = config.BaiduApiKey;
        PackyKeyBox.Password = config.PackyApiKey;
        SelectByTag(PackyEndpointBox, config.PackyEndpoint);
        PackyModelBox.Text = config.PackyModel;
        DeepSeekKeyBox.Password = config.DeepSeekApiKey;
        DeepSeekModelBox.Text = config.DeepSeekModel;
        HotkeyBox.Text = config.Hotkey;
        AutoStartBox.IsChecked = config.AutoStart;
        HideOnFocusBox.IsChecked = config.HideOnLostFocus;
        RefreshCategories();
    }

    private static void SelectByTag(WpfComboBox comboBox, string? value)
    {
        foreach (var item in comboBox.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals(item.Tag?.ToString(), value, StringComparison.OrdinalIgnoreCase))
            {
                comboBox.SelectedItem = item;
                return;
            }
        }

        comboBox.SelectedIndex = 0;
    }

    private static string SelectedTag(WpfComboBox comboBox, string fallback)
    {
        return comboBox.SelectedItem is ComboBoxItem item && item.Tag is not null
            ? item.Tag.ToString()!
            : fallback;
    }

    private void EngineBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initializing)
        {
            UpdateEngineHint();
        }
    }

    private void UpdateEngineHint()
    {
        EngineHint.Text = SelectedTag(EngineBox, "baidu") switch
        {
            "packy" => "使用 PackyAPI 的 GPT 系模型（Responses API）。按 token 计费，通常 2–5 秒返回；失败会自动回退百度。",
            "deepseek" => "使用 DeepSeek deepseek-flash。按 token 计费，通常 2–5 秒返回；失败会自动回退百度。",
            _ => "使用百度翻译。优先大模型文本翻译，按字符计费；额度用尽或失败时使用通用翻译。"
        };
    }

    private async void FetchPackyModels_Click(object sender, RoutedEventArgs e)
    {
        var key = PackyKeyBox.Password.Trim();
        var endpoint = SelectedTag(PackyEndpointBox, "https://slb-v1.api.fan");
        await FetchModelsAsync(LlmProvider.PackyApi, endpoint, key, PackyModelBox, sender as WpfButton);
    }

    private async void FetchDeepSeekModels_Click(object sender, RoutedEventArgs e)
    {
        var key = DeepSeekKeyBox.Password.Trim();
        await FetchModelsAsync(LlmProvider.DeepSeek, "https://api.deepseek.com", key, DeepSeekModelBox, sender as WpfButton);
    }

    private async Task FetchModelsAsync(
        LlmProvider provider,
        string baseUrl,
        string apiKey,
        WpfComboBox target,
        WpfButton? button)
    {
        if (button is not null)
        {
            button.IsEnabled = false;
        }

        StatusText.Text = "正在获取模型列表…";
        try
        {
            var models = await _llmClient.GetModelsAsync(provider, baseUrl, apiKey, CancellationToken.None);
            if (models.Count == 0)
            {
                StatusText.Text = "该服务没有返回可用模型。";
                return;
            }

            var current = target.Text.Trim();
            target.ItemsSource = models;
            target.Text = models.Contains(current) ? current : models[0];
            StatusText.Text = $"已获取 {models.Count} 个模型。";
        }
        catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or IOException or System.Text.Json.JsonException)
        {
            StatusText.Text = ex.Message;
        }
        finally
        {
            if (button is not null)
            {
                button.IsEnabled = true;
            }
        }
    }

    private void RefreshCategories()
    {
        var selected = CategoryList.SelectedItem?.ToString();
        CategoryList.ItemsSource = _categoryStore.Categories;
        if (selected is not null && _categoryStore.Categories.Contains(selected))
        {
            CategoryList.SelectedItem = selected;
        }
    }

    private void AddCategory_Click(object sender, RoutedEventArgs e)
    {
        var result = _categoryStore.Add(NewCategoryBox.Text);
        StatusText.Text = result.Message;
        if (result.Succeeded)
        {
            NewCategoryBox.Clear();
            RefreshCategories();
            _categoriesChanged();
        }
    }

    private void RemoveCategory_Click(object sender, RoutedEventArgs e)
    {
        if (CategoryList.SelectedItem is null)
        {
            return;
        }

        var category = CategoryList.SelectedItem.ToString()!;
        var result = _categoryStore.Remove(category, _vocabStore.IsCategoryUsed);
        StatusText.Text = result.Message;
        if (result.Succeeded)
        {
            RefreshCategories();
            _categoriesChanged();
        }
    }

    private void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "导出生词本",
            Filter = "CSV 文件 (*.csv)|*.csv",
            FileName = $"TransBook-{DateTime.Now:yyyyMMdd}.csv"
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            CsvExportService.Export(dialog.FileName, _vocabStore.Entries);
            StatusText.Text = "CSV 已导出。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            StatusText.Text = "CSV 导出失败，请检查目标文件是否被占用。";
        }
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var hotkey = HotkeyBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(hotkey))
        {
            StatusText.Text = "热键不能为空。";
            return;
        }

        var engine = SelectedTag(EngineBox, "baidu");
        if (engine == "packy" && string.IsNullOrWhiteSpace(PackyModelBox.Text))
        {
            StatusText.Text = "请填写或选择 PackyAPI 模型。";
            return;
        }

        if (engine == "deepseek" && string.IsNullOrWhiteSpace(DeepSeekModelBox.Text))
        {
            StatusText.Text = "请填写或选择 DeepSeek 模型。";
            return;
        }

        var hotkeyResult = _tryUpdateHotkey(hotkey);
        if (!hotkeyResult.Succeeded)
        {
            StatusText.Text = hotkeyResult.Error;
            return;
        }

        var config = _configStore.Config;
        var oldHotkey = config.Hotkey;
        config.Hotkey = hotkey;
        config.TranslationEngine = engine;
        config.BaiduAppId = AppIdBox.Text.Trim();
        config.BaiduAppKey = AppKeyBox.Password.Trim();
        config.BaiduApiKey = ApiKeyBox.Password.Trim();
        config.PackyApiKey = PackyKeyBox.Password.Trim();
        config.PackyEndpoint = SelectedTag(PackyEndpointBox, "https://slb-v1.api.fan");
        config.PackyModel = PackyModelBox.Text.Trim();
        config.DeepSeekApiKey = DeepSeekKeyBox.Password.Trim();
        config.DeepSeekModel = DeepSeekModelBox.Text.Trim();
        config.AutoStart = AutoStartBox.IsChecked == true;
        config.HideOnLostFocus = HideOnFocusBox.IsChecked == true;

        try
        {
            _configStore.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            config.Hotkey = oldHotkey;
            _tryUpdateHotkey(oldHotkey);
            StatusText.Text = "配置保存失败，原热键已保留。";
            return;
        }

        try
        {
            AutoStartService.SetEnabled(config.AutoStart);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            StatusText.Text = "配置已保存，但开机启动设置失败。";
            return;
        }

        Close();
    }
}
