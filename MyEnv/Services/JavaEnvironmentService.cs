using System.Diagnostics;
using Microsoft.Win32;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>
/// Java 环境变量管理。
/// 切换版本时只写入当前用户的 JAVA_HOME 和 PATH，不修改任何系统级注册表。
/// 系统级 PATH 在 Windows 中始终排在用户 PATH 前面；如果用户自己在那里配置了
/// 其他 Java 路径，切换后本程序会给出提示，由用户自行删除系统 PATH 中的条目。
/// RuntimeState 记录我们写入过哪条 PATH，避免误删用户自己的配置。
/// </summary>
public sealed class JavaEnvironmentService
{
    private readonly AppRepository _repository;

    public JavaEnvironmentService(AppRepository repository)
    {
        _repository = repository;
    }

    /// <summary>判断某个已安装版本是否就是当前生效的 Java 环境（三个 JDK 来源共享同一组环境变量）。</summary>
    public bool IsActive(InstalledLanguage language) =>
        ComponentCatalog.IsJavaLanguageId(language.LanguageId)
        && AppPaths.PathsEqual(_repository.RuntimeState.ActiveJavaPath, language.InstallPath);

    /// <summary>
    /// 把指定版本设为当前 Java 环境。
    /// 不提前阻塞切换；如果系统 PATH 中的其他条目仍然优先生效，返回带提示的成功结果。
    /// </summary>
    public Task<OperationResult> ActivateAsync(
        InstalledLanguage language,
        CancellationToken cancellationToken = default)
    {
        var javaExecutable = Path.Combine(language.InstallPath, "bin", "java.exe");
        if (!File.Exists(javaExecutable))
        {
            return Task.FromResult(OperationResult.Fail(
                $"找不到 java.exe，该版本可能没有安装完整：{language.InstallPath}"));
        }

        try
        {
            var applyResult = ApplyUserEnvironment(language);
            if (!applyResult.Success)
            {
                return Task.FromResult(applyResult);
            }

            SystemEnvironment.BroadcastChange();

            var displayName = ComponentCatalog.Find(language.LanguageId)?.DisplayName ?? "Java";
            var message = $"已将 {displayName} {language.Version} 设为当前 Java 环境（JAVA_HOME 与用户 PATH 已更新）。";

            // 系统 PATH 永远排在用户 PATH 前面。如果那里还有用户自己配置的其他 java.exe，
            // 用户级切换不会生效；这里不再展示具体路径，只提示用户清理自己的 PATH。
            var effectiveJava = FindFirstEffectiveJavaExecutable();
            if (effectiveJava is not null && !AppPaths.PathsEqual(effectiveJava, javaExecutable))
            {
                return Task.FromResult(OperationResult.Warning(
                    message
                    + " 检测到 PATH 中仍有更优先的 Java 路径：请删除系统环境变量 PATH 中自己配置的 Java 路径，"
                    + "并重新打开终端或 IDE 后生效。"));
            }

            return Task.FromResult(OperationResult.Ok(message));
        }
        catch (Exception ex)
        {
            AppLog.Error($"切换 Java 环境失败：{language.InstallPath}", ex);
            return Task.FromResult(OperationResult.Fail($"切换 Java 环境失败：{ex.Message}"));
        }
    }

    /// <summary>
    /// 卸载某个 Java 版本前调用，清理它留下的用户环境变量。
    /// 系统级变量不归本程序管理，不做任何修改。
    /// 返回非空字符串表示需要提示用户的遗留问题。
    /// </summary>
    public Task<string?> RemoveFromEnvironmentAsync(
        InstalledLanguage language,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var isActive = IsActive(language);
            var currentPath = SystemEnvironment.ReadUserValue(SystemEnvironment.PathVariableName) ?? string.Empty;
            var entries = SplitPath(currentPath);
            var versionBinPath = NormalizeEntry(Path.Combine(language.InstallPath, "bin"));

            var keptEntries = entries
                .Where(entry =>
                {
                    var normalized = NormalizeEntry(entry);
                    if (normalized.Length == 0)
                    {
                        return false;
                    }

                    // 当前生效版本：把程序管理过的所有 Java bin 路径都清掉
                    if (isActive && IsManagedJavaBinEntry(entry))
                    {
                        return false;
                    }

                    // 非生效版本：只移除指向这个版本 bin 的条目
                    return !string.Equals(normalized, versionBinPath, StringComparison.OrdinalIgnoreCase);
                })
                .ToList();

            var newPathValue = string.Join(';', keptEntries);
            if (!string.Equals(newPathValue, currentPath, StringComparison.Ordinal))
            {
                SystemEnvironment.WriteUserValue(
                    SystemEnvironment.PathVariableName,
                    newPathValue,
                    RegistryValueKind.ExpandString);
            }

            var javaHome = SystemEnvironment.ReadUserValue(SystemEnvironment.JavaHomeVariableName);
            if (!string.IsNullOrWhiteSpace(javaHome) &&
                AppPaths.PathsEqual(Environment.ExpandEnvironmentVariables(javaHome), language.InstallPath))
            {
                SystemEnvironment.DeleteUserValue(SystemEnvironment.JavaHomeVariableName);
            }

            if (isActive)
            {
                _repository.RuntimeState.ActiveJavaVersion = null;
                _repository.RuntimeState.ActiveJavaPath = null;
                _repository.RuntimeState.LastJavaBinPathInUserPath = null;
                _repository.SaveRuntimeState();
            }

            SystemEnvironment.BroadcastChange();

            return Task.FromResult<string?>(null);
        }
        catch (Exception ex)
        {
            AppLog.Error($"清理 Java 环境变量失败：{language.InstallPath}", ex);
            return Task.FromResult<string?>($"清理 Java 环境变量失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 读取系统的 Java 环境信息用于界面展示：
    /// 用户级 / 系统级 JAVA_HOME，以及当前 PATH 里能直接找到的 java.exe。
    /// </summary>
    public async Task<JavaEnvironmentInfo> DetectEnvironmentAsync(CancellationToken cancellationToken = default)
    {
        // 读注册表和遍历 PATH 都是同步磁盘操作，放到线程池，避免打开设置页时卡住界面。
        var (userJavaHome, machineJavaHome, effectiveJavaHome, pathJavaExecutable) = await Task.Run(() =>
        {
            var userHome = ExpandPath(SystemEnvironment.ReadUserValue(SystemEnvironment.JavaHomeVariableName));
            var machineHome = ExpandPath(SystemEnvironment.ReadMachineValue(SystemEnvironment.JavaHomeVariableName));
            var effectiveHome = !string.IsNullOrWhiteSpace(userHome) ? userHome : machineHome;
            return (userHome, machineHome, effectiveHome, FindFirstEffectiveJavaExecutable());
        }, cancellationToken);

        var version = pathJavaExecutable is null
            ? null
            : await GetJavaVersionAsync(pathJavaExecutable, cancellationToken);

        return new JavaEnvironmentInfo(
            userJavaHome,
            machineJavaHome,
            effectiveJavaHome,
            pathJavaExecutable,
            version);
    }

    /// <summary>写入用户级 JAVA_HOME 和 PATH，并记录切换状态。</summary>
    private OperationResult ApplyUserEnvironment(InstalledLanguage language)
    {
        var binPath = NormalizeEntry(Path.Combine(language.InstallPath, "bin"));
        var currentPath = SystemEnvironment.ReadUserValue(SystemEnvironment.PathVariableName) ?? string.Empty;
        var entries = SplitPath(currentPath)
            .Where(entry => !IsManagedJavaBinEntry(entry))
            .ToList();

        // 放在用户 PATH 的最前面，尽量减少被其他 Java 抢占的可能。
        entries.Insert(0, binPath);
        var newPathValue = string.Join(';', entries);

        if (newPathValue.Length > AppConstants.MaxUserPathLength)
        {
            return OperationResult.Fail(
                $"用户 PATH 已经太长（{newPathValue.Length} 个字符），无法安全加入 Java 路径。请先在系统中精简 PATH。");
        }

        SystemEnvironment.WriteUserValue(
            SystemEnvironment.PathVariableName,
            newPathValue,
            RegistryValueKind.ExpandString);
        SystemEnvironment.WriteUserValue(
            SystemEnvironment.JavaHomeVariableName,
            language.InstallPath,
            RegistryValueKind.String);

        _repository.RuntimeState.ActiveJavaVersion = language.Version;
        _repository.RuntimeState.ActiveJavaPath = language.InstallPath;
        _repository.RuntimeState.LastJavaBinPathInUserPath = binPath;
        _repository.SaveRuntimeState();

        return OperationResult.Ok();
    }

    /// <summary>按 Windows 的实际顺序（系统 PATH 在前、用户 PATH 在后）查找第一个 java.exe。</summary>
    private static string? FindFirstEffectiveJavaExecutable()
    {
        var machineJavaHome = ExpandPath(
            SystemEnvironment.ReadMachineValue(SystemEnvironment.JavaHomeVariableName));
        var machineJava = FindFirstJavaInMachinePath(machineJavaHome);
        if (machineJava is not null)
        {
            return machineJava;
        }

        var userJavaHome = ExpandPath(
            SystemEnvironment.ReadUserValue(SystemEnvironment.JavaHomeVariableName));
        var userPath = SystemEnvironment.ReadUserValue(SystemEnvironment.PathVariableName) ?? string.Empty;
        return FindFirstJavaInPath(userPath, userJavaHome);
    }

    private static string? FindFirstJavaInMachinePath(string? machineJavaHome)
    {
        var machinePath = SystemEnvironment.ReadMachineValue(SystemEnvironment.PathVariableName) ?? string.Empty;
        return FindFirstJavaInPath(machinePath, machineJavaHome);
    }

    private static string? FindFirstJavaInPath(string pathValue, string? javaHome)
    {
        foreach (var entry in SplitPath(pathValue))
        {
            var directory = ExpandPathEntry(entry, javaHome);
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            try
            {
                var candidate = Path.Combine(directory, "java.exe");
                if (File.Exists(candidate))
                {
                    return Path.GetFullPath(candidate);
                }
            }
            catch
            {
                // PATH 中可能存在包含非法字符的目录，跳过即可。
            }
        }

        return null;
    }

    /// <summary>
    /// 展开单个 PATH 条目。%JAVA_HOME% 必须按所在作用域的值替换，
    /// 不能直接用当前进程的环境变量，否则可能拿到错误作用域的值。
    /// </summary>
    private static string ExpandPathEntry(string entry, string? javaHome)
    {
        var value = entry.Trim().Trim('"');
        if (value.Length == 0)
        {
            return string.Empty;
        }

        if (value.Contains("%JAVA_HOME%", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(javaHome))
            {
                return string.Empty;
            }

            value = value.Replace("%JAVA_HOME%", javaHome, StringComparison.OrdinalIgnoreCase);
        }

        return Environment.ExpandEnvironmentVariables(value).Trim();
    }

    /// <summary>执行 java -version，返回第一行版本信息。失败时返回 null。</summary>
    private static async Task<string?> GetJavaVersionAsync(
        string javaExecutable,
        CancellationToken cancellationToken)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = javaExecutable,
                Arguments = "-version",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return null;
            }

            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch
                {
                    // 忽略。
                }

                return null;
            }

            var text = (await errorTask + Environment.NewLine + await outputTask).Trim();
            return text.Length == 0
                ? null
                : text.Split('\n', StringSplitOptions.RemoveEmptyEntries)[0].Trim();
        }
        catch
        {
            return null;
        }
    }

    private bool IsManagedJavaBinEntry(string entry)
    {
        var normalized = NormalizeEntry(entry);
        if (normalized.Length == 0)
        {
            return false;
        }

        // 上次由本程序写入的路径
        var trackedPath = NormalizeEntry(_repository.RuntimeState.LastJavaBinPathInUserPath ?? string.Empty);
        if (trackedPath.Length > 0 &&
            string.Equals(normalized, trackedPath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // 位于本程序管理目录下、以 bin 结尾的路径（用于清理历史残留）。
        // 三个 JDK 来源各自有独立安装根目录，旧版的通用 java 目录也一并识别为受管路径。
        var managedRoots = ComponentCatalog.JavaFamilyIds
            .Append(LegacyJavaDirectoryId)
            .Select(id => Path.Combine(_repository.LanguagesInstallRoot, id)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        foreach (var managedRoot in managedRoots)
        {
            if (normalized.StartsWith(
                    managedRoot + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase) &&
                normalized.EndsWith(
                    Path.DirectorySeparatorChar + "bin",
                    StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>旧版通用 Java 安装目录名，仅用于清理历史遗留的环境变量条目。</summary>
    private const string LegacyJavaDirectoryId = "java";

    private static string NormalizeEntry(string path) =>
        path.Trim().Trim('"').TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static List<string> SplitPath(string value) =>
        value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

    private static string? ExpandPath(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : Environment.ExpandEnvironmentVariables(value);
}
