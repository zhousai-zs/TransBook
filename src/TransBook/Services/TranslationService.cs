using TransBook.Models;

namespace TransBook.Services;

internal sealed class TranslationService
{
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

    internal TranslationService(DictionaryService dictionary, BaiduTranslateService baidu)
    {
        _dictionary = dictionary;
        _baidu = baidu;
    }

    internal async Task<TranslationResult> TranslateAsync(
        string text,
        AppConfig config,
        CancellationToken cancellationToken)
    {
        var kind = TextClassifier.Classify(text);
        if (kind == TextKind.Word)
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

        var summaryLines = new List<string> { details.DirectGloss };
        summaryLines.AddRange(details.Groups
            .Select(group => $"{Abbreviate(group.PartOfSpeech)} {string.Join("；", group.Senses.Select(sense => sense.DefinitionZh))}")
            .Where(line => line.Trim().Length > 4));

        return TranslationResultExtensions.Success(string.Join(Environment.NewLine, summaryLines), translation.Parts, details);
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
        return PartOfSpeechAbbreviations.TryGetValue(partOfSpeech.ToLowerInvariant(), out var abbreviation)
            ? abbreviation
            : partOfSpeech;
    }
}
