namespace TransBook.Models;

internal sealed record TranslationResult(
    bool Succeeded,
    string Text,
    string ErrorMessage,
    IReadOnlyList<string> Parts,
    string ErrorCode,
    WordDetails? Details);

internal static class TranslationResultExtensions
{
    internal static TranslationResult Success(
        string text,
        IReadOnlyList<string>? parts = null,
        WordDetails? details = null)
        => new(true, text, string.Empty, parts ?? new[] { text }, string.Empty, details);

    internal static TranslationResult Failure(string message, string errorCode = "")
        => new(false, string.Empty, message, Array.Empty<string>(), errorCode, null);
}
