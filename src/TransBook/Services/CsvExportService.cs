using System.IO;
using System.Text;
using TransBook.Models;

namespace TransBook.Services;

internal static class CsvExportService
{
    internal static void Export(string path, IReadOnlyList<VocabEntry> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var builder = new StringBuilder();
        builder.AppendLine("word,meaning,category,created,last_seen,hits,type");
        foreach (var entry in entries)
        {
            builder.Append(Escape(entry.Word)).Append(',')
                .Append(Escape(entry.Meaning)).Append(',')
                .Append(Escape(entry.Category)).Append(',')
                .Append(Escape(entry.Created.UtcDateTime.ToString("O"))).Append(',')
                .Append(Escape(entry.LastSeen.UtcDateTime.ToString("O"))).Append(',')
                .Append(entry.Hits.ToString()).Append(',')
                .AppendLine(Escape(entry.Type));
        }

        File.WriteAllText(path, builder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private static string Escape(string value)
    {
        if (value.Contains('"'))
        {
            value = value.Replace("\"", "\"\"");
        }

        return value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r')
            ? $"\"{value}\""
            : value;
    }
}
