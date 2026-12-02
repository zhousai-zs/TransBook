using System.IO;
using System.Text.Json;
using TransBook.Models;

namespace TransBook.Services;

/// <summary>
/// 翻译结果本地缓存：按“引擎 + 模型 + 文本”区分，最多保留 500 条，重复查询零网络请求。
/// 写盘做了延迟合并，避免每查一个词就把整份缓存重写一遍；退出时由 <see cref="Flush"/> 兜底。
/// </summary>
internal sealed class TranslationCacheStore : IDisposable
{
    private const int MaxEntries = 500;
    private static readonly TimeSpan FlushDelay = TimeSpan.FromSeconds(1.5);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = false
    };

    private readonly string _path;
    private readonly Dictionary<string, CachedEntry> _entries = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private readonly System.Threading.Timer _flushTimer;
    private bool _dirty;
    private bool _disposed;

    private TranslationCacheStore(string path)
    {
        _path = path;
        _flushTimer = new System.Threading.Timer(_ => FlushSafe(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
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
            if (_disposed)
            {
                return;
            }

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

            _dirty = true;
            _flushTimer.Change(FlushDelay, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>立即把内存缓存写入磁盘；退出应用、强制刷新前调用。</summary>
    internal void Flush()
    {
        lock (_gate)
        {
            WriteToDisk();
        }
    }

    private void WriteToDisk()
    {
        if (!_dirty)
        {
            return;
        }

        try
        {
            var content = JsonSerializer.Serialize(_entries.Values.ToList(), JsonOptions);
            AtomicFileWriter.WriteAllText(_path, content);
            _dirty = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 缓存写失败不影响查询结果，下次查询会再次尝试。
        }
    }

    private void FlushSafe()
    {
        try
        {
            Flush();
        }
        catch (ObjectDisposedException)
        {
            // 退出过程中定时器回调可能晚到，忽略。
        }
    }

    /// <summary>把当前缓存文件重命名为 cache_bak_yyyyMMddHHmmss.json，并新建空缓存。</summary>
    internal string ArchiveAndReset()
    {
        lock (_gate)
        {
            // 先把还没落盘的条目写出去，否则它们会随归档一起丢掉。
            WriteToDisk();
            _entries.Clear();
            _dirty = false;
            _flushTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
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
            _dirty = false;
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

    public void Dispose()
    {
        Flush();
        lock (_gate)
        {
            _disposed = true;
        }

        _flushTimer.Dispose();
    }

    private sealed class CachedEntry
    {
        public string Key { get; set; } = string.Empty;
        public string Text { get; set; } = string.Empty;
        public WordDetails? Details { get; set; }
        public DateTimeOffset SavedAt { get; set; }
    }
}
