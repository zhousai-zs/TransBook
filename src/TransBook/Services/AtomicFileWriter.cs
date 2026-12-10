using System.IO;
using System.Text;

namespace TransBook.Services;

internal static class AtomicFileWriter
{
    /// <summary>
    /// 先写临时文件再原子替换，避免写到一半崩溃/断电把原文件写坏。
    /// </summary>
    /// <param name="createBackup">是否把旧文件保留为 <c>.bak</c>。加密迁移时应传 false，避免明文残留。</param>
    internal static void WriteAllText(string targetPath, string content, bool createBackup = true)
    {
        var fullPath = Path.GetFullPath(targetPath);
        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);

        // 先编码好再落盘：编码阶段抛异常时原文件还没被碰过。
        var bytes = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(content);
        var tempPath = Path.Combine(directory, $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(fullPath))
            {
                ReplaceWithFallback(tempPath, fullPath, createBackup ? fullPath + ".bak" : null);
            }
            else
            {
                File.Move(tempPath, fullPath);
            }
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    /// <summary>
    /// <see cref="File.Replace(string, string, string)"/> 在 exFAT/FAT32 移动盘、网络共享、
    /// 目标只读或目标被占用时会失败（部分场景抛的是 PlatformNotSupportedException），
    /// 这里统一降级为「先备份再覆盖」，让配置/词库/缓存在这些环境下也能正常保存。
    /// </summary>
    private static void ReplaceWithFallback(string tempPath, string targetPath, string? backupPath)
    {
        try
        {
            File.Replace(tempPath, targetPath, backupPath, ignoreMetadataErrors: true);
            return;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException or NotSupportedException)
        {
            LogService.Info($"File.Replace 不可用（{ex.GetType().Name}），改用覆盖写入：{Path.GetFileName(targetPath)}");
        }

        if (backupPath is not null)
        {
            try
            {
                File.Copy(targetPath, backupPath, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 备份失败不阻断主流程，主文件仍会写入。
            }
        }

        ClearReadOnly(targetPath);
        File.Copy(tempPath, targetPath, overwrite: true);
    }

    private static void ClearReadOnly(string path)
    {
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReadOnly) != 0)
            {
                File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 清不掉就让后面的 Copy 抛出更明确的异常。
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 临时文件删不掉不影响结果，下次启动也不会被读到。
        }
    }
}
