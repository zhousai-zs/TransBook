using System.IO;
using System.Text;
using TransBook.Models;
using TransBook.Services;

namespace TransBook.Tests;

public class CsvExportServiceTests : IDisposable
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
    public void Export_WritesUtf8BomAndEscapesSpecialCharacters()
    {
        var path = Path.Combine(_directory, "export.csv");
        var entries = new[]
        {
            new VocabEntry
            {
                Word = "hello, world",
                Meaning = "你好,\"朋友\"",
                Category = "通用词组",
                Type = "phrase"
            }
        };

        CsvExportService.Export(path, entries);

        var bytes = File.ReadAllBytes(path);
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("\"hello, world\"", text);
        Assert.Contains("\"你好,\"\"朋友\"\"\"", text);
        Assert.Contains("通用词组", text);
    }
}
