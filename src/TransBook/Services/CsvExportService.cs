using System.IO;
using System.Text;
using TransBook.Models;

namespace TransBook.Services;

internal static class CsvExportService
{
    private const string Header = "word,meaning,category,created,last_seen,hits,type";

    /// <summary>把词库写成 CSV（UTF-8 BOM，Excel 直接双击不乱码）。返回写入的条目数。</summary>
    internal static int Export(string path, IReadOnlyList<VocabEntry> entries)
    {
        var builder = new StringBuilder();
        builder.Append(Header).Append("\r\n");
        foreach (var entry in entries)
        {
            builder.Append(Escape(entry.Word)).Append(',')
                .Append(Escape(entry.Meaning)).Append(',')
                .Append(Escape(entry.Category)).Append(',')
                .Append(Escape(entry.Created.UtcDateTime.ToString("O"))).Append(',')
                .Append(Escape(entry.LastSeen.UtcDateTime.ToString("O"))).Append(',')
                .Append(entry.Hits.ToString()).Append(',')
                .Append(Escape(entry.Type)).Append("\r\n");
        }

        WriteAllText(path, builder.ToString(), withBom: true);
        return entries.Count;
    }

    /// <summary>
    /// 导出目标常在 U 盘、桌面或网络盘上，目录可能不存在、文件可能被 Excel 占用。
    /// 先确保目录存在，再对共享冲突做两次短重试，最后才把异常抛给调用方提示。
    /// </summary>
    private static void WriteAllText(string path, string content, bool withBom)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: withBom);
        var preamble = encoding.GetPreamble();
        var body = encoding.GetBytes(content);

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var stream = new FileStream(fullPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                // GetBytes 不会输出 BOM，需要单独写 preamble，否则 Excel 打开中文会乱码。
                if (preamble.Length > 0)
                {
                    stream.Write(preamble, 0, preamble.Length);
                }

                stream.Write(body, 0, body.Length);
                return;
            }
            catch (IOException) when (attempt < 2)
            {
                Thread.Sleep(150);
            }
        }
    }

    private static string Escape(string? value)
    {
        value ??= string.Empty;
        if (value.Contains('"'))
        {
            value = value.Replace("\"", "\"\"");
        }

        return value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r')
            ? $"\"{value}\""
            : value;
    }
}
