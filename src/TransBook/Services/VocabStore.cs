using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using TransBook.Models;

namespace TransBook.Services;

internal enum VocabSaveStatus
{
    Added,
    AlreadySaved,
    Failed
}

internal sealed class VocabStore
{
    private const string GeneralCategory = "通用词组";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly string _path;
    private List<VocabEntry> _entries = new();
    private Dictionary<string, int> _index = new();

    private VocabStore(string path)
    {
        _path = path;
    }

    internal string? LoadError { get; private set; }

    internal bool IsReadOnly => LoadError is not null;

    internal IReadOnlyList<VocabEntry> Entries => _entries;

    internal static VocabStore Load(string path)
    {
        var store = new VocabStore(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path))
        {
            return store;
        }

        var entries = new List<VocabEntry>();
        var index = new Dictionary<string, int>();
        var lineNumber = 0;

        foreach (var line in File.ReadLines(path))
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            try
            {
                var entry = JsonSerializer.Deserialize<VocabEntry>(line, JsonOptions);
                if (entry is null ||
                    string.IsNullOrWhiteSpace(entry.Word) ||
                    string.IsNullOrWhiteSpace(entry.Category))
                {
                    throw new JsonException("词条字段不完整。");
                }

                entry.Word = entry.Word.Trim();
                entry.Category = entry.Category.Trim();
                var key = CreateKey(entry.Word, entry.Category);
                if (index.TryGetValue(key, out var existingIndex))
                {
                    var existing = entries[existingIndex];
                    existing.Hits += entry.Hits;
                    if (entry.LastSeen > existing.LastSeen)
                    {
                        existing.LastSeen = entry.LastSeen;
                    }
                }
                else
                {
                    index[key] = entries.Count;
                    entries.Add(entry);
                }
            }
            catch (JsonException)
            {
                store.LoadError = $"vocab.jsonl 第 {lineNumber} 行损坏，已禁用保存以防覆盖原文件。";
                return store;
            }
        }

        store._entries = entries;
        store._index = index;
        return store;
    }

    internal (VocabSaveStatus Status, string Message) Save(
        string word,
        string meaning,
        string category,
        DateTimeOffset? now = null)
    {
        if (IsReadOnly)
        {
            return (VocabSaveStatus.Failed, LoadError!);
        }

        word = word.Trim();
        meaning = meaning.Trim();
        category = category.Trim();
        if (!TextClassifier.CanSave(word) || meaning.Length == 0 || category.Length == 0)
        {
            return (VocabSaveStatus.Failed, "只有单词和短语可以保存，且释义和分类不能为空。");
        }

        try
        {
            var timestamp = now ?? DateTimeOffset.UtcNow;
            var key = CreateKey(word, category);
            var candidate = new List<VocabEntry>(_entries);
            VocabSaveStatus status;

            if (_index.TryGetValue(key, out var existingIndex))
            {
                var existing = candidate[existingIndex];
                candidate[existingIndex] = new VocabEntry
                {
                    Word = existing.Word,
                    Meaning = existing.Meaning,
                    Category = existing.Category,
                    Created = existing.Created,
                    LastSeen = timestamp,
                    Hits = existing.Hits + 1,
                    Type = existing.Type
                };
                status = VocabSaveStatus.AlreadySaved;
            }
            else
            {
                candidate.Add(new VocabEntry
                {
                    Word = word,
                    Meaning = meaning,
                    Category = category,
                    Created = timestamp,
                    LastSeen = timestamp,
                    Hits = 1,
                    Type = TextClassifier.Classify(word) == TextKind.Word ? "word" : "phrase"
                });
                status = VocabSaveStatus.Added;
            }

            Persist(candidate);

            _entries = candidate;
            RebuildIndex();
            return (status, status == VocabSaveStatus.Added ? "已保存 ✓" : "已收录 ✓");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (VocabSaveStatus.Failed, "生词保存失败，原词库文件未被覆盖，请检查文件是否被占用。");
        }
    }

    /// <summary>修改已有词条（原词 + 原分类定位），可同时改词、释义和分类。</summary>
    internal (bool Succeeded, string Message) Update(
        string originalWord,
        string originalCategory,
        string newWord,
        string newMeaning,
        string newCategory)
    {
        if (IsReadOnly)
        {
            return (false, LoadError!);
        }

        newWord = newWord.Trim();
        newMeaning = newMeaning.Trim();
        newCategory = newCategory.Trim();
        if (!TextClassifier.CanSave(newWord) || newMeaning.Length == 0 || newCategory.Length == 0)
        {
            return (false, "单词、释义和分类不能为空，且只能是单词或短语。");
        }

        var originalKey = CreateKey(originalWord, originalCategory);
        if (!_index.TryGetValue(originalKey, out var index))
        {
            return (false, "未找到要修改的词条。");
        }

        var newKey = CreateKey(newWord, newCategory);
        if (!string.Equals(newKey, originalKey, StringComparison.Ordinal) && _index.ContainsKey(newKey))
        {
            return (false, "修改后会与同分类下的已有词条重复。");
        }

        try
        {
            var candidate = new List<VocabEntry>(_entries);
            var existing = candidate[index];
            candidate[index] = new VocabEntry
            {
                Word = newWord,
                Meaning = newMeaning,
                Category = newCategory,
                Created = existing.Created,
                LastSeen = existing.LastSeen,
                Hits = existing.Hits,
                Type = TextClassifier.Classify(newWord) == TextKind.Word ? "word" : "phrase"
            };
            Persist(candidate);
            _entries = candidate;
            RebuildIndex();
            return (true, "已修改 ✓");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, "修改失败，原词库文件未被覆盖。");
        }
    }

    internal (bool Succeeded, string Message) Delete(string word, string category)
    {
        if (IsReadOnly)
        {
            return (false, LoadError!);
        }

        var key = CreateKey(word, category);
        if (!_index.TryGetValue(key, out var index))
        {
            return (false, "未找到要删除的词条。");
        }

        try
        {
            var candidate = new List<VocabEntry>(_entries);
            candidate.RemoveAt(index);
            Persist(candidate);
            _entries = candidate;
            RebuildIndex();
            return (true, "已删除 ✓");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, "删除失败，原词库文件未被覆盖。");
        }
    }

    private void Persist(List<VocabEntry> entries)
    {
        var content = string.Join(
            Environment.NewLine,
            entries.Select(entry => JsonSerializer.Serialize(entry, JsonOptions)));
        if (content.Length > 0)
        {
            content += Environment.NewLine;
        }

        AtomicFileWriter.WriteAllText(_path, content);
    }

    internal bool IsCategoryUsed(string category)
    {
        return _entries.Any(entry =>
            string.Equals(entry.Category, category, StringComparison.Ordinal));
    }

    internal IReadOnlyList<VocabEntry> FindWord(string word)
    {
        word = word.Trim();
        return _entries
            .Where(entry => string.Equals(entry.Word, word, StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private static string CreateKey(string word, string category)
    {
        return word.ToUpperInvariant() + "\u001F" + category;
    }

    private void RebuildIndex()
    {
        _index = new Dictionary<string, int>();
        for (var i = 0; i < _entries.Count; i++)
        {
            _index[CreateKey(_entries[i].Word, _entries[i].Category)] = i;
        }
    }
}
