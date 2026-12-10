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
            var created = new ConfigStore(path, new AppConfig());
            created.Save();
            return created;
        }

        var json = File.ReadAllText(path);
        AppConfig config;
        try
        {
            config = ReadConfig(json);
        }
        catch (Exception ex) when (ex is InvalidDataException or JsonException)
        {
            // 配置损坏时不能让用户完全用不了软件：备份原文件，用默认配置继续启动。
            var backupPath = path + $".corrupt-{DateTime.Now:yyyyMMddHHmmss}.bak";
            try
            {
                File.Copy(path, backupPath, overwrite: false);
            }
            catch (Exception copyError) when (copyError is IOException or UnauthorizedAccessException)
            {
                backupPath = path;
            }

            LogService.Error($"config.json 无法解析，已备份为 {Path.GetFileName(backupPath)}，本次使用默认配置。", ex);
            var fallback = new ConfigStore(path, new AppConfig());
            try
            {
                fallback.Save(createBackup: false);
            }
            catch (Exception saveError) when (saveError is IOException or UnauthorizedAccessException)
            {
                // 写不进去也不影响本次启动。
            }

            return fallback;
        }

        var store = new ConfigStore(path, config);

        // 旧版本是明文配置：启动时顺手加密一次，避免用户一直停留在明文状态。
        if (!json.Contains("dpapi:", StringComparison.Ordinal) && HasSecrets(config))
        {
            try
            {
                // 不生成 .bak：旧备份里是明文密钥，留着等于没加密。
                store.Save(createBackup: false);
                var legacyBackup = path + ".bak";
                if (File.Exists(legacyBackup))
                {
                    File.Delete(legacyBackup);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 迁移失败不阻止启动，下次保存配置时会再加密。
            }
        }

        return store;
    }

    private static bool HasSecrets(AppConfig config)
    {
        return config.BaiduAppKey.Length > 0
               || config.BaiduApiKey.Length > 0
               || config.PackyApiKey.Length > 0
               || config.DeepSeekApiKey.Length > 0;
    }

    internal void Save(bool createBackup = true)
    {
        AtomicFileWriter.WriteAllText(_path, SerializeEncrypted(Config), createBackup);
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
