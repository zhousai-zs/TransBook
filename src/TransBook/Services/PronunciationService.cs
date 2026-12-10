using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace TransBook.Services;

/// <summary>
/// 使用 Windows 自带的 SAPI 语音合成朗读，不依赖第三方包，离线可用。
/// </summary>
/// <remarks>
/// SAPI 的 SpVoice 是 COM 对象，有线程亲和性：在 A 线程创建、到 B 线程调用会抛
/// RPC_E_WRONG_THREAD(0x8001010E)。旧实现把首次创建的实例缓存在静态字段里，一旦首次调用
/// 来自线程池线程，之后所有 UI 线程的调用都会失败，表现为「发音永久不可用」。
/// 现在统一放在一个专属 STA 线程上创建和调用，失败时销毁重建一次，避免一次失败就永久失效。
/// </remarks>
internal static class PronunciationService
{
    private static readonly Lazy<SpeakerThread> Speaker =
        new(() => new SpeakerThread(), LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>异步朗读（立即返回）。成功表示已交给语音引擎，不代表朗读已完成。</summary>
    internal static bool TrySpeak(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        try
        {
            return Speaker.Value.TrySpeak(text);
        }
        catch (Exception ex)
        {
            LogService.Error("系统朗读调用失败", ex);
            return false;
        }
    }

    /// <summary>打断当前朗读并清空排队内容。</summary>
    internal static void Stop()
    {
        try
        {
            Speaker.Value.Stop();
        }
        catch (Exception ex)
        {
            LogService.Error("停止系统朗读失败", ex);
        }
    }

    private sealed class SpeakerThread
    {
        private const int SvsFlagsAsync = 1;
        private const int SvsFlagsPurgeBeforeSpeak = 2;
        private static readonly TimeSpan InvokeTimeout = TimeSpan.FromSeconds(3);

        private readonly object _gate = new();
        private Dispatcher? _dispatcher;
        private Type? _voiceType;
        private object? _voice;

        internal SpeakerThread()
        {
            using var ready = new ManualResetEventSlim(false);
            var thread = new Thread(() =>
            {
                _dispatcher = Dispatcher.CurrentDispatcher;
                ready.Set();
                Dispatcher.Run();
            })
            {
                IsBackground = true,
                Name = "TransBook.Speech"
            };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            if (!ready.Wait(TimeSpan.FromSeconds(3)))
            {
                LogService.Error("系统朗读线程启动超时。");
            }
        }

        internal bool TrySpeak(string text)
        {
            return Invoke(() => SpeakCore(text));
        }

        internal void Stop()
        {
            Invoke(() =>
            {
                try
                {
                    if (_voice is null || _voiceType is null)
                    {
                        return true;
                    }

                    _voiceType.InvokeMember(
                        "Speak",
                        BindingFlags.InvokeMethod,
                        binder: null,
                        target: _voice,
                        args: new object[] { string.Empty, SvsFlagsAsync | SvsFlagsPurgeBeforeSpeak });
                    return true;
                }
                catch (Exception ex) when (IsRecoverable(ex))
                {
                    ReleaseVoice();
                    return true;
                }
            });
        }

        private bool Invoke(Func<bool> action)
        {
            var dispatcher = _dispatcher;
            if (dispatcher is null || dispatcher.HasShutdownStarted)
            {
                return false;
            }

            try
            {
                // 带超时：语音线程若被卡住，也不能把 UI 线程一起拖死。
                var result = dispatcher.Invoke(action, DispatcherPriority.Normal, CancellationToken.None, InvokeTimeout);
                return result is true;
            }
            catch (TimeoutException)
            {
                LogService.Error("系统朗读线程无响应，已跳过本次朗读。");
                return false;
            }
            catch (Exception ex) when (ex is TaskCanceledException or InvalidOperationException)
            {
                LogService.Error("系统朗读线程不可用。", ex);
                return false;
            }
        }

        private bool SpeakCore(string text)
        {
            lock (_gate)
            {
                for (var attempt = 0; attempt < 2; attempt++)
                {
                    try
                    {
                        _voiceType ??= Type.GetTypeFromProgID("SAPI.SpVoice");
                        if (_voiceType is null)
                        {
                            LogService.Error("系统朗读不可用：系统没有注册 SAPI.SpVoice（可能缺少语音组件）。");
                            return false;
                        }

                        _voice ??= Activator.CreateInstance(_voiceType);
                        if (_voice is null)
                        {
                            LogService.Error("系统朗读不可用：无法创建 SAPI 语音对象。");
                            return false;
                        }

                        // flag 1 = SVSFlagsAsync：立即返回，朗读在语音线程继续，不阻塞界面。
                        _voiceType.InvokeMember(
                            "Speak",
                            BindingFlags.InvokeMethod,
                            binder: null,
                            target: _voice,
                            args: new object[] { text, SvsFlagsAsync });
                        return true;
                    }
                    catch (Exception ex) when (IsRecoverable(ex))
                    {
                        // 第一次失败通常是 COM 实例已失效，销毁重建再试一次。
                        LogService.Error($"系统朗读第 {attempt + 1} 次尝试失败。", ex);
                        ReleaseVoice();
                    }
                }

                return false;
            }
        }

        private static bool IsRecoverable(Exception exception)
        {
            return exception is COMException
                or TargetInvocationException
                or MissingMethodException
                or InvalidCastException
                or ArgumentException;
        }

        private void ReleaseVoice()
        {
            var voice = _voice;
            _voice = null;
            if (voice is null)
            {
                return;
            }

            try
            {
                if (Marshal.IsComObject(voice))
                {
                    Marshal.FinalReleaseComObject(voice);
                }
            }
            catch (Exception ex) when (ex is COMException or InvalidOperationException)
            {
                // 释放失败不影响下次重建。
            }
        }
    }
}
