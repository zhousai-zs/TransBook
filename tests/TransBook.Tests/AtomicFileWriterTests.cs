using System.IO;
using TransBook.Platform;
using TransBook.Services;

namespace TransBook.Tests;

public class AtomicFileWriterTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "TransBookTests",
        Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void WriteAllText_CreatesBackupAndReplacesContent()
    {
        var path = Path.Combine(_directory, "data.txt");
        AtomicFileWriter.WriteAllText(path, "old");
        AtomicFileWriter.WriteAllText(path, "new");

        Assert.Equal("new", File.ReadAllText(path));
        Assert.Equal("old", File.ReadAllText(path + ".bak"));
    }

    [Theory]
    [InlineData("Ctrl+Q", true)]
    [InlineData("Alt+T", true)]
    [InlineData("Shift+F1", true)]
    [InlineData("Q", false)]
    [InlineData("Ctrl", false)]
    [InlineData("Ctrl+Ctrl", false)]
    public void TryParse_ValidatesHotkeyCombinations(string hotkey, bool expected)
    {
        Assert.Equal(expected, HotkeyManager.TryParse(hotkey, out _, out _));
    }
}
