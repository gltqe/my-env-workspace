using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services.ConfigEditing;

namespace MyEnv.Services;

/// <summary>
/// Nginx 的安装、运行与配置管理。
/// 所有进程匹配都限定在当前版本的安装目录内，保证多版本可以同时运行、互不影响。
/// </summary>
public sealed class NginxService : IConfigService
{
    private static readonly Regex ListenDirectiveRegex = new(
        @"(?m)^(?<prefix>\s*listen\s+)(?<address>\[[^\]]+\]:|\d{1,3}(?:\.\d{1,3}){3}:)?(?<port>\d+)(?<suffix>[^;]*);",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex FirstPortRegex = new(
        @"(?m)^\s*listen\s+(?:\[[^\]]+\]:|\d{1,3}(?:\.\d{1,3}){3}:)?(?<port>\d+)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly AppRepository _repository;
    private readonly PortService _portService;

    public NginxService(AppRepository repository, PortService portService)
    {
        _repository = repository;
        _portService = portService;
    }

    public bool SupportsMultipleConfigFiles => true;

    public string SaveAndReloadButtonText => "保存并重载";

    /// <summary>
    /// 当前实例使用的主程序文件名。旧数据没有这个字段（或手动改成空值）时回退到 nginx.exe。
    /// </summary>
    public string GetExecutableFileName(InstalledService service)
    {
        var fileName = string.IsNullOrWhiteSpace(service.ExecutableFileName)
            ? AppConstants.NginxExecutableFileName
            : service.ExecutableFileName.Trim();

        // 只取文件名部分，避免元数据被手工改成带路径的值后拼出安装目录之外的路径。
        return Path.GetFileName(fileName);
    }

    public string GetExecutablePath(InstalledService service) =>
        Path.Combine(service.InstallPath, GetExecutableFileName(service));

    public string GetConfigPath(InstalledService service) =>
        Path.Combine(service.InstallPath, "conf", "nginx.conf");

    /// <summary>
    /// 校验用户输入的可执行文件名。缺少 .exe 时自动补全，返回 null 表示通过；
    /// normalizedFileName 是最终要写入磁盘的名称。
    /// </summary>
    public static string? ValidateExecutableFileName(
        string? requestedFileName,
        out string normalizedFileName)
    {
        normalizedFileName = (requestedFileName ?? string.Empty).Trim();

        if (normalizedFileName.Length == 0)
        {
            return "请输入可执行文件名。";
        }

        if (!normalizedFileName.EndsWith(
                AppConstants.ExecutableFileExtension,
                StringComparison.OrdinalIgnoreCase))
        {
            normalizedFileName += AppConstants.ExecutableFileExtension;
        }

        if (normalizedFileName.Length > AppConstants.ServiceExecutableNameMaxLength)
        {
            return $"文件名不能超过 {AppConstants.ServiceExecutableNameMaxLength} 个字符。";
        }

        if (normalizedFileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            normalizedFileName.Contains(Path.DirectorySeparatorChar) ||
            normalizedFileName.Contains(Path.AltDirectorySeparatorChar))
        {
            return "文件名不能包含路径分隔符或非法字符。";
        }

        var stem = Path.GetFileNameWithoutExtension(normalizedFileName);
        if (string.IsNullOrWhiteSpace(stem) || stem is "." or "..")
        {
            return "文件名不能为空，也不能只有扩展名。";
        }

        return null;
    }

    /// <summary>
    /// 重命名当前实例的主程序，让任务管理器里能直接区分多个 Nginx。
    /// Nginx 在 Windows 上创建 worker 时读取自身模块路径，停止 / 重载也依赖
    /// logs/nginx.pid 和命名事件，因此重命名主程序是安全的；改名后需要重新启动服务。
    /// </summary>
    public async Task<OperationResult> RenameExecutableAsync(
        InstalledService service,
        string requestedFileName)
    {
        if (await IsRunningAsync(service))
        {
            return OperationResult.Fail("请先停止服务，再修改可执行文件名。");
        }

        var validationError = ValidateExecutableFileName(requestedFileName, out var newFileName);
        if (validationError is not null)
        {
            return OperationResult.Fail(validationError);
        }

        var currentFileName = GetExecutableFileName(service);
        if (string.Equals(currentFileName, newFileName, StringComparison.OrdinalIgnoreCase))
        {
            return OperationResult.Ok("可执行文件名没有变化。");
        }

        var currentPath = Path.Combine(service.InstallPath, currentFileName);
        var targetPath = Path.Combine(service.InstallPath, newFileName);

        if (!File.Exists(currentPath))
        {
            return OperationResult.Fail(
                $"未找到 {currentFileName}，请检查安装目录：{service.InstallPath}");
        }

        if (File.Exists(targetPath))
        {
            return OperationResult.Fail($"安装目录中已经存在 {newFileName}，请换一个名称。");
        }

        try
        {
            File.Move(currentPath, targetPath);
        }
        catch (Exception ex)
        {
            AppLog.Error($"重命名 Nginx 可执行文件失败：{currentPath} -> {targetPath}", ex);
            return OperationResult.Fail($"重命名失败：{ex.Message}");
        }

        service.ExecutableFileName = newFileName;
        _repository.UpdateInstalledService(service);

        return OperationResult.Ok(
            $"可执行文件已重命名为 {newFileName}。启动服务后，任务管理器中的进程名称会随之改变。");
    }

    /// <summary>
    /// 旧版本为规避中文路径创建的目录联接位置。
    /// 现在 Nginx 直接从安装目录启动，这里仅用于卸载时清理历史遗留的联接。
    /// </summary>
    private static string GetRuntimeLinkPath(InstalledService service)
    {
        var normalizedInstallPath = Path.GetFullPath(service.InstallPath).ToUpperInvariant();
        var hash = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(normalizedInstallPath)))[..8]
            .ToLowerInvariant();

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            AppConstants.LocalDataFolderName,
            AppConstants.RuntimeLinksFolderName,
            $"nginx-{service.Version}-{hash}");
    }

    /// <summary>卸载时清理旧版本可能留下的运行时目录联接。</summary>
    public void CleanupRuntimeLink(InstalledService service)
    {
        FileSystemHelper.TryDeleteJunction(GetRuntimeLinkPath(service));
    }

    public IReadOnlyList<LogFileInfo> GetLogFiles(InstalledService service)
    {
        var logDirectory = Path.Combine(service.InstallPath, "logs");
        return
        [
            new LogFileInfo("错误日志 (error.log)", Path.Combine(logDirectory, "error.log")),
            new LogFileInfo("访问日志 (access.log)", Path.Combine(logDirectory, "access.log"))
        ];
    }

    public Task<bool> IsRunningAsync(InstalledService service) =>
        Task.Run(() =>
        {
            var processes = FindNginxProcesses(service);
            try
            {
                return processes.Count > 0;
            }
            finally
            {
                foreach (var process in processes)
                {
                    process.Dispose();
                }
            }
        });

    public async Task<OperationResult> StartAsync(InstalledService service)
    {
        var executablePath = GetExecutablePath(service);
        if (!File.Exists(executablePath))
        {
            return OperationResult.Fail(
                $"未找到 {GetExecutableFileName(service)}，请检查安装目录：{service.InstallPath}");
        }

        if (await IsRunningAsync(service))
        {
            return OperationResult.Ok("服务已经在运行。");
        }

        if (!_portService.IsPortAvailable(service.Port))
        {
            var owners = await _portService.GetPortOwnersAsync(service.Port);
            return OperationResult.Fail(
                $"端口 {service.Port} 已被占用，无法启动。{Environment.NewLine}{PortService.DescribeOwners(owners)}");
        }

        var testResult = await RunNginxCommandAsync(
            service,
            service.InstallPath,
            BuildArguments("-t"),
            AppConstants.ConfigTestTimeoutMilliseconds);

        if (testResult.ExitCode != 0)
        {
            var logHint = await GetErrorLogHintAsync(service);
            return OperationResult.Fail(
                "Nginx 配置校验失败，请先检查配置文件。" +
                Environment.NewLine + Environment.NewLine + TrimOutput(testResult.Output) + logHint);
        }

        try
        {
            var startInfo = CreateStartInfo(GetExecutablePath(service), service.InstallPath);
            foreach (var argument in BuildArguments())
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return OperationResult.Fail("无法启动 Nginx 进程。");
            }

            var deadline = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < deadline)
            {
                await Task.Delay(150);

                if (process.HasExited)
                {
                    var logHint = await GetErrorLogHintAsync(service);
                    return OperationResult.Fail(
                        $"Nginx 启动后立即退出（退出代码 {process.ExitCode}）。{logHint}");
                }

                if (await IsRunningAsync(service))
                {
                    // 稍等片刻再确认一次，排除进程刚启动就退出的情况。
                    await Task.Delay(500);
                    if (await IsRunningAsync(service))
                    {
                        return OperationResult.Ok($"Nginx 已启动，监听端口 {service.Port}。");
                    }
                }
            }

            var timeoutLog = await GetErrorLogHintAsync(service);
            return OperationResult.Fail(
                "启动超时，没有检测到 Nginx 进程。" + timeoutLog);
        }
        catch (Exception ex)
        {
            AppLog.Error($"启动 Nginx 失败：{service.InstallPath}", ex);
            return OperationResult.Fail($"启动 Nginx 失败：{ex.Message}");
        }
    }

    public async Task<OperationResult> StopAsync(InstalledService service)
    {
        if (!await IsRunningAsync(service))
        {
            return OperationResult.Ok("服务已经停止。");
        }

        if (File.Exists(GetExecutablePath(service)))
        {
            await RunNginxCommandAsync(
                service,
                service.InstallPath,
                BuildArguments("-s", "quit"),
                AppConstants.ConfigTestTimeoutMilliseconds);

            if (await WaitUntilStoppedAsync(service, AppConstants.ProcessStopWaitMilliseconds))
            {
                return OperationResult.Ok("服务已停止。");
            }

            await RunNginxCommandAsync(
                service,
                service.InstallPath,
                BuildArguments("-s", "stop"),
                AppConstants.ConfigTestTimeoutMilliseconds);

            if (await WaitUntilStoppedAsync(service, AppConstants.ProcessStopWaitMilliseconds))
            {
                return OperationResult.Ok("服务已停止。");
            }
        }

        // 信号方式失败时，最后只强杀当前安装目录下的 nginx 进程，不会波及其他版本。
        var remaining = FindNginxProcesses(service);
        try
        {
            foreach (var process in remaining)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception ex)
                {
                    AppLog.Warn($"强制结束 Nginx 进程失败：{ex.Message}");
                }
            }
        }
        finally
        {
            foreach (var process in remaining)
            {
                process.Dispose();
            }
        }

        if (await WaitUntilStoppedAsync(service, AppConstants.ProcessStopWaitMilliseconds))
        {
            return OperationResult.Ok("服务已强制停止。");
        }

        return OperationResult.Fail("未能停止服务，可能仍有 Nginx 进程占用文件。请稍后重试。");
    }

    public async Task<OperationResult> ChangePortAsync(InstalledService service, int newPort)
    {
        if (newPort is < 1 or > 65535)
        {
            return OperationResult.Fail("端口必须在 1 到 65535 之间。");
        }

        if (await IsRunningAsync(service))
        {
            return OperationResult.Fail("请先停止服务，再修改端口。");
        }

        if (newPort == service.Port)
        {
            return OperationResult.Ok("端口未发生变化。");
        }

        if (!_portService.IsPortAvailable(newPort))
        {
            var owners = await _portService.GetPortOwnersAsync(newPort);
            return OperationResult.Fail(
                $"端口 {newPort} 已被占用，请更换端口。{Environment.NewLine}{PortService.DescribeOwners(owners)}");
        }

        var configPath = GetConfigPath(service);
        string originalContent;
        try
        {
            originalContent = await File.ReadAllTextAsync(configPath);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"读取 Nginx 配置失败：{ex.Message}");
        }

        var matches = ListenDirectiveRegex.Matches(originalContent);
        if (matches.Count == 0)
        {
            return OperationResult.Fail("配置文件中没有找到可修改的 listen 端口。");
        }

        var updatedContent = ReplaceListenPort(originalContent, newPort);

        try
        {
            await WriteConfigAsync(configPath, updatedContent);
            var testResult = await RunNginxCommandAsync(
                service,
                service.InstallPath,
                BuildArguments("-t"),
                AppConstants.ConfigTestTimeoutMilliseconds);

            if (testResult.ExitCode != 0)
            {
                await WriteConfigAsync(configPath, originalContent);
                return OperationResult.Fail(
                    "新端口的配置未通过 Nginx 校验，已还原原配置。" +
                    Environment.NewLine + TrimOutput(testResult.Output));
            }

            service.Port = newPort;
            _repository.UpdateInstalledService(service);
            return OperationResult.Ok($"端口已修改为 {newPort}，启动服务后生效。");
        }
        catch (Exception ex)
        {
            AppLog.Error($"修改 Nginx 端口失败：{configPath}", ex);
            try
            {
                await WriteConfigAsync(configPath, originalContent);
            }
            catch
            {
                // 还原失败时保留原始异常，界面会展示详细原因。
            }

            return OperationResult.Fail($"修改端口失败：{ex.Message}");
        }
    }

    public async Task<string> ReadConfigAsync(InstalledService service)
    {
        var configPath = GetConfigPath(service);
        if (!File.Exists(configPath))
        {
            throw new FileNotFoundException("未找到 nginx.conf，请检查安装是否完整。", configPath);
        }

        return await File.ReadAllTextAsync(configPath);
    }

    public Task<OperationResult> SaveConfigAsync(InstalledService service, string content) =>
        SaveConfigFileAsync(service, GetConfigPath(service), content);

    /// <summary>
    /// 保存任意一个 Nginx 配置文件（主配置或 include 进来的子配置）。
    /// 写入后执行 nginx -t 做整份配置校验；失败时还原原文件，新建的文件则直接删除。
    /// </summary>
    public async Task<OperationResult> SaveConfigFileAsync(
        InstalledService service,
        string configPath,
        string content)
    {
        string normalizedPath;
        try
        {
            normalizedPath = Path.GetFullPath(configPath);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"配置文件路径无效：{ex.Message}");
        }

        string? originalContent = null;

        // WinUI 文本框会把换行规范成单个 \r。Nginx 的 # 注释只认 \n 作为行尾，
        // 直接写盘会让注释吞掉后面的 events/http 配置，因此统一转成 CRLF。
        content = NormalizeLineEndings(content);

        try
        {
            if (File.Exists(normalizedPath))
            {
                originalContent = await File.ReadAllTextAsync(normalizedPath);
            }

            await WriteConfigAsync(normalizedPath, content);
            var testResult = await RunNginxCommandAsync(
                service,
                service.InstallPath,
                BuildArguments("-t"),
                AppConstants.ConfigTestTimeoutMilliseconds);

            if (testResult.ExitCode != 0)
            {
                await TryRestoreConfigAsync(normalizedPath, originalContent);
                return OperationResult.Fail(
                    "配置未通过 Nginx 校验，修改未保存。" +
                    Environment.NewLine + TrimOutput(testResult.Output));
            }

            // 只有主配置里的 listen 才代表界面显示的端口。单独保存子配置时不改动端口元数据。
            var mainConfigPath = Path.GetFullPath(GetConfigPath(service));
            if (string.Equals(normalizedPath, mainConfigPath, StringComparison.OrdinalIgnoreCase) &&
                TryGetFirstListenPort(content, out var parsedPort) &&
                parsedPort != service.Port &&
                !await IsRunningAsync(service))
            {
                service.Port = parsedPort;
                _repository.UpdateInstalledService(service);
            }

            return OperationResult.Ok("配置已保存。");
        }
        catch (Exception ex)
        {
            AppLog.Error($"保存 Nginx 配置失败：{normalizedPath}", ex);
            await TryRestoreConfigAsync(normalizedPath, originalContent);
            return OperationResult.Fail($"保存配置失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 让正在运行的 Nginx 重新读取配置。服务未运行时不需要 reload：
    /// 下次启动会直接使用刚保存的配置。
    /// </summary>
    public async Task<OperationResult> ReloadAsync(InstalledService service)
    {
        if (!await IsRunningAsync(service))
        {
            return OperationResult.Ok("配置已保存。服务当前未运行，启动后会自动生效。");
        }

        var reloadResult = await RunNginxCommandAsync(
            service,
            service.InstallPath,
            BuildArguments("-s", "reload"),
            AppConstants.ConfigTestTimeoutMilliseconds);

        if (reloadResult.ExitCode != 0)
        {
            var logHint = await GetErrorLogHintAsync(service);
            return OperationResult.Fail(
                "配置已保存，但重载失败。" +
                Environment.NewLine + TrimOutput(reloadResult.Output) + logHint);
        }

        return OperationResult.Ok("配置已保存并重载，新配置已生效。");
    }

    /// <summary>校验失败或写入异常时恢复原文件；文件原本不存在时删除新建的文件。</summary>
    private async Task TryRestoreConfigAsync(string configPath, string? originalContent)
    {
        try
        {
            if (originalContent is not null)
            {
                await WriteConfigAsync(configPath, originalContent);
            }
            else if (File.Exists(configPath))
            {
                File.Delete(configPath);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error($"还原 Nginx 配置文件失败：{configPath}", ex);
        }
    }

    private static string NormalizeLineEndings(string content) =>
        content.Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Replace("\n", "\r\n");

    private async Task WriteConfigAsync(string configPath, string content)
    {
        var directory = Path.GetDirectoryName(configPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllTextAsync(configPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    /// <summary>
    /// 工作目录设为安装目录，Nginx 用工作目录作为前缀，相对路径和中文目录都能正常工作。
    /// 可执行文件路径由调用方传入，支持用户把主程序改成自定义名称。
    /// </summary>
    private static ProcessStartInfo CreateStartInfo(
        string executablePath,
        string workingDirectory)
    {
        return new ProcessStartInfo
        {
            FileName = executablePath,
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            CreateNoWindow = true
        };
    }

    /// <summary>
    /// 只传相对路径参数（-p . 与 conf/nginx.conf）。
    /// Nginx 的 -p 参数无法正确接收含中文的绝对路径，但以安装目录作为工作目录、
    /// 使用相对前缀时可以正常运行在中文路径下。
    /// </summary>
    private static List<string> BuildArguments(params string[] leadingArguments)
    {
        var arguments = new List<string>(leadingArguments);
        arguments.Add("-p");
        arguments.Add(".");
        arguments.Add("-c");
        arguments.Add("conf/nginx.conf");
        return arguments;
    }

    private async Task<(int ExitCode, string Output)> RunNginxCommandAsync(
        InstalledService service,
        string runtimePath,
        IReadOnlyList<string> arguments,
        int timeoutMilliseconds)
    {
        try
        {
            var startInfo = CreateStartInfo(GetExecutablePath(service), runtimePath);
            startInfo.RedirectStandardOutput = true;
            startInfo.RedirectStandardError = true;

            foreach (var argument in arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return (-1, $"无法启动 {GetExecutableFileName(service)}。");
            }

            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();

            using var timeout = new CancellationTokenSource(timeoutMilliseconds);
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

                return (-1, "执行 Nginx 命令超时。");
            }

            var output = (await outputTask + Environment.NewLine + await errorTask).Trim();
            return (process.ExitCode, output);
        }
        catch (Exception ex)
        {
            AppLog.Error("执行 Nginx 命令失败", ex);
            return (-1, ex.Message);
        }
    }

    private async Task<bool> WaitUntilStoppedAsync(InstalledService service, int timeoutMilliseconds)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        while (DateTime.UtcNow < deadline)
        {
            if (!await IsRunningAsync(service))
            {
                return true;
            }

            await Task.Delay(200);
        }

        return !await IsRunningAsync(service);
    }

    /// <summary>只匹配当前版本的 Nginx 进程，避免误杀其他版本的 nginx。</summary>
    private List<Process> FindNginxProcesses(InstalledService service)
    {
        var result = new List<Process>();

        // 按配置中的可执行文件名查找：重命名后 worker / master 都使用新名称，
        // 如果固定查 "nginx" 会完全找不到进程。
        var processName = Path.GetFileNameWithoutExtension(GetExecutableFileName(service));
        foreach (var process in Process.GetProcessesByName(processName))
        {
            try
            {
                if (process.HasExited)
                {
                    process.Dispose();
                    continue;
                }

                var executablePath = process.MainModule?.FileName;
                if (!string.IsNullOrWhiteSpace(executablePath) &&
                    FileSystemHelper.IsPathInside(executablePath, service.InstallPath))
                {
                    result.Add(process);
                }
                else
                {
                    process.Dispose();
                }
            }
            catch
            {
                process.Dispose();
            }
        }

        return result;
    }

    private async Task<string> GetErrorLogHintAsync(InstalledService service)
    {
        try
        {
            var logPath = Path.Combine(service.InstallPath, "logs", "error.log");
            var lines = await LogTailReader.ReadLastLinesAsync(logPath, 20);
            return string.IsNullOrWhiteSpace(lines)
                ? string.Empty
                : Environment.NewLine + Environment.NewLine + "最近错误日志：" + Environment.NewLine + lines;
        }
        catch
        {
            return string.Empty;
        }
    }

    /// <summary>
    /// 把配置中所有 listen 指令的端口替换为新端口，保留监听地址（如 IPv6、127.0.0.1）与附加参数。
    /// 安装时用于把官方默认的 80 端口改成本机可用的端口。
    /// </summary>
    public static string ReplaceListenPort(string content, int port) =>
        ListenDirectiveRegex.Replace(
            content,
            match => $"{match.Groups["prefix"].Value}{match.Groups["address"].Value}{port}{match.Groups["suffix"].Value};");

    /// <summary>读取配置文件中第一个 listen 指令的端口，用于同步界面显示的端口。</summary>
    public static bool TryGetFirstListenPort(string content, out int port)
    {
        var match = FirstPortRegex.Match(content);
        if (match.Success && int.TryParse(match.Groups["port"].Value, out port))
        {
            return true;
        }

        port = 0;
        return false;
    }

    private static string TrimOutput(string output)
    {
        const int maxLength = 2500;
        if (string.IsNullOrWhiteSpace(output))
        {
            return "（没有更多输出信息）";
        }

        return output.Length <= maxLength ? output : output[..maxLength] + "…";
    }
}
