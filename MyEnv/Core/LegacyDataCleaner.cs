using System.Text.Json;
using Microsoft.Win32;
using MyEnv.Models;

namespace MyEnv.Core;

/// <summary>
/// 旧数据安全清理：把 DataSchemaVersion 从旧版本升级到当前版本时执行一次，可重复执行。
/// 只移除无法再表示或不再支持的安装记录，绝不删除用户的磁盘目录或文件；
/// 清理旧版受管 Java 环境变量时只处理本程序管理的 languages\java 路径。
/// </summary>
public static class LegacyDataCleaner
{
    private const string IsInPlaceProperty = "isInPlace";
    private const string LegacyJavaDirectoryId = "java";

    /// <summary>执行一次清理；返回 false 表示部分步骤失败，保留版本号以便下次启动重试。</summary>
    public static bool TryClean(string configDirectory, string languagesInstallRoot)
    {
        var success = true;
        var removedLanguagePaths = new List<string>();

        var servicesPath = Path.Combine(configDirectory, AppConstants.InstalledServicesFileName);
        success &= TryCleanServices(servicesPath);

        var languagesPath = Path.Combine(configDirectory, AppConstants.InstalledLanguagesFileName);
        success &= TryCleanLanguages(languagesPath, removedLanguagePaths);

        var runtimePath = Path.Combine(configDirectory, AppConstants.RuntimeStateFileName);
        success &= TryCleanRuntimeState(runtimePath, languagesInstallRoot, removedLanguagePaths);

        // 环境变量写注册表失败只记录日志，不阻止启动。
        TryCleanLegacyEnvironment(languagesInstallRoot);

        return success;
    }

    private static bool TryCleanServices(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return true;
            }

            var root = JsonDocument.Parse(File.ReadAllText(path));
            if (root.RootElement.ValueKind != JsonValueKind.Array)
            {
                AppLog.Warn($"旧服务安装记录不是数组，跳过清理：{path}");
                return false;
            }

            var kept = new List<InstalledService>();
            var changed = false;
            foreach (var element in root.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object)
                {
                    changed = true;
                    continue;
                }

                if (IsInPlaceRecord(element))
                {
                    // 只删除记录，绝不删除记录指向的用户外部目录。
                    changed = true;
                    continue;
                }

                var service = JsonSerializer.Deserialize<InstalledService>(element.GetRawText(), JsonFile.Options);
                if (service is null)
                {
                    changed = true;
                    continue;
                }

                kept.Add(service);
            }

            if (changed)
            {
                JsonFile.Save(path, kept);
                AppLog.Info($"旧数据清理：从服务安装记录移除了 {root.RootElement.GetArrayLength() - kept.Count} 条无效记录。");
            }

            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error($"清理旧服务安装记录失败：{path}", ex);
            return false;
        }
    }

    private static bool TryCleanLanguages(string path, List<string> removedLanguagePaths)
    {
        try
        {
            if (!File.Exists(path))
            {
                return true;
            }

            var validIds = ComponentCatalog.Languages
                .Where(item => item.IsAvailable)
                .Select(item => item.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var root = JsonDocument.Parse(File.ReadAllText(path));
            if (root.RootElement.ValueKind != JsonValueKind.Array)
            {
                AppLog.Warn($"旧语言安装记录不是数组，跳过清理：{path}");
                return false;
            }

            var kept = new List<InstalledLanguage>();
            var changed = false;
            foreach (var element in root.RootElement.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object)
                {
                    changed = true;
                    continue;
                }

                var languageId = ReadString(element, "languageId");
                var installPath = ReadString(element, "installPath");
                var isInPlace = IsInPlaceRecord(element);
                var isKnown = !string.IsNullOrWhiteSpace(languageId) && validIds.Contains(languageId);

                if (isInPlace || !isKnown)
                {
                    // 只移除应用记录；用户磁盘上的旧 Java 目录或外部目录保持原样。
                    changed = true;
                    if (!string.IsNullOrWhiteSpace(installPath))
                    {
                        removedLanguagePaths.Add(installPath);
                    }

                    continue;
                }

                var language = JsonSerializer.Deserialize<InstalledLanguage>(element.GetRawText(), JsonFile.Options);
                if (language is null)
                {
                    changed = true;
                    continue;
                }

                kept.Add(language);
            }

            if (changed)
            {
                JsonFile.Save(path, kept);
                AppLog.Info($"旧数据清理：从语言安装记录移除了 {root.RootElement.GetArrayLength() - kept.Count} 条旧记录。");
            }

            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error($"清理旧语言安装记录失败：{path}", ex);
            return false;
        }
    }

    private static bool TryCleanRuntimeState(
        string path,
        string languagesInstallRoot,
        List<string> removedLanguagePaths)
    {
        try
        {
            if (!File.Exists(path))
            {
                return true;
            }

            var state = JsonSerializer.Deserialize<RuntimeState>(
                File.ReadAllText(path),
                JsonFile.Options);
            if (state is null)
            {
                return true;
            }

            var changed = false;
            if (!string.IsNullOrWhiteSpace(state.ActiveJavaPath) &&
                (IsRemovedPath(state.ActiveJavaPath, removedLanguagePaths) ||
                 IsOldManagedJavaPath(state.ActiveJavaPath, languagesInstallRoot)))
            {
                state.ActiveJavaVersion = null;
                state.ActiveJavaPath = null;
                state.LastJavaBinPathInUserPath = null;
                changed = true;
            }

            if (!string.IsNullOrWhiteSpace(state.LastJavaBinPathInUserPath) &&
                (IsRemovedPath(state.LastJavaBinPathInUserPath, removedLanguagePaths) ||
                 IsOldManagedJavaPath(state.LastJavaBinPathInUserPath, languagesInstallRoot)))
            {
                state.LastJavaBinPathInUserPath = null;
                changed = true;
            }

            if (changed)
            {
                JsonFile.Save(path, state);
                AppLog.Info("旧数据清理：已清空指向旧版 Java 的运行时状态。");
            }

            return true;
        }
        catch (Exception ex)
        {
            AppLog.Error($"清理旧运行时状态失败：{path}", ex);
            return false;
        }
    }

    private static void TryCleanLegacyEnvironment(string languagesInstallRoot)
    {
        try
        {
            var changed = false;
            var currentPath = SystemEnvironment.ReadUserValue(SystemEnvironment.PathVariableName) ?? string.Empty;
            var entries = currentPath
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(entry => !IsOldManagedJavaBinEntry(entry, languagesInstallRoot))
                .ToList();
            var newPath = string.Join(';', entries);
            if (!string.Equals(newPath, currentPath, StringComparison.Ordinal))
            {
                SystemEnvironment.WriteUserValue(
                    SystemEnvironment.PathVariableName,
                    newPath,
                    RegistryValueKind.ExpandString);
                changed = true;
            }

            var javaHome = SystemEnvironment.ReadUserValue(SystemEnvironment.JavaHomeVariableName);
            if (!string.IsNullOrWhiteSpace(javaHome))
            {
                var expanded = Environment.ExpandEnvironmentVariables(javaHome.Trim().Trim('"'));
                if (IsOldManagedJavaPath(expanded, languagesInstallRoot))
                {
                    SystemEnvironment.DeleteUserValue(SystemEnvironment.JavaHomeVariableName);
                    changed = true;
                }
            }

            if (changed)
            {
                SystemEnvironment.BroadcastChange();
                AppLog.Info("旧数据清理：已移除用户环境变量中指向旧版受管 Java 的条目。");
            }
        }
        catch (Exception ex)
        {
            // 注册表写入失败只记录日志，不阻止启动。
            AppLog.Warn($"清理旧版 Java 用户环境变量失败：{ex.Message}");
        }
    }

    private static bool IsInPlaceRecord(JsonElement element) =>
        TryGetProperty(element, IsInPlaceProperty, out var value) &&
        value.ValueKind == JsonValueKind.True;

    private static string ReadString(JsonElement element, string name) =>
        TryGetProperty(element, name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? string.Empty
            : string.Empty;

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static bool IsRemovedPath(string path, List<string> removedLanguagePaths) =>
        removedLanguagePaths.Any(removed => AppPaths.PathsEqual(path, removed));

    private static bool IsOldManagedJavaPath(string path, string languagesInstallRoot)
    {
        try
        {
            var normalized = AppPaths.NormalizeDirectory(path);
            var legacyRoot = AppPaths.NormalizeDirectory(
                Path.Combine(languagesInstallRoot, LegacyJavaDirectoryId));
            return normalized.StartsWith(
                legacyRoot + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsOldManagedJavaBinEntry(string entry, string languagesInstallRoot)
    {
        var trimmed = entry.Trim().Trim('"');
        if (trimmed.Length == 0)
        {
            return false;
        }

        var normalized = trimmed.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return normalized.EndsWith(Path.DirectorySeparatorChar + "bin", StringComparison.OrdinalIgnoreCase) &&
               IsOldManagedJavaPath(normalized, languagesInstallRoot);
    }
}
