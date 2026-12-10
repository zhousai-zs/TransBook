using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using TransBook.Models;
using TransBook.Services;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;

namespace TransBook;

public partial class VocabWindow : Window
{
    private const string AllCategories = "全部分类";

    private static readonly string[] SortOptions =
    {
        "最近收录",
        "字母 A→Z",
        "出现次数",
        "最早收录"
    };

    private readonly VocabStore _vocabStore;
    private readonly CategoryStore _categoryStore;
    private readonly DispatcherTimer _searchTimer;
    private string? _selectedWord;
    private string? _selectedCategory;
    private VocabEntry? _lastDeleted;

    internal VocabWindow(VocabStore vocabStore, CategoryStore categoryStore)
    {
        _vocabStore = vocabStore;
        _categoryStore = categoryStore;
        InitializeComponent();

        // 词条多的时候逐字符刷新会明显卡顿，输入停顿 150ms 再过滤。
        var searchTimer = new DispatcherTimer(
            TimeSpan.FromMilliseconds(150),
            DispatcherPriority.Background,
            (_, _) => { },
            Dispatcher)
        {
            IsEnabled = false
        };
        searchTimer.Tick += (_, _) =>
        {
            searchTimer.Stop();
            RefreshList();
        };
        _searchTimer = searchTimer;

        CategoryBox.ItemsSource = categoryStore.Categories;
        InitializeFilters();
        RefreshList();

        if (vocabStore.IsReadOnly)
        {
            StatusText.Text = vocabStore.LoadError;
            WordBox.IsEnabled = MeaningBox.IsEnabled = CategoryBox.IsEnabled = false;
        }
        else if (vocabStore.Warning is { Length: > 0 } warning)
        {
            StatusText.Text = warning;
        }
    }

    private void InitializeFilters()
    {
        SortBox.ItemsSource = SortOptions;
        SortBox.SelectedIndex = 0;
        RefreshCategoryFilter();
    }

    private void RefreshCategoryFilter()
    {
        var selected = CategoryFilterBox.SelectedItem as string ?? AllCategories;
        var items = new List<string> { AllCategories };
        items.AddRange(_categoryStore.Categories);
        CategoryFilterBox.ItemsSource = items;
        CategoryFilterBox.SelectedItem = items.Contains(selected) ? selected : AllCategories;
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        RefreshList();
    }

    private void RefreshList()
    {
        var filter = SearchBox.Text.Trim();
        var categoryFilter = CategoryFilterBox.SelectedItem as string ?? AllCategories;
        var matched = _vocabStore.Entries
            .Where(entry => filter.Length == 0
                            || entry.Word.Contains(filter, StringComparison.OrdinalIgnoreCase)
                            || entry.Meaning.Contains(filter, StringComparison.OrdinalIgnoreCase)
                            || entry.Category.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .Where(entry => categoryFilter == AllCategories ||
                            string.Equals(entry.Category, categoryFilter, StringComparison.Ordinal));

        IEnumerable<VocabEntry> sorted = SortBox.SelectedIndex switch
        {
            1 => matched.OrderBy(entry => entry.Word, StringComparer.OrdinalIgnoreCase),
            2 => matched.OrderByDescending(entry => entry.Hits).ThenByDescending(entry => entry.LastSeen),
            3 => matched.OrderBy(entry => entry.LastSeen),
            _ => matched.OrderByDescending(entry => entry.LastSeen)
        };

        var list = sorted
            .Select(entry => new VocabRow
            {
                Word = entry.Word,
                Meaning = entry.Meaning,
                MeaningPreview = BuildPreview(entry.Meaning),
                Category = entry.Category,
                Hits = entry.Hits,
                LastSeenText = entry.LastSeen.ToLocalTime().ToString("yyyy-MM-dd")
            })
            .ToList();

        EntryList.ItemsSource = list;
        var scope = categoryFilter == AllCategories ? string.Empty : $"（{categoryFilter}）";
        CountText.Text = $"共 {_vocabStore.Entries.Count} 个词条{scope}" +
                         (filter.Length > 0 || categoryFilter != AllCategories
                             ? $"，筛选出 {list.Count} 条"
                             : string.Empty);
        EmptyState.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyState.Text = filter.Length > 0 || categoryFilter != AllCategories
            ? "没有匹配的词条。"
            : "还没有生词。查词后点击「保存生词」就会出现在这里。";
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _searchTimer.Stop();
        _searchTimer.Start();
    }

    /// <summary>把多行释义压成一行做列表预览，顺手清掉多余空白。</summary>
    private static string BuildPreview(string meaning)
    {
        var single = meaning
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Replace("\n", "；", StringComparison.Ordinal);
        while (single.Contains("  ", StringComparison.Ordinal))
        {
            single = single.Replace("  ", " ", StringComparison.Ordinal);
        }

        return single.Trim();
    }

    private void ExportCsv_Click(object sender, RoutedEventArgs e)
    {
        ExportService.ExportWithDialog(this, ExportFormat.Csv, _vocabStore);
    }

    private void ExportJson_Click(object sender, RoutedEventArgs e)
    {
        ExportService.ExportWithDialog(this, ExportFormat.Json, _vocabStore);
    }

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
        RefreshCategoryFilter();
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
        if (!result.Succeeded)
        {
            return;
        }

        _lastDeleted = result.Removed;
        UndoDeleteButton.Visibility = Visibility.Visible;
        ClearSelection();
        RefreshList();
    }

    private void UndoDelete_Click(object sender, RoutedEventArgs e)
    {
        if (_lastDeleted is null)
        {
            return;
        }

        var result = _vocabStore.Restore(_lastDeleted);
        StatusText.Text = result.Message;
        if (!result.Succeeded)
        {
            return;
        }

        _lastDeleted = null;
        UndoDeleteButton.Visibility = Visibility.Collapsed;
        RefreshCategoryFilter();
        RefreshList();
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
