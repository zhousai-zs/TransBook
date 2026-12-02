using TransBook.Models;
using TransBook.Services;

namespace TransBook.Tests;

public class TranslationServiceLlmParsingTests
{
    [Fact]
    public void TryBuildLlmWordResult_ParsesJsonAndFallsBackToDictionaryMetadata()
    {
        var dictionary = new WordDetails
        {
            Word = "encountered",
            Phonetic = "/ɪnˈkaʊntəd/",
            AudioUrl = "https://example.com/audio.mp3"
        };
        const string json = """
            ```json
            {"core":"遇到；遭遇","usage":"多指意外遇到困难或某人","groups":[
              {"pos":"v.","senses":[
                {"definition_zh":"意外遇到某人或发现某物","definition_en":"to meet unexpectedly",
                 "example_en":"We encountered problems.","example_zh":"我们遇到了问题。"}
              ]}
            ]}
            ```
            """;

        var result = TranslationService.TryBuildLlmWordResult("encountered", json, dictionary);

        Assert.NotNull(result);
        Assert.True(result!.Succeeded);
        Assert.Equal("/ɪnˈkaʊntəd/", result.Details!.Phonetic);
        Assert.Equal("https://example.com/audio.mp3", result.Details.AudioUrl);
        Assert.Equal("遇到；遭遇", result.Details.DirectGloss);
        Assert.Equal("多指意外遇到困难或某人", result.Details.Usage);
        Assert.Single(result.Details.Groups);
        Assert.Equal("v.", result.Details.Groups[0].PartOfSpeech);
        Assert.Contains("遇到", result.Text);
    }

    [Fact]
    public void TryBuildLlmWordResult_RejectsNonJson()
    {
        var result = TranslationService.TryBuildLlmWordResult("hello", "抱歉，我无法回答。", null);

        Assert.Null(result);
    }

    [Theory]
    [InlineData("baidu", TranslationEngineKind.Baidu)]
    [InlineData("packy", TranslationEngineKind.PackyApi)]
    [InlineData("deepseek", TranslationEngineKind.DeepSeek)]
    [InlineData("unknown", TranslationEngineKind.Baidu)]
    public void ParseEngine_MapsConfigValue(string value, TranslationEngineKind expected)
    {
        Assert.Equal(expected, TranslationService.ParseEngine(value));
    }
}
