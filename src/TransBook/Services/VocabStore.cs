using System.IO;
using System.Text.Json;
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
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions BackupJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly string _path;
    private List<VocabEntry> _entries = new();
    private Dictionary<string, int> _index = new();

    private VocabStore(string path)
    {
        _path = path;
    }

    /// <summary>词库仍有部分行无法解析，但已经备份原文件，可以继续写入。</summary>
    internal string? Warning { get; private set; }

    /// <summary>只有在「损坏行无法备份」时才进入只读，避免覆盖用户唯一的数据。</summary>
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
        var corruptLines = new List<int>();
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
                corruptLines.Add(lineNumber);
            }
        }

        store._entries = entries;
        store._index = index;

        if (corruptLines.Count > 0)
        {
            // 跳过坏行继续可用，但先把原文件整份备份，防止后续保存覆盖掉还能手工抢救的内容。
            if (TryBackup(path, out var backupPath, out var backupError))
            {
                store.Warning =
                    $"vocab.jsonl 有 {corruptLines.Count} 行损坏（第 {string.Join("、", corruptLines.Take(5))}" +
                    (corruptLines.Count > 5 ? " 等" : string.Empty) +
                    $" 行），已跳过；原文件备份为 {Path.GetFileName(backupPath)}。";
            }
            else
            {
                store.LoadError = $"vocab.jsonl 有 {corruptLines.Count} 行损坏，且备份失败（{backupError}），已禁用保存。";
            }
        }

        return store;
    }

    private static bool TryBackup(string path, out string backupPath, out string error)
    {
        backupPath = path + $".corrupt-{DateTime.Now:yyyyMMddHHmmss}.bak";
        try
        {
            File.Copy(path, backupPath, overwrite: false);
            error = string.Empty;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            backupPath = string.Empty;
            return false;
        }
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
                    Meaning = meaning,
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

    internal (bool Succeeded, string Message, VocabEntry? Removed) Delete(string word, string category)
    {
        if (IsReadOnly)
        {
            return (false, LoadError!, null);
        }

        var key = CreateKey(word, category);
        if (!_index.TryGetValue(key, out var index))
        {
            return (false, "未找到要删除的词条。", null);
        }

        try
        {
            var candidate = new List<VocabEntry>(_entries);
            var removed = candidate[index];
            candidate.RemoveAt(index);
            Persist(candidate);
            _entries = candidate;
            RebuildIndex();
            return (true, "已删除 ✓", removed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, "删除失败，原词库文件未被覆盖。", null);
        }
    }

    /// <summary>把刚删除的词条放回词库（撤销删除）。</summary>
    internal (bool Succeeded, string Message) Restore(VocabEntry entry)
    {
        if (IsReadOnly)
        {
            return (false, LoadError!);
        }

        var key = CreateKey(entry.Word, entry.Category);
        if (_index.ContainsKey(key))
        {
            return (false, "该词条已存在，无需撤销。");
        }

        try
        {
            var candidate = new List<VocabEntry>(_entries) { entry };
            Persist(candidate);
            _entries = candidate;
            RebuildIndex();
            return (true, $"已撤销删除：{entry.Word} ✓");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, "撤销失败，请检查文件是否被占用。");
        }
    }

    /// <summary>导出完整词库为 JSON 数组，用于换机迁移或外部备份。</summary>
    internal void ExportJson(string path)
    {
        var content = JsonSerializer.Serialize(_entries, BackupJsonOptions);
        AtomicFileWriter.WriteAllText(path, content);
    }

    /// <summary>
    /// 从 JSON 数组（或 JSONL）合并导入：同词同分类保留较新的释义、较大的命中次数，
    /// 不删除任何已有词条。
    /// </summary>
    internal (bool Succeeded, string Message, int Imported) ImportJson(
        string path,
        out IReadOnlyList<string> categories)
    {
        categories = Array.Empty<string>();
        if (IsReadOnly)
        {
            return (false, LoadError!, 0);
        }

        List<VocabEntry>? incoming;
        try
        {
            incoming = ParseBackup(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return (false, $"读取备份失败：{ex.Message}", 0);
        }

        if (incoming is null || incoming.Count == 0)
        {
            return (false, "备份文件里没有可导入的词条。", 0);
        }

        var candidate = new List<VocabEntry>(_entries);
        var index = new Dictionary<string, int>(_index, StringComparer.Ordinal);
        var imported = 0;
        var seenCategories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in incoming)
        {
            var word = (entry.Word ?? string.Empty).Trim();
            var category = (entry.Category ?? string.Empty).Trim();
            var meaning = entry.Meaning ?? string.Empty;
            if (word.Length == 0 || category.Length == 0)
            {
                continue;
            }

            var key = CreateKey(word, category);
            seenCategories.Add(category);
            if (index.TryGetValue(key, out var existingIndex))
            {
                var existing = candidate[existingIndex];
                var useIncoming = entry.LastSeen >= existing.LastSeen;
                candidate[existingIndex] = new VocabEntry
                {
                    Word = existing.Word,
                    Meaning = useIncoming ? meaning : existing.Meaning,
                    Category = existing.Category,
                    Created = existing.Created <= entry.Created ? existing.Created : entry.Created,
                    LastSeen = existing.LastSeen >= entry.LastSeen ? existing.LastSeen : entry.LastSeen,
                    Hits = Math.Max(existing.Hits, entry.Hits),
                    Type = existing.Type
                };
                imported++;
            }
            else
            {
                index[key] = candidate.Count;
                candidate.Add(new VocabEntry
                {
                    Word = word,
                    Meaning = meaning,
                    Category = category,
                    Created = entry.Created,
                    LastSeen = entry.LastSeen,
                    Hits = entry.Hits <= 0 ? 1 : entry.Hits,
                    Type = string.IsNullOrEmpty(entry.Type)
                        ? TextClassifier.Classify(word) == TextKind.Word ? "word" : "phrase"
                        : entry.Type
                });
                imported++;
            }
        }

        try
        {
            Persist(candidate);
            _entries = candidate;
            RebuildIndex();
            categories = seenCategories.ToList();
            return (true, $"已导入 {imported} 个词条（合并，不覆盖已有词条）。", imported);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, "导入失败，原词库文件未被覆盖。", 0);
        }
    }

    private static List<VocabEntry>? ParseBackup(string content)
    {
        var trimmed = content.TrimStart();
        if (trimmed.StartsWith('['))
        {
            return JsonSerializer.Deserialize<List<VocabEntry>>(content, BackupJsonOptions);
        }

        var entries = new List<VocabEntry>();
        foreach (var line in content.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var entry = JsonSerializer.Deserialize<VocabEntry>(line.Trim(), JsonOptions);
            if (entry is not null)
            {
                entries.Add(entry);
            }
        }

        return entries;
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
