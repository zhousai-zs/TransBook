using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using TransBook.Models;

namespace TransBook.Services;

internal sealed class BaiduTranslateService : IDisposable
{
    private const string GeneralEndpoint = "https://fanyi-api.baidu.com/api/trans/vip/translate";
    private const string LlmEndpoint = "https://fanyi-api.baidu.com/ait/api/aiTextTranslate";
    private static readonly TimeSpan MinRequestInterval = TimeSpan.FromMilliseconds(1050);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(20);
    private readonly HttpClient _client;
    private readonly SemaphoreSlim _requestLock = new(1, 1);
    private DateTime _lastRequestStartedUtc = DateTime.MinValue;
    private bool _isDisposed;

    internal BaiduTranslateService()
        : this(new HttpClient(new HttpClientHandler { AutomaticDecompression = DecompressionMethods.All }))
    {
    }

    internal BaiduTranslateService(HttpClient client)
    {
        _client = client;
        _client.Timeout = Timeout.InfiniteTimeSpan;
    }

    internal static string CreateSign(string appId, string text, string salt, string appKey)
    {
        var source = appId + text + salt + appKey;
        var hash = MD5.HashData(Encoding.UTF8.GetBytes(source));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    /// <summary>
    /// 优先走大模型文本翻译（API Key 鉴权），未配置 Key 或鉴权失败时回退到通用文本翻译（sign 鉴权）。
    /// </summary>
    internal async Task<TranslationResult> TranslateSmartAsync(
        string text,
        string appId,
        string appKey,
        string apiKey,
        CancellationToken cancellationToken)
    {
        text = text.Trim();
        if (text.Length == 0)
        {
            return TranslationResultExtensions.Failure("请输入需要翻译的内容。");
        }

        if (string.IsNullOrWhiteSpace(appId))
        {
            return TranslationResultExtensions.Failure("尚未配置百度翻译 AppID，请前往设置。");
        }

        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            var json = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["appid"] = appId,
                ["from"] = "en",
                ["to"] = "zh",
                ["q"] = text,
                ["model_type"] = "llm"
            });
            using var request = new HttpRequestMessage(HttpMethod.Post, LlmEndpoint)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
            var llmResult = await SendAsync(request, cancellationToken);

            var canFallback = !string.IsNullOrWhiteSpace(appKey);
            if (llmResult.Succeeded || !canFallback ||
                llmResult.ErrorCode is not ("52003" or "54001" or "58002" or "90107"))
            {
                return llmResult;
            }
        }
        else if (string.IsNullOrWhiteSpace(appKey))
        {
            return TranslationResultExtensions.Failure("尚未配置百度翻译 API Key 或 AppKey，请前往设置。");
        }

        var salt = Guid.NewGuid().ToString("N");
        using var form = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["q"] = text,
            ["from"] = "en",
            ["to"] = "zh",
            ["appid"] = appId,
            ["salt"] = salt,
            ["sign"] = CreateSign(appId, text, salt, appKey)
        });
        using var generalRequest = new HttpRequestMessage(HttpMethod.Post, GeneralEndpoint) { Content = form };
        return await SendAsync(generalRequest, cancellationToken);
    }

    private async Task<TranslationResult> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var entered = false;
        try
        {
            await _requestLock.WaitAsync(cancellationToken);
            entered = true;

            var remaining = MinRequestInterval - (DateTime.UtcNow - _lastRequestStartedUtc);
            if (remaining > TimeSpan.Zero)
            {
                await Task.Delay(remaining, cancellationToken);
            }

            _lastRequestStartedUtc = DateTime.UtcNow;
            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(RequestTimeout);

            using var response = await _client.SendAsync(request, timeoutSource.Token);
            var responseText = await response.Content.ReadAsStringAsync(timeoutSource.Token);
            if (!response.IsSuccessStatusCode)
            {
                return TranslationResultExtensions.Failure(
                    $"翻译服务暂时不可用（HTTP {(int)response.StatusCode}）。");
            }

            return ParseResponse(responseText);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return TranslationResultExtensions.Failure("已取消查询。");
        }
        catch (OperationCanceledException)
        {
            return TranslationResultExtensions.Failure("翻译请求超时，请稍后重试。");
        }
        catch (HttpRequestException)
        {
            return TranslationResultExtensions.Failure("网络连接失败，请检查网络后重试。");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return TranslationResultExtensions.Failure("翻译服务返回了无法识别的结果。");
        }
        finally
        {
            if (entered)
            {
                _requestLock.Release();
            }
        }
    }

    internal static TranslationResult ParseResponse(string responseText)
    {
        using var document = JsonDocument.Parse(responseText);
        var root = document.RootElement;

        var errorCode = GetString(root, "error_code");
        if (!string.IsNullOrWhiteSpace(errorCode) && errorCode != "52000")
        {
            var message = errorCode switch
            {
                "52001" or "52002" => "翻译服务暂时不可用，请稍后重试。",
                "52003" or "54001" => "百度翻译凭据无效，请检查 API Key、AppID 和 AppKey。",
                "54003" => "查询过于频繁，请稍后再试。",
                "58001" => "翻译服务不支持当前语言方向。",
                "58002" => "百度翻译服务当前已关闭，请在控制台开通。",
                _ => $"翻译失败（百度错误码 {errorCode}）。"
            };
            return TranslationResultExtensions.Failure(message, errorCode);
        }

        if (!root.TryGetProperty("trans_result", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return TranslationResultExtensions.Failure("翻译结果为空，请稍后重试。");
        }

        var translated = new List<string>();
        foreach (var item in items.EnumerateArray())
        {
            var dst = GetString(item, "dst");
            if (!string.IsNullOrWhiteSpace(dst))
            {
                translated.Add(dst.Trim());
            }
        }

        return translated.Count == 0
            ? TranslationResultExtensions.Failure("翻译结果为空，请稍后重试。")
            : TranslationResultExtensions.Success(string.Join(Environment.NewLine, translated), translated);
    }

    private static string GetString(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var value))
        {
            return string.Empty;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Number => value.GetRawText(),
            _ => string.Empty
        };
    }

    public void Dispose()
    {
        if (_isDisposed)
        {
            return;
        }

        _isDisposed = true;
        _client.Dispose();
        _requestLock.Dispose();
    }
}
