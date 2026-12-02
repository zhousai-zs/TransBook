using System.Windows;
using System.Windows.Controls;
using TransBook.Services;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;

namespace TransBook;

public partial class VocabWindow : Window
{
    private readonly VocabStore _vocabStore;
    private readonly CategoryStore _categoryStore;
    private string? _selectedWord;
    private string? _selectedCategory;

    internal VocabWindow(VocabStore vocabStore, CategoryStore categoryStore)
    {
        _vocabStore = vocabStore;
        _categoryStore = categoryStore;
        InitializeComponent();
        CategoryBox.ItemsSource = categoryStore.Categories;
        RefreshList();

        if (vocabStore.IsReadOnly)
        {
            StatusText.Text = vocabStore.LoadError;
            WordBox.IsEnabled = MeaningBox.IsEnabled = CategoryBox.IsEnabled = false;
        }
    }

    private void RefreshList()
    {
        var filter = SearchBox.Text.Trim();
        var rows = _vocabStore.Entries
            .OrderByDescending(entry => entry.LastSeen)
            .Select(entry => new VocabRow
            {
                Word = entry.Word,
                Meaning = entry.Meaning,
                MeaningPreview = entry.Meaning.Replace("\r", " ").Replace("\n", "；"),
                Category = entry.Category,
                Hits = entry.Hits,
                LastSeenText = entry.LastSeen.ToLocalTime().ToString("yyyy-MM-dd")
            })
            .Where(row => filter.Length == 0
                          || row.Word.Contains(filter, StringComparison.OrdinalIgnoreCase)
                          || row.Meaning.Contains(filter, StringComparison.OrdinalIgnoreCase)
                          || row.Category.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToList();

        EntryList.ItemsSource = rows;
        CountText.Text = $"共 {_vocabStore.Entries.Count} 个词条" + (filter.Length > 0 ? $"，筛选出 {rows.Count} 条" : string.Empty);
        EmptyState.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Text = filter.Length > 0
            ? "没有匹配的词条。"
            : "还没有生词。查词后点击「保存生词」就会出现在这里。";
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshList();

    private void EntryList_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // 让释义列吃掉窗口变宽后多出来的空间；变窄时保留最小可读宽度并出现横向滚动。
        var fixedWidth = WordColumn.Width + CategoryColumn.Width + HitsColumn.Width + DateColumn.Width;
        var available = EntryList.ActualWidth - SystemParameters.VerticalScrollBarWidth - 16;
        var target = Math.Max(220, available - fixedWidth);
        if (Math.Abs(MeaningColumn.Width - target) > 0.5)
        {
            MeaningColumn.Width = target;
        }
    }

    private void EntryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EntryList.SelectedItem is not VocabRow row)
        {
            return;
        }

        _selectedWord = row.Word;
        _selectedCategory = row.Category;
        WordBox.Text = row.Word;
        MeaningBox.Text = row.Meaning;
        CategoryBox.SelectedItem = _categoryStore.Categories.Contains(row.Category) ? row.Category : CategoryStore.DefaultCategory;
    }

    private void SaveEdit_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedWord is null || _selectedCategory is null)
        {
            return;
        }

        var result = _vocabStore.Update(
            _selectedWord,
            _selectedCategory,
            WordBox.Text,
            MeaningBox.Text,
            CategoryBox.SelectedItem?.ToString() ?? CategoryStore.DefaultCategory);
        StatusText.Text = result.Message;
        if (!result.Succeeded)
        {
            return;
        }

        var savedWord = WordBox.Text.Trim();
        var savedCategory = CategoryBox.SelectedItem?.ToString() ?? CategoryStore.DefaultCategory;
        RefreshList();
        EntryList.SelectedItem = EntryList.Items.Cast<VocabRow>()
            .FirstOrDefault(row => row.Word == savedWord && row.Category == savedCategory);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedWord is null || _selectedCategory is null)
        {
            return;
        }

        var confirm = MessageBox.Show(
            this,
            $"确定删除“{_selectedWord}”（{_selectedCategory}）吗？此操作会立即写入词库文件。",
            "删除生词",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes)
        {
            return;
        }

        var result = _vocabStore.Delete(_selectedWord, _selectedCategory);
        StatusText.Text = result.Message;
        if (result.Succeeded)
        {
            ClearSelection();
            RefreshList();
        }
    }

    private void CancelEdit_Click(object sender, RoutedEventArgs e)
    {
        EntryList.SelectedItem = null;
        ClearSelection();
    }

    private void ClearSelection()
    {
        _selectedWord = null;
        _selectedCategory = null;
        WordBox.Clear();
        MeaningBox.Clear();
    }
}

public sealed class VocabRow
{
    public required string Word { get; init; }
    public required string Meaning { get; init; }
    public required string MeaningPreview { get; init; }
    public required string Category { get; init; }
    public required int Hits { get; init; }
    public required string LastSeenText { get; init; }
}
