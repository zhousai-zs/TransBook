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
        Assert.Equal("新的释义", entry.Meaning);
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

        var result = store.Save("This is a whole sentence with many extra words in it.", "译文", "通用词组");

        Assert.Equal(VocabSaveStatus.Failed, result.Status);
        Assert.Empty(store.Entries);
    }

    [Fact]
    public void Load_CorruptLine_BacksUpFileAndKeepsSavingAvailable()
    {
        var path = CreatePath();
        Directory.CreateDirectory(_directory);
        const string content = "{\"word\":\"broken\"\n";
        File.WriteAllText(path, content);

        var store = VocabStore.Load(path);

        Assert.False(store.IsReadOnly);
        Assert.False(string.IsNullOrWhiteSpace(store.Warning));
        var backups = Directory.GetFiles(_directory, "vocab.jsonl.corrupt-*.bak");
        var backup = Assert.Single(backups);
        Assert.Equal(content, File.ReadAllText(backup));

        var result = store.Save("word", "词", "通用词组");
        Assert.Equal(VocabSaveStatus.Added, result.Status);
    }

    [Fact]
    public void Update_ChangesWordMeaningAndCategoryAtomically()
    {
        var path = CreatePath();
        var store = VocabStore.Load(path);
        store.Save("refactor", "重构", "通用词组");

        var result = store.Update("refactor", "通用词组", "refactor", "重构代码", "代码开发");

        Assert.True(result.Succeeded);
        var reloaded = VocabStore.Load(path);
        var entry = Assert.Single(reloaded.Entries);
        Assert.Equal("重构代码", entry.Meaning);
        Assert.Equal("代码开发", entry.Category);
        Assert.Equal(1, entry.Hits);
    }

    [Fact]
    public void Update_RejectsCollisionWithExistingEntry()
    {
        var store = VocabStore.Load(CreatePath());
        store.Save("alpha", "A", "通用词组");
        store.Save("beta", "B", "通用词组");

        var result = store.Update("beta", "通用词组", "ALPHA", "C", "通用词组");

        Assert.False(result.Succeeded);
        Assert.Equal(2, store.Entries.Count);
    }

    [Fact]
    public void Delete_RemovesOnlyTargetEntry()
    {
        var store = VocabStore.Load(CreatePath());
        store.Save("alpha", "A", "通用词组");
        store.Save("beta", "B", "通用词组");

        var result = store.Delete("alpha", "通用词组");

        Assert.True(result.Succeeded);
        var entry = Assert.Single(VocabStore.Load(CreatePath()).Entries);
        Assert.Equal("beta", entry.Word);
    }

    [Fact]
    public void FindWord_IsCaseInsensitiveAndReturnsAllCategories()
    {
        var store = VocabStore.Load(CreatePath());
        store.Save("Encounter", "遇到", "通用词组");
        store.Save("encounter", "遭遇", "代码开发");

        var matches = store.FindWord("ENCOUNTER");

        Assert.Equal(2, matches.Count);
        Assert.Equal(2, matches.Select(entry => entry.Category).Distinct().Count());
    }

    [Fact]
    public void Delete_ThenRestore_BringsEntryBack()
    {
        var store = VocabStore.Load(CreatePath());
        store.Save("alpha", "A", "通用词组");

        var deleted = store.Delete("alpha", "通用词组");
        var restored = store.Restore(deleted.Removed!);

        Assert.True(restored.Succeeded);
        var entry = Assert.Single(store.Entries);
        Assert.Equal("alpha", entry.Word);
        Assert.Equal("A", entry.Meaning);
    }

    [Fact]
    public void ExportThenImportJson_MergesWithoutDuplicating()
    {
        var target = VocabStore.Load(CreatePath());
        target.Save("alpha", "旧释义", "通用词组");

        // 备份来自更晚的时间点，导入后应保留较新的释义。
        var sourceDirectory = Path.Combine(_directory, "source");
        Directory.CreateDirectory(sourceDirectory);
        var source = VocabStore.Load(Path.Combine(sourceDirectory, "vocab.jsonl"));
        source.Save("alpha", "A", "通用词组");
        source.Save("beta", "B", "代码开发");
        var backupPath = Path.Combine(_directory, "backup.json");
        source.ExportJson(backupPath);

        var result = target.ImportJson(backupPath, out var categories);

        Assert.True(result.Succeeded);
        Assert.Equal(2, result.Imported);
        Assert.Equal(2, target.Entries.Count);
        Assert.Contains("代码开发", categories);
        Assert.Equal("A", target.FindWord("alpha").Single().Meaning);
    }

    [Fact]
    public void Warning_IsNullForCleanFile()
    {
        var store = VocabStore.Load(CreatePath());
        store.Save("alpha", "A", "通用词组");

        Assert.Null(VocabStore.Load(CreatePath()).Warning);
    }
}
