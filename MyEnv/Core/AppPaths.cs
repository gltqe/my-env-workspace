namespace MyEnv.Core;

/// <summary>
/// 应用相关路径。默认数据根目录是 exe 同级的 MyEnvHome，
/// 用户可以在设置中整体切换数据根目录；config / cache / logs / services / languages
/// 始终是数据根目录下的固定子目录，不再单独配置。
/// 自定义位置记录在 exe 同级的 data-root.json 指针文件中：它不是一个目录，
/// 因此即使数据和 exe 分开存放，也只会存在一个 MyEnvHome。
/// </summary>
public static class AppPaths
{
    /// <summary>exe 所在目录。单文件发布时也指向 exe 本身所在目录。</summary>
    public static string AppDirectory { get; } = ResolveAppDirectory();

    /// <summary>当前正在运行的 exe 路径。单文件发布时就是用户双击的那个文件。</summary>
    public static string ExecutablePath =>
        Environment.ProcessPath
        ?? Path.Combine(AppDirectory, AppConstants.ApplicationExecutableFileName);

    /// <summary>默认数据根目录：exe 同级的 MyEnvHome。</summary>
    public static string DefaultHomeDirectory =>
        Path.Combine(AppDirectory, AppConstants.HomeFolderName);

    /// <summary>
    /// 数据根目录指针文件。放在 exe 同级而不是 MyEnvHome 内，
    /// 这样数据迁走时不会留下一个“只有指针文件”的第二份 MyEnvHome。
    /// </summary>
    public static string DataRootPointerFilePath =>
        Path.Combine(AppDirectory, AppConstants.DataRootPointerFileName);

    /// <summary>
    /// 旧版指针文件：曾经放在默认 MyEnvHome 内。启动时仍会读取一次，
    /// 成功读取后自动迁移到 exe 同级，并清理旧的指针目录。
    /// </summary>
    public static string LegacyDataRootPointerFilePath =>
        Path.Combine(DefaultHomeDirectory, AppConstants.DataRootPointerFileName);

    public static string DefaultConfigDirectory => GetConfigDirectory(DefaultHomeDirectory);

    public static string DefaultCacheDirectory => GetCacheDirectory(DefaultHomeDirectory);

    public static string DefaultLogDirectory => GetLogDirectory(DefaultHomeDirectory);

    public static string DefaultServicesRoot => GetServicesRoot(DefaultHomeDirectory);

    public static string DefaultLanguagesRoot => GetLanguagesRoot(DefaultHomeDirectory);

    // 以下是旧版（数据直接放在 exe 同级）的路径，只在升级迁移时读取。
    public static string LegacyConfigPointerFilePath =>
        Path.Combine(AppDirectory, AppConstants.LegacyConfigPointerFileName);

    public static string LegacyConfigDirectory =>
        Path.Combine(AppDirectory, AppConstants.DefaultConfigFolderName);

    public static string LegacyServicesRoot =>
        Path.Combine(AppDirectory, AppConstants.ServicesFolderName);

    public static string LegacyLanguagesRoot =>
        Path.Combine(AppDirectory, AppConstants.LanguagesFolderName);

    public static string LegacyCacheDirectory =>
        Path.Combine(LegacyConfigDirectory, AppConstants.CacheFolderName);

    public static string LegacyLogDirectory =>
        Path.Combine(LegacyConfigDirectory, AppConstants.LogsFolderName);

    /// <summary>迁移旧目录时使用的临时目录，成功后整体改名为 MyEnvHome。</summary>
    public static string MigrationStagingDirectory =>
        Path.Combine(AppDirectory, AppConstants.MigrationStagingFolderName);

    public static string GetConfigDirectory(string dataRoot) =>
        Path.Combine(dataRoot, AppConstants.DefaultConfigFolderName);

    public static string GetCacheDirectory(string dataRoot) =>
        Path.Combine(dataRoot, AppConstants.CacheFolderName);

    public static string GetLogDirectory(string dataRoot) =>
        Path.Combine(dataRoot, AppConstants.LogsFolderName);

    public static string GetServicesRoot(string dataRoot) =>
        Path.Combine(dataRoot, AppConstants.ServicesFolderName);

    public static string GetLanguagesRoot(string dataRoot) =>
        Path.Combine(dataRoot, AppConstants.LanguagesFolderName);

    /// <summary>把相对路径解析为绝对路径，同时去掉末尾分隔符。</summary>
    public static string NormalizeDirectory(string path)
    {
        var fullPath = Path.GetFullPath(path.Trim());
        return fullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    /// <summary>
    /// 把用户在文件夹选择器中选中的目录解析成真正的数据根目录：
    /// 选中的就是 MyEnvHome 时直接使用，否则在它下面新建 MyEnvHome。
    /// 这样用户只需要选一个“存放位置”，不会把 config / cache / services 等目录
    /// 直接散落在用户自己的文件夹里，也方便以后整体搬走或备份。
    /// </summary>
    public static string ResolveDataRootSelection(string selectedDirectory)
    {
        var normalized = NormalizeDirectory(selectedDirectory);
        var leafName = Path.GetFileName(normalized);
        if (string.Equals(leafName, AppConstants.HomeFolderName, StringComparison.OrdinalIgnoreCase))
        {
            return normalized;
        }

        return Path.Combine(normalized, AppConstants.HomeFolderName);
    }

    /// <summary>
    /// 计算“数据根目录和 exe 位于同一层”时，exe 应该放在哪里。
    /// 例如数据根目录是 D:\Tools\MyEnvHome，exe 就是 D:\Tools\MyEnv.exe。
    /// </summary>
    public static string GetExecutablePathForDataRoot(string dataRoot)
    {
        var normalizedRoot = NormalizeDirectory(dataRoot);
        var parent = Path.GetDirectoryName(normalizedRoot);
        if (string.IsNullOrWhiteSpace(parent))
        {
            throw new IOException($"无法确定数据根目录的上级目录：{normalizedRoot}");
        }

        return Path.Combine(parent, Path.GetFileName(ExecutablePath));
    }

    /// <summary>默认数据根目录的友好说明，不在界面展示当前电脑上的绝对路径。</summary>
    public const string DefaultHomeDirectoryDescription = "exe 所在目录下的 MyEnvHome";

    public static bool PathsEqual(string? left, string? right)
    {
        if (string.IsNullOrWhiteSpace(left) || string.IsNullOrWhiteSpace(right))
        {
            return false;
        }

        try
        {
            return string.Equals(
                NormalizeDirectory(left),
                NormalizeDirectory(right),
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>把位于 oldRoot 下的路径替换为 newRoot 下的对应路径；不在其下时原样返回。</summary>
    public static string ReplaceRoot(string path, string oldRoot, string newRoot)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        var normalizedOldRoot = NormalizeDirectory(oldRoot);
        if (PathsEqual(path, normalizedOldRoot))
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

    private static string ResolveAppDirectory()
    {
        var processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath))
        {
            var directory = Path.GetDirectoryName(processPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                return directory;
            }
        }

        return AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
    }
}
