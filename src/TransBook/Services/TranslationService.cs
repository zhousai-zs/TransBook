using System.Text.Json;
using System.Text.Json.Serialization;
using TransBook.Models;

namespace TransBook.Services;

public enum TranslationEngineKind
{
    Baidu,
    PackyApi,
    DeepSeek
}

internal sealed class TranslationService
{
    private const string WordInstructions =
        "你是英语学习词典编辑，服务中文母语学习者。只输出一个 JSON 对象，不要 Markdown、不要解释。\n" +
        "JSON 结构：{\"core\":\"最核心的中文释义，20字以内\",\"phonetic\":\"IPA音标，可空\"," +
        "\"usage\":\"一句中文用法或语义辨析提示，可空\",\"groups\":[{\"pos\":\"adj.\"," +
        "\"senses\":[{\"definition_zh\":\"该义项的中文解释\",\"definition_en\":\"英文释义\"," +
        "\"example_en\":\"英文例句\",\"example_zh\":\"例句中文翻译\"}]}]}\n" +
        "要求：1-3 个词性，每个词性 1-3 个义项，优先常用义，例句简短自然，不要编造生僻义。";

    private const string SentenceInstructions =
        "你是专业翻译。把用户提供的英文翻译成自然、准确的简体中文。只输出译文，不要解释、不要引号、不要 Markdown。";

    private static readonly Dictionary<string, string> PartOfSpeechAbbreviations = new()
    {
        ["noun"] = "n.",
        ["verb"] = "v.",
        ["adjective"] = "adj.",
        ["adverb"] = "adv.",
        ["preposition"] = "prep.",
        ["conjunction"] = "conj.",
        ["pronoun"] = "pron.",
        ["interjection"] = "int.",
        ["determiner"] = "det.",
        ["exclamation"] = "excl."
    };

    private readonly DictionaryService _dictionary;
    private readonly BaiduTranslateService _baidu;
    private readonly OpenAiCompatibleClient _llm;
    private readonly TranslationCacheStore _cache;
    private readonly OfflineDictionaryService _offline;

    internal TranslationService(
        DictionaryService dictionary,
        BaiduTranslateService baidu,
        OpenAiCompatibleClient llm,
        TranslationCacheStore cache,
        OfflineDictionaryService offline)
    {
        _dictionary = dictionary;
        _baidu = baidu;
        _llm = llm;
        _cache = cache;
        _offline = offline;
    }

    /// <summary>内置离线词典的词条数，供设置页展示。</summary>
    internal int OfflineEntryCount => _offline.Count;

    /// <summary>判断内置词典是否收录该词，用于换源前的快速提示。</summary>
    internal bool HasOfflineEntry(string? text) => _offline.Lookup(text) is not null;

    internal static TranslationEngineKind ParseEngine(string? value)    {
        return value?.ToLowerInvariant() switch
        {
            "packy" or "packyapi" => TranslationEngineKind.PackyApi,
            "deepseek" => TranslationEngineKind.DeepSeek,
            _ => TranslationEngineKind.Baidu
        };
    }

    /// <param name="requestedSource">本次显式指定的翻译源；<see cref="TranslationSource.Auto"/> 表示按配置决定。</param>
    internal async Task<TranslationResult> TranslateAsync(
        string text,
        AppConfig config,
        CancellationToken cancellationToken,
        TranslationSource requestedSource = TranslationSource.Auto)
    {
        if (TextClassifier.Classify(text) == TextKind.Unsupported)
        {
            return TranslationResultExtensions.Failure("目前只支持英文内容，请选中英文后再试。");
        }

        var kind = TextClassifier.Classify(text);

        // 用户明确要求离线词典：只查本地，没收录就直说，不偷偷联网。
        if (requestedSource == TranslationSource.Offline)
        {
            var localEntry = _offline.Lookup(text);
            return localEntry is not null
                ? BuildOfflineResult(localEntry, fellBack: false)
                : TranslationResultExtensions.Failure($"内置离线词典没有收录 “{text.Trim()}”，可换其他源重译。");
        }

        var engine = requestedSource switch
        {
            TranslationSource.Baidu => TranslationEngineKind.Baidu,
            TranslationSource.PackyApi => TranslationEngineKind.PackyApi,
            TranslationSource.DeepSeek => TranslationEngineKind.DeepSeek,
            _ => ParseEngine(config.TranslationEngine)
        };

        var cacheKey = BuildCacheKey(engine, config, text);
        var cached = _cache.TryGet(cacheKey);
        if (cached is not null)
        {
            return cached with { Source = ToTranslationSource(engine) };
        }

        // 用户选择「优先离线」时，单词直接走内置词典：零延迟、零额度消耗。
        if (requestedSource == TranslationSource.Auto && config.PreferOfflineDictionary && kind == TextKind.Word)
        {
            var local = _offline.Lookup(text);
            if (local is not null)
            {
                return BuildOfflineResult(local, fellBack: false);
            }
        }

        TranslationResult result;
        if (engine != TranslationEngineKind.Baidu)
        {
            var (llmResult, llmError) = await TryTranslateWithLlmAsync(text, engine, config, cancellationToken);
            if (llmResult is not null)
            {
                result = llmResult with { Source = ToTranslationSource(engine) };
            }
            else
            {
                // 回退必须让用户看见：否则界面上只显示「百度翻译」，看起来像模型配置没生效。
                var baiduResult = (await TranslateWithBaiduAsync(text, config, cancellationToken))
                    with { Source = TranslationSource.Baidu };
                var reason = string.IsNullOrWhiteSpace(llmError) ? "大模型没有返回可用结果" : llmError.Trim();
                result = baiduResult.Succeeded
                    ? baiduResult with { Warning = $"大模型翻译不可用（{reason}），已回退百度翻译" }
                    : baiduResult;
            }
        }
        else
        {
            result = (await TranslateWithBaiduAsync(text, config, cancellationToken)) with { Source = TranslationSource.Baidu };
        }

        if (result.Succeeded)
        {
            _cache.Store(cacheKey, result);
            return result;
        }

        // 在线失败（断网、额度用尽、超时）时，用内置词典兜底，至少能给出释义。
        if (kind == TextKind.Word)
        {
            var local = _offline.Lookup(text);
            if (local is not null)
            {
                return BuildOfflineResult(local, fellBack: true);
            }
        }

        return result;
    }

    private static TranslationSource ToTranslationSource(TranslationEngineKind engine)
    {
        return engine switch
        {
            TranslationEngineKind.PackyApi => TranslationSource.PackyApi,
            TranslationEngineKind.DeepSeek => TranslationSource.DeepSeek,
            _ => TranslationSource.Baidu
        };
    }

    private static TranslationResult BuildOfflineResult(WordDetails details, bool fellBack)
    {
        var lines = new List<string>();
        if (details.DirectGloss.Length > 0)
        {
            lines.Add(details.DirectGloss);
        }

        lines.AddRange(details.Groups
            .Where(group => group.PartOfSpeech.Length > 0)
            .Select(group =>
                $"{group.PartOfSpeech} {string.Join("；", group.Senses.Select(sense => sense.DefinitionZh))}"));

        var warning = fellBack
            ? "在线翻译不可用，已使用内置离线词典"
            : "来自内置离线词典";

        return TranslationResultExtensions.Success(
            string.Join(Environment.NewLine, lines),
            details: details,
            warning: warning,
            source: TranslationSource.Offline);
    }

    private static string BuildCacheKey(TranslationEngineKind engine, AppConfig config, string text)
    {
        var model = engine switch
        {
            TranslationEngineKind.PackyApi => $"{config.PackyEndpoint}|{config.PackyModel}",
            TranslationEngineKind.DeepSeek => config.DeepSeekModel,
            _ => "default"
        };
        var normalized = TextClassifier.Classify(text) == TextKind.Word
            ? text.Trim().ToLowerInvariant()
            : text.Trim();
        return $"{engine}|{model}|{normalized}";
    }

    private async Task<(TranslationResult? Result, string Error)> TryTranslateWithLlmAsync(
        string text,
        TranslationEngineKind engine,
        AppConfig config,
        CancellationToken cancellationToken)
    {
        var provider = engine == TranslationEngineKind.PackyApi ? LlmProvider.PackyApi : LlmProvider.DeepSeek;
        var baseUrl = engine == TranslationEngineKind.PackyApi ? config.PackyEndpoint : Endpoints.DeepSeekDefault;
        var model = engine == TranslationEngineKind.PackyApi ? config.PackyModel : config.DeepSeekModel;
        var apiKey = engine == TranslationEngineKind.PackyApi ? config.PackyApiKey : config.DeepSeekApiKey;
        var kind = TextClassifier.Classify(text);

        if (kind != TextKind.Word)
        {
            var result = await _llm.CompleteAsync(
                provider, baseUrl, model, apiKey,
                SentenceInstructions, text, jsonOutput: false, cancellationToken);
            return result.Succeeded && result.Text.Trim().Length > 0
                ? (TranslationResultExtensions.Success(result.Text.Trim()), string.Empty)
                : (null, result.ErrorMessage);
        }

        var dictionary = await LookupWordAsync(text, cancellationToken);
        var prompt = BuildWordPrompt(text, dictionary);
        var completion = await _llm.CompleteAsync(
            provider, baseUrl, model, apiKey,
            WordInstructions, prompt, jsonOutput: true, cancellationToken);
        if (!completion.Succeeded)
        {
            return (null, completion.ErrorMessage);
        }

        var parsed = TryBuildLlmWordResult(text, completion.Text, dictionary);
        return parsed is not null
            ? (parsed, string.Empty)
            : (null, "模型返回的 JSON 无法解析");
    }

    internal static TranslationResult? TryBuildLlmWordResult(
        string word,
        string rawJson,
        WordDetails? dictionary)
    {
        var payload = ParseWordPayload(rawJson);
        if (payload is null)
        {
            return null;
        }

        var details = new WordDetails
        {
            Word = word.Trim(),
            Phonetic = string.IsNullOrWhiteSpace(payload.Phonetic) ? dictionary?.Phonetic ?? string.Empty : payload.Phonetic.Trim(),
            AudioUrl = dictionary?.AudioUrl ?? string.Empty,
            DirectGloss = payload.Core?.Trim() ?? string.Empty,
            Usage = payload.Usage?.Trim() ?? string.Empty
        };

        foreach (var group in payload.Groups ?? new List<LlmGroup>())
        {
            var pos = group.Pos?.Trim() ?? string.Empty;
            var detailGroup = new PartOfSpeechGroup { PartOfSpeech = pos };
            foreach (var sense in group.Senses ?? new List<LlmSense>())
            {
                var definition = sense.DefinitionZh?.Trim() ?? string.Empty;
                if (definition.Length == 0)
                {
                    continue;
                }

                detailGroup.Senses.Add(new Sense
                {
                    DefinitionZh = definition,
                    DefinitionEn = sense.DefinitionEn?.Trim() ?? string.Empty,
                    ExampleEn = sense.ExampleEn?.Trim() ?? string.Empty,
                    ExampleZh = sense.ExampleZh?.Trim() ?? string.Empty
                });
            }

            if (detailGroup.Senses.Count > 0)
            {
                details.Groups.Add(detailGroup);
            }
        }

        if (details.DirectGloss.Length == 0 && details.Groups.Count == 0)
        {
            return null;
        }

        if (details.Groups.Count == 0)
        {
            details.Groups.Add(new PartOfSpeechGroup
            {
                PartOfSpeech = string.Empty,
                Senses = new List<Sense>
                {
                    new() { DefinitionZh = details.DirectGloss }
                }
            });
        }

        if (details.DirectGloss.Length == 0)
        {
            details.DirectGloss = details.Groups[0].Senses[0].DefinitionZh;
        }

        var summary = new List<string> { details.DirectGloss };
        summary.AddRange(details.Groups
            .Where(group => group.PartOfSpeech.Length > 0)
            .Select(group =>
                $"{Abbreviate(group.PartOfSpeech)} {string.Join("；", group.Senses.Select(sense => sense.DefinitionZh))}")
            .Where(line => line.Trim().Length > 4));

        return TranslationResultExtensions.Success(
            string.Join(Environment.NewLine, summary),
            summary,
            details);
    }

    private static LlmWordPayload? ParseWordPayload(string rawJson)
    {
        var start = rawJson.IndexOf('{');
        var end = rawJson.LastIndexOf('}');
        if (start < 0 || end <= start)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<LlmWordPayload>(
                rawJson[start..(end + 1)],
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string BuildWordPrompt(string word, WordDetails? dictionary)
    {
        if (dictionary is null || dictionary.Groups.Count == 0)
        {
            return $"单词：{word.Trim()}\n参考词典数据：无。请直接生成准确的中文词典条目。";
        }

        var lines = new List<string> { $"单词：{word.Trim()}", "参考词典数据：" };
        foreach (var group in dictionary.Groups.Take(3))
        {
            foreach (var sense in group.Senses.Take(3))
            {
                lines.Add($"- [{group.PartOfSpeech}] {sense.DefinitionEn}");
                if (sense.ExampleEn.Length > 0)
                {
                    lines.Add($"  例句：{sense.ExampleEn}");
                }
            }
        }

        lines.Add("请基于参考数据生成中文词典条目，保留合适的英文释义和例句。");
        return string.Join(Environment.NewLine, lines);
    }

    private async Task<TranslationResult> TranslateWithBaiduAsync(
        string text,
        AppConfig config,
        CancellationToken cancellationToken)
    {
        if (TextClassifier.Classify(text) == TextKind.Word)
        {
            var details = await LookupWordAsync(text, cancellationToken);
            if (details is not null)
            {
                return await TranslateWordDetailsAsync(details, config, cancellationToken);
            }
        }

        return await _baidu.TranslateSmartAsync(
            text, config.BaiduAppId, config.BaiduAppKey, config.BaiduApiKey, cancellationToken);
    }

    private async Task<WordDetails?> LookupWordAsync(string word, CancellationToken cancellationToken)
    {
        try
        {
            return await _dictionary.LookupAsync(word, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task<TranslationResult> TranslateWordDetailsAsync(
        WordDetails details,
        AppConfig config,
        CancellationToken cancellationToken)
    {
        var lines = new List<(string Line, Action<string> Assign)>();
        var index = 0;
        var directNumber = ++index;
        lines.Add(($"[{directNumber}] {details.Word}", zh => details.DirectGloss = StripPrefix(zh, directNumber, string.Empty)));
        foreach (var group in details.Groups)
        {
            var abbreviation = Abbreviate(group.PartOfSpeech);
            foreach (var sense in group.Senses)
            {
                var number = ++index;
                lines.Add(($"[{number}] {abbreviation} {sense.DefinitionEn}",
                    zh => sense.DefinitionZh = StripPrefix(zh, number, abbreviation)));
                if (sense.ExampleEn.Length > 0)
                {
                    var exampleNumber = ++index;
                    lines.Add(($"[{exampleNumber}] 例句: {sense.ExampleEn}",
                        zh => sense.ExampleZh = StripPrefix(zh, exampleNumber, string.Empty)));
                }
            }
        }

        var translation = await _baidu.TranslateSmartAsync(
            string.Join("\n", lines.Select(item => item.Line)),
            config.BaiduAppId,
            config.BaiduAppKey,
            config.BaiduApiKey,
            cancellationToken);
        if (!translation.Succeeded)
        {
            return translation;
        }

        var count = Math.Min(lines.Count, translation.Parts.Count);
        for (var i = 0; i < count; i++)
        {
            lines[i].Assign(translation.Parts[i]);
        }

        var warning = string.Empty;
        if (translation.Parts.Count < lines.Count)
        {
            // 百度偶尔会把多行合并返回。此处丢弃没拿到译文的义项，而不是显示空卡片。
            DropUntranslatedSenses(details);
            warning = $"译文仅返回 {translation.Parts.Count}/{lines.Count} 行，已省略缺失的义项。";
        }

        var summaryLines = new List<string>();
        if (details.DirectGloss.Length > 0)
        {
            summaryLines.Add(details.DirectGloss);
        }

        summaryLines.AddRange(details.Groups
            .Select(group => $"{Abbreviate(group.PartOfSpeech)} {string.Join("；", group.Senses.Select(sense => sense.DefinitionZh))}")
            .Where(line => line.Trim().Length > 4));

        return TranslationResultExtensions.Success(
            string.Join(Environment.NewLine, summaryLines),
            translation.Parts,
            details,
            warning: warning);
    }

    /// <summary>移除没有拿到中文译文的义项和空词性分组。</summary>
    private static void DropUntranslatedSenses(WordDetails details)
    {
        foreach (var group in details.Groups)
        {
            group.Senses.RemoveAll(sense => sense.DefinitionZh.Trim().Length == 0);
        }

        details.Groups.RemoveAll(group => group.Senses.Count == 0);
    }

    private static string StripPrefix(string text, int number, string abbreviation)
    {
        var value = text.Trim();
        var marker = $"[{number}]";
        if (value.StartsWith(marker, StringComparison.Ordinal))
        {
            value = value[marker.Length..].Trim();
        }

        if (abbreviation.Length > 0 && value.StartsWith(abbreviation, StringComparison.OrdinalIgnoreCase))
        {
            value = value[abbreviation.Length..].Trim();
        }

        return value.TrimEnd('。', ';', '；');
    }

    private static string Abbreviate(string partOfSpeech)
    {
        if (partOfSpeech.Length == 0 || partOfSpeech.Contains('.'))
        {
            return partOfSpeech;
        }

        return PartOfSpeechAbbreviations.TryGetValue(partOfSpeech.ToLowerInvariant(), out var abbreviation)
            ? abbreviation
            : partOfSpeech;
    }

    private sealed class LlmWordPayload
    {
        public string? Core { get; set; }
        public string? Phonetic { get; set; }
        public string? Usage { get; set; }
        public List<LlmGroup>? Groups { get; set; }
    }

    private sealed class LlmGroup
    {
        [JsonPropertyName("pos")]
        public string? Pos { get; set; }

        [JsonPropertyName("senses")]
        public List<LlmSense>? Senses { get; set; }
    }

    private sealed class LlmSense
    {
        [JsonPropertyName("definition_zh")]
        public string? DefinitionZh { get; set; }

        [JsonPropertyName("definition_en")]
        public string? DefinitionEn { get; set; }

        [JsonPropertyName("example_en")]
        public string? ExampleEn { get; set; }

        [JsonPropertyName("example_zh")]
        public string? ExampleZh { get; set; }
    }
}
