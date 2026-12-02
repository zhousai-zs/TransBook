using TransBook.Platform;

namespace TransBook.Services;

internal sealed record SelectionCaptureResult(bool HasSelection, string Text);

internal static class SelectionCaptureService
{
    private const int MaxWaitMilliseconds = 500;
    private const int PollIntervalMilliseconds = 20;

    /// <summary>
    /// 仅当本次 Ctrl+C 真正改变了剪贴板时才算抓到选区；否则返回 HasSelection=false，
    /// 由调用方保留上一次的查询内容，避免用旧剪贴板覆盖界面。
    /// </summary>
    internal static async Task<SelectionCaptureResult> CaptureAsync(CancellationToken cancellationToken)
    {
        var snapshot = ClipboardSnapshot.TryCreate();
        if (snapshot is null || (snapshot.HasContent && !snapshot.CanRestore))
        {
            return new SelectionCaptureResult(false, string.Empty);
        }

        var initialSequence = NativeMethods.GetClipboardSequenceNumber();
        var sequenceAfterCopy = initialSequence;

        try
        {
            SendCtrlC();

            var elapsed = 0;
            while (elapsed < MaxWaitMilliseconds)
            {
                sequenceAfterCopy = NativeMethods.GetClipboardSequenceNumber();
                if (sequenceAfterCopy != initialSequence)
                {
                    break;
                }

                await Task.Delay(PollIntervalMilliseconds, cancellationToken);
                elapsed += PollIntervalMilliseconds;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (sequenceAfterCopy == initialSequence)
            {
                return new SelectionCaptureResult(false, string.Empty);
            }

            var copiedText = await ReadClipboardTextAsync(cancellationToken);
            return new SelectionCaptureResult(
                !string.IsNullOrWhiteSpace(copiedText),
                copiedText.Trim());
        }
        finally
        {
            if (sequenceAfterCopy != initialSequence)
            {
                var currentSequence = NativeMethods.GetClipboardSequenceNumber();
                if (currentSequence == sequenceAfterCopy)
                {
                    try
                    {
                        snapshot.Restore();
                    }
                    catch
                    {
                        // 剪贴板可能被其他进程占用；已取得的选区文本仍可用于查询。
                    }
                }
            }
        }
    }

    internal static string ReadClipboardText()
    {
        try
        {
            return System.Windows.Forms.Clipboard.ContainsText()
                ? System.Windows.Forms.Clipboard.GetText().Trim()
                : string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static async Task<string> ReadClipboardTextAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var text = ReadClipboardText();
            if (text.Length > 0)
            {
                return text;
            }

            if (attempt < 2)
            {
                await Task.Delay(PollIntervalMilliseconds, cancellationToken);
            }
        }

        return string.Empty;
    }

    private static void SendCtrlC()
    {
        try
        {
            NativeMethods.keybd_event(
                NativeMethods.VkControl, 0, 0, UIntPtr.Zero);
            NativeMethods.keybd_event(
                NativeMethods.VkC, 0, 0, UIntPtr.Zero);
        }
        finally
        {
            NativeMethods.keybd_event(
                NativeMethods.VkC, 0, NativeMethods.KeyeventfKeyup, UIntPtr.Zero);
            NativeMethods.keybd_event(
                NativeMethods.VkControl, 0, NativeMethods.KeyeventfKeyup, UIntPtr.Zero);
        }
    }
}
