using System.Windows;
using System.Windows.Controls;
using TransBook.Services;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;

namespace TransBook;

public partial class VocabWindow : Window
{
    private sealed class Row
    {
        public required string Word { get; init; }
        public required string Meaning { get; init; }
        public required string Category { get; init; }
        public required int Hits { get; init; }
        public required string LastSeenText { get; init; }
    }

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
            .Select(entry => new Row
            {
                Word = entry.Word,
                Meaning = entry.Meaning,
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
        CountText.Text = $"{rows.Count} 条";
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshList();

    private void EntryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EntryList.SelectedItem is not Row row)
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
        EntryList.SelectedItem = EntryList.Items.Cast<Row>()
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
