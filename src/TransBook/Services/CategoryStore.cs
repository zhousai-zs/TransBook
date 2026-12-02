using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TransBook.Services;

internal sealed class CategoryStore
{
    public const string DefaultCategory = "通用词组";
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly string _path;
    private string[] _categories;

    private CategoryStore(string path, string[] categories, string? loadError)
    {
        _path = path;
        _categories = categories;
        LoadError = loadError;
    }

    internal string? LoadError { get; }

    internal bool IsReadOnly => LoadError is not null;

    internal IReadOnlyList<string> Categories => _categories;

    internal static CategoryStore Load(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path))
        {
            var categories = new[] { DefaultCategory, "代码开发" };
            AtomicFileWriter.WriteAllText(path, JsonSerializer.Serialize(categories, JsonOptions));
            return new CategoryStore(path, categories, null);
        }

        try
        {
            var loaded = JsonSerializer.Deserialize<string[]>(File.ReadAllText(path), JsonOptions);
            if (loaded is null)
            {
                throw new JsonException("分类文件为空。");
            }

            var categories = loaded
                .Where(item => !string.IsNullOrWhiteSpace(item))
                .Select(item => item.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (!categories.Contains(DefaultCategory))
            {
                categories.Insert(0, DefaultCategory);
            }

            return new CategoryStore(path, categories.ToArray(), null);
        }
        catch (JsonException)
        {
            return new CategoryStore(
                path,
                new[] { DefaultCategory, "代码开发" },
                "categories.json 已损坏，分类修改已禁用，原文件保持不变。");
        }
    }

    internal (bool Succeeded, string Message) Add(string category)
    {
        if (IsReadOnly)
        {
            return (false, LoadError!);
        }

        category = category.Trim();
        if (category.Length == 0)
        {
            return (false, "分类名称不能为空。");
        }

        if (_categories.Any(item => string.Equals(item, category, StringComparison.OrdinalIgnoreCase)))
        {
            return (false, "该分类已存在。");
        }

        return SaveCategories(_categories.Append(category).ToArray());
    }

    internal (bool Succeeded, string Message) Remove(
        string category,
        Func<string, bool> isCategoryUsed)
    {
        if (IsReadOnly)
        {
            return (false, LoadError!);
        }

        if (string.Equals(category, DefaultCategory, StringComparison.Ordinal))
        {
            return (false, "“通用词组”是默认分类，不能删除。");
        }

        if (isCategoryUsed(category))
        {
            return (false, "该分类仍被词条使用，请先调整相关词条分类。");
        }

        return SaveCategories(_categories.Where(item => item != category).ToArray());
    }

    /// <summary>导入备份后，把备份里出现但本地没有的分类补进来（不会删除任何分类）。</summary>
    internal void EnsureCategories(IEnumerable<string> categories)
    {
        if (IsReadOnly)
        {
            return;
        }

        var missing = categories
            .Select(item => item.Trim())
            .Where(item => item.Length > 0 &&
                           !_categories.Contains(item, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (missing.Count == 0)
        {
            return;
        }

        SaveCategories(_categories.Concat(missing).ToArray());
    }

    private (bool Succeeded, string Message) SaveCategories(string[] categories)
    {
        try
        {
            AtomicFileWriter.WriteAllText(_path, JsonSerializer.Serialize(categories, JsonOptions));
            _categories = categories;
            return (true, string.Empty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, "分类保存失败，请检查文件是否被占用。");
        }
    }
}
