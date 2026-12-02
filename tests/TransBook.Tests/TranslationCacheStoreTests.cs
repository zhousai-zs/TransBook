using System.IO;
using TransBook.Models;
using TransBook.Services;

namespace TransBook.Tests;

public class TranslationCacheStoreTests : IDisposable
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

    private string CreatePath() => Path.Combine(_directory, "cache.json");

    [Fact]
    public void StoreAndLoad_PreservesDetailsAndMarksCacheHit()
    {
        var path = CreatePath();
        var store = TranslationCacheStore.Load(path);
        var result = TranslationResultExtensions.Success(
            "遇到；遭遇",
            details: new WordDetails
            {
                Word = "encountered",
                Phonetic = "/ɪnˈkaʊntərd/",
                DirectGloss = "遇到；遭遇",
                Usage = "意外遇到",
                Groups =
                {
                    new PartOfSpeechGroup
                    {
                        PartOfSpeech = "v.",
                        Senses = { new Sense { DefinitionZh = "意外遇到" } }
                    }
                }
            });

        store.Store("deepseek|deepseek-flash|encountered", result);
        store.Flush();
        var reloaded = TranslationCacheStore.Load(path).TryGet("deepseek|deepseek-flash|encountered");

        Assert.NotNull(reloaded);
        Assert.True(reloaded!.FromCache);
        Assert.Equal("遇到；遭遇", reloaded.Text);
        Assert.Equal("/ɪnˈkaʊntərd/", reloaded.Details!.Phonetic);
        Assert.Equal("意外遇到", reloaded.Details.Usage);
    }

    [Fact]
    public void TryGet_IsCaseSensitiveForCacheKey()
    {
        var store = TranslationCacheStore.Load(CreatePath());
        store.Store("key", TranslationResultExtensions.Success("译文"));

        Assert.Null(store.TryGet("KEY"));
    }

    [Fact]
    public void Clear_RemovesMemoryAndFile()
    {
        var path = CreatePath();
        var store = TranslationCacheStore.Load(path);
        store.Store("key", TranslationResultExtensions.Success("译文"));

        store.Clear();

        Assert.Equal(0, store.Count);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void ArchiveAndReset_BacksUpOldFileAndCreatesEmptyCache()
    {
        var path = CreatePath();
        var store = TranslationCacheStore.Load(path);
        store.Store("key", TranslationResultExtensions.Success("译文"));

        var backup = store.ArchiveAndReset();

        Assert.True(File.Exists(backup));
        Assert.Contains("cache_bak_", Path.GetFileName(backup));
        Assert.Equal(0, store.Count);
        Assert.Equal("[]", File.ReadAllText(path));
    }
}
