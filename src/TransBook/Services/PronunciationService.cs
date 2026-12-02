using System.Reflection;
using System.Runtime.InteropServices;

namespace TransBook.Services;

/// <summary>使用 Windows 自带的 SAPI 语音合成朗读，不依赖第三方包，离线可用。</summary>
internal static class PronunciationService
{
    private static readonly object Gate = new();
    private static Type? _voiceType;
    private static object? _voice;

    internal static bool TrySpeak(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        lock (Gate)
        {
            try
            {
                _voiceType ??= Type.GetTypeFromProgID("SAPI.SpVoice");
                if (_voiceType is null)
                {
                    return false;
                }

                _voice ??= Activator.CreateInstance(_voiceType);
                if (_voice is null)
                {
                    return false;
                }

                // flag 1 = SVSFlagsAsync：立即返回，朗读在系统语音线程继续，不阻塞界面。
                _voiceType.InvokeMember(
                    "Speak",
                    BindingFlags.InvokeMethod,
                    binder: null,
                    target: _voice,
                    args: new object[] { text, 1 });
                return true;
            }
            catch (Exception ex) when (ex is COMException or TargetInvocationException or MissingMethodException)
            {
                return false;
            }
        }
    }
}
