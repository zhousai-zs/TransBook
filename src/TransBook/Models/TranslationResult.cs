namespace TransBook.Models;

internal sealed record TranslationResult(
    bool Succeeded,
    string Text,
    string ErrorMessage,
    IReadOnlyList<string> Parts,
    string ErrorCode,
    WordDetails? Details,
    bool FromCache = false,
    string Warning = "",
    TranslationSource Source = TranslationSource.Auto);

internal static class TranslationResultExtensions
{
    internal static TranslationResult Success(
        string text,
        IReadOnlyList<string>? parts = null,
        WordDetails? details = null,
        bool fromCache = false,
        string warning = "",
        TranslationSource source = TranslationSource.Auto)
        => new(true, text, string.Empty, parts ?? new[] { text }, string.Empty, details, fromCache, warning, source);

    internal static TranslationResult Failure(string message, string errorCode = "")
        => new(false, string.Empty, message, Array.Empty<string>(), errorCode, null);
}
