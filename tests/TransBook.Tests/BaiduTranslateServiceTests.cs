using System.Net;
using System.Text;
using TransBook.Services;

namespace TransBook.Tests;

public class BaiduTranslateServiceTests
{
    [Fact]
    public void CreateSign_MatchesIndependentMd5Vector()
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
        Assert.Equal(new[] { "你好", "世界" }, result.Parts);
    }

    [Fact]
    public void ParseResponse_ConvertsErrorWithoutLeakingDetails()
    {
        const string json = "{\"error_code\":52003,\"error_msg\":\"unauthorized\"}";

        var result = BaiduTranslateService.ParseResponse(json);

        Assert.False(result.Succeeded);
        Assert.Equal("52003", result.ErrorCode);
        Assert.DoesNotContain("unauthorized", result.ErrorMessage);
    }

    [Fact]
    public async Task TranslateSmartAsync_MissingAppId_DoesNotSendRequest()
    {
        var handler = new FakeHandler();
        using var client = new HttpClient(handler);
        using var service = new BaiduTranslateService(client);

        var result = await service.TranslateSmartAsync("hello", "", "", "", CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal(0, handler.RequestCount);
    }

    [Fact]
    public async Task TranslateSmartAsync_UsesLlmEndpointWithBearerKey()
    {
        var handler = new FakeHandler();
        using var client = new HttpClient(handler);
        using var service = new BaiduTranslateService(client);

        var result = await service.TranslateSmartAsync("hello", "id", "app-key", "api-key", CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("你好", result.Text);
        Assert.Equal("https://fanyi-api.baidu.com/ait/api/aiTextTranslate", handler.LastUri);
        Assert.Equal("Bearer", handler.LastAuthScheme);
        Assert.Equal("api-key", handler.LastAuthParameter);
        Assert.Contains("\"model_type\":\"llm\"", handler.LastContent);
    }

    [Fact]
    public async Task TranslateSmartAsync_FallsBackToGeneralWhenLlmAuthFails()
    {
        var handler = new FakeHandler
        {
            Responder = request => request.RequestUri!.AbsolutePath.Contains("/ait/")
                ? Json("{\"error_code\":\"54001\",\"error_msg\":\"Invalid token\"}")
                : Json("{\"trans_result\":[{\"dst\":\"你好\"}]}")
        };
        using var client = new HttpClient(handler);
        using var service = new BaiduTranslateService(client);

        var result = await service.TranslateSmartAsync("hello", "id", "app-key", "api-key", CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(2, handler.RequestCount);
        Assert.EndsWith("/api/trans/vip/translate", handler.LastUri);
        Assert.Contains("sign=", handler.LastContent);
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(body, Encoding.UTF8, "application/json")
    };

    private sealed class FakeHandler : HttpMessageHandler
    {
        internal int RequestCount { get; private set; }
        internal string LastMethod { get; private set; } = string.Empty;
        internal string LastContent { get; private set; } = string.Empty;
        internal string LastUri { get; private set; } = string.Empty;
        internal string? LastAuthScheme { get; private set; }
        internal string? LastAuthParameter { get; private set; }
        internal Func<HttpRequestMessage, HttpResponseMessage>? Responder { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            RequestCount++;
            LastMethod = request.Method.Method;
            LastUri = request.RequestUri?.ToString() ?? string.Empty;
            LastAuthScheme = request.Headers.Authorization?.Scheme;
            LastAuthParameter = request.Headers.Authorization?.Parameter;
            LastContent = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return Responder?.Invoke(request)
                   ?? Json("{\"trans_result\":[{\"dst\":\"你好\"}]}");
        }
    }
}
