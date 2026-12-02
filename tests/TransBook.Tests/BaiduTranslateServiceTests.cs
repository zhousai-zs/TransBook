using System.Net;
using System.Text;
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

    [Fact]
    public async Task TranslateAsync_MissingCredentials_DoesNotSendRequest()
    {
        var handler = new FakeHandler();
        using var client = new HttpClient(handler);
        using var service = new BaiduTranslateService(client);

        var result = await service.TranslateAsync("hello", "", "", CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task TranslateAsync_SendsPostWithFormAndParsesResponse()
    {
        var handler = new FakeHandler
        {
            Response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("{\"trans_result\":[{\"dst\":\"你好\"}]}", Encoding.UTF8, "application/json")
            }
        };
        using var client = new HttpClient(handler);
        using var service = new BaiduTranslateService(client);

        var result = await service.TranslateAsync("hello", "id", "key", CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("你好", result.Text);
        Assert.Equal(1, handler.RequestCount);
        Assert.Equal("POST", handler.LastMethod);
        Assert.Contains("from=en", handler.LastContent);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        internal int RequestCount { get; private set; }
        internal string LastMethod { get; private set; } = string.Empty;
        internal string LastContent { get; private set; } = string.Empty;
        internal HttpResponseMessage Response { get; set; } = new(HttpStatusCode.OK);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            LastMethod = request.Method.Method;
            LastContent = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return Response;
        }
    }
}
