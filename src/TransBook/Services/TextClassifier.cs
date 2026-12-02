namespace TransBook.Models;

public enum TextKind
{
    Empty,
    Word,
    Phrase,
    Sentence
}

internal static class TextClassifier
{
    internal static TextKind Classify(string? text)
    {
        var value = text?.Trim() ?? string.Empty;
        if (value.Length == 0)
        {
            return TextKind.Empty;
        }

        var count = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        return count switch
        {
            1 => TextKind.Word,
            <= 3 => TextKind.Phrase,
            _ => TextKind.Sentence
        };
    }

    internal static bool CanSave(string? text)
    {
        var kind = Classify(text);
        return kind is TextKind.Word or TextKind.Phrase;
    }
}
