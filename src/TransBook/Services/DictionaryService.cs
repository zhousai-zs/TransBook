using System.Net.Http;
using System.Text.Json;
using TransBook.Models;

namespace TransBook.Services;

internal sealed class DictionaryService : IDisposable
{
    private const string Endpoint = "https://api.dictionaryapi.dev/api/v2/entries/en/";
    private readonly HttpClient _client = new() { Timeout = TimeSpan.FromSeconds(6) };

    internal async Task<WordDetails?> LookupAsync(string word, CancellationToken cancellationToken)
    {
        var url = Endpoint + Uri.EscapeDataString(word.Trim());
        using var response = await _client.GetAsync(url, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        if (document.RootElement.ValueKind != JsonValueKind.Array || document.RootElement.GetArrayLength() == 0)
        {
            return null;
        }

        var root = document.RootElement[0];
        var details = new WordDetails { Word = word.Trim() };

        if (root.TryGetProperty("phonetics", out var phonetics) && phonetics.ValueKind == JsonValueKind.Array)
        {
            details.Phonetic = phonetics.EnumerateArray()
                .Select(item => GetString(item, "text"))
                .FirstOrDefault(text => !string.IsNullOrWhiteSpace(text)) ?? string.Empty;
            details.AudioUrl = phonetics.EnumerateArray()
                .Select(item => GetString(item, "audio"))
                .FirstOrDefault(audio => !string.IsNullOrWhiteSpace(audio)) ?? string.Empty;
        }

        if (details.Phonetic.Length == 0)
        {
            details.Phonetic = GetString(root, "phonetic");
        }

        if (!root.TryGetProperty("meanings", out var meanings) || meanings.ValueKind != JsonValueKind.Array)
        {
            return details.Groups.Count > 0 ? details : null;
        }

        // 常见词性优先（形容词/动词/名词/副词），避免生僻词性排在最前。
        var priority = new[] { "adjective", "verb", "noun", "adverb" };
        var orderedMeanings = meanings.EnumerateArray()
            .OrderBy(item =>
            {
                var index = Array.IndexOf(priority, GetString(item, "partOfSpeech").ToLowerInvariant());
                return index < 0 ? priority.Length : index;
            });

        foreach (var meaning in orderedMeanings.Take(3))
        {
            var group = new PartOfSpeechGroup { PartOfSpeech = GetString(meaning, "partOfSpeech") };
            if (!meaning.TryGetProperty("definitions", out var definitions) || definitions.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var definition in definitions.EnumerateArray().Take(3))
            {
                var sense = new Sense
                {
                    DefinitionEn = GetString(definition, "definition"),
                    ExampleEn = GetString(definition, "example")
                };
                if (sense.DefinitionEn.Length > 0)
                {
                    group.Senses.Add(sense);
                }
            }

            if (group.Senses.Count > 0)
            {
                details.Groups.Add(group);
            }
        }

        return details.Groups.Count > 0 ? details : null;
    }

    public void Dispose() => _client.Dispose();

    private static string GetString(JsonElement element, string propertyName)
    {
        return element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(propertyName, out var value)
            && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;
    }
}
