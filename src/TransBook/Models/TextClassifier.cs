namespace TransBook.Models;

public enum TextKind
{
    Empty,
    Word,
    Phrase,
    Sentence,

    /// <summary>非英文内容（中日韩、西里尔、阿拉伯等），当前不翻译。</summary>
    Unsupported
}

internal static class TextClassifier
{
    /// <summary>超过这个词数就当作句子，避免长句被存进生词本。</summary>
    private const int MaxPhraseWords = 8;

    private static readonly char[] SentenceEndings = { '!', '?', ';', '！', '？', '；', '。' };

    internal static TextKind Classify(string? text)
    {
        var value = text?.Trim() ?? string.Empty;
        if (value.Length == 0)
        {
            return TextKind.Empty;
        }

        if (IsNonEnglish(value))
        {
            return TextKind.Unsupported;
        }

        var words = value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        var hasSentenceEnding = value.IndexOfAny(SentenceEndings) >= 0;
        var hasTrailingPeriod = value.EndsWith('.');

        if (words <= 1 && !hasSentenceEnding)
        {
            // 单个词后面跟句号（etc. / e.g.）仍按单词处理。
            return TextKind.Word;
        }

        if (hasSentenceEnding || hasTrailingPeriod || words > MaxPhraseWords)
        {
            return TextKind.Sentence;
        }

        return TextKind.Phrase;
    }

    internal static bool CanSave(string? text)
    {
        return Classify(text) is TextKind.Word or TextKind.Phrase;
    }

    /// <summary>
    /// 判断是否为非英文文本。只拦截「CJK / 假名 / 谚文 / 希腊 / 西里尔 / 阿拉伯 / 泰文」等区段，
    /// 保留 café、naïve 这类带变音符号的拉丁词。
    /// </summary>
    private static bool IsNonEnglish(string value)
    {
        foreach (var ch in value)
        {
            if (ch >= 0x2E80)
            {
                return true;
            }

            if (ch is >= (char)0x0370 and <= (char)0x03FF
                or >= (char)0x0400 and <= (char)0x04FF
                or >= (char)0x0590 and <= (char)0x06FF
                or >= (char)0x0E00 and <= (char)0x0E7F)
            {
                return true;
            }
        }

        return false;
    }
}
