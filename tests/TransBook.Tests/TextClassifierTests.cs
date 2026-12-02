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
    [InlineData("one two three four", TextKind.Phrase)]
    [InlineData("one\ntwo\tthree  four", TextKind.Phrase)]
    [InlineData("as a matter of fact", TextKind.Phrase)]
    [InlineData("one two three four five six seven eight", TextKind.Phrase)]
    [InlineData("one two three four five six seven eight nine", TextKind.Sentence)]
    [InlineData("This is a sentence.", TextKind.Sentence)]
    [InlineData("Really?", TextKind.Sentence)]
    [InlineData("etc.", TextKind.Word)]
    [InlineData("café", TextKind.Word)]
    [InlineData("你好", TextKind.Unsupported)]
    [InlineData("これはテストです", TextKind.Unsupported)]
    [InlineData("Привет", TextKind.Unsupported)]
    public void Classify_ReturnsExpectedKind(string text, TextKind expected)
    {
        Assert.Equal(expected, TextClassifier.Classify(text));
    }

    [Theory]
    [InlineData("word", true)]
    [InlineData("as a matter of fact", true)]
    [InlineData("This is a whole sentence with eight words here now.", false)]
    [InlineData("中文内容", false)]
    public void CanSave_OnlyAllowsWordsAndPhrases(string text, bool expected)
    {
        Assert.Equal(expected, TextClassifier.CanSave(text));
    }
}
