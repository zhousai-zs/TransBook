using System.Net;
using System.Text;
using TransBook.Services;

namespace TransBook.Tests;

public class OpenAiCompatibleClientTests
{
    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    [Fact]
    public async Task GetModelsAsync_FiltersNonResponseModelsForPacky()
    {
        var handler = new FakeHandler(_ => Json(
            "{\"data\":[{\"id\":\"gpt-6.1-terra\",\"supported_endpoint_types\":[\"openai-response\"]}," +
            "{\"id\":\"image-only\",\"supported_endpoint_types\":[\"images\"]}]}"));
        using var client = new HttpClient(handler);
        using var service = new OpenAiCompatibleClient(client);

        var models = await service.GetModelsAsync(LlmProvider.PackyApi, "https://cf.api.fan", "key", CancellationToken.None);

        Assert.Equal(new[] { "gpt-6.1-terra" }, models);
    }

    [Fact]
    public async Task CompleteAsync_ParsesPackyResponsesOutput()
    {
        var handler = new FakeHandler(_ => Json(
            "{\"status\":\"completed\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"你好\"}]}]}"));
        using var client = new HttpClient(handler);
        using var service = new OpenAiCompatibleClient(client);

        var result = await service.CompleteAsync(
            LlmProvider.PackyApi, "https://slb-v1.api.fan", "gpt-6.1-terra", "key",
            "instructions", "hello", false, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal("你好", result.Text);
        Assert.EndsWith("/v1/responses", handler.LastUri);
    }

    [Fact]
    public async Task CompleteAsync_ParsesDeepSeekChatCompletion()
    {
        var handler = new FakeHandler(_ => Json(
            "{\"choices\":[{\"message\":{\"content\":\"{\\\"core\\\":\\\"测试\\\"}\"}}]}"));
        using var client = new HttpClient(handler);
        using var service = new OpenAiCompatibleClient(client);

        var result = await service.CompleteAsync(
            LlmProvider.DeepSeek, "https://api.deepseek.com", "deepseek-flash", "key",
            "instructions", "hello", true, CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Contains("core", result.Text);
        Assert.EndsWith("/v1/chat/completions", handler.LastUri);
        Assert.Contains("\"json_object\"", handler.LastContent);
    }

    [Fact]
    public async Task CompleteAsync_ConvertsApiErrorToFriendlyMessage()
    {
        var handler = new FakeHandler(_ => Json(
            "{\"error\":{\"message\":\"invalid api key\"}}", HttpStatusCode.Unauthorized));
        using var client = new HttpClient(handler);
        using var service = new OpenAiCompatibleClient(client);

        var result = await service.CompleteAsync(
            LlmProvider.PackyApi, "https://cf.api.fan", "gpt-6.1-terra", "bad",
            "instructions", "hello", false, CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Contains("invalid api key", result.ErrorMessage);
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        internal string LastUri { get; private set; } = string.Empty;
        internal string LastContent { get; private set; } = string.Empty;

        internal FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri?.ToString() ?? string.Empty;
            LastContent = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return _responder(request);
        }
    }
}
