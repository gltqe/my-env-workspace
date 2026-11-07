using System.Diagnostics;
using System.Text.Json;
using MyEnv.Models;

namespace MyEnv.Core;

/// <summary>
/// 把旧版目录布局迁移到 MyEnvHome。
/// 旧版布局：exe\config（里面还有 cache 和 logs）、exe\services、exe\languages。
/// 新布局：exe\MyEnvHome\{config,cache,logs,services,languages}。
///
/// 为了不影响已经自定义过配置目录的用户，这里只处理“标准旧布局”，
/// 并且先在临时目录里完成所有操作，最后整体改名，失败时回滚已移动的目录。
/// </summary>
public static class LegacyLayoutMigrator
{
    public static void TryMigrate()
    {
        // 判断是否已经完成迁移不能只看 MyEnvHome 是否存在：
        // 迁移失败后，应用仍会在 MyEnvHome 下创建 cache/logs，必须允许下次启动重试。
        if (IsHomeInitialized())
        {
            return;
        }

        // 上次迁移中途失败留下的临时目录，先不动它，避免误删已经搬进去的安装文件。
        if (Directory.Exists(AppPaths.MigrationStagingDirectory))
        {
            Debug.WriteLine($"发现未完成的迁移目录：{AppPaths.MigrationStagingDirectory}");
            return;
        }

        // 旧版指针存在，说明用户手动改过配置目录，不擅自移动任何数据。
        if (File.Exists(AppPaths.LegacyConfigPointerFilePath))
        {
            return;
        }

        var hasLegacyConfig = Directory.Exists(AppPaths.LegacyConfigDirectory);
        var hasLegacyServices = Directory.Exists(AppPaths.LegacyServicesRoot);
        var hasLegacyLanguages = Directory.Exists(AppPaths.LegacyLanguagesRoot);

        if (!hasLegacyConfig && !hasLegacyServices && !hasLegacyLanguages)
        {
            return;
        }

        var stagingDirectory = AppPaths.MigrationStagingDirectory;
        var stagingConfigDirectory = Path.Combine(stagingDirectory, AppConstants.DefaultConfigFolderName);
        var stagingCacheDirectory = Path.Combine(stagingDirectory, AppConstants.CacheFolderName);
        var stagingLogDirectory = Path.Combine(stagingDirectory, AppConstants.LogsFolderName);
        var stagingServicesDirectory = Path.Combine(stagingDirectory, AppConstants.ServicesFolderName);
        var stagingLanguagesDirectory = Path.Combine(stagingDirectory, AppConstants.LanguagesFolderName);

        var servicesMoved = false;
        var languagesMoved = false;
        var cacheMoved = false;
        var logsMoved = false;

        try
        {
            Directory.CreateDirectory(stagingConfigDirectory);

            // 注意：Directory.Move 要求目标不存在，所以这里先不创建目标子目录。
            // 服务与语言环境是核心数据，搬不动就中止迁移并回滚，避免出现“一半新一半旧”的布局。
            servicesMoved = MoveRequiredDirectory(
                AppPaths.LegacyServicesRoot, stagingServicesDirectory, "服务安装目录");
            languagesMoved = MoveRequiredDirectory(
                AppPaths.LegacyLanguagesRoot, stagingLanguagesDirectory, "语言安装目录");

            // 缓存和日志是附属数据，搬不过去也不影响配置和安装记录的完整性。
            cacheMoved = TryMoveDirectory(AppPaths.LegacyCacheDirectory, stagingCacheDirectory);
            logsMoved = TryMoveDirectory(AppPaths.LegacyLogDirectory, stagingLogDirectory);

            // 源目录不存在（或移动失败）时，补上空的默认目录，保证新布局完整。
            Directory.CreateDirectory(stagingCacheDirectory);
            Directory.CreateDirectory(stagingLogDirectory);
            Directory.CreateDirectory(stagingServicesDirectory);
            Directory.CreateDirectory(stagingLanguagesDirectory);

            var settings = LoadLegacy<AppSettings>(AppConstants.SettingsFileName) ?? new AppSettings();
            var installedServices = LoadLegacy<List<InstalledService>>(
                AppConstants.InstalledServicesFileName) ?? [];
            var installedLanguages = LoadLegacy<List<InstalledLanguage>>(
                AppConstants.InstalledLanguagesFileName) ?? [];

            if (servicesMoved)
            {
                RewriteServicePaths(installedServices);
            }

            if (languagesMoved)
            {
                RewriteLanguagePaths(installedLanguages);
            }

            JsonFile.Save(Path.Combine(stagingConfigDirectory, AppConstants.SettingsFileName), settings);
            JsonFile.Save(
                Path.Combine(stagingConfigDirectory, AppConstants.InstalledServicesFileName),
                installedServices);
            JsonFile.Save(
                Path.Combine(stagingConfigDirectory, AppConstants.InstalledLanguagesFileName),
                installedLanguages);

            CopyOptionalFile(
                Path.Combine(AppPaths.LegacyConfigDirectory, AppConstants.RuntimeStateFileName),
                Path.Combine(stagingConfigDirectory, AppConstants.RuntimeStateFileName));

            CommitStagingDirectory(stagingDirectory);
            AppLog.Info("旧版数据目录已迁移到 MyEnvHome。");
        }
        catch (Exception ex)
        {
            // 把已经搬走的目录放回原位，保证旧版本仍可正常使用。
            if (servicesMoved)
            {
                TryMoveDirectory(stagingServicesDirectory, AppPaths.LegacyServicesRoot);
            }

            if (languagesMoved)
            {
                TryMoveDirectory(stagingLanguagesDirectory, AppPaths.LegacyLanguagesRoot);
            }

            if (cacheMoved)
            {
                TryMoveDirectory(stagingCacheDirectory, AppPaths.LegacyCacheDirectory);
            }

            if (logsMoved)
            {
                TryMoveDirectory(stagingLogDirectory, AppPaths.LegacyLogDirectory);
            }

            TryDeleteDirectory(stagingDirectory);

            // 迁移失败时不能写 MyEnvHome 里的日志，否则会留下一个“看似已迁移”的空目录。
            LogToLegacyFile("迁移旧版数据目录失败，将继续使用原目录。" + Environment.NewLine + ex);
        }
    }

    /// <summary>
    /// 判断新布局是否已经初始化完成。
    /// 不能只看 MyEnvHome 是否存在：迁移失败后程序仍会在里面创建 cache 和 logs，
    /// 只有配置目录（或配置目录指针）出现，才说明迁移真正完成。
    /// </summary>
    private static bool IsHomeInitialized() =>
        File.Exists(AppPaths.DataRootPointerFilePath)
        || File.Exists(AppPaths.LegacyDataRootPointerFilePath)
        || Directory.Exists(AppPaths.DefaultConfigDirectory);

    /// <summary>
    /// 读取旧目录里的 JSON；文件不存在时返回默认值。
    /// 这里不使用 JsonFile.Load，避免读取失败时 AppLog 提前在 MyEnvHome 下建日志目录，
    /// 导致“迁移失败但 MyEnvHome 已存在”的假象。
    /// </summary>
    private static T? LoadLegacy<T>(string fileName) where T : class
    {
        var path = Path.Combine(AppPaths.LegacyConfigDirectory, fileName);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), JsonFile.Options);
        }
        catch (Exception ex)
        {
            BackupBrokenLegacyFile(path);
            LogToLegacyFile($"读取旧版配置失败，将使用默认值：{path}{Environment.NewLine}{ex.Message}");
            return null;
        }
    }

    private static void BackupBrokenLegacyFile(string filePath)
    {
        try
        {
            var backupPath = $"{filePath}.corrupt-{DateTime.Now:yyyyMMddHHmmss}";
            File.Copy(filePath, backupPath, overwrite: true);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"备份损坏配置失败：{filePath}，{ex.Message}");
        }
    }

    private static void RewriteServicePaths(IEnumerable<InstalledService> items)
    {
        foreach (var item in items)
        {
            item.InstallPath = ReplaceRoot(
                item.InstallPath,
                AppPaths.LegacyServicesRoot,
                AppPaths.DefaultServicesRoot);
        }
    }

    private static void RewriteLanguagePaths(IEnumerable<InstalledLanguage> items)
    {
        foreach (var item in items)
        {
            item.InstallPath = ReplaceRoot(
                item.InstallPath,
                AppPaths.LegacyLanguagesRoot,
                AppPaths.DefaultLanguagesRoot);
        }
    }

    private static string ReplaceRoot(string path, string oldRoot, string newRoot)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        var normalizedOldRoot = AppPaths.NormalizeDirectory(oldRoot);
        if (AppPaths.PathsEqual(path, normalizedOldRoot))
        {
            return newRoot;
        }

        var prefix = normalizedOldRoot + Path.DirectorySeparatorChar;
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return path;
        }

        return Path.Combine(newRoot, path[prefix.Length..]);
    }

    /// <summary>移动核心目录；源目录不存在时返回 false，移动失败则中止整次迁移。</summary>
    private static bool MoveRequiredDirectory(string source, string destination, string label)
    {
        if (!Directory.Exists(source))
        {
            return false;
        }

        if (TryMoveDirectory(source, destination))
        {
            return true;
        }

        throw new IOException(
            $"无法移动{label}：{source} → {destination}。请关闭正在使用其中文件的程序后重新启动 MyEnv。");
    }

    /// <summary>把临时目录提交到 MyEnvHome；目标已存在时合并，避免上次失败留下的空目录阻断迁移。</summary>
    private static void CommitStagingDirectory(string stagingDirectory)
    {
        if (!Directory.Exists(AppPaths.DefaultHomeDirectory))
        {
            MoveDirectoryWithRetry(stagingDirectory, AppPaths.DefaultHomeDirectory);
            return;
        }

        // 上次迁移失败时程序可能已经创建了 cache/logs，这里逐个合并。
        // config 最后移动：它出现就代表整个迁移完成。
        MoveStagingChild(stagingDirectory, AppConstants.CacheFolderName, required: false);
        MoveStagingChild(stagingDirectory, AppConstants.LogsFolderName, required: false);
        MoveStagingChild(stagingDirectory, AppConstants.ServicesFolderName, required: true);
        MoveStagingChild(stagingDirectory, AppConstants.LanguagesFolderName, required: true);
        MoveStagingChild(stagingDirectory, AppConstants.DefaultConfigFolderName, required: true);

        TryDeleteDirectory(stagingDirectory);
    }

    private static void MoveStagingChild(string stagingDirectory, string folderName, bool required)
    {
        var source = Path.Combine(stagingDirectory, folderName);
        if (!Directory.Exists(source))
        {
            return;
        }

        var destination = Path.Combine(AppPaths.DefaultHomeDirectory, folderName);
        if (!Directory.Exists(destination))
        {
            if (TryMoveDirectory(source, destination) || !required)
            {
                return;
            }

            throw new IOException($"无法把迁移数据合并到目标目录：{destination}");
        }

        // cache 和 logs 是附属数据，保留现有的一份即可。
        if (!required)
        {
            TryDeleteDirectory(source);
            return;
        }

        throw new IOException($"目标目录已存在，无法合并迁移数据：{destination}");
    }

    private static bool TryMoveDirectory(string source, string destination)
    {
        if (!Directory.Exists(source) || Directory.Exists(destination))
        {
            return false;
        }

        try
        {
            MoveDirectoryWithRetry(source, destination);
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"迁移目录失败：{source} → {destination}，{ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 移动目录，并针对杀毒软件、资源管理器等短暂占用做重试。
    /// Directory.Move 在同一磁盘上是瞬间完成的，重试不会复制大文件。
    /// </summary>
    private static void MoveDirectoryWithRetry(string source, string destination)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Directory.Move(source, destination);
                return;
            }
            catch (Exception ex) when (
                (ex is IOException or UnauthorizedAccessException)
                && attempt < AppConstants.MigrationMoveRetryCount)
            {
                Debug.WriteLine(
                    $"迁移目录被占用，第 {attempt} 次重试：{source} → {destination}，{ex.Message}");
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
            Debug.WriteLine($"清理迁移目录失败：{path}，{ex.Message}");
        }
    }

    private static void CopyOptionalFile(string source, string destination)
    {
        if (File.Exists(source))
        {
            File.Copy(source, destination, overwrite: true);
        }
    }

    /// <summary>迁移失败时旧版日志目录仍然有效，直接写进去，避免创建 MyEnvHome。</summary>
    private static void LogToLegacyFile(string message)
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LegacyLogDirectory);
            var line = $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] [ERROR] {message}{Environment.NewLine}";
            File.AppendAllText(Path.Combine(AppPaths.LegacyLogDirectory, "app.log"), line);
        }
        catch
        {
            // 迁移日志写入失败时只影响排查，不影响启动。
        }
    }
}
