using MyEnv.Models;

namespace MyEnv.Services.ConfigEditing;

/// <summary>
/// 配置编辑器左侧列表中的一项。FilePath 是真实路径，DisplayPath 是展示给用户的
/// 相对路径（文件在安装目录外时直接显示绝对路径）。
/// IsLoaded 表示 Nginx 当前是否会读取这个文件：主配置和 include 引用到的文件为 true，
/// 只是放在 include 目录里、但没有任何 include 指向它的文件为 false。
/// </summary>
public sealed record ConfigFileEntry(
    string FilePath,
    string DisplayPath,
    bool IsMain,
    bool IsLoaded = true)
{
    public string FileName => Path.GetFileName(FilePath);
}

/// <summary>
/// 一次配置发现的结果：Files 是主配置、include 引用到的文件，以及 include 目录下
/// 尚未被加载的 .conf 文件（IsLoaded = false）；
/// SuggestedDirectories 是新建配置文件时可以放置的目录（主配置目录和 include 指向的目录）。
/// </summary>
public sealed record ConfigDiscoveryResult(
    IReadOnlyList<ConfigFileEntry> Files,
    IReadOnlyList<string> SuggestedDirectories)
{
    public static ConfigDiscoveryResult Empty { get; } = new([], []);
}

/// <summary>
/// 一种服务的配置文件发现策略。不同软件的配置拆分方式不同：
/// Nginx 通过 include 引用其它文件，以后 MySQL / Redis 可以各自实现。
/// </summary>
public interface IConfigFileDiscovery
{
    /// <summary>策略名称，仅用于调试和展示。</summary>
    string DisplayName { get; }

    /// <summary>找出该服务当前实际会读取的所有配置文件。</summary>
    Task<ConfigDiscoveryResult> DiscoverAsync(
        InstalledService service,
        ComponentDefinition definition);
}

/// <summary>
/// 按组件 Id 选择配置发现策略。没有专用策略的服务只显示主配置文件。
/// </summary>
public static class ConfigFileDiscoveryRegistry
{
    private static readonly IConfigFileDiscovery Nginx = new NginxConfigFileDiscovery();

    private static readonly IConfigFileDiscovery SingleFile = new SingleFileConfigFileDiscovery();

    public static IConfigFileDiscovery Resolve(string? componentId) =>
        componentId?.ToLowerInvariant() switch
        {
            ComponentCatalog.NginxId => Nginx,
            _ => SingleFile
        };
}

/// <summary>没有专用策略时的兜底实现：只编辑组件清单里的主配置文件。</summary>
public sealed class SingleFileConfigFileDiscovery : IConfigFileDiscovery
{
    public string DisplayName => "单文件";

    public Task<ConfigDiscoveryResult> DiscoverAsync(
        InstalledService service,
        ComponentDefinition definition)
    {
        var mainConfigPath = ConfigPathHelper.GetMainConfigPath(service, definition);
        if (mainConfigPath is null || !File.Exists(mainConfigPath))
        {
            return Task.FromResult(ConfigDiscoveryResult.Empty);
        }

        var directory = Path.GetDirectoryName(mainConfigPath);
        var files = new List<ConfigFileEntry>
        {
            new(
                mainConfigPath,
                ConfigPathHelper.GetDisplayPath(mainConfigPath, service.InstallPath),
                IsMain: true)
        };

        IReadOnlyList<string> directories = string.IsNullOrWhiteSpace(directory)
            ? []
            : [directory];

        return Task.FromResult(new ConfigDiscoveryResult(files, directories));
    }
}

/// <summary>配置路径相关的公共计算，供各种发现策略复用。</summary>
internal static class ConfigPathHelper
{
    /// <summary>主配置文件不存在或组件未配置时返回 null。</summary>
    public static string? GetMainConfigPath(
        InstalledService service,
        ComponentDefinition definition)
    {
        if (string.IsNullOrWhiteSpace(definition.ConfigRelativePath))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(
                Path.Combine(service.InstallPath, definition.ConfigRelativePath));
        }
        catch
        {
            return null;
        }
    }

    /// <summary>文件在安装目录内时返回相对路径，否则返回绝对路径，避免出现一长串 ..\..\。</summary>
    public static string GetDisplayPath(string path, string installPath)
    {
        try
        {
            var relative = Path.GetRelativePath(installPath, path);
            if (relative != ".." &&
                !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
                !Path.IsPathRooted(relative))
            {
                return relative;
            }
        }
        catch
        {
            // 路径格式异常时直接展示原始路径。
        }

        return path;
    }
}
