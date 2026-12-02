using TransBook.Platform;
using IDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace TransBook.Services;

internal sealed class ClipboardSnapshot
{
    private ClipboardSnapshot(IDataObject? dataObject, string text, bool canRestore)
    {
        DataObject = dataObject;
        Text = text;
        CanRestore = canRestore;
    }

    internal IDataObject? DataObject { get; }

    internal string Text { get; }

    internal bool CanRestore { get; }

    internal bool HasContent => DataObject is not null || Text.Length > 0;

    internal static ClipboardSnapshot? TryCreate()
    {
        try
        {
            var hasDataObject = NativeMethods.OleGetClipboard(out var dataObject) >= 0;
            var text = SelectionCaptureService.ReadClipboardText();
            var hasContent = hasDataObject || text.Length > 0;

            return new ClipboardSnapshot(
                hasDataObject ? dataObject : null,
                text,
                hasDataObject || !hasContent);
        }
        catch
        {
            return null;
        }
    }

    internal void Restore()
    {
        if (!CanRestore)
        {
            return;
        }

        if (DataObject is not null)
        {
            NativeMethods.OleSetClipboard(DataObject);
            return;
        }

        if (Text.Length > 0)
        {
            System.Windows.Forms.Clipboard.SetText(Text);
        }
        else
        {
            System.Windows.Forms.Clipboard.Clear();
        }
    }
}
