using TransBook.Platform;

namespace TransBook.Services;

internal static class SelectionCaptureService
{
    private const int MaxWaitMilliseconds = 500;
    private const int PollIntervalMilliseconds = 20;

    internal static async Task<string?> CaptureAsync(CancellationToken cancellationToken)
    {
        var snapshot = ClipboardSnapshot.TryCreate();
        if (snapshot is null)
        {
            return ReadClipboardText();
        }

        if (snapshot.HasContent && !snapshot.CanRestore)
        {
            return snapshot.Text;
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
            var copiedText = await ReadClipboardTextAsync(cancellationToken);
            return string.IsNullOrWhiteSpace(copiedText) ? snapshot.Text : copiedText.Trim();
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
                        // 剪贴板可能被其他进程占用；已保存文本仍可作为回退结果。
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
