using TransBook.Services;

namespace TransBook.Tests;

public class OfflineDictionaryServiceTests
{
    [Fact]
    public void Lookup_KnownWord_ReturnsStructuredDetails()
    {
        var service = new OfflineDictionaryService();

        var details = service.Lookup("significant");

        Assert.NotNull(details);
        Assert.Equal("significant", details!.Word);
        Assert.False(string.IsNullOrWhiteSpace(details.Phonetic));
        Assert.False(string.IsNullOrWhiteSpace(details.DirectGloss));
        Assert.NotEmpty(details.Groups);
        Assert.Contains(details.Groups, group => group.PartOfSpeech.Length > 0);
    }

    [Fact]
    public void Lookup_IsCaseInsensitive()
    {
        var service = new OfflineDictionaryService();

        var lower = service.Lookup("encounter");
        var upper = service.Lookup("ENCOUNTER");

        Assert.NotNull(lower);
        Assert.NotNull(upper);
        Assert.Equal(lower!.DirectGloss, upper!.DirectGloss);
    }

    [Fact]
    public void Lookup_UnknownWord_ReturnsNull()
    {
        var service = new OfflineDictionaryService();

        Assert.Null(service.Lookup("zzzznotarealword"));
    }

    [Fact]
    public void Lookup_Phrase_ReturnsNull()
    {
        var service = new OfflineDictionaryService();

        Assert.Null(service.Lookup("take off"));
    }

    [Fact]
    public void Count_IsPopulatedFromEmbeddedResource()
    {
        var service = new OfflineDictionaryService();

        Assert.True(service.Count > 10_000);
    }

    [Theory]
    [InlineData("n. 苹果", "n.", "苹果")]
    [InlineData("ad. 同样地", "adv.", "同样地")]
    [InlineData("a. 重要的", "adj.", "重要的")]
    [InlineData("vt. 遇见", "v.", "遇见")]
    public void BuildWordDetails_NormalizesPartOfSpeech(string line, string expectedPos, string expectedDefinition)
    {
        var details = OfflineDictionaryService.BuildWordDetails("word", string.Empty, line);

        var group = Assert.Single(details.Groups);
        Assert.Equal(expectedPos, group.PartOfSpeech);
        Assert.Equal(expectedDefinition, group.Senses[0].DefinitionZh);
    }

    [Fact]
    public void BuildWordDetails_SkipsDomainTagsAndUsesFirstLineAsGloss()
    {
        var details = OfflineDictionaryService.BuildWordDetails(
            "apple", "'æpl", "n. 苹果\n[医] 苹果\n[计] 苹果公司");

        Assert.Equal("n. 苹果", details.Groups[0].PartOfSpeech + " " + details.Groups[0].Senses[0].DefinitionZh);
        Assert.Equal("苹果", details.Groups[0].Senses[0].DefinitionZh);
        Assert.Equal("苹果", details.DirectGloss);
        Assert.Single(details.Groups);
    }

    [Fact]
    public void BuildWordDetails_LineWithoutPartOfSpeechBecomesDirectGloss()
    {
        var details = OfflineDictionaryService.BuildWordDetails("hmm", string.Empty, "嗯，表示犹豫");

        Assert.Equal("嗯，表示犹豫", details.DirectGloss);
        Assert.Single(details.Groups);
    }
}
