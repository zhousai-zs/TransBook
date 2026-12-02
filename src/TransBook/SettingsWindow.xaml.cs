using System.IO;
using System.Windows;
using Microsoft.Win32;
using TransBook.Platform;
using TransBook.Services;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace TransBook;

public partial class SettingsWindow : Window
{
    private readonly ConfigStore _configStore;
    private readonly CategoryStore _categoryStore;
    private readonly VocabStore _vocabStore;
    private readonly Func<string, (bool Succeeded, string Error)> _tryUpdateHotkey;
    private readonly Action _categoriesChanged;

    internal SettingsWindow(
        ConfigStore configStore,
        CategoryStore categoryStore,
        VocabStore vocabStore,
        Func<string, (bool Succeeded, string Error)> tryUpdateHotkey,
        Action categoriesChanged)
    {
        _configStore = configStore;
        _categoryStore = categoryStore;
        _vocabStore = vocabStore;
        _tryUpdateHotkey = tryUpdateHotkey;
        _categoriesChanged = categoriesChanged;
        InitializeComponent();

        AppIdBox.Text = configStore.Config.BaiduAppId;
        AppKeyBox.Password = configStore.Config.BaiduAppKey;
        ApiKeyBox.Password = configStore.Config.BaiduApiKey;
        HotkeyBox.Text = configStore.Config.Hotkey;
        AutoStartBox.IsChecked = configStore.Config.AutoStart;
        HideOnFocusBox.IsChecked = configStore.Config.HideOnLostFocus;
        RefreshCategories();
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

        var hotkeyResult = _tryUpdateHotkey(hotkey);
        if (!hotkeyResult.Succeeded)
        {
            StatusText.Text = hotkeyResult.Error;
            return;
        }

        var oldHotkey = _configStore.Config.Hotkey;
        _configStore.Config.Hotkey = hotkey;
        _configStore.Config.BaiduAppId = AppIdBox.Text.Trim();
        _configStore.Config.BaiduAppKey = AppKeyBox.Password.Trim();
        _configStore.Config.BaiduApiKey = ApiKeyBox.Password.Trim();
        _configStore.Config.AutoStart = AutoStartBox.IsChecked == true;
        _configStore.Config.HideOnLostFocus = HideOnFocusBox.IsChecked == true;

        try
        {
            _configStore.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _configStore.Config.Hotkey = oldHotkey;
            _tryUpdateHotkey(oldHotkey);
            StatusText.Text = "配置保存失败，原热键已保留。";
            return;
        }

        try
        {
            AutoStartService.SetEnabled(_configStore.Config.AutoStart);
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            StatusText.Text = "配置已保存，但开机启动设置失败。";
            return;
        }

        Close();
    }
}
