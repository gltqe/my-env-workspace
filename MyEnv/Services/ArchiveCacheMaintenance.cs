using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>一次缓存清理的结果，用于在界面上告诉用户清理了多少内容。</summary>
public sealed record ArchiveCacheCleanupResult(
    int DeletedFileCount,
    long FreedBytes,
    int DeletedDirectoryCount)
{
    public bool HasChanges =>
        DeletedFileCount > 0 || DeletedDirectoryCount > 0;
}

/// <summary>
/// 安装包缓存清理。应用每次启动时在后台运行一次，不创建定时器，也不会阻塞主线程。
///
/// 缓存目录的布局是 &lt;数据根目录&gt;\cache\&lt;组件 ID&gt;\&lt;文件&gt;，
/// 里面既有下载完成的安装包，也有断点续传用的 .part 和进度文件。
/// 它们都只是“可重新下载的缓存”，因此统一按最后修改时间进行清理。
/// </summary>
public static class ArchiveCacheMaintenance
{
    /// <summary>在后台线程执行清理，避免扫描大量文件时占用 UI 线程。</summary>
    public static Task<ArchiveCacheCleanupResult> CleanupAsync(
        string cacheDirectory,
        ArchiveRetentionPolicy policy,
        DateTime nowUtc) =>
        Task.Run(() => Cleanup(cacheDirectory, policy, nowUtc));

    /// <summary>同步清理入口，主要便于测试和复用；界面应调用 CleanupAsync。</summary>
    public static ArchiveCacheCleanupResult Cleanup(
        string cacheDirectory,
        ArchiveRetentionPolicy policy,
        DateTime nowUtc)
    {
        var cutoffUtc = GetCutoffUtc(policy, nowUtc);
        if (cutoffUtc is null || string.IsNullOrWhiteSpace(cacheDirectory))
        {
            return new ArchiveCacheCleanupResult(0, 0, 0);
        }

        if (!Directory.Exists(cacheDirectory))
        {
            return new ArchiveCacheCleanupResult(0, 0, 0);
        }

        var deletedFiles = 0;
        var freedBytes = 0L;

        // 枚举完成后统一处理，避免边遍历边删除目录造成集合变化。
        IReadOnlyList<string> files;
        try
        {
            files = Directory
                .EnumerateFiles(cacheDirectory, "*", SearchOption.AllDirectories)
                .ToList();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"扫描安装包缓存失败：{cacheDirectory}，{ex.Message}");
            return new ArchiveCacheCleanupResult(0, 0, 0);
        }

        foreach (var file in files)
        {
            try
            {
                var info = new FileInfo(file);
                if (info.LastWriteTimeUtc > cutoffUtc.Value)
                {
                    continue;
                }

                var length = info.Length;
                info.Delete();
                deletedFiles++;
                freedBytes += length;
            }
            catch (FileNotFoundException)
            {
                // 文件在枚举和处理之间被其他流程删除，属于正常竞态。
            }
            catch (Exception ex)
            {
                AppLog.Warn($"删除过期缓存文件失败：{file}，{ex.Message}");
            }
        }

        var deletedDirectories = DeleteEmptyDirectories(cacheDirectory);

        if (deletedFiles > 0 || deletedDirectories > 0)
        {
            AppLog.Info(
                $"安装包缓存清理完成：删除 {deletedFiles} 个文件、" +
                $"{deletedDirectories} 个空目录，释放 {freedBytes} 字节。");
        }

        return new ArchiveCacheCleanupResult(deletedFiles, freedBytes, deletedDirectories);
    }

    /// <summary>
    /// 删除某个组件某个版本的下载缓存（安装包、.part 断点和进度文件）。
    /// 卸载该版本后调用：这个版本已经不再需要安装包，缓存不应继续占用空间。
    /// 缓存文件名以“版本号_来源哈希”开头，因此按前缀即可精确匹配该版本的所有来源。
    /// 返回实际删除的文件数量。
    /// </summary>
    public static int DeleteVersionCache(string cacheDirectory, string componentId, string version)
    {
        if (string.IsNullOrWhiteSpace(cacheDirectory) ||
            string.IsNullOrWhiteSpace(componentId) ||
            string.IsNullOrWhiteSpace(version))
        {
            return 0;
        }

        var directory = Path.Combine(cacheDirectory, componentId);
        if (!Directory.Exists(directory))
        {
            return 0;
        }

        var prefix = version.Trim() + "_";
        IReadOnlyList<string> files;
        try
        {
            files = Directory.EnumerateFiles(directory, "*", SearchOption.TopDirectoryOnly).ToList();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"扫描版本缓存失败：{directory}，{ex.Message}");
            return 0;
        }

        var deleted = 0;
        foreach (var file in files)
        {
            try
            {
                if (!Path.GetFileName(file).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                File.Delete(file);
                deleted++;
            }
            catch (FileNotFoundException)
            {
                // 文件已经被其他流程删除，属于正常竞态。
            }
            catch (Exception ex)
            {
                AppLog.Warn($"删除版本缓存失败：{file}，{ex.Message}");
            }
        }

        // 组件缓存目录清空后顺手删除，避免留下空目录。
        try
        {
            if (!Directory.EnumerateFileSystemEntries(directory).Any())
            {
                Directory.Delete(directory);
            }
        }
        catch
        {
            // 目录被占用或仍有文件时保留即可。
        }

        if (deleted > 0)
        {
            AppLog.Info($"已清理卸载版本的下载缓存：{componentId} {version}，共 {deleted} 个文件。");
        }

        return deleted;
    }

    /// <summary>
    /// 计算清理截止时间。Never 返回 null 表示不清理；
    /// DeleteImmediately 使用“启动时刻”，这样本次启动后新下载的文件不会在同一轮被误删。
    /// </summary>
    public static DateTime? GetCutoffUtc(ArchiveRetentionPolicy policy, DateTime nowUtc) =>
        policy switch
        {
            ArchiveRetentionPolicy.DeleteImmediately => nowUtc,
            ArchiveRetentionPolicy.Keep3Days =>
                nowUtc.AddDays(-AppConstants.ArchiveRetentionThreeDays),
            ArchiveRetentionPolicy.Keep7Days =>
                nowUtc.AddDays(-AppConstants.ArchiveRetentionSevenDays),
            ArchiveRetentionPolicy.Keep30Days =>
                nowUtc.AddDays(-AppConstants.ArchiveRetentionThirtyDays),
            ArchiveRetentionPolicy.Keep150Days =>
                nowUtc.AddDays(-AppConstants.ArchiveRetentionOneHundredFiftyDays),
            _ => null
        };

    /// <summary>
    /// 自底向上删除空目录，只处理缓存根目录内部的子目录。
    /// 即使某个目录里还有文件，也只会跳过它，不影响其他空目录的清理。
    /// </summary>
    private static int DeleteEmptyDirectories(string cacheRoot)
    {
        var deleted = 0;
        IReadOnlyList<string> directories;
        try
        {
            directories = Directory
                .EnumerateDirectories(cacheRoot, "*", SearchOption.AllDirectories)
                .OrderByDescending(path => path.Length)
                .ToList();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"枚举缓存目录失败：{cacheRoot}，{ex.Message}");
            return 0;
        }

        foreach (var directory in directories)
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(directory).Any())
                {
                    Directory.Delete(directory, recursive: false);
                    deleted++;
                }
            }
            catch (DirectoryNotFoundException)
            {
                // 已经被前面的删除操作带走，忽略即可。
            }
            catch (Exception ex)
            {
                AppLog.Warn($"删除空缓存目录失败：{directory}，{ex.Message}");
            }
        }

        return deleted;
    }
}
