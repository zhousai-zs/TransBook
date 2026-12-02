using TransBook.Services;
using TransBook.Models;

namespace TransBook.Tests;

public class TextClassifierTests
{
    [Theory]
    [InlineData("", TextKind.Empty)]
    [InlineData("  \t ", TextKind.Empty)]
    [InlineData("significant", TextKind.Word)]
    [InlineData("take  part", TextKind.Phrase)]
    [InlineData("one two three", TextKind.Phrase)]
    [InlineData("one two three four", TextKind.Sentence)]
    [InlineData("one\ntwo\tthree  four", TextKind.Sentence)]
    public void Classify_ReturnsExpectedKind(string text, TextKind expected)
    {
        Assert.Equal(expected, TextClassifier.Classify(text));
    }
}
