using System.IO;
using TransBook.Services;

namespace TransBook.Tests;

public class ConfigStoreTests : IDisposable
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

    private string CreatePath() => Path.Combine(_directory, "config.json");

    [Fact]
    public void Load_CreatesDefaultConfig()
    {
        var store = ConfigStore.Load(CreatePath());

        Assert.Equal("Ctrl+Q", store.Config.Hotkey);
        Assert.True(store.Config.AutoStart);
        Assert.Equal("通用词组", store.Config.DefaultCategory);
    }

    [Fact]
    public void Save_PersistsChangedValues()
    {
        var path = CreatePath();
        var store = ConfigStore.Load(path);
        store.Config.BaiduAppId = "test-id";
        store.Config.Hotkey = "Alt+T";
        store.Save();

        var reloaded = ConfigStore.Load(path);

        Assert.Equal("test-id", reloaded.Config.BaiduAppId);
        Assert.Equal("Alt+T", reloaded.Config.Hotkey);
    }

    [Fact]
    public void Save_EncryptsSecretsOnDiskButLoadsThemBack()
    {
        var path = CreatePath();
        var store = ConfigStore.Load(path);
        store.Config.BaiduAppKey = "super-secret-key";
        store.Config.DeepSeekApiKey = "sk-deepseek";
        store.Save();

        var raw = File.ReadAllText(path);
        Assert.DoesNotContain("super-secret-key", raw);
        Assert.DoesNotContain("sk-deepseek", raw);
        Assert.Contains("dpapi:", raw);

        var reloaded = ConfigStore.Load(path);
        Assert.Equal("super-secret-key", reloaded.Config.BaiduAppKey);
        Assert.Equal("sk-deepseek", reloaded.Config.DeepSeekApiKey);
    }

    [Fact]
    public void Load_AcceptsLegacyPlaintextAndMigratesImmediately()
    {
        var path = CreatePath();
        Directory.CreateDirectory(_directory);
        File.WriteAllText(
            path,
            "{\"hotkey\":\"Ctrl+Q\",\"baiduAppKey\":\"legacy-plain\",\"autoStart\":true}");

        var store = ConfigStore.Load(path);
        Assert.Equal("legacy-plain", store.Config.BaiduAppKey);
        Assert.DoesNotContain("legacy-plain", File.ReadAllText(path));
        Assert.Equal("legacy-plain", ConfigStore.Load(path).Config.BaiduAppKey);
    }

    [Fact]
    public void Load_RecoversFromCorruptJsonInsteadOfBlockingStartup()
    {
        var path = CreatePath();
        Directory.CreateDirectory(_directory);
        File.WriteAllText(path, "{ 这不是 JSON ");

        var store = ConfigStore.Load(path);

        // 用默认配置继续跑，原文件已备份，损坏内容不会丢。
        Assert.Equal("Ctrl+Q", store.Config.Hotkey);
        var backups = Directory.GetFiles(_directory, "config.json.corrupt-*.bak");
        Assert.Single(backups);
        Assert.Contains("这不是 JSON", File.ReadAllText(backups[0]));
        Assert.Equal("Ctrl+Q", ConfigStore.Load(path).Config.Hotkey);
    }
}
