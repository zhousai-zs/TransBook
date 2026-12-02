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
}
