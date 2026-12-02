using System.Text;
using System.IO;
using System.Text.Json;
using TransBook.Models;

namespace TransBook.Services;

internal sealed class ConfigStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    private readonly string _path;

    private ConfigStore(string path, AppConfig config)
    {
        _path = path;
        Config = config;
    }

    internal AppConfig Config { get; private set; }

    internal static ConfigStore Load(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path))
        {
            var store = new ConfigStore(path, new AppConfig());
            store.Save();
            return store;
        }

        var config = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(path), JsonOptions)
                     ?? new AppConfig();
        return new ConfigStore(path, config);
    }

    internal void Save()
    {
        AtomicFileWriter.WriteAllText(_path, JsonSerializer.Serialize(Config, JsonOptions));
    }
}
