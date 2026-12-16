using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using MyEnv.Models;

namespace MyEnv.Core;

/// <summary>一次 MyEnv.exe 迁移的结果提示，用于应用启动时展示。</summary>
public sealed record AppRelocationNotice(bool Success, string Message);

/// <summary>
/// 把 MyEnv.exe 迁移到新的 MyEnvHome 所在目录。
///
/// Windows 不允许移动正在运行的 exe，所以这里采用“退出后执行”的方式：
/// 1. 在当前 exe 旁写入迁移计划；
/// 2. 启动一个隐藏的 PowerShell 辅助进程，等待当前应用退出；
/// 3. 辅助进程把 MyEnv.exe 移动到新位置、清理旧指针文件，然后启动新 exe；
/// 4. 下一次启动时读取结果文件，提示迁移成功或失败。
///
/// 只有单文件发布版才允许自动迁移，否则移动一个 exe 会丢失旁边的 dll 等文件。
/// </summary>
public static class AppRelocationService
{
    // 所有路径都通过环境变量传给 PowerShell，避免把可能包含中文的路径直接拼进脚本。
    private const string OldExecutableVariable = "MYENV_RELOCATE_OLD_EXE";
    private const string NewExecutableVariable = "MYENV_RELOCATE_NEW_EXE";
    private const string OldPointerVariable = "MYENV_RELOCATE_POINTER";
    private const string OldHomeVariable = "MYENV_RELOCATE_OLD_HOME";
    private const string PlanVariable = "MYENV_RELOCATE_PLAN";
    private const string ResultVariable = "MYENV_RELOCATE_RESULT";
    private const string ScriptVariable = "MYENV_RELOCATE_SCRIPT";
    private const string ParentProcessVariable = "MYENV_RELOCATE_PARENT_PID";

    // PowerShell 只负责等待、移动和重启；具体提示文案由 C# 端生成。
    private const string HelperScript = """
        $ErrorActionPreference = 'SilentlyContinue'

        $parentId = 0
        [void][int]::TryParse($env:MYENV_RELOCATE_PARENT_PID, [ref]$parentId)
        if ($parentId -gt 0) {
            # 安装可能持续很久，不能给等待设置固定上限；只要应用还在运行就一直等。
            # 取消迁移时 CancelPendingRelocation 会结束本进程，并删除计划文件。
            while ($true) {
                $process = Get-Process -Id $parentId -ErrorAction SilentlyContinue
                if ($null -eq $process) { break }
                if (-not (Test-Path -LiteralPath $env:MYENV_RELOCATE_PLAN)) { exit }
                Start-Sleep -Seconds 1
            }
        }

        # 进程退出后文件句柄可能还会保留一小段时间，给系统一点释放时间。
        Start-Sleep -Milliseconds 500

        $moved = $false
        $lastError = ''
        for ($attempt = 0; $attempt -lt 30; $attempt++) {
            try {
                $targetDirectory = Split-Path -Parent $env:MYENV_RELOCATE_NEW_EXE
                if (-not (Test-Path -LiteralPath $targetDirectory)) {
                    New-Item -ItemType Directory -Path $targetDirectory -Force | Out-Null
                }

                # 不用 -Force：目标位置如果后来出现了同名文件，宁可失败也不能覆盖。
                Move-Item -LiteralPath $env:MYENV_RELOCATE_OLD_EXE -Destination $env:MYENV_RELOCATE_NEW_EXE -ErrorAction Stop
                $moved = $true
                break
            }
            catch {
                $lastError = $_.Exception.Message
                Start-Sleep -Milliseconds 500
            }
        }

        if ($moved) {
            # exe 已经和新 MyEnvHome 同目录，不再需要指针文件。
            Remove-Item -LiteralPath $env:MYENV_RELOCATE_POINTER -Force -ErrorAction SilentlyContinue
            if ($env:MYENV_RELOCATE_OLD_HOME -and (Test-Path -LiteralPath $env:MYENV_RELOCATE_OLD_HOME)) {
                # 不带 -Recurse：只删除空目录，避免误删用户后来放进旧位置的文件。
                Remove-Item -LiteralPath $env:MYENV_RELOCATE_OLD_HOME -Force -ErrorAction SilentlyContinue
            }
            Remove-Item -LiteralPath $env:MYENV_RELOCATE_PLAN -Force -ErrorAction SilentlyContinue

            $started = $false
            $startError = ''
            for ($attempt = 0; $attempt -lt 10; $attempt++) {
                try {
                    Start-Process -FilePath $env:MYENV_RELOCATE_NEW_EXE -WorkingDirectory (Split-Path -Parent $env:MYENV_RELOCATE_NEW_EXE) -ErrorAction Stop
                    $started = $true
                    break
                }
                catch {
                    $startError = $_.Exception.Message
                    Start-Sleep -Milliseconds 500
                }
            }

            if ($started) {
                Set-Content -LiteralPath $env:MYENV_RELOCATE_RESULT -Value ("SUCCESS|" + $env:MYENV_RELOCATE_NEW_EXE) -Encoding UTF8
            }
            else {
                # exe 已经移动成功，但自动启动失败；提示用户手动打开新位置。
                Set-Content -LiteralPath $env:MYENV_RELOCATE_RESULT -Value ("MOVED_START_FAILED|" + $env:MYENV_RELOCATE_NEW_EXE + "|" + $startError) -Encoding UTF8
            }
        }
        else {
            Set-Content -LiteralPath $env:MYENV_RELOCATE_RESULT -Value ("FAILED|" + $lastError) -Encoding UTF8
            Remove-Item -LiteralPath $env:MYENV_RELOCATE_PLAN -Force -ErrorAction SilentlyContinue
            Start-Process -FilePath $env:MYENV_RELOCATE_OLD_EXE -WorkingDirectory (Split-Path -Parent $env:MYENV_RELOCATE_OLD_EXE)
        }

        Remove-Item -LiteralPath $env:MYENV_RELOCATE_SCRIPT -Force -ErrorAction SilentlyContinue
        """;

    /// <summary>
    /// 当前是否是单文件发布版。开发环境（exe 旁边有 MyEnv.dll）移动 exe 会让程序无法启动，
    /// 因此禁用自动迁移，只允许迁移数据目录。
    ///
    /// 注意：不能通过 Assembly.Location 判断。build.bat 使用了
    /// IncludeAllContentForSelfExtract=true，单文件版会先把 dll 解压到临时目录再加载，
    /// 此时 Assembly.Location 指向临时目录而不是 exe 旁边，会误判成“不是单文件”。
    /// 唯一可靠的依据是 exe 同级是否存在 MyEnv.dll：多文件运行时它必然在，
    /// 单文件运行时它必然不在。
    /// </summary>
    public static bool IsSelfRelocationSupported
    {
        get
        {
            if (!File.Exists(AppPaths.ExecutablePath))
            {
                return false;
            }

            return !File.Exists(
                Path.Combine(
                    AppPaths.AppDirectory,
                    AppConstants.ApplicationAssemblyFileName));
        }
    }

    public static string PlanFilePath =>
        Path.Combine(AppPaths.AppDirectory, AppConstants.RelocationPlanFileName);

    /// <summary>
    /// 是否还有等待执行的 exe 迁移计划。安装完成后的自动重启会先检查它，
    /// 避免用户中途改了数据根目录、计划已取消却仍然重启。
    /// </summary>
    public static bool HasPendingRelocation => File.Exists(PlanFilePath);

    public static string ResultFilePath =>
        Path.Combine(Path.GetTempPath(), AppConstants.RelocationResultFileName);

    public static string GetTargetExecutablePath(string newDataRoot) =>
        AppPaths.GetExecutablePathForDataRoot(newDataRoot);

    /// <summary>
    /// 读取待执行迁移的“来源说明”（例如“MySQL 8.4.13”）。
    /// 下载页用它告诉用户是哪个版本勾选了同步迁移、为什么 exe 还没移动。
    /// 没有待执行计划，或计划不是安装流程登记的（例如设置页迁移）时返回 null。
    /// </summary>
    public static string? GetPendingRelocationSource()
    {
        var source = TryReadPlan(PlanFilePath)?.SourceDescription;
        return string.IsNullOrWhiteSpace(source) ? null : source.Trim();
    }

    /// <summary>
    /// 迁移前检查目标 exe 位置。只做检查，不移动任何文件。
    /// 返回成功并不代表一定需要移动：如果 exe 已经在目标目录，调用方会跳过迁移。
    /// </summary>
    public static OperationResult ValidateTarget(string newDataRoot)
    {
        string targetExecutable;
        try
        {
            targetExecutable = GetTargetExecutablePath(newDataRoot);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"无法计算新的 exe 位置：{ex.Message}");
        }

        if (AppPaths.PathsEqual(targetExecutable, AppPaths.ExecutablePath))
        {
            return OperationResult.Ok("MyEnv.exe 已与新的 MyEnvHome 位于同一目录，无需移动。");
        }

        if (!IsSelfRelocationSupported)
        {
            return OperationResult.Fail(
                "当前不是单文件发布版，无法自动迁移 MyEnv.exe（移动 exe 会丢失旁边的程序文件）。"
                + "请只迁移数据目录，或手动移动整个程序目录。");
        }

        if (File.Exists(targetExecutable))
        {
            return OperationResult.Fail(
                $"目标位置已经存在 MyEnv.exe，无法覆盖：{targetExecutable}。"
                + "请先移走该文件或选择其他存放位置。");
        }

        try
        {
            var oldDirectory = Path.GetDirectoryName(AppPaths.ExecutablePath);
            if (string.IsNullOrWhiteSpace(oldDirectory))
            {
                return OperationResult.Fail("无法确定当前 exe 所在目录。");
            }

            var targetAccess = AccessGuard.CheckDirectoryWritable(Path.GetDirectoryName(targetExecutable)!);
            if (!targetAccess.IsAllowed)
            {
                return OperationResult.Fail(targetAccess.RequiresElevation
                    ? $"目标位置需要管理员权限才能写入：{targetAccess.Detail}"
                    : $"目标位置不可写：{targetAccess.Detail}");
            }

            // 移动 exe 需要删除旧文件，因此旧目录也必须可写。
            var oldAccess = AccessGuard.CheckDirectoryWritable(oldDirectory);
            if (!oldAccess.IsAllowed)
            {
                return OperationResult.Fail(oldAccess.RequiresElevation
                    ? $"当前程序目录需要管理员权限才能写入，无法移动 exe：{oldAccess.Detail}"
                    : $"当前程序目录不可写，无法移动 exe：{oldAccess.Detail}");
            }

            if ((File.GetAttributes(AppPaths.ExecutablePath) & FileAttributes.ReadOnly) != 0)
            {
                return OperationResult.Fail("当前 MyEnv.exe 是只读文件，无法自动迁移，请先取消只读属性。");
            }

            return OperationResult.Ok($"MyEnv.exe 将迁移到：{targetExecutable}");
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"检查 exe 目标位置失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 安排“应用退出后迁移 exe”。成功后辅助进程会一直等待当前进程结束。
    /// sourceDescription 会写进计划文件，供下载页显示是哪个安装任务触发了迁移。
    /// </summary>
    public static async Task<OperationResult> ScheduleAsync(
        string newDataRoot,
        string? sourceDescription = null)
    {
        string targetExecutable;
        try
        {
            targetExecutable = GetTargetExecutablePath(newDataRoot);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"无法计算新的 exe 位置：{ex.Message}");
        }

        if (AppPaths.PathsEqual(targetExecutable, AppPaths.ExecutablePath))
        {
            return OperationResult.Ok("MyEnv.exe 已与新的 MyEnvHome 位于同一目录，无需移动。");
        }

        var validation = ValidateTarget(newDataRoot);
        if (!validation.Success)
        {
            return validation;
        }

        // 上一次未完成的计划如果还在，先取消，避免两个辅助进程同时移动同一个 exe。
        var cancelResult = await CancelPendingRelocationAsync();
        if (!cancelResult.Success)
        {
            return cancelResult;
        }

        var plan = new RelocationPlan
        {
            OldExecutablePath = AppPaths.ExecutablePath,
            NewExecutablePath = targetExecutable,
            OldPointerPath = AppPaths.DataRootPointerFilePath,
            OldHomeDirectory = AppPaths.DefaultHomeDirectory,
            SourceDescription = sourceDescription?.Trim() ?? string.Empty,
            CreatedAt = DateTimeOffset.Now
        };

        var planPath = PlanFilePath;
        try
        {
            JsonFile.Save(planPath, plan);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"写入 exe 迁移计划失败：{ex.Message}");
        }

        // 清掉上次遗留的结果提示，只展示本次迁移的结果。
        FileSystemHelper.TryDeleteFile(ResultFilePath);

        var startResult = StartHelper(planPath, plan);
        if (!startResult.Success)
        {
            FileSystemHelper.TryDeleteFile(planPath);
            return OperationResult.Fail(startResult.Message);
        }

        plan.HelperProcessId = startResult.ProcessId;
        try
        {
            JsonFile.Save(planPath, plan);
        }
        catch
        {
            // 辅助进程已经开始运行；即使 PID 没写进计划，也不影响正常退出迁移。
        }

        return OperationResult.Ok(
            $"MyEnv.exe 将在应用退出后迁移到：{targetExecutable}");
    }

    /// <summary>
    /// 应用启动时检查上一次是否还有未完成的 exe 迁移。
    /// 返回 true 表示已经启动辅助进程（或辅助进程仍在运行），当前进程应立刻退出。
    /// </summary>
    public static bool TryCompletePendingRelocation(out string? error)
    {
        error = null;

        var planPath = PlanFilePath;
        var plan = TryReadPlan(planPath);
        if (plan is null)
        {
            return false;
        }

        // 计划不是当前 exe 留下的（例如用户已经把 exe 搬到新位置），删除陈旧计划即可。
        if (!AppPaths.PathsEqual(plan.OldExecutablePath, AppPaths.ExecutablePath))
        {
            FileSystemHelper.TryDeleteFile(planPath);
            return false;
        }

        if (IsHelperProcessAlive(plan.HelperProcessId))
        {
            return true;
        }

        var startResult = StartHelper(planPath, plan);
        if (startResult.Success)
        {
            plan.HelperProcessId = startResult.ProcessId;
            try
            {
                JsonFile.Save(planPath, plan);
            }
            catch
            {
                // 计划写入失败不影响已启动的辅助进程。
            }

            return true;
        }

        // 辅助进程无法启动时删除计划，让应用正常打开，并把原因显示给用户。
        FileSystemHelper.TryDeleteFile(planPath);
        error = startResult.Message;
        return false;
    }

    /// <summary>读取并删除启动提示。没有提示时返回 null。</summary>
    public static AppRelocationNotice? TryConsumeResult()
    {
        var path = ResultFilePath;
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var content = File.ReadAllText(path).Trim();
            FileSystemHelper.TryDeleteFile(path);

            if (content.StartsWith("SUCCESS|", StringComparison.OrdinalIgnoreCase))
            {
                var target = content["SUCCESS|".Length..].Trim();
                return new AppRelocationNotice(
                    true,
                    string.IsNullOrWhiteSpace(target)
                        ? "MyEnv.exe 已迁移到新位置，应用已自动重启。"
                        : $"MyEnv.exe 已迁移到新位置并自动重启：{target}");
            }

            if (content.StartsWith("MOVED_START_FAILED|", StringComparison.OrdinalIgnoreCase))
            {
                var parts = content.Split('|', 3);
                var target = parts.Length > 1 ? parts[1].Trim() : string.Empty;
                var reason = parts.Length > 2 ? parts[2].Trim() : string.Empty;
                return new AppRelocationNotice(
                    false,
                    $"MyEnv.exe 已移动到新位置，但自动启动失败，请手动运行：{target}"
                    + (string.IsNullOrWhiteSpace(reason) ? string.Empty : Environment.NewLine + reason));
            }

            if (content.StartsWith("FAILED|", StringComparison.OrdinalIgnoreCase))
            {
                var reason = content["FAILED|".Length..].Trim();
                return new AppRelocationNotice(
                    false,
                    "自动迁移 MyEnv.exe 失败，程序仍从原位置启动。"
                    + (string.IsNullOrWhiteSpace(reason) ? string.Empty : Environment.NewLine + reason));
            }
        }
        catch
        {
            FileSystemHelper.TryDeleteFile(path);
        }

        return null;
    }

    /// <summary>
    /// 取消尚未执行的 exe 迁移。用户再次修改数据根目录时必须调用，
    /// 否则旧计划会在退出后把 exe 搬到已经不再使用的位置。
    /// 结束辅助进程并等待其退出可能耗时数秒，异步执行避免阻塞界面。
    /// </summary>
    public static async Task<OperationResult> CancelPendingRelocationAsync()
    {
        var planPath = PlanFilePath;
        var plan = TryReadPlan(planPath);
        if (plan is null)
        {
            FileSystemHelper.TryDeleteFile(planPath);
            FileSystemHelper.TryDeleteFile(ResultFilePath);
            return OperationResult.Ok();
        }

        if (IsHelperProcessAlive(plan.HelperProcessId))
        {
            try
            {
                using var process = Process.GetProcessById(plan.HelperProcessId);
                process.Kill(entireProcessTree: true);

                // 等待旧辅助进程完全退出，避免它仍在监听当前进程退出。
                // 超时也继续往下走：进程已被结束，删除计划后旧辅助进程不会再移动 exe。
                using var timeout = new CancellationTokenSource(AppConstants.ProcessStopWaitMilliseconds);
                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    AppLog.Warn("等待 exe 迁移辅助进程退出超时，继续清理迁移计划。");
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn($"取消 exe 迁移辅助进程失败：{ex.Message}");
                return OperationResult.Fail(
                    "无法取消已经安排的 MyEnv.exe 迁移，请先退出应用后重新操作。");
            }
        }

        FileSystemHelper.TryDeleteFile(planPath);
        FileSystemHelper.TryDeleteFile(ResultFilePath);
        return OperationResult.Ok();
    }

    private static HelperStartResult StartHelper(string planPath, RelocationPlan plan)
    {
        string scriptPath;
        try
        {
            scriptPath = Path.Combine(
                Path.GetTempPath(),
                $"MyEnv-relocate-{Guid.NewGuid():N}.ps1");
            // PowerShell 5.1 只有在检测到 BOM 时才按 UTF-8 读取脚本。
            File.WriteAllText(
                scriptPath,
                HelperScript,
                new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
        catch (Exception ex)
        {
            return new HelperStartResult(false, 0, $"创建 exe 迁移辅助脚本失败：{ex.Message}");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = ResolvePowerShellPath(),
            WorkingDirectory = Path.GetTempPath(),
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        };

        foreach (var argument in new[]
                 {
                     "-NoProfile",
                     "-ExecutionPolicy", "Bypass",
                     "-WindowStyle", "Hidden",
                     "-File", scriptPath
                 })
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment[OldExecutableVariable] = plan.OldExecutablePath;
        startInfo.Environment[NewExecutableVariable] = plan.NewExecutablePath;
        startInfo.Environment[OldPointerVariable] = plan.OldPointerPath;
        startInfo.Environment[OldHomeVariable] = plan.OldHomeDirectory;
        startInfo.Environment[PlanVariable] = planPath;
        startInfo.Environment[ResultVariable] = ResultFilePath;
        startInfo.Environment[ScriptVariable] = scriptPath;
        startInfo.Environment[ParentProcessVariable] =
            Environment.ProcessId.ToString(CultureInfo.InvariantCulture);

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                FileSystemHelper.TryDeleteFile(scriptPath);
                return new HelperStartResult(false, 0, "无法启动 exe 迁移辅助进程。");
            }

            return new HelperStartResult(true, process.Id, string.Empty);
        }
        catch (Exception ex)
        {
            FileSystemHelper.TryDeleteFile(scriptPath);
            return new HelperStartResult(false, 0, $"启动 exe 迁移辅助进程失败：{ex.Message}");
        }
    }

    private static bool IsHelperProcessAlive(int processId)
    {
        if (processId <= 0)
        {
            return false;
        }

        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited &&
                   string.Equals(process.ProcessName, "powershell", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static RelocationPlan? TryReadPlan(string planPath)
    {
        try
        {
            if (!File.Exists(planPath))
            {
                return null;
            }

            var json = File.ReadAllText(planPath);
            return string.IsNullOrWhiteSpace(json)
                ? null
                : JsonSerializer.Deserialize<RelocationPlan>(json, JsonFile.Options);
        }
        catch
        {
            return null;
        }
    }

    private static string ResolvePowerShellPath()
    {
        var systemDirectory = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var windowsPowerShell = Path.Combine(
            systemDirectory,
            "WindowsPowerShell",
            "v1.0",
            "powershell.exe");
        return File.Exists(windowsPowerShell) ? windowsPowerShell : "powershell.exe";
    }

    private sealed record HelperStartResult(bool Success, int ProcessId, string Message);

    /// <summary>写入到旧 exe 旁边的迁移计划。</summary>
    private sealed class RelocationPlan
    {
        public string OldExecutablePath { get; set; } = string.Empty;

        public string NewExecutablePath { get; set; } = string.Empty;

        public string OldPointerPath { get; set; } = string.Empty;

        public string OldHomeDirectory { get; set; } = string.Empty;

        /// <summary>触发迁移的安装任务，例如“MySQL 8.4.13”；设置页发起的迁移为空。</summary>
        public string SourceDescription { get; set; } = string.Empty;

        public int HelperProcessId { get; set; }

        public DateTimeOffset CreatedAt { get; set; }
    }
}
