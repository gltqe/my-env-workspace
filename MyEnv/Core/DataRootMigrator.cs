using System.Diagnostics;

namespace MyEnv.Core;

/// <summary>
/// 数据根目录迁移：把 config/cache/logs/services/languages 整棵树搬到新位置。
/// 迁移失败时尽量保留原目录，不留下“一半新、一半旧”的布局。
/// </summary>
public static class DataRootMigrator
{
    /// <summary>
    /// 校验并移动数据根目录。调用方必须提前确认没有正在运行的服务。
    /// 目标目录必须不存在或为空目录。
    /// </summary>
    public static async Task MoveAsync(string sourceRoot, string targetRoot, CancellationToken cancellationToken = default)
    {
        var source = AppPaths.NormalizeDirectory(sourceRoot);
        var target = AppPaths.NormalizeDirectory(targetRoot);

        if (AppPaths.PathsEqual(source, target))
        {
            return;
        }

        if (FileSystemHelper.IsPathInside(target, source) || FileSystemHelper.IsPathInside(source, target))
        {
            throw new IOException("新的数据根目录不能位于当前数据目录内部，也不能是当前数据目录的上级目录。");
        }

        if (!Directory.Exists(source))
        {
            throw new DirectoryNotFoundException($"当前数据根目录不存在：{source}");
        }

        if (Directory.Exists(target))
        {
            if (Directory.EnumerateFileSystemEntries(target).Any())
            {
                throw new IOException($"目标目录不是空目录，请选择空目录或新建目录：{target}");
            }

            // 用户在选择器里新建的空目录通常已经存在；Directory.Move 要求目标不存在。
            Directory.Delete(target);
        }

        try
        {
            await Task.Run(() => MoveCore(source, target, cancellationToken), cancellationToken);
        }
        catch
        {
            // 同盘移动失败时源目录通常还在；跨盘复制失败时清理目标里的半成品。
            if (!Directory.Exists(source) && Directory.Exists(target))
            {
                TryDeleteDirectory(target);
            }

            throw;
        }
    }

    private static void MoveCore(string source, string target, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (CanMoveDirectly(source, target))
        {
            MoveDirectoryWithRetry(source, target);
            return;
        }

        // 跨磁盘时 Directory.Move 不支持，退化为复制后删除。
        CopyDirectory(source, target, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        DeleteDirectoryWithRetry(source);
    }

    private static bool CanMoveDirectly(string source, string target) =>
        string.Equals(
            Path.GetPathRoot(source),
            Path.GetPathRoot(target),
            StringComparison.OrdinalIgnoreCase);

    private static void MoveDirectoryWithRetry(string source, string target)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(source, target);
                return;
            }
            catch (Exception ex) when (
                (ex is IOException or UnauthorizedAccessException)
                && attempt < AppConstants.MigrationMoveRetryCount)
            {
                Debug.WriteLine(
                    $"移动数据目录被占用，第 {attempt} 次重试：{source} → {target}，{ex.Message}");
                Thread.Sleep(AppConstants.MigrationMoveRetryDelayMilliseconds);
            }
        }
    }

    private static void CopyDirectory(string source, string target, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(target);

        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, directory)));
        }

        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var destination = Path.Combine(target, Path.GetRelativePath(source, file));
            var parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrWhiteSpace(parent))
            {
                Directory.CreateDirectory(parent);
            }

            File.Copy(file, destination, overwrite: false);
        }
    }

    private static void DeleteDirectoryWithRetry(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception ex) when (
                (ex is IOException or UnauthorizedAccessException)
                && attempt < AppConstants.MigrationMoveRetryCount)
            {
                Debug.WriteLine($"删除旧数据目录被占用，第 {attempt} 次重试：{path}，{ex.Message}");
                Thread.Sleep(AppConstants.MigrationMoveRetryDelayMilliseconds);
            }
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"清理迁移目标失败：{path}，{ex.Message}");
        }
    }
}
