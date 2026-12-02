using TransBook.Services;

namespace TransBook.Tests;

public class BaiduTranslateServiceTests
{
    [Fact]
    public void CreateSign_MatchesBaiduReferenceVector()
    {
        var sign = BaiduTranslateService.CreateSign(
            "2015063000000001",
            "苹果",
            "1435660288",
            "12345678");

        Assert.Equal("558fdd96815e4215375bda5c14085cb4", sign);
    }

    [Fact]
    public void ParseResponse_JoinsAllTranslatedLines()
    {
        const string json = "{\"trans_result\":[{\"src\":\"hello\",\"dst\":\"你好\"},{\"src\":\"world\",\"dst\":\"世界\"}]}";

        var result = BaiduTranslateService.ParseResponse(json);

        Assert.True(result.Succeeded);
        Assert.Equal($"你好{Environment.NewLine}世界", result.Text);
    }

    [Fact]
    public void ParseResponse_ConvertsErrorWithoutLeakingDetails()
    {
        const string json = "{\"error_code\":\"52003\",\"error_msg\":\"unauthorized\"}";

        var result = BaiduTranslateService.ParseResponse(json);

        Assert.False(result.Succeeded);
        Assert.Contains("AppID", result.ErrorMessage);
    }
}
