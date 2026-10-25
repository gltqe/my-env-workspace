using System.Text.RegularExpressions;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services.ConfigEditing;

/// <summary>
/// Nginx 配置发现：从主配置出发，递归解析所有 include 指令。
/// Nginx 的相对 include 路径以主配置文件所在目录为基准（例如 conf/nginx.conf 中的
/// include ../config/*.conf 会解析到安装目录下的 config 目录），并支持通配符和绝对路径。
/// </summary>
public sealed class NginxConfigFileDiscovery : IConfigFileDiscovery
{
    // 匹配行首的 include 指令。必须从行首开始，避免把 log_format 等指令值里的 "include" 当成 include。
    private static readonly Regex IncludeRegex = new(
        @"^[ \t]*include\s+(?<path>""[^""]*""|'[^']*'|[^;]+?)\s*;",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly char[] WildcardChars = ['*', '?'];

    public string DisplayName => "Nginx";

    public async Task<ConfigDiscoveryResult> DiscoverAsync(
        InstalledService service,
        ComponentDefinition definition)
    {
        var mainConfigPath = ConfigPathHelper.GetMainConfigPath(service, definition);
        if (mainConfigPath is null || !File.Exists(mainConfigPath))
        {
            return ConfigDiscoveryResult.Empty;
        }

        var mainDirectory = Path.GetDirectoryName(mainConfigPath) ?? service.InstallPath;
        var files = new List<ConfigFileEntry>
        {
            new(
                mainConfigPath,
                ConfigPathHelper.GetDisplayPath(mainConfigPath, service.InstallPath),
                IsMain: true)
        };

        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            Path.GetFullPath(mainConfigPath)
        };

        var suggestedDirectories = new List<string>();
        var queue = new Queue<string>();
        queue.Enqueue(mainConfigPath);

        // 广度优先：主配置 → 一级 include → 二级 include……，和 Nginx 的加载顺序一致。
        while (queue.Count > 0 && files.Count < AppConstants.ConfigDiscoveryMaxFiles)
        {
            var currentPath = queue.Dequeue();
            string content;
            try
            {
                content = await File.ReadAllTextAsync(currentPath);
            }
            catch (Exception ex)
            {
                AppLog.Warn($"读取 Nginx 配置文件失败：{currentPath}，{ex.Message}");
                continue;
            }

            foreach (var pattern in ParseIncludePatterns(content))
            {
                AddSuggestedDirectory(
                    suggestedDirectories,
                    ResolveSearchDirectory(pattern, mainDirectory));

                foreach (var includedPath in ExpandIncludePattern(pattern, mainDirectory))
                {
                    if (files.Count >= AppConstants.ConfigDiscoveryMaxFiles)
                    {
                        AppLog.Warn(
                            $"Nginx include 文件超过 {AppConstants.ConfigDiscoveryMaxFiles} 个，已停止继续扫描。");
                        break;
                    }

                    var fullPath = TryGetFullPath(includedPath);
                    if (fullPath is null ||
                        !File.Exists(fullPath) ||
                        !visited.Add(fullPath))
                    {
                        continue;
                    }

                    files.Add(new ConfigFileEntry(
                        fullPath,
                        ConfigPathHelper.GetDisplayPath(fullPath, service.InstallPath),
                        IsMain: false));
                    queue.Enqueue(fullPath);
                }
            }
        }

        // 主配置目录放在最后：如果存在 include 目录，新建文件时优先推荐会被自动加载的目录。
        AddSuggestedDirectory(suggestedDirectories, mainDirectory);

        // 用户可能把新建的 .conf 放进 conf 目录，却忘了在主配置里 include。
        // 这些文件不会被 Nginx 读取，但必须显示出来，否则用户会以为文件丢了。
        AddUnloadedConfigFiles(files, visited, suggestedDirectories, service.InstallPath);

        return new ConfigDiscoveryResult(files, suggestedDirectories);
    }

    /// <summary>
    /// 扫描 include 目录（以及主配置目录）下尚未被 include 的 .conf 文件，
    /// 以 IsLoaded = false 加入列表。只扫描当前目录，避免把整棵无关目录树都列出来。
    /// </summary>
    private static void AddUnloadedConfigFiles(
        List<ConfigFileEntry> files,
        HashSet<string> loadedPaths,
        IReadOnlyList<string> directories,
        string installPath)
    {
        var addedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var directory in directories)
        {
            if (files.Count >= AppConstants.ConfigDiscoveryMaxFiles)
            {
                return;
            }

            if (!Directory.Exists(directory))
            {
                continue;
            }

            try
            {
                foreach (var candidate in Directory.EnumerateFiles(
                             directory,
                             "*.conf",
                             SearchOption.TopDirectoryOnly))
                {
                    if (files.Count >= AppConstants.ConfigDiscoveryMaxFiles)
                    {
                        AppLog.Warn(
                            $"配置目录中的 .conf 文件超过 {AppConstants.ConfigDiscoveryMaxFiles} 个，已停止继续扫描。");
                        return;
                    }

                    var fullPath = TryGetFullPath(candidate);
                    if (fullPath is null ||
                        loadedPaths.Contains(fullPath) ||
                        !addedPaths.Add(fullPath))
                    {
                        continue;
                    }

                    files.Add(new ConfigFileEntry(
                        fullPath,
                        ConfigPathHelper.GetDisplayPath(fullPath, installPath),
                        IsMain: false,
                        IsLoaded: false));
                }
            }
            catch (Exception ex)
                when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                AppLog.Warn($"扫描未加载的配置文件失败：{directory}，{ex.Message}");
            }
        }
    }

    /// <summary>逐行提取 include 指令，先去掉 # 注释，避免把注释里的示例当成真实配置。</summary>
    private static IEnumerable<string> ParseIncludePatterns(string content)
    {
        var normalized = content.Replace("\r\n", "\n").Replace('\r', '\n');
        foreach (var rawLine in normalized.Split('\n'))
        {
            var line = StripComment(rawLine);
            if (line.IndexOf("include", StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            foreach (Match match in IncludeRegex.Matches(line))
            {
                var pattern = Unquote(match.Groups["path"].Value.Trim());
                if (!string.IsNullOrWhiteSpace(pattern))
                {
                    yield return pattern;
                }
            }
        }
    }

    /// <summary>去掉引号外的 # 及其后面的内容；引号里的 # 属于路径本身。</summary>
    private static string StripComment(string line)
    {
        var inSingleQuote = false;
        var inDoubleQuote = false;
        var escaped = false;

        for (var index = 0; index < line.Length; index++)
        {
            var character = line[index];

            if (escaped)
            {
                escaped = false;
                continue;
            }

            if (character == '\\' && (inSingleQuote || inDoubleQuote))
            {
                escaped = true;
                continue;
            }

            if (character == '\'' && !inDoubleQuote)
            {
                inSingleQuote = !inSingleQuote;
                continue;
            }

            if (character == '"' && !inSingleQuote)
            {
                inDoubleQuote = !inDoubleQuote;
                continue;
            }

            if (character == '#' && !inSingleQuote && !inDoubleQuote)
            {
                return line[..index];
            }
        }

        return line;
    }

    private static string Unquote(string value)
    {
        if (value.Length >= 2 &&
            ((value[0] == '"' && value[^1] == '"') ||
             (value[0] == '\'' && value[^1] == '\'')))
        {
            return value[1..^1];
        }

        return value;
    }

    /// <summary>
    /// 计算 include 路径对应的“搜索目录”，用于向用户推荐新建文件的位置。
    /// 含通配符时取第一个通配符所在的目录；不含通配符时取文件所在目录。
    /// </summary>
    private static string? ResolveSearchDirectory(string pattern, string baseDirectory)
    {
        try
        {
            var combined = NormalizeSeparators(
                Path.IsPathRooted(pattern)
                    ? pattern
                    : Path.Combine(baseDirectory, pattern));

            var wildcardIndex = combined.IndexOfAny(WildcardChars);
            if (wildcardIndex < 0)
            {
                var directory = Path.GetDirectoryName(combined);
                return string.IsNullOrWhiteSpace(directory)
                    ? null
                    : Path.GetFullPath(directory);
            }

            var prefix = combined[..wildcardIndex];
            var separatorIndex = prefix.LastIndexOf(Path.DirectorySeparatorChar);
            var searchDirectory = separatorIndex >= 0
                ? prefix[..separatorIndex]
                : baseDirectory;

            return string.IsNullOrWhiteSpace(searchDirectory)
                ? null
                : Path.GetFullPath(searchDirectory);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        {
            AppLog.Warn($"解析 Nginx include 目录失败：{pattern}，{ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// 把 include 路径展开成真实文件列表。支持：
    /// 相对路径（基于主配置目录）、绝对路径、* 与 ? 通配符，以及通配符出现在子目录中的情况。
    /// </summary>
    private static IReadOnlyList<string> ExpandIncludePattern(string pattern, string baseDirectory)
    {
        var results = new List<string>();

        try
        {
            var combined = NormalizeSeparators(
                Path.IsPathRooted(pattern)
                    ? pattern
                    : Path.Combine(baseDirectory, pattern));

            var wildcardIndex = combined.IndexOfAny(WildcardChars);
            if (wildcardIndex < 0)
            {
                var fullPath = Path.GetFullPath(combined);
                if (File.Exists(fullPath))
                {
                    results.Add(fullPath);
                }

                return results;
            }

            // 先把通配符之前的部分解析成绝对目录，再逐段展开后面的通配符段。
            var prefix = combined[..wildcardIndex];
            var separatorIndex = prefix.LastIndexOf(Path.DirectorySeparatorChar);
            var searchDirectory = separatorIndex >= 0
                ? prefix[..separatorIndex]
                : baseDirectory;
            searchDirectory = Path.GetFullPath(searchDirectory);

            var remainder = combined[(separatorIndex + 1)..];
            var segments = remainder.Split(
                Path.DirectorySeparatorChar,
                StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length == 0)
            {
                return results;
            }

            var directories = new List<string> { searchDirectory };

            for (var index = 0; index < segments.Length; index++)
            {
                var segment = segments[index];
                var isLastSegment = index == segments.Length - 1;
                var hasWildcard = segment.IndexOfAny(WildcardChars) >= 0;
                var nextDirectories = new List<string>();

                foreach (var directory in directories)
                {
                    if (!Directory.Exists(directory))
                    {
                        continue;
                    }

                    try
                    {
                        if (hasWildcard && !isLastSegment)
                        {
                            nextDirectories.AddRange(
                                Directory.EnumerateDirectories(directory, segment));
                            continue;
                        }

                        if (hasWildcard)
                        {
                            results.AddRange(Directory.EnumerateFiles(directory, segment));
                            continue;
                        }

                        var candidate = Path.Combine(directory, segment);
                        if (isLastSegment)
                        {
                            if (File.Exists(candidate))
                            {
                                results.Add(candidate);
                            }
                        }
                        else if (Directory.Exists(candidate))
                        {
                            nextDirectories.Add(candidate);
                        }
                    }
                    catch (Exception ex)
                        when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                    {
                        AppLog.Warn($"枚举 Nginx include 路径失败：{directory}，{ex.Message}");
                    }
                }

                if (isLastSegment)
                {
                    break;
                }

                directories = nextDirectories;
            }
        }
        catch (Exception ex)
            when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            AppLog.Warn($"展开 Nginx include 路径失败：{pattern}，{ex.Message}");
        }

        return results;
    }

    private static void AddSuggestedDirectory(List<string> directories, string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return;
        }

        try
        {
            var fullPath = Path.GetFullPath(directory);
            if (!directories.Contains(fullPath, StringComparer.OrdinalIgnoreCase))
            {
                directories.Add(fullPath);
            }
        }
        catch
        {
            // 路径无效时不加入推荐列表。
        }
    }

    private static string NormalizeSeparators(string path) =>
        path.Replace(Path.AltDirectorySeparatorChar, Path.DirectorySeparatorChar);

    private static string? TryGetFullPath(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch
        {
            return null;
        }
    }
}
