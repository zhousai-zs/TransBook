using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;

namespace TransBook.Services;

internal enum AudioOutcome
{
    /// <summary>播放了在线词典/合成音频。</summary>
    RemoteAudio,

    /// <summary>在线音频不可用，改用 Windows 系统朗读。</summary>
    SystemSpeech,

    /// <summary>两种方式都失败。</summary>
    Failed,

    /// <summary>本次播放被新的请求打断，属于正常情况。</summary>
    Canceled
}

internal sealed record AudioPlaybackResult(AudioOutcome Outcome, string Message);

/// <summary>
/// 单词发音：先把音频下载到本地缓存再播放，失败时回退到系统朗读。
/// </summary>
/// <remarks>
/// 旧实现直接把 dictionaryapi.dev 返回的 URL 交给 WPF 的 <see cref="MediaPlayer"/>。实测这些
/// 媒体地址已经全部返回 404（部分网络下是 403），MediaPlayer 只能异步报 MediaFailed，
/// 用户听到的是一段沉默后再被系统朗读接管，看起来就是「音频播放失败」。
/// 现在改成：先 HTTP 下载并校验内容（挡掉 404 的 HTML 错误页），落到本地缓存，
/// 再用 MediaPlayer 播放本地文件；任何一步失败都直接走系统朗读，并且一定有可见反馈。
/// </remarks>
internal sealed class AudioPlaybackService : IDisposable
{
    private const int MinAudioBytes = 1024;
    private const int MaxCacheFiles = 300;
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(6);

    private readonly HttpClient _client;
    private readonly string _cacheDirectory;
    private MediaPlayer? _player;
    private CancellationTokenSource? _currentCts;
    private bool _disposed;

    internal AudioPlaybackService(string cacheDirectory)
    {
        _cacheDirectory = cacheDirectory;
        _client = new HttpClient { Timeout = DownloadTimeout };
        _client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) TransBook/1.0");
    }

    /// <summary>播放某个单词的发音。必须在 UI 线程调用（<see cref="MediaPlayer"/> 有线程亲和性）。</summary>
    internal async Task<AudioPlaybackResult> PlayAsync(string word, string? dictionaryAudioUrl)
    {
        if (string.IsNullOrWhiteSpace(word))
        {
            return new AudioPlaybackResult(AudioOutcome.Failed, "没有可朗读的单词。");
        }

        // 只取消上一次，不在这里 Dispose：上一次调用的 finally 会释放它自己的 CTS，
        // 提前 Dispose 会让对方已注册的取消回调抛 ObjectDisposedException。
        CancelCurrent();

        var cts = new CancellationTokenSource();
        _currentCts = cts;
        var trimmed = word.Trim();

        try
        {
            foreach (var url in BuildCandidateUrls(trimmed, dictionaryAudioUrl))
            {
                if (cts.IsCancellationRequested)
                {
                    return new AudioPlaybackResult(AudioOutcome.Canceled, string.Empty);
                }

                var file = await TryGetAudioFileAsync(url, cts.Token);
                if (file is null)
                {
                    continue;
                }

                if (await TryPlayFileAsync(file, cts.Token))
                {
                    return new AudioPlaybackResult(AudioOutcome.RemoteAudio, string.Empty);
                }
            }
        }
        catch (OperationCanceledException)
        {
            return new AudioPlaybackResult(AudioOutcome.Canceled, string.Empty);
        }
        catch (Exception ex)
        {
            LogService.Error("播放在线发音失败，回退系统朗读。", ex);
        }
        finally
        {
            if (ReferenceEquals(_currentCts, cts))
            {
                _currentCts = null;
            }

            cts.Dispose();
        }

        if (cts.IsCancellationRequested)
        {
            return new AudioPlaybackResult(AudioOutcome.Canceled, string.Empty);
        }

        if (PronunciationService.TrySpeak(trimmed))
        {
            return new AudioPlaybackResult(AudioOutcome.SystemSpeech, string.Empty);
        }

        return new AudioPlaybackResult(
            AudioOutcome.Failed,
            "发音失败：在线音频不可用，系统朗读也没能启动。请检查网络和 Windows 语音组件。");
    }

    /// <summary>停止播放并打断未完成的下载。</summary>
    internal void Stop()
    {
        CancelCurrent();
        try
        {
            _player?.Stop();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            // 播放器已释放，忽略。
        }
    }

    private void CancelCurrent()
    {
        var cts = _currentCts;
        _currentCts = null;
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (Exception ex) when (ex is ObjectDisposedException or AggregateException)
        {
            // 上一次调用已经结束并释放，忽略。
        }
    }

    /// <summary>
    /// 候选音源：优先用有道词典的发音接口（国内直连稳定），再退回词典接口自带的音频地址。
    /// </summary>
    private static IEnumerable<string> BuildCandidateUrls(string word, string? dictionaryAudioUrl)
    {
        yield return "https://dict.youdao.com/dictvoice?audio=" + Uri.EscapeDataString(word) + "&type=2";

        if (!string.IsNullOrWhiteSpace(dictionaryAudioUrl) &&
            Uri.TryCreate(dictionaryAudioUrl.Trim(), UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            yield return uri.AbsoluteUri;
        }
    }

    /// <summary>下载音频到本地缓存；已经缓存过就直接返回路径，失败返回 null。</summary>
    private async Task<string?> TryGetAudioFileAsync(string url, CancellationToken cancellationToken)
    {
        var cachePath = Path.Combine(_cacheDirectory, Hash(url) + ".mp3");
        try
        {
            var info = new FileInfo(cachePath);
            if (info.Exists && info.Length >= MinAudioBytes)
            {
                return cachePath;
            }

            Directory.CreateDirectory(_cacheDirectory);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(DownloadTimeout);
            using var response = await _client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                LogService.Info($"发音下载失败（HTTP {(int)response.StatusCode}）：{url}");
                return null;
            }

            var bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token);
            if (!LooksLikeAudio(bytes))
            {
                LogService.Info($"发音地址返回的不是音频，已忽略：{url}");
                return null;
            }

            var tempPath = cachePath + ".tmp";
            await File.WriteAllBytesAsync(tempPath, bytes, timeout.Token);
            File.Move(tempPath, cachePath, overwrite: true);
            TrimCache();
            return cachePath;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or TaskCanceledException)
        {
            LogService.Info($"发音下载异常（{ex.GetType().Name}）：{url}");
            return null;
        }
    }

    /// <summary>挡掉 404 时返回的 HTML 错误页，避免 MediaPlayer 去解析网页。</summary>
    private static bool LooksLikeAudio(byte[] bytes)
    {
        if (bytes.Length < MinAudioBytes)
        {
            return false;
        }

        // ID3 头（mp3）、MPEG 帧同步（0xFF Ex/Fx）、RIFF（wav）、OggS
        if (bytes[0] == 0x49 && bytes[1] == 0x44 && bytes[2] == 0x33)
        {
            return true;
        }

        if (bytes[0] == 0xFF && (bytes[1] & 0xE0) == 0xE0)
        {
            return true;
        }

        if (bytes[0] == 0x52 && bytes[1] == 0x49 && bytes[2] == 0x46 && bytes[3] == 0x46)
        {
            return true;
        }

        if (bytes[0] == 0x4F && bytes[1] == 0x67 && bytes[2] == 0x67 && bytes[3] == 0x53)
        {
            return true;
        }

        var head = Encoding.ASCII.GetString(bytes, 0, Math.Min(64, bytes.Length)).TrimStart();
        return !head.StartsWith("<", StringComparison.Ordinal) &&
               !head.StartsWith("{", StringComparison.Ordinal);
    }

    private async Task<bool> TryPlayFileAsync(string path, CancellationToken cancellationToken)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || !dispatcher.CheckAccess())
        {
            LogService.Error("播放在线发音失败：不在 UI 线程。");
            return false;
        }

        MediaPlayer player;
        try
        {
            player = _player ??= CreatePlayer();
        }
        catch (Exception ex)
        {
            LogService.Error("创建音频播放器失败。", ex);
            return false;
        }

        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        void OnOpened(object? sender, EventArgs args) => completion.TrySetResult(player.HasAudio);

        void OnFailed(object? sender, ExceptionEventArgs args)
        {
            LogService.Error("MediaPlayer 播放失败。", args.ErrorException);
            completion.TrySetResult(false);
        }

        player.MediaOpened += OnOpened;
        player.MediaFailed += OnFailed;

        try
        {
            player.Stop();
            player.Close();
            player.Volume = 1.0;
            player.Open(new Uri(path, UriKind.Absolute));
            player.Play();

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(OpenTimeout);
            using var registration = timeout.Token.Register(() =>
            {
                LogService.Info("MediaPlayer 打开音频超时。");
                completion.TrySetResult(false);
            });

            return await completion.Task;
        }
        catch (Exception ex) when (ex is UriFormatException or ArgumentException or InvalidOperationException or IOException)
        {
            LogService.Error("打开音频文件失败。", ex);
            return false;
        }
        finally
        {
            player.MediaOpened -= OnOpened;
            player.MediaFailed -= OnFailed;
        }
    }

    private MediaPlayer CreatePlayer()
    {
        return new MediaPlayer { Volume = 1.0 };
    }

    /// <summary>缓存目录只保留最近使用的若干个文件，避免无限增长。</summary>
    private void TrimCache()
    {
        try
        {
            var files = new DirectoryInfo(_cacheDirectory)
                .EnumerateFiles("*.mp3")
                .OrderByDescending(file => file.LastAccessTimeUtc)
                .Skip(MaxCacheFiles)
                .ToList();
            foreach (var file in files)
            {
                file.Delete();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 清理失败不影响播放。
        }
    }

    private static string Hash(string value)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        return Convert.ToHexString(bytes, 0, 12).ToLowerInvariant();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        CancelCurrent();
        try
        {
            _player?.Close();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            // 忽略。
        }

        _player = null;
        _client.Dispose();
    }
}
