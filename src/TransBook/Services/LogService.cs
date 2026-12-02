using System.IO;
using System.Text;

namespace TransBook.Services;

/// <summary>
/// 极简本地日志：写入 <c>%APPDATA%\TransBook\logs\app-yyyyMMdd.log</c>，单文件超过 1MB 后滚动，
/// 只保留最近 7 天。应用不联网上报，日志仅用于本地排查。
/// </summary>
internal static class LogService
{
    private const long MaxBytes = 1024 * 1024;
    private const int KeepDays = 7;
    private static readonly object Gate = new();
    private static string _directory = string.Empty;

    internal static string DirectoryPath => _directory;

    internal static void Initialize(string dataDirectory)
    {
        lock (Gate)
        {
            _directory = Path.Combine(dataDirectory, "logs");
            try
            {
                Directory.CreateDirectory(_directory);
                foreach (var file in Directory.EnumerateFiles(_directory, "app-*.log"))
                {
                    var info = new FileInfo(file);
                    if (info.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-KeepDays))
                    {
                        info.Delete();
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 日志目录不可用不应影响主流程。
            }
        }
    }

    internal static void Info(string message) => Write("INFO", message, null);

    internal static void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private static void Write(string level, string message, Exception? exception)
    {
        if (_directory.Length == 0)
        {
            return;
        }

        lock (Gate)
        {
            try
            {
                var path = Path.Combine(_directory, $"app-{DateTime.Now:yyyyMMdd}.log");
                var builder = new StringBuilder()
                    .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
                    .Append(" [").Append(level).Append("] ")
                    .AppendLine(message);
                if (exception is not null)
                {
                    builder.AppendLine(exception.ToString());
                }

                var info = new FileInfo(path);
                if (info.Exists && info.Length > MaxBytes)
                {
                    File.Move(path, Path.Combine(_directory, $"app-{DateTime.Now:yyyyMMdd-HHmmss}.log"), true);
                }

                File.AppendAllText(path, builder.ToString(), Encoding.UTF8);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 写日志失败时静默放弃，避免异常在异常处理里递归。
            }
        }
    }
}
