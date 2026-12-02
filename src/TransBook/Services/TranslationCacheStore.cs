using System.IO;
using System.Text.Json;
using TransBook.Models;

namespace TransBook.Services;

/// <summary>翻译结果本地缓存：按“引擎 + 模型 + 文本”区分，最多保留 500 条，重复查询零网络请求。</summary>
internal sealed class TranslationCacheStore
{
    private const int MaxEntries = 500;
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    private readonly string _path;
    private readonly Dictionary<string, CachedEntry> _entries = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    private TranslationCacheStore(string path)
    {
        _path = path;
    }

    internal int Count
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count;
            }
        }
    }

    internal static TranslationCacheStore Load(string path)
    {
        var store = new TranslationCacheStore(path);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!File.Exists(path))
            {
                return store;
            }

            var entries = JsonSerializer.Deserialize<List<CachedEntry>>(File.ReadAllText(path), JsonOptions);
            foreach (var entry in entries ?? new List<CachedEntry>())
            {
                if (!string.IsNullOrWhiteSpace(entry.Key))
                {
                    store._entries[entry.Key] = entry;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // 缓存损坏不应影响查词，直接当作空缓存。
        }

        return store;
    }

    internal TranslationResult? TryGet(string key)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out var entry))
            {
                return null;
            }

            return TranslationResultExtensions.Success(
                entry.Text,
                new[] { entry.Text },
                entry.Details,
                fromCache: true);
        }
    }

    internal void Store(string key, TranslationResult result, DateTimeOffset? now = null)
    {
        if (!result.Succeeded)
        {
            return;
        }

        lock (_gate)
        {
            _entries[key] = new CachedEntry
            {
                Key = key,
                Text = result.Text,
                Details = result.Details,
                SavedAt = now ?? DateTimeOffset.UtcNow
            };

            if (_entries.Count > MaxEntries)
            {
                foreach (var oldest in _entries.Values
                             .OrderBy(entry => entry.SavedAt)
                             .Take(_entries.Count - MaxEntries)
                             .ToList())
                {
                    _entries.Remove(oldest.Key);
                }
            }

            try
            {
                var content = JsonSerializer.Serialize(_entries.Values.ToList(), JsonOptions);
                AtomicFileWriter.WriteAllText(_path, content);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 缓存写失败不影响查询结果。
            }
        }
    }

    /// <summary>把当前缓存文件重命名为 cache_bak_yyyyMMddHHmmss.json，并新建空缓存。</summary>
    internal string ArchiveAndReset()
    {
        lock (_gate)
        {
            _entries.Clear();
            var directory = Path.GetDirectoryName(_path)!;
            Directory.CreateDirectory(directory);
            string? backupPath = null;

            if (File.Exists(_path))
            {
                var stamp = DateTime.Now.ToString("yyyyMMddHHmmss");
                backupPath = Path.Combine(directory, $"cache_bak_{stamp}.json");
                var suffix = 1;
                while (File.Exists(backupPath))
                {
                    backupPath = Path.Combine(directory, $"cache_bak_{stamp}_{suffix++}.json");
                }

                File.Move(_path, backupPath);
            }

            AtomicFileWriter.WriteAllText(_path, "[]");
            return backupPath ?? string.Empty;
        }
    }

    internal void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            try
            {
                if (File.Exists(_path))
                {
                    File.Delete(_path);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 忽略删除失败，下次不会命中已清空的内存缓存。
            }
        }
    }

    private sealed class CachedEntry
    {
        public string Key { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public WordDetails? Details { get; set; }
        public DateTimeOffset SavedAt { get; set; }
    }
}
