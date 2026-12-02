using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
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

    /// <summary>落盘时需要 DPAPI 加密的字段（JSON 中的 camelCase 名）。</summary>
    private static readonly string[] SecretFields =
    {
        "baiduAppKey",
        "baiduApiKey",
        "packyApiKey",
        "deepSeekApiKey"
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

        return new ConfigStore(path, ReadConfig(File.ReadAllText(path)));
    }

    internal void Save()
    {
        AtomicFileWriter.WriteAllText(_path, SerializeEncrypted(Config));
    }

    private static AppConfig ReadConfig(string json)
    {
        JsonObject? node;
        try
        {
            node = JsonNode.Parse(json) as JsonObject;
        }
        catch (JsonException)
        {
            throw new InvalidDataException("config.json 不是有效的 JSON。");
        }

        if (node is null)
        {
            return new AppConfig();
        }

        // 旧版本写入的是明文，没有 dpapi: 前缀，Unprotect 会原样返回，下次保存时自动加密。
        foreach (var field in SecretFields)
        {
            if (node[field] is JsonValue value && value.TryGetValue<string>(out var stored))
            {
                node[field] = DpapiProtector.Unprotect(stored);
            }
        }

        return node.Deserialize<AppConfig>(JsonOptions) ?? new AppConfig();
    }

    private static string SerializeEncrypted(AppConfig config)
    {
        var node = JsonSerializer.SerializeToNode(config, JsonOptions) as JsonObject
                   ?? new JsonObject();
        foreach (var field in SecretFields)
        {
            if (node[field] is JsonValue value &&
                value.TryGetValue<string>(out var plain) &&
                plain.Length > 0)
            {
                node[field] = DpapiProtector.Protect(plain);
            }
        }

        return node.ToJsonString(JsonOptions);
    }
}
