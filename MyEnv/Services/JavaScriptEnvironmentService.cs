using System.Diagnostics;
using Microsoft.Win32;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>Node.js 环境检测结果，用于语言页的“系统环境”卡片。</summary>
public sealed record JavaScriptEnvironmentInfo(
    string? PathNodeExecutable,
    string? NodeVersion,
    string? NpmVersion);

/// <summary>
/// Node.js 环境变量管理。
/// Node.js 没有类似 JAVA_HOME 的必需变量，安装目录本身就是命令目录（node.exe 在根目录），
/// 因此切换版本时只需要维护当前用户 PATH 中由本程序写入的那一项。
/// 系统级 PATH 在 Windows 中始终排在用户 PATH 前面，如果那里存在其他 node.exe，
/// 用户级设置无法覆盖；切换前由界面提示用户手动删除，删除后才会真正切换。
/// </summary>
public sealed class JavaScriptEnvironmentService
{
    private readonly AppRepository _repository;

    public JavaScriptEnvironmentService(AppRepository repository)
    {
        _repository = repository;
    }

    /// <summary>判断某个已安装版本是否就是当前生效的 Node.js 环境。</summary>
    public bool IsActive(InstalledLanguage language) =>
        string.Equals(language.LanguageId, ComponentCatalog.JavaScriptId, StringComparison.OrdinalIgnoreCase)
        && AppPaths.PathsEqual(_repository.RuntimeState.ActiveJavaScriptPath, language.InstallPath);

    /// <summary>
    /// 把指定版本设为当前 Node.js 环境：清理本程序管理过的旧 PATH 项，
    /// 把新版本的安装根目录放到用户 PATH 最前面。
    /// 系统 PATH 抢占时直接失败并列出条目，由界面先引导用户手动清理。
    /// </summary>
    public Task<OperationResult> ActivateAsync(
        InstalledLanguage language,
        CancellationToken cancellationToken = default)
    {
        var nodeExecutable = Path.Combine(
            language.InstallPath,
            AppConstants.JavaScriptExecutableFileName);
        if (!File.Exists(nodeExecutable))
        {
            return Task.FromResult(OperationResult.Fail(
                $"找不到 {AppConstants.JavaScriptExecutableFileName}，该版本可能没有安装完整：{language.InstallPath}"));
        }

        try
        {
            // 系统 PATH 会抢在用户 PATH 前面；存在冲突时必须先让用户手动清理。
            var conflicts = FindSystemPathConflicts(language);
            if (conflicts.Count > 0)
            {
                return Task.FromResult(
                    OperationResult.Fail(BuildSystemPathConflictMessage(conflicts)));
            }

            var applyResult = ApplyUserEnvironment(language);
            if (!applyResult.Success)
            {
                return Task.FromResult(applyResult);
            }

            SystemEnvironment.BroadcastChange();

            string? warning = null;
            var effectiveNode = FindFirstEffectiveNodeExecutable();
            if (effectiveNode is not null && !AppPaths.PathsEqual(effectiveNode, nodeExecutable))
            {
                warning = $"PATH 中最先找到的仍是 {effectiveNode}，它不是刚切换的版本。";
            }

            var message = $"已将 PATH 中的 Node.js 切换为 {language.Version}，npm 会随 Node.js 一起生效。"
                          + "已打开的终端、IDE 需要重新打开后才会读取到新环境。";

            return Task.FromResult(warning is null
                ? OperationResult.Ok(message)
                : OperationResult.Warning($"{message} {warning}"));
        }
        catch (Exception ex)
        {
            AppLog.Error($"切换 Node.js 环境失败：{language.InstallPath}", ex);
            return Task.FromResult(OperationResult.Fail($"切换 Node.js 环境失败：{ex.Message}"));
        }
    }

    /// <summary>
    /// 找出系统 PATH 中会抢占该版本的其他 node.exe 目录。
    /// 界面在切换前调用它列出条目，由用户手动从系统 PATH 中删除。
    /// </summary>
    public IReadOnlyList<SystemPathConflict> FindSystemPathConflicts(InstalledLanguage language) =>
        SystemPathConflictScanner.FindInMachinePath(
            AppConstants.JavaScriptExecutableFileName,
            Path.Combine(language.InstallPath, AppConstants.JavaScriptExecutableFileName));

    /// <summary>绕过界面预检直接调用切换时的兜底错误提示。</summary>
    private static string BuildSystemPathConflictMessage(IReadOnlyList<SystemPathConflict> conflicts) =>
        "系统 PATH 中存在会抢占的 Node.js 路径，用户级设置无法覆盖它们："
        + string.Join("；", conflicts.Select(conflict => conflict.Entry))
        + "。请先在系统环境变量中删除这些条目后再切换。";

    /// <summary>卸载 Node.js 版本前清理它留下的用户 PATH 项。</summary>
    public Task<string?> RemoveFromEnvironmentAsync(
        InstalledLanguage language,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var isActive = IsActive(language);
            var currentPath = SystemEnvironment.ReadUserValue(SystemEnvironment.PathVariableName)
                              ?? string.Empty;
            var entries = SplitPath(currentPath);
            var versionPath = NormalizeEntry(language.InstallPath);

            var keptEntries = entries
                .Where(entry =>
                {
                    var normalized = NormalizeEntry(entry);
                    if (normalized.Length == 0)
                    {
                        return false;
                    }

                    // 当前生效版本：把本程序管理过的所有 Node.js 路径都清掉。
                    if (isActive && IsManagedJavaScriptEntry(entry))
                    {
                        return false;
                    }

                    // 非生效版本：只移除指向这个版本目录的条目。
                    return !string.Equals(normalized, versionPath, StringComparison.OrdinalIgnoreCase);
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

            if (isActive)
            {
                _repository.RuntimeState.ActiveJavaScriptVersion = null;
                _repository.RuntimeState.ActiveJavaScriptPath = null;
                _repository.RuntimeState.LastJavaScriptPathInUserPath = null;
                _repository.SaveRuntimeState();
            }

            SystemEnvironment.BroadcastChange();
            return Task.FromResult<string?>(null);
        }
        catch (Exception ex)
        {
            AppLog.Error($"清理 Node.js 环境变量失败：{language.InstallPath}", ex);
            return Task.FromResult<string?>($"清理 Node.js 环境变量失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 读取当前 PATH 中实际生效的 node.exe，并查询 node / npm 版本。
    /// 查找顺序与 Windows 一致：系统 PATH 在前，用户 PATH 在后。
    /// </summary>
    public async Task<JavaScriptEnvironmentInfo> DetectEnvironmentAsync(
        CancellationToken cancellationToken = default)
    {
        var nodeExecutable = FindFirstEffectiveNodeExecutable();
        var nodeVersion = await QueryNodeVersionAsync(nodeExecutable, cancellationToken).ConfigureAwait(false);
        var npmVersion = await QueryNpmVersionAsync(nodeExecutable, cancellationToken).ConfigureAwait(false);
        return new JavaScriptEnvironmentInfo(nodeExecutable, nodeVersion, npmVersion);
    }

    /// <summary>执行 node --version，返回例如 “v26.13.1”；失败时返回 null。</summary>
    public static async Task<string?> QueryNodeVersionAsync(
        string? nodeExecutable,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(nodeExecutable))
        {
            return null;
        }

        var output = await RunNodeCommandAsync(
            nodeExecutable,
            ["--version"],
            cancellationToken).ConfigureAwait(false);
        return output?.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()?.Trim();
    }

    /// <summary>
    /// 通过指定 node.exe 运行它自带的 npm-cli.js，返回 npm 版本。
    /// 同一个安装目录中的 node 与 npm 是配套的，用 node 直接执行脚本可以避开 npm.cmd 的窗口闪烁。
    /// </summary>
    public static async Task<string?> QueryNpmVersionAsync(
        string? nodeExecutable,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(nodeExecutable))
        {
            return null;
        }

        var npmCli = GetNpmCliPath(nodeExecutable);
        if (npmCli is null || !File.Exists(npmCli))
        {
            return null;
        }

        var output = await RunNodeCommandAsync(
            nodeExecutable,
            [npmCli, "--version"],
            cancellationToken).ConfigureAwait(false);
        return output?.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault()?.Trim();
    }

    /// <summary>根据 node.exe 的位置推导同一安装目录中的 npm-cli.js，找不到时返回 null。</summary>
    public static string? GetNpmCliPath(string nodeExecutable)
    {
        var nodeDirectory = Path.GetDirectoryName(nodeExecutable);
        return string.IsNullOrWhiteSpace(nodeDirectory)
            ? null
            : Path.Combine(
                nodeDirectory,
                AppConstants.JavaScriptNodeModulesFolderName,
                AppConstants.JavaScriptNpmFolderName,
                AppConstants.JavaScriptNpmBinFolderName,
                AppConstants.JavaScriptNpmCliFileName);
    }

    /// <summary>写入用户 PATH，并记录切换状态。</summary>
    private OperationResult ApplyUserEnvironment(InstalledLanguage language)
    {
        var installPath = NormalizeEntry(language.InstallPath);
        var currentPath = SystemEnvironment.ReadUserValue(SystemEnvironment.PathVariableName) ?? string.Empty;
        var entries = SplitPath(currentPath)
            .Where(entry => !IsManagedJavaScriptEntry(entry))
            .ToList();

        // node.exe 就在安装根目录，因此放入整个安装目录，而不是 bin 子目录。
        entries.Insert(0, installPath);
        var newPathValue = string.Join(';', entries);

        if (newPathValue.Length > AppConstants.MaxUserPathLength)
        {
            return OperationResult.Fail(
                $"用户 PATH 已经太长（{newPathValue.Length} 个字符），无法安全加入 Node.js 路径。请先在系统中精简 PATH。");
        }

        SystemEnvironment.WriteUserValue(
            SystemEnvironment.PathVariableName,
            newPathValue,
            RegistryValueKind.ExpandString);

        _repository.RuntimeState.ActiveJavaScriptVersion = language.Version;
        _repository.RuntimeState.ActiveJavaScriptPath = language.InstallPath;
        _repository.RuntimeState.LastJavaScriptPathInUserPath = installPath;
        _repository.SaveRuntimeState();

        return OperationResult.Ok();
    }

    private bool IsManagedJavaScriptEntry(string entry)
    {
        var normalized = NormalizeEntry(entry);
        if (normalized.Length == 0)
        {
            return false;
        }

        // 上次由本程序写入的路径。
        var trackedPath = NormalizeEntry(
            _repository.RuntimeState.LastJavaScriptPathInUserPath ?? string.Empty);
        if (trackedPath.Length > 0 &&
            string.Equals(normalized, trackedPath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // 位于本程序管理的 Node.js 安装目录下（用于清理历史残留）。
        var managedRoot = Path.Combine(
                _repository.LanguagesInstallRoot,
                ComponentCatalog.JavaScriptId)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        return normalized.StartsWith(
            managedRoot + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>按 Windows 的实际顺序（系统 PATH 在前、用户 PATH 在后）查找第一个 node.exe。</summary>
    private static string? FindFirstEffectiveNodeExecutable()
    {
        var machineNode = FindFirstNodeInMachinePath();
        if (machineNode is not null)
        {
            return machineNode;
        }

        var userPath = SystemEnvironment.ReadUserValue(SystemEnvironment.PathVariableName) ?? string.Empty;
        return FindFirstNodeInPath(userPath);
    }

    private static string? FindFirstNodeInMachinePath()
    {
        var machinePath = SystemEnvironment.ReadMachineValue(SystemEnvironment.PathVariableName) ?? string.Empty;
        return FindFirstNodeInPath(machinePath);
    }

    private static string? FindFirstNodeInPath(string pathValue)
    {
        foreach (var entry in SplitPath(pathValue))
        {
            var directory = Environment.ExpandEnvironmentVariables(entry.Trim().Trim('"')).Trim();
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            try
            {
                var candidate = Path.Combine(directory, AppConstants.JavaScriptExecutableFileName);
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

    /// <summary>运行 node 命令并合并标准输出 / 标准错误；超时或失败时返回 null。</summary>
    private static async Task<string?> RunNodeCommandAsync(
        string nodeExecutable,
        IReadOnlyList<string> arguments,
        CancellationToken cancellationToken)
    {
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = nodeExecutable,
                WorkingDirectory = Path.GetDirectoryName(nodeExecutable) ?? string.Empty,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = new Process { StartInfo = startInfo };
            if (!process.Start())
            {
                return null;
            }

            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(
                TimeSpan.FromMilliseconds(AppConstants.JavaScriptVersionQueryTimeoutMilliseconds));

            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryKill(process);
                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                return null;
            }

            var text = string.Join(
                Environment.NewLine,
                new[] { await outputTask, await errorTask }
                    .Where(value => !string.IsNullOrWhiteSpace(value)));
            return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"执行 Node.js 版本命令失败：{nodeExecutable}，{ex.Message}");
            return null;
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"结束 Node.js 版本检测进程失败：{ex.Message}");
        }
    }

    private static string NormalizeEntry(string path) =>
        path.Trim().Trim('"').TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static List<string> SplitPath(string value) =>
        value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
}