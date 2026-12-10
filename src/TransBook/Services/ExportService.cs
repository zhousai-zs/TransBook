using System.Diagnostics;
using System.IO;
using System.Windows;
using MessageBox = System.Windows.MessageBox;
using MessageBoxButton = System.Windows.MessageBoxButton;
using MessageBoxImage = System.Windows.MessageBoxImage;

namespace TransBook.Services;

internal enum ExportFormat
{
    Csv,
    Json
}

/// <summary>
/// 统一的导出流程：选路径 → 写文件 → 弹窗告知结果（可直接打开所在文件夹）。
/// </summary>
/// <remarks>
/// 旧实现在设置页把结果写到页面最底部的 StatusText，而导出按钮在页面中部；
/// 用户点完导出看不到任何反馈，误以为「点了没反应」。现在一律用弹窗给出明确结果。
/// </remarks>
internal static class ExportService
{
    internal static void ExportWithDialog(Window? owner, ExportFormat format, VocabStore store)
    {
        var entries = store.Entries;
        if (entries.Count == 0)
        {
            Show(owner, "生词本还是空的，没有可导出的内容。", "导出生词本", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var isCsv = format == ExportFormat.Csv;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = isCsv ? "导出生词本（CSV）" : "导出 JSON 备份",
            Filter = isCsv ? "CSV 文件 (*.csv)|*.csv" : "JSON 备份 (*.json)|*.json",
            DefaultExt = isCsv ? ".csv" : ".json",
            AddExtension = true,
            OverwritePrompt = true,
            FileName = isCsv
                ? $"TransBook-{DateTime.Now:yyyyMMdd}.csv"
                : $"TransBook-backup-{DateTime.Now:yyyyMMdd-HHmm}.json",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        };

        if (dialog.ShowDialog(owner) != true)
        {
            return;
        }

        try
        {
            var count = isCsv
                ? CsvExportService.Export(dialog.FileName, entries)
                : ExportJson(store, dialog.FileName, entries.Count);

            var hint = isCsv
                ? "CSV 已导出，可用 Excel 直接打开（UTF-8 编码，不会乱码）。"
                : "JSON 备份已导出，可在设置页「导入 JSON 备份」恢复。";

            var openFolder = Show(
                owner,
                $"{hint}\n\n共 {count} 个词条\n{dialog.FileName}\n\n是否打开所在文件夹？",
                "导出成功",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information);
            if (openFolder == MessageBoxResult.Yes)
            {
                RevealInExplorer(dialog.FileName);
            }
        }
        catch (Exception ex)
        {
            LogService.Error($"导出失败：{dialog.FileName}", ex);
            Show(
                owner,
                $"导出失败：{Describe(ex)}\n\n目标：{dialog.FileName}\n\n" +
                "常见原因：文件正被 Excel 等程序占用、目标盘只读或已拔出、没有写入权限。",
                "导出失败",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private static MessageBoxResult Show(
        Window? owner,
        string message,
        string title,
        MessageBoxButton button,
        MessageBoxImage image)
    {
        return owner is null
            ? MessageBox.Show(message, title, button, image)
            : MessageBox.Show(owner, message, title, button, image);
    }

    private static int ExportJson(VocabStore store, string path, int count)
    {
        store.ExportJson(path);
        return count;
    }

    private static string Describe(Exception exception)
    {
        return exception switch
        {
            UnauthorizedAccessException => "没有写入权限，或目标文件是只读的。",
            DirectoryNotFoundException => "目标文件夹不存在或已被删除。",
            PathTooLongException => "路径太长。",
            IOException => "文件被占用或磁盘不可写。",
            _ => exception.Message
        };
    }

    private static void RevealInExplorer(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{path}\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            LogService.Error("打开资源管理器失败。", ex);
        }
    }
}
