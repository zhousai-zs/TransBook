using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace TransBook.Services;

internal enum LlmProvider
{
    PackyApi,
    DeepSeek
}

internal sealed record LlmTextResult(bool Succeeded, string Text, string ErrorMessage);

internal sealed class OpenAiCompatibleClient : IDisposable
{
    private readonly HttpClient _client;

    internal OpenAiCompatibleClient()
        : this(new HttpClient())
    {
    }

    internal OpenAiCompatibleClient(HttpClient client)
    {
        _client = client;
        _client.Timeout = TimeSpan.FromSeconds(60);
    }

    /// <summary>拉取 OpenAI 兼容服务的模型列表，只返回可对话的文本模型。</summary>
    internal async Task<IReadOnlyList<string>> GetModelsAsync(
        LlmProvider provider,
        string baseUrl,
        string apiKey,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            throw new InvalidOperationException("请先填写该服务的 API Key。");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, BuildUrl(baseUrl, "/v1/models"));
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey.Trim());
        using var response = await _client.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"获取模型列表失败（HTTP {(int)response.StatusCode}）。");
        }

        using var document = JsonDocument.Parse(body);
        if (!document.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<string>();
        }

        var models = new List<string>();
        foreach (var item in data.EnumerateArray())
        {
            var id = item.TryGetProperty("id", out var idValue) ? idValue.GetString() : null;
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            if (provider == LlmProvider.PackyApi &&
                item.TryGetProperty("supported_endpoint_types", out var types) &&
                types.ValueKind == JsonValueKind.Array &&
                !types.EnumerateArray().Any(type =>
                    string.Equals(type.GetString(), "openai-response", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            models.Add(id);
        }

        return models;
    }

    /// <summary>调用模型完成一次生成；Packy 走 Responses API，DeepSeek 走 Chat Completions。</summary>
    internal async Task<LlmTextResult> CompleteAsync(
        LlmProvider provider,
        string baseUrl,
        string model,
        string apiKey,
        string instructions,
        string userContent,
        bool jsonOutput,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return new LlmTextResult(false, string.Empty, "尚未配置该翻译引擎的 API Key。");
        }

        if (string.IsNullOrWhiteSpace(model))
        {
            return new LlmTextResult(false, string.Empty, "尚未选择翻译模型。");
        }

        try
        {
            return provider == LlmProvider.PackyApi
                ? await CompletePackyAsync(baseUrl, model, apiKey, instructions, userContent, cancellationToken)
                : await CompleteDeepSeekAsync(baseUrl, model, apiKey, instructions, userContent, jsonOutput, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new LlmTextResult(false, string.Empty, "已取消查询。");
        }
        catch (OperationCanceledException)
        {
            return new LlmTextResult(false, string.Empty, "模型响应超时，请稍后重试。");
        }
        catch (HttpRequestException)
        {
            return new LlmTextResult(false, string.Empty, "网络连接失败，请检查网络后重试。");
        }
        catch (JsonException)
        {
            return new LlmTextResult(false, string.Empty, "模型返回了无法识别的结果。");
        }
    }

    private async Task<LlmTextResult> CompletePackyAsync(
        string baseUrl,
        string model,
        string apiKey,
        string instructions,
        string userContent,
        CancellationToken cancellationToken)
    {
        var payload = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["model"] = model,
            ["instructions"] = instructions,
            ["input"] = new[] { new Dictionary<string, string> { ["role"] = "user", ["content"] = userContent } },
            ["store"] = false
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, BuildUrl(baseUrl, "/v1/responses"))
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey.Trim());

        using var response = await _client.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;

        if (!response.IsSuccessStatusCode)
        {
            return new LlmTextResult(false, string.Empty, ExtractErrorMessage(root, response.StatusCode));
        }

        if (root.TryGetProperty("output", out var output) && output.ValueKind == JsonValueKind.Array)
        {
            var builder = new StringBuilder();
            foreach (var item in output.EnumerateArray())
            {
                if (!item.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var part in content.EnumerateArray())
                {
                    if (part.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                    {
                        builder.Append(text.GetString());
                    }
                }
            }

            return builder.Length > 0
                ? new LlmTextResult(true, builder.ToString(), string.Empty)
                : new LlmTextResult(false, string.Empty, "模型没有返回文本内容。");
        }

        return new LlmTextResult(false, string.Empty, ExtractErrorMessage(root, response.StatusCode));
    }

    private async Task<LlmTextResult> CompleteDeepSeekAsync(
        string baseUrl,
        string model,
        string apiKey,
        string instructions,
        string userContent,
        bool jsonOutput,
        CancellationToken cancellationToken)
    {
        var payload = new Dictionary<string, object>
        {
            ["model"] = model,
            ["messages"] = new[]
            {
                new Dictionary<string, string> { ["role"] = "system", ["content"] = instructions },
                new Dictionary<string, string> { ["role"] = "user", ["content"] = userContent }
            },
            ["stream"] = false
        };
        if (jsonOutput)
        {
            payload["response_format"] = new Dictionary<string, string> { ["type"] = "json_object" };
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, BuildUrl(baseUrl, "/v1/chat/completions"))
        {
            Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey.Trim());

        using var response = await _client.SendAsync(request, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        using var document = JsonDocument.Parse(body);
        var root = document.RootElement;

        if (!response.IsSuccessStatusCode)
        {
            return new LlmTextResult(false, string.Empty, ExtractErrorMessage(root, response.StatusCode));
        }

        if (root.TryGetProperty("choices", out var choices) &&
            choices.ValueKind == JsonValueKind.Array &&
            choices.GetArrayLength() > 0 &&
            choices[0].TryGetProperty("message", out var message) &&
            message.TryGetProperty("content", out var content) &&
            content.ValueKind == JsonValueKind.String)
        {
            return new LlmTextResult(true, content.GetString() ?? string.Empty, string.Empty);
        }

        return new LlmTextResult(false, string.Empty, "模型没有返回文本内容。");
    }

    private static string ExtractErrorMessage(JsonElement root, System.Net.HttpStatusCode statusCode)
    {
        if (root.TryGetProperty("error", out var error))
        {
            if (error.ValueKind == JsonValueKind.Object &&
                error.TryGetProperty("message", out var message) &&
                message.ValueKind == JsonValueKind.String)
            {
                return $"模型服务错误：{message.GetString()}";
            }

            if (error.ValueKind == JsonValueKind.String)
            {
                return $"模型服务错误：{error.GetString()}";
            }
        }

        return $"模型服务暂时不可用（HTTP {(int)statusCode}）。";
    }

    private static string BuildUrl(string baseUrl, string path)
    {
        var root = baseUrl.Trim().TrimEnd('/');
        if (root.EndsWith("/v1", StringComparison.OrdinalIgnoreCase))
        {
            root = root[..^3];
        }

        return root + path;
    }

    public void Dispose() => _client.Dispose();
}
