using System.IO;
using TransBook.Services;

namespace TransBook.Tests;

public class VocabStoreTests : IDisposable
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

    private string CreatePath() => Path.Combine(_directory, "vocab.jsonl");

    [Fact]
    public void Save_DuplicateWordInSameCategory_IncrementsHitsWithoutNewRow()
    {
        var path = CreatePath();
        var store = VocabStore.Load(path);
        var first = store.Save("Example", "示例", "通用词组");

        var second = VocabStore.Load(path).Save("example", "新的释义", "通用词组");

        Assert.Equal(VocabSaveStatus.Added, first.Status);
        Assert.Equal(VocabSaveStatus.AlreadySaved, second.Status);
        var reloaded = VocabStore.Load(path);
        var entry = Assert.Single(reloaded.Entries);
        Assert.Equal(2, entry.Hits);
        Assert.Equal("示例", entry.Meaning);
    }

    [Fact]
    public void Save_SameWordInDifferentCategories_CreatesTwoEntries()
    {
        var path = CreatePath();
        var store = VocabStore.Load(path);

        store.Save("refactor", "重构", "通用词组");
        store.Save("refactor", "重构", "代码开发");

        Assert.Equal(2, store.Entries.Count);
    }

    [Fact]
    public void Save_Sentence_IsRejected()
    {
        var store = VocabStore.Load(CreatePath());

        var result = store.Save("one two three four", "译文", "通用词组");

        Assert.Equal(VocabSaveStatus.Failed, result.Status);
        Assert.Empty(store.Entries);
    }

    [Fact]
    public void Load_CorruptLine_DisablesSavingAndPreservesOriginalFile()
    {
        var path = CreatePath();
        Directory.CreateDirectory(_directory);
        const string content = "{\"word\":\"broken\"\n";
        File.WriteAllText(path, content);

        var store = VocabStore.Load(path);
        var result = store.Save("word", "词", "通用词组");

        Assert.True(store.IsReadOnly);
        Assert.Equal(VocabSaveStatus.Failed, result.Status);
        Assert.Equal(content, File.ReadAllText(path));
    }
}
