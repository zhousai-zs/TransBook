using System.IO;
using TransBook.Services;

namespace TransBook.Tests;

public class CategoryStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "TransBookTests",
        Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private string CreatePath() => Path.Combine(_directory, "categories.json");

    [Fact]
    public void Load_CreatesDefaultCategories()
    {
        var store = CategoryStore.Load(CreatePath());

        Assert.Equal(new[] { "通用词组", "代码开发" }, store.Categories);
    }

    [Fact]
    public void AddAndRemove_PersistsCategories()
    {
        var store = CategoryStore.Load(CreatePath());
        var added = store.Add("金融");
        Assert.True(added.Succeeded);

        var removed = store.Remove("金融", _ => false);

        Assert.True(removed.Succeeded);
        Assert.Equal(2, CategoryStore.Load(CreatePath()).Categories.Count);
    }

    [Fact]
    public void Remove_DefaultOrUsedCategory_IsRejected()
    {
        var store = CategoryStore.Load(CreatePath());

        Assert.False(store.Remove(CategoryStore.DefaultCategory, _ => false).Succeeded);
        Assert.False(store.Remove("代码开发", _ => true).Succeeded);
    }
}
