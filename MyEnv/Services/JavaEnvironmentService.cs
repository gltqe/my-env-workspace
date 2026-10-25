using System.Diagnostics;
using Microsoft.Win32;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>
/// Java 环境变量管理。
/// 切换版本时写入当前用户的 JAVA_HOME 和 PATH；如果系统级 PATH 会抢占，
/// 再通过管理员实例把系统 JAVA_HOME 同步到同一个版本。
/// RuntimeState 记录我们写入过哪条 PATH，避免误删用户自己的配置。
/// </summary>
public sealed class JavaEnvironmentService
{
    private readonly AppRepository _repository;

    public JavaEnvironmentService(AppRepository repository)
    {
        _repository = repository;
    }

    /// <summary>判断某个已安装版本是否就是当前生效的 Java 环境。</summary>
    public bool IsActive(InstalledLanguage language) =>
        string.Equals(language.LanguageId, ComponentCatalog.JavaId, StringComparison.OrdinalIgnoreCase)
        && AppPaths.PathsEqual(_repository.RuntimeState.ActiveJavaPath, language.InstallPath);

    /// <summary>
    /// 把指定版本设为当前 Java 环境。
    /// 先确认系统 PATH 不会抢占（必要时请求管理员同步系统 JAVA_HOME），
    /// 再写用户变量，避免出现“界面显示已切换、cmd 里却没变”的半完成状态。
    /// </summary>
    public async Task<OperationResult> ActivateAsync(
        InstalledLanguage language,
        CancellationToken cancellationToken = default)
    {
        var javaExecutable = Path.Combine(language.InstallPath, "bin", "java.exe");
        if (!File.Exists(javaExecutable))
        {
            return OperationResult.Fail(
                $"找不到 java.exe，该版本可能没有安装完整：{language.InstallPath}");
        }

        try
        {
            string? warning = null;
            var syncedSystemJavaHome = false;

            switch (AnalyzeSystemPathShadow(language.InstallPath))
            {
                case SystemPathShadow.SyncRequired:
                    var syncResult = await SyncSystemJavaHomeAsync(language.InstallPath, cancellationToken);
                    if (!syncResult.Success)
                    {
                        return syncResult;
                    }

                    syncedSystemJavaHome = true;
                    break;

                case SystemPathShadow.Blocked:
                    // 系统 PATH 里写死了其他 Java 的 bin 目录，改系统 JAVA_HOME 也覆盖不了。
                    warning = "系统 PATH 中存在固定的 Java 路径，用户级设置无法覆盖它；"
                              + "如需让 cmd 使用当前版本，请手动从系统 PATH 中移除该条目。";
                    break;
            }

            var applyResult = ApplyUserEnvironment(language);
            if (!applyResult.Success)
            {
                return applyResult;
            }

            SystemEnvironment.BroadcastChange();

            var effectiveJava = FindFirstEffectiveJavaExecutable();
            if (effectiveJava is not null && !AppPaths.PathsEqual(effectiveJava, javaExecutable))
            {
                warning ??= $"PATH 中最先找到的仍是 {effectiveJava}，它不是刚切换的版本。";
            }

            var message = $"已将 JAVA_HOME 切换为 Java {language.Version}。";
            if (syncedSystemJavaHome)
            {
                message += "系统级 JAVA_HOME 已同步（管理员权限）。";
            }

            message += "已打开的终端或 IDE 需要重新打开后才会读取到新环境。";

            return warning is null
                ? OperationResult.Ok(message)
                : OperationResult.Warning($"{message} {warning}");
        }
        catch (Exception ex)
        {
            AppLog.Error($"切换 Java 环境失败：{language.InstallPath}", ex);
            return OperationResult.Fail($"切换 Java 环境失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 卸载某个 Java 版本前调用，清理它留下的用户环境变量；
    /// 如果系统 JAVA_HOME 由我们同步到了这个版本，还会恢复同步前的原值。
    /// 返回非空字符串表示需要提示用户的遗留问题。
    /// </summary>
    public async Task<string?> RemoveFromEnvironmentAsync(
        InstalledLanguage language,
        CancellationToken cancellationToken = default)
    {
        try
        {
            // 如果“切换前备份”的系统 JAVA_HOME 正指向即将删除的版本，
            // 这个备份就失效了；先清掉，避免以后卸载其他版本时恢复到已删除的目录。
            DropStaleSystemJavaHomeBackup(language);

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

            return await RestoreSystemJavaHomeAsync(language, cancellationToken);
        }
        catch (Exception ex)
        {
            AppLog.Error($"清理 Java 环境变量失败：{language.InstallPath}", ex);
            return $"清理 Java 环境变量失败：{ex.Message}";
        }
    }

    /// <summary>
    /// 读取系统的 Java 环境信息用于界面展示：
    /// 用户级 / 系统级 JAVA_HOME，以及当前 PATH 里能直接找到的 java.exe。
    /// </summary>
    public async Task<JavaEnvironmentInfo> DetectEnvironmentAsync(CancellationToken cancellationToken = default)
    {
        var userJavaHome = ExpandPath(SystemEnvironment.ReadUserValue(SystemEnvironment.JavaHomeVariableName));
        var machineJavaHome = ExpandPath(SystemEnvironment.ReadMachineValue(SystemEnvironment.JavaHomeVariableName));
        var effectiveJavaHome = !string.IsNullOrWhiteSpace(userJavaHome) ? userJavaHome : machineJavaHome;

        var pathJavaExecutable = FindFirstEffectiveJavaExecutable();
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

    /// <summary>
    /// 判断系统级 PATH 是否会抢在用户 PATH 前面解析到其他 Java。
    /// Windows 的进程 PATH 永远是“系统在前、用户在后”，所以用户 PATH 无法覆盖系统条目。
    /// </summary>
    private static SystemPathShadow AnalyzeSystemPathShadow(string installPath)
    {
        var selectedJava = Path.Combine(installPath, "bin", "java.exe");
        var machineJavaHome = ExpandPath(
            SystemEnvironment.ReadMachineValue(SystemEnvironment.JavaHomeVariableName));

        var currentFirst = FindFirstJavaInMachinePath(machineJavaHome);
        if (currentFirst is null || AppPaths.PathsEqual(currentFirst, selectedJava))
        {
            return SystemPathShadow.None;
        }

        // 把系统 PATH 里的 %JAVA_HOME% 换成目标版本后再看一次：
        // 命中目标版本说明同步系统 JAVA_HOME 就能解决；仍是别的路径说明写死了。
        var afterSyncFirst = FindFirstJavaInMachinePath(installPath);
        return afterSyncFirst is not null && AppPaths.PathsEqual(afterSyncFirst, selectedJava)
            ? SystemPathShadow.SyncRequired
            : SystemPathShadow.Blocked;
    }

    /// <summary>请求管理员权限，把系统 JAVA_HOME 同步到指定版本，并保存原值以便卸载时恢复。</summary>
    private async Task<OperationResult> SyncSystemJavaHomeAsync(
        string installPath,
        CancellationToken cancellationToken)
    {
        var previousJavaHome = SystemEnvironment.ReadMachineValue(SystemEnvironment.JavaHomeVariableName);
        var result = await SystemEnvironment.SetMachineJavaHomeElevatedAsync(installPath, cancellationToken);
        if (!result.Success)
        {
            return OperationResult.Fail(
                $"{result.Message} 为避免出现“用户变量已改、cmd 却没变”的状态，本次切换没有修改任何环境变量。");
        }

        if (!_repository.RuntimeState.HasMachineJavaHomeBackup)
        {
            _repository.RuntimeState.HasMachineJavaHomeBackup = true;
            _repository.RuntimeState.MachineJavaHomeBackup = previousJavaHome;
        }

        _repository.RuntimeState.MachineJavaHomeManagedPath = installPath;
        _repository.SaveRuntimeState();
        return OperationResult.Ok();
    }

    /// <summary>
    /// 卸载某个版本时，如果系统 JAVA_HOME 的“切换前备份”正好指向它，
    /// 备份就失去了恢复意义，直接清除；同时清理记录中的同步目标路径。
    /// </summary>
    private void DropStaleSystemJavaHomeBackup(InstalledLanguage language)
    {
        var state = _repository.RuntimeState;
        var changed = false;

        if (state.HasMachineJavaHomeBackup &&
            AppPaths.PathsEqual(state.MachineJavaHomeBackup, language.InstallPath))
        {
            state.HasMachineJavaHomeBackup = false;
            state.MachineJavaHomeBackup = null;
            changed = true;
        }

        if (AppPaths.PathsEqual(state.MachineJavaHomeManagedPath, language.InstallPath))
        {
            state.MachineJavaHomeManagedPath = null;
            changed = true;
        }

        if (changed)
        {
            _repository.SaveRuntimeState();
        }
    }

    /// <summary>
    /// 卸载时如果系统 JAVA_HOME 仍指向被删除的版本，恢复同步前的原值；
    /// 原值不存在则直接清除。返回需要提示用户的遗留问题。
    /// </summary>
    private async Task<string?> RestoreSystemJavaHomeAsync(
        InstalledLanguage language,
        CancellationToken cancellationToken)
    {
        var current = SystemEnvironment.ReadMachineValue(SystemEnvironment.JavaHomeVariableName);
        if (!AppPaths.PathsEqual(current, language.InstallPath))
        {
            return null;
        }

        var state = _repository.RuntimeState;
        var restoreValue = state.HasMachineJavaHomeBackup ? state.MachineJavaHomeBackup : null;
        if (restoreValue is not null && AppPaths.PathsEqual(restoreValue, language.InstallPath))
        {
            restoreValue = null;
        }

        var result = await SystemEnvironment.SetMachineJavaHomeElevatedAsync(restoreValue, cancellationToken);
        if (!result.Success)
        {
            return $"系统 JAVA_HOME 仍指向已卸载的版本（{language.InstallPath}），"
                   + $"恢复原值失败：{result.Message} 请手动修改系统环境变量。";
        }

        state.HasMachineJavaHomeBackup = false;
        state.MachineJavaHomeBackup = null;
        state.MachineJavaHomeManagedPath = null;
        _repository.SaveRuntimeState();
        return null;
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

        // 位于本程序管理目录下、以 bin 结尾的路径（用于清理历史残留）
        var managedJavaRoot = Path.Combine(
                _repository.LanguagesInstallRoot,
                ComponentCatalog.JavaId)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        return normalized.StartsWith(
                   managedJavaRoot + Path.DirectorySeparatorChar,
                   StringComparison.OrdinalIgnoreCase)
               && normalized.EndsWith(
                   Path.DirectorySeparatorChar + "bin",
                   StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeEntry(string path) =>
        path.Trim().Trim('"').TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static List<string> SplitPath(string value) =>
        value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

    private static string? ExpandPath(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? null
            : Environment.ExpandEnvironmentVariables(value);

    /// <summary>系统 PATH 对用户切换结果的影响。</summary>
    private enum SystemPathShadow
    {
        None,
        SyncRequired,
        Blocked
    }
}
