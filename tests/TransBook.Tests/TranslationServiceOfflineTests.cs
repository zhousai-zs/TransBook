using System.IO;
using TransBook.Models;
using TransBook.Services;

namespace TransBook.Tests;

public class TranslationServiceOfflineTests : IDisposable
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

    [Fact]
    public async Task TranslateAsync_PreferOffline_AnswersFromLocalDictionary()
    {
        var cache = TranslationCacheStore.Load(Path.Combine(_directory, "cache.json"));
        using var dictionary = new DictionaryService();
        using var baidu = new BaiduTranslateService();
        using var llm = new OpenAiCompatibleClient();
        var service = new TranslationService(
            dictionary, baidu, llm, cache, new OfflineDictionaryService());

        var config = new AppConfig { PreferOfflineDictionary = true };
        var result = await service.TranslateAsync("significant", config, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Contains("离线", result.Warning);
        Assert.Equal(TranslationSource.Offline, result.Source);
        Assert.NotNull(result.Details);
        Assert.Equal("significant", result.Details!.Word);
        cache.Dispose();
    }

    [Fact]
    public async Task TranslateAsync_ExplicitOffline_WorksEvenWhenPreferenceIsOff()
    {
        var cache = TranslationCacheStore.Load(Path.Combine(_directory, "cache2.json"));
        using var dictionary = new DictionaryService();
        using var baidu = new BaiduTranslateService();
        using var llm = new OpenAiCompatibleClient();
        var service = new TranslationService(
            dictionary, baidu, llm, cache, new OfflineDictionaryService());

        var config = new AppConfig { PreferOfflineDictionary = false, TranslationEngine = "deepseek" };
        var result = await service.TranslateAsync(
            "encounter", config, CancellationToken.None, TranslationSource.Offline);

        Assert.True(result.Succeeded);
        Assert.Equal(TranslationSource.Offline, result.Source);
        cache.Dispose();
    }

    [Fact]
    public async Task TranslateAsync_ExplicitOffline_UnknownWord_ReportsWithoutNetwork()
    {
        var cache = TranslationCacheStore.Load(Path.Combine(_directory, "cache3.json"));
        using var dictionary = new DictionaryService();
        using var baidu = new BaiduTranslateService();
        using var llm = new OpenAiCompatibleClient();
        var service = new TranslationService(
            dictionary, baidu, llm, cache, new OfflineDictionaryService());

        var config = new AppConfig();
        var result = await service.TranslateAsync(
            "zzzznotarealword", config, CancellationToken.None, TranslationSource.Offline);

        Assert.False(result.Succeeded);
        Assert.Contains("没有收录", result.ErrorMessage);
        cache.Dispose();
    }
}
