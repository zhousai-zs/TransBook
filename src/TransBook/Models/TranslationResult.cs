namespace TransBook.Models;

internal sealed record TranslationResult(
    bool Succeeded,
    string Text,
    string ErrorMessage);

internal static class TranslationResultExtensions
{
    internal static TranslationResult Success(string text) => new(true, text, string.Empty);

    internal static TranslationResult Failure(string message) => new(false, string.Empty, message);
}
