using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services.ConfigEditing;

namespace MyEnv.Services;

/// <summary>
/// Redis 的安装、运行与配置管理。
///
/// Redis 官方不提供 Windows 版本，这里管理的是 redis-windows 社区构建：
/// redis-server.exe / redis-cli.exe / redis.conf 都位于安装目录根目录。
///
/// 设计要点：
/// 1. 不注册 Windows 服务，进程由 MyEnv 自己启动和停止。
/// 2. 进程匹配限定在当前安装目录内，多个版本可以同时安装、同时运行。
/// 3. 日志和数据目录默认放在安装目录下的 logs / data，卸载时删除安装目录即可零残留。
/// 4. 密码直接保存在 redis.conf 的 requirepass 中，查看密码就是读取配置文件，
///    不需要像 MySQL 那样额外保存一份 DPAPI 凭据。
/// </summary>
public sealed class RedisService : IConfigService
{
    // Redis 配置指令名。Redis 的配置是“指令名 + 空格 + 参数”的形式，
    // 同一指令重复出现时后面的会覆盖前面的，所以解析时统一取最后一次。
    private const string PortDirective = "port";
    private const string BindDirective = "bind";
    private const string ProtectedModeDirective = "protected-mode";
    private const string RequirePassDirective = "requirepass";
    private const string LogFileDirective = "logfile";
    private const string DirDirective = "dir";
    private const string DaemonizeDirective = "daemonize";

    // 常用配置表单会用到的指令名。
    private const string MaxMemoryDirective = "maxmemory";
    private const string MaxMemoryPolicyDirective = "maxmemory-policy";
    private const string AppendOnlyDirective = "appendonly";
    private const string SaveDirective = "save";
    private const string DatabasesDirective = "databases";
    private const string TimeoutDirective = "timeout";
    private const string MaxClientsDirective = "maxclients";
    private const string LogLevelDirective = "loglevel";

    private readonly AppRepository _repository;
    private readonly PortService _portService;

    public RedisService(AppRepository repository, PortService portService)
    {
        _repository = repository;
        _portService = portService;
    }

    // IConfigService：redis.conf 是单文件配置，没有 include，也不需要“未加载”概念。
    public bool SupportsMultipleConfigFiles => false;

    // Redis 不支持在线重载整个配置文件，保存后只能重启进程让配置生效。
    public string SaveAndReloadButtonText => "保存并重启";

    public string GetExecutableFileName(InstalledService service)
    {
        var fileName = string.IsNullOrWhiteSpace(service.ExecutableFileName)
            ? AppConstants.RedisExecutableFileName
            : service.ExecutableFileName.Trim();
        return Path.GetFileName(fileName);
    }

    public string GetExecutablePath(InstalledService service) =>
        Path.Combine(service.InstallPath, GetExecutableFileName(service));

    public string GetConfigPath(InstalledService service) =>
        Path.Combine(service.InstallPath, AppConstants.RedisConfigFileName);

    public string GetClientPath(InstalledService service) =>
        Path.Combine(service.InstallPath, AppConstants.RedisClientFileName);

    /// <summary>默认数据目录；配置里显式写了 dir 时以配置为准。</summary>
    public static string GetDefaultDataDirectory(InstalledService service) =>
        Path.Combine(service.InstallPath, AppConstants.RedisDataFolderName);

    /// <summary>默认日志文件；配置里显式写了 logfile 时以配置为准。</summary>
    public static string GetDefaultLogPath(InstalledService service) =>
        Path.Combine(
            service.InstallPath,
            AppConstants.RedisLogsFolderName,
            AppConstants.RedisLogFileName);

    public IReadOnlyList<LogFileInfo> GetLogFiles(InstalledService service)
    {
        var logPath = GetDefaultLogPath(service);

        // 用户可能通过配置编辑把日志放到其他位置，日志窗口应跟随配置。
        try
        {
            var configPath = GetConfigPath(service);
            if (File.Exists(configPath))
            {
                var content = File.ReadAllText(configPath);
                var configuredPath = ResolveConfiguredLogPath(service, content);
                if (!string.IsNullOrWhiteSpace(configuredPath))
                {
                    logPath = configuredPath;
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"读取 Redis 日志路径失败：{service.InstallPath}，{ex.Message}");
        }

        return
        [
            new LogFileInfo($"运行日志 ({Path.GetFileName(logPath)})", logPath)
        ];
    }

    // ------------------------------------------------------------ 运行状态

    public Task<bool> IsRunningAsync(InstalledService service) =>
        Task.Run(() =>
        {
            var processes = FindRedisProcesses(service);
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

        var configPath = GetConfigPath(service);
        string configContent;
        try
        {
            if (!File.Exists(configPath))
            {
                // 本地导入的旧目录可能没有配置文件，启动前补一份最小配置。
                configContent = BuildDefaultConfig(service.Port);
                await WriteConfigAsync(configPath, configContent);
            }
            else
            {
                configContent = await ReadConfigContentAsync(configPath);
            }
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"读取 Redis 配置失败：{ex.Message}");
        }

        // 用户可能在外部改过 redis.conf，接口显示的端口必须和实际配置一致。
        if (TryGetPort(configContent, out var configPort) && configPort is >= 1 and <= 65535)
        {
            if (configPort != service.Port)
            {
                service.Port = configPort;
                _repository.UpdateInstalledService(service);
            }
        }
        else
        {
            return OperationResult.Fail(
                "redis.conf 中没有找到有效的 port 配置，请先在“修改配置文件”中设置端口。");
        }

        if (!_portService.IsPortAvailable(service.Port))
        {
            var owners = await _portService.GetPortOwnersAsync(service.Port);
            return OperationResult.Fail(
                $"端口 {service.Port} 已被占用，无法启动。{Environment.NewLine}{PortService.DescribeOwners(owners)}");
        }

        try
        {
            EnsureRuntimeDirectories(service, configContent);
            // redis.conf 里没有写日志文件时，用命令行参数补上：
            // 界面启动的子进程没有控制台，输出到 stdout 的日志用户看不到。
            var commandLineOverrides = new List<string>();
            if (!HasNonEmptyDirective(configContent, LogFileDirective))
            {
                commandLineOverrides.Add("--" + LogFileDirective);
                commandLineOverrides.Add(AppConstants.RedisDefaultLogRelativePath);
            }

            if (!HasNonEmptyDirective(configContent, DirDirective))
            {
                commandLineOverrides.Add("--" + DirDirective);
                commandLineOverrides.Add(AppConstants.RedisDefaultDataRelativePath);
            }

            var password = GetConfiguredPassword(configContent);
            var output = new ProcessOutputCollector();
            var startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                WorkingDirectory = service.InstallPath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            // 只传相对路径，安装目录可以包含中文；工作目录已经设为安装目录。
            startInfo.ArgumentList.Add(AppConstants.RedisConfigFileName);
            foreach (var argument in commandLineOverrides)
            {
                startInfo.ArgumentList.Add(argument);
            }

            var process = new Process { StartInfo = startInfo };
            process.OutputDataReceived += (_, args) => output.Append(args.Data);
            process.ErrorDataReceived += (_, args) => output.Append(args.Data);
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using (process)
            {
                var (ready, error) = await WaitForServerReadyAsync(
                    service,
                    process,
                    password,
                    AppConstants.RedisStartTimeoutMilliseconds,
                    CancellationToken.None);

                if (!ready)
                {
                    KillProcessTree(process);
                    return OperationResult.Fail(
                        $"Redis 启动失败：{error}" +
                        BuildOutputHint(output.ToString()) +
                        await GetLogHintAsync(service, configContent));
                }
            }

            return OperationResult.Ok($"Redis 已启动，监听端口 {service.Port}。");
        }
        catch (Exception ex)
        {
            AppLog.Error($"启动 Redis 失败：{service.InstallPath}", ex);
            return OperationResult.Fail($"启动 Redis 失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 打开一个连接到当前实例的 redis-cli 控制台。
    /// 密码通过 REDISCLI_AUTH 环境变量传递，不会出现在命令行参数中；
    /// 子进程使用独立控制台窗口，用户可以直接在其中执行 Redis 命令。
    /// </summary>
    public async Task<OperationResult> LaunchClientAsync(InstalledService service)
    {
        var clientPath = GetClientPath(service);
        if (!File.Exists(clientPath))
        {
            return OperationResult.Fail(
                $"未找到 {AppConstants.RedisClientFileName}，请检查安装目录：{service.InstallPath}");
        }

        if (!await IsRunningAsync(service))
        {
            return OperationResult.Fail("Redis 服务当前未运行，请先启动服务再打开 redis-cli。");
        }

        // 先做一次 PING，确认端口、密码和运行状态一致，避免打开一个无用的控制台。
        var password = GetConfiguredPassword(service);
        var ping = await RunRedisClientAsync(
            service,
            ["PING"],
            password,
            AppConstants.RedisClientTimeoutMilliseconds);

        if (ping.ExitCode != 0 ||
            !ping.Output.Contains("PONG", StringComparison.OrdinalIgnoreCase))
        {
            return OperationResult.Fail(
                "Redis 没有响应 redis-cli 的 PING，暂时无法打开客户端。" +
                Environment.NewLine + TrimOutput(ping.Output));
        }

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = clientPath,
                WorkingDirectory = service.InstallPath,
                UseShellExecute = false,
                CreateNoWindow = false
            };

            startInfo.ArgumentList.Add("-h");
            startInfo.ArgumentList.Add(AppConstants.RedisDefaultBindAddress);
            startInfo.ArgumentList.Add("-p");
            startInfo.ArgumentList.Add(service.Port.ToString());

            if (!string.IsNullOrEmpty(password))
            {
                startInfo.Environment[AppConstants.RedisClientAuthEnvironmentVariable] = password;
            }

            // 这里不重定向输入输出，redis-cli 会使用自己的控制台窗口接收用户输入。
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return OperationResult.Fail("无法启动 redis-cli 进程。");
            }

            return OperationResult.Ok(
                $"已打开 redis-cli，连接到 {AppConstants.RedisDefaultBindAddress}:{service.Port}。" +
                "关闭控制台窗口即可退出客户端。");
        }
        catch (Exception ex)
        {
            AppLog.Error($"启动 redis-cli 失败：{service.InstallPath}", ex);
            return OperationResult.Fail($"启动 redis-cli 失败：{ex.Message}");
        }
    }

    public async Task<OperationResult> StopAsync(InstalledService service)
    {
        if (!await IsRunningAsync(service))
        {
            return OperationResult.Ok("服务已经停止。");
        }

        // 优先通过 redis-cli SHUTDOWN 正常关闭，让 Redis 完成数据落盘。
        // 密码错误、redis-cli 缺失或进程无响应时，再退回强制结束进程。
        var password = ReadConfiguredPassword(service);
        await RunRedisClientAsync(
            service,
            ["SHUTDOWN"],
            password,
            AppConstants.RedisStopTimeoutMilliseconds);

        if (await WaitUntilStoppedAsync(service, AppConstants.RedisStopTimeoutMilliseconds))
        {
            return OperationResult.Ok("服务已停止。");
        }

        var remaining = FindRedisProcesses(service);
        try
        {
            foreach (var process in remaining)
            {
                KillProcessTree(process);
            }
        }
        finally
        {
            foreach (var process in remaining)
            {
                process.Dispose();
            }
        }

        var stopped = await WaitUntilStoppedAsync(service, AppConstants.ProcessStopWaitMilliseconds);
        return stopped
            ? OperationResult.Ok("服务已强制停止。")
            : OperationResult.Fail("未能停止 Redis，可能仍有进程占用文件，请稍后重试。");
    }

    /// <summary>停止进程，用于卸载流程。</summary>
    public Task<OperationResult> StopForUninstallAsync(InstalledService service) =>
        StopAsync(service);

    // ------------------------------------------------------------ 端口与配置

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
        if (!File.Exists(configPath))
        {
            return OperationResult.Fail("未找到 redis.conf，请先重新安装或恢复配置文件。");
        }

        string originalContent;
        try
        {
            originalContent = await ReadConfigContentAsync(configPath);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"读取 Redis 配置失败：{ex.Message}");
        }

        var updatedContent = ReplacePortInConfig(originalContent, newPort);
        try
        {
            await WriteConfigAsync(configPath, updatedContent);

            // 写盘后再解析一次，确保配置里确实有可用的 port 行。
            if (!TryGetPort(updatedContent, out var parsedPort) || parsedPort != newPort)
            {
                await WriteConfigAsync(configPath, originalContent);
                return OperationResult.Fail("新端口的配置未通过检查，已还原原配置。");
            }

            service.Port = newPort;
            _repository.UpdateInstalledService(service);
            return OperationResult.Ok($"端口已修改为 {newPort}，启动服务后生效。");
        }
        catch (Exception ex)
        {
            AppLog.Error($"修改 Redis 端口失败：{configPath}", ex);
            try
            {
                await WriteConfigAsync(configPath, originalContent);
            }
            catch
            {
                // 还原失败时保留原始异常，界面会显示详细原因。
            }

            return OperationResult.Fail($"修改端口失败：{ex.Message}");
        }
    }

    // ------------------------------------------------------------ 常用配置表单

    /// <summary>
    /// 读取常用配置表单的初始值。配置里缺失的项返回 Redis 的常见默认值，
    /// 用户不修改就不会写回 redis.conf；密码直接读取 requirepass 的明文。
    /// </summary>
    public async Task<(RedisCommonSettings Settings, string? Error)> LoadCommonSettingsAsync(
        InstalledService service)
    {
        // 先放入安装记录里的端口，配置里存在 port 时再由配置值覆盖。
        var settings = new RedisCommonSettings { Port = service.Port };
        var configPath = GetConfigPath(service);
        if (!File.Exists(configPath))
        {
            return (settings, "未找到 redis.conf，请先重新安装或恢复配置文件。");
        }

        try
        {
            var content = await ReadConfigContentAsync(configPath);
            ApplyParsedSettings(settings, content);
            return (settings, null);
        }
        catch (Exception ex)
        {
            return (settings, $"读取 Redis 配置失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 保存常用配置表单。
    /// 只改密码时沿用“Redis 密码”的在线修改流程，服务无需重启；
    /// 其它配置改动需要重启进程，服务正在运行时会自动停止、写入、启动验证，
    /// 启动失败则还原原配置并恢复原来的运行状态。
    /// </summary>
    public async Task<OperationResult> SaveCommonSettingsAsync(
        InstalledService service,
        RedisCommonSettings settings)
    {
        if (ValidateCommonSettings(settings) is string validationError)
        {
            return OperationResult.Fail(validationError);
        }

        var configPath = GetConfigPath(service);
        if (!File.Exists(configPath))
        {
            return OperationResult.Fail("未找到 redis.conf，请先重新安装或恢复配置文件。");
        }

        string originalContent;
        try
        {
            originalContent = await ReadConfigContentAsync(configPath);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"读取 Redis 配置失败：{ex.Message}");
        }

        var original = new RedisCommonSettings { Port = service.Port };
        ApplyParsedSettings(original, originalContent);

        // 端口和其它常用参数分开处理：端口还需要同步安装记录，并参与占用检测。
        var portChanged = settings.Port != original.Port;
        if (portChanged && !_portService.IsPortAvailable(settings.Port))
        {
            var owners = await _portService.GetPortOwnersAsync(settings.Port);
            return OperationResult.Fail(
                $"端口 {settings.Port} 已被占用，请更换端口。" +
                Environment.NewLine + PortService.DescribeOwners(owners));
        }

        var passwordChanged = !string.Equals(settings.Password, original.Password, StringComparison.Ordinal);
        var changes = BuildCommonSettingsChanges(settings, original);
        var saveRulesChanged = !RedisConfigValues.SaveRulesEqual(
            settings.RdbSaveRules,
            original.RdbSaveRules);
        var hasParameterChanges = changes.Count > 0 || saveRulesChanged;

        if (!hasParameterChanges && !portChanged)
        {
            if (!passwordChanged)
            {
                return OperationResult.Ok("配置未发生变化。");
            }

            var passwordOnlyResult = await ChangePasswordAsync(service, null, settings.Password);
            return passwordOnlyResult.Success
                ? passwordOnlyResult with
                {
                    Message = passwordOnlyResult.Message + Environment.NewLine + "其他配置未发生变化。"
                }
                : passwordOnlyResult;
        }

        var wasRunning = await IsRunningAsync(service);
        if (wasRunning)
        {
            var stopResult = await StopAsync(service);
            if (!stopResult.Success)
            {
                return OperationResult.Fail(
                    "修改常用配置需要先停止服务，但停止失败。" +
                    Environment.NewLine + stopResult.Message);
            }
        }

        var updatedContent = ApplyCommonSettings(
            originalContent,
            changes,
            saveRulesChanged ? settings.RdbSaveRules : null);
        if (portChanged)
        {
            updatedContent = ReplacePortInConfig(updatedContent, settings.Port);
        }

        if (passwordChanged)
        {
            updatedContent = SetPasswordInConfig(updatedContent, settings.Password);
        }

        try
        {
            await WriteConfigAsync(configPath, updatedContent);

            // 先确认配置里确实写入了新端口，再同步安装记录，避免元数据和配置文件脱节。
            if (portChanged &&
                (!TryGetPort(updatedContent, out var parsedPort) || parsedPort != settings.Port))
            {
                await TryRestoreConfigAsync(configPath, originalContent);
                if (wasRunning)
                {
                    await StartAsync(service);
                }

                return OperationResult.Fail("新端口的配置未通过检查，已还原原配置。");
            }

            if (portChanged)
            {
                service.Port = settings.Port;
                _repository.UpdateInstalledService(service);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error($"保存 Redis 常用配置失败：{configPath}", ex);
            await TryRestoreConfigAsync(configPath, originalContent);
            if (wasRunning)
            {
                await StartAsync(service);
            }

            return OperationResult.Fail($"保存 Redis 常用配置失败：{ex.Message}");
        }

        if (!wasRunning)
        {
            // Redis 没有配置校验命令。服务未运行时只保存配置，启动后再验证并自动暴露问题。
            return OperationResult.Ok(
                BuildCommonSettingsSummary(settings, hasParameterChanges, portChanged, passwordChanged) +
                " 服务当前未运行，启动后生效。");
        }

        var startResult = await StartAsync(service);
        if (!startResult.Success)
        {
            await RestoreConfigAndStateAsync(
                service,
                configPath,
                originalContent,
                original.Port,
                wasRunning: true);
            return OperationResult.Fail(
                "新配置已写入，但 Redis 无法启动，已还原原配置并重新启动旧配置。" +
                Environment.NewLine + startResult.Message);
        }

        return OperationResult.Ok(
            BuildCommonSettingsSummary(settings, hasParameterChanges, portChanged, passwordChanged) +
            " 服务已按新配置启动。");
    }

    /// <summary>把表单值转换成需要改动的指令集合；只包含真正变化的项。</summary>
    private static Dictionary<string, string> BuildCommonSettingsChanges(
        RedisCommonSettings settings,
        RedisCommonSettings original)
    {
        var changes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // redis.conf 用空白分隔指令和参数，"1 gb" 会被当成两个参数，保存前去掉空白。
        var maxMemory = NormalizeSizeText(settings.MaxMemory);
        if (!string.Equals(maxMemory, NormalizeSizeText(original.MaxMemory), StringComparison.OrdinalIgnoreCase))
        {
            changes[MaxMemoryDirective] = maxMemory;
        }

        if (settings.MaxMemoryPolicy != original.MaxMemoryPolicy)
        {
            changes[MaxMemoryPolicyDirective] = settings.MaxMemoryPolicy.ToConfigValue();
        }

        if (settings.AppendOnly != original.AppendOnly)
        {
            changes[AppendOnlyDirective] = settings.AppendOnly ? "yes" : "no";
        }

        if (settings.Databases != original.Databases)
        {
            changes[DatabasesDirective] = settings.Databases.ToString(CultureInfo.InvariantCulture);
        }

        if (settings.TimeoutSeconds != original.TimeoutSeconds)
        {
            changes[TimeoutDirective] = settings.TimeoutSeconds.ToString(CultureInfo.InvariantCulture);
        }

        if (settings.MaxClients != original.MaxClients)
        {
            changes[MaxClientsDirective] = settings.MaxClients.ToString(CultureInfo.InvariantCulture);
        }

        if (settings.LogLevel != original.LogLevel)
        {
            changes[LogLevelDirective] = settings.LogLevel.ToConfigValue();
        }

        return changes;
    }

    /// <summary>构造保存成功的提示，只列出用户实际改动的项。</summary>
    private static string BuildCommonSettingsSummary(
        RedisCommonSettings settings,
        bool hasParameterChanges,
        bool portChanged,
        bool passwordChanged)
    {
        var parts = new List<string>();
        if (portChanged)
        {
            parts.Add($"端口 {settings.Port}");
        }

        if (hasParameterChanges)
        {
            parts.Add("常用参数");
        }

        if (passwordChanged)
        {
            parts.Add("密码");
        }

        return $"已保存{string.Join("、", parts)}。";
    }

    /// <summary>校验常用配置表单；返回 null 表示通过。窗口在关闭前也会调用，避免无效值被提交。</summary>
    public static string? ValidateCommonSettings(RedisCommonSettings settings)
    {
        if (settings.Port is < AppConstants.MinTcpPort or > AppConstants.MaxTcpPort)
        {
            return $"端口必须在 {AppConstants.MinTcpPort} 到 {AppConstants.MaxTcpPort} 之间。";
        }

        if (!IsValidMemorySize(settings.MaxMemory))
        {
            return "最大内存格式不正确。可以填写 0（不限制）、512mb、1gb 或纯数字（单位字节）。";
        }

        if (settings.Databases is < 1 or > AppConstants.RedisMaxDatabasesLimit)
        {
            return $"数据库数量必须在 1 到 {AppConstants.RedisMaxDatabasesLimit} 之间。";
        }

        if (settings.TimeoutSeconds < 0)
        {
            return "客户端空闲超时不能为负数，0 表示不断开空闲连接。";
        }

        if (settings.MaxClients is < 1 or > AppConstants.RedisMaxClientsLimit)
        {
            return $"最大客户端数必须在 1 到 {AppConstants.RedisMaxClientsLimit} 之间。";
        }

        if (settings.RdbSaveRules.Count > AppConstants.RedisRdbSaveRuleMaxCount)
        {
            return $"RDB 快照规则最多 {AppConstants.RedisRdbSaveRuleMaxCount} 条。";
        }

        var seenSaveRules = new HashSet<(int Seconds, int Changes)>();
        for (var index = 0; index < settings.RdbSaveRules.Count; index++)
        {
            var rule = settings.RdbSaveRules[index];
            if (rule.Seconds is < 1 or > AppConstants.RedisRdbSaveSecondsMax)
            {
                return $"第 {index + 1} 条 RDB 快照规则的秒数必须在 1 到 {AppConstants.RedisRdbSaveSecondsMax} 之间。";
            }

            if (rule.Changes is < 1 or > AppConstants.RedisRdbSaveChangesMax)
            {
                return $"第 {index + 1} 条 RDB 快照规则的修改键数必须在 1 到 {AppConstants.RedisRdbSaveChangesMax} 之间。";
            }

            if (!seenSaveRules.Add((rule.Seconds, rule.Changes)))
            {
                return $"第 {index + 1} 条 RDB 快照规则与前面的规则重复（{rule.Seconds} 秒 / {rule.Changes} 个键），请删除重复项。";
            }
        }

        return ValidatePassword(settings.Password);
    }

    /// <summary>
    /// 校验 maxmemory 的常用写法：0、1048576、512mb、1gb。
    /// Redis 接受 K / M / G（对应 1000）和 KB / MB / GB（对应 1024）后缀，
    /// 这里只做格式检查，实际大小由 Redis 在启动时解析。
    /// </summary>
    private static bool IsValidMemorySize(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        Regex.IsMatch(
            value.Trim(),
            @"^\d+\s*(?:[kmg]b?|b)?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>把 redis.conf 中的值填入表单对象；缺失项保留模型里的默认值。</summary>
    private static void ApplyParsedSettings(
        RedisCommonSettings settings,
        string content)
    {
        // port 缺失时保留调用方放入的安装记录端口；存在时以配置文件为准。
        if (TryGetPort(content, out var port))
        {
            settings.Port = port;
        }

        if (TryGetLastDirectiveValue(content, MaxMemoryDirective, out var maxMemory))
        {
            var parsed = ParseRedisValue(maxMemory);
            if (parsed.Length > 0)
            {
                settings.MaxMemory = parsed;
            }
        }

        if (TryGetLastDirectiveValue(content, MaxMemoryPolicyDirective, out var policy) &&
            RedisConfigValues.TryParsePolicy(ParseRedisValue(policy), out var parsedPolicy))
        {
            settings.MaxMemoryPolicy = parsedPolicy;
        }

        if (TryGetLastDirectiveValue(content, AppendOnlyDirective, out var appendOnly))
        {
            settings.AppendOnly = IsYes(ParseRedisValue(appendOnly));
        }

        // 配置里没有 save 行时，Redis 使用编译时的默认快照规则；
        // ParseSaveRules 会返回这些默认规则，保证刚安装完界面也能看到实际生效的规则。
        settings.RdbSaveRules = RedisConfigValues.ParseSaveRules(
            GetDirectiveValues(content, SaveDirective));

        if (TryGetLastDirectiveValue(content, DatabasesDirective, out var databases) &&
            int.TryParse(
                ParseRedisValue(databases).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var parsedDatabases) &&
            parsedDatabases is >= 1 and <= AppConstants.RedisMaxDatabasesLimit)
        {
            settings.Databases = parsedDatabases;
        }

        if (TryGetLastDirectiveValue(content, TimeoutDirective, out var timeout) &&
            int.TryParse(
                ParseRedisValue(timeout).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var parsedTimeout) &&
            parsedTimeout >= 0)
        {
            settings.TimeoutSeconds = parsedTimeout;
        }

        if (TryGetLastDirectiveValue(content, MaxClientsDirective, out var maxClients) &&
            int.TryParse(
                ParseRedisValue(maxClients).Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var parsedMaxClients) &&
            parsedMaxClients is >= 1 and <= AppConstants.RedisMaxClientsLimit)
        {
            settings.MaxClients = parsedMaxClients;
        }

        if (TryGetLastDirectiveValue(content, LogLevelDirective, out var logLevel) &&
            RedisConfigValues.TryParseLogLevel(ParseRedisValue(logLevel), out var parsedLogLevel))
        {
            settings.LogLevel = parsedLogLevel;
        }

        settings.Password = GetConfiguredPassword(content);
    }

    private static bool IsYes(string value) =>
        string.Equals(value, "yes", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(value, "1", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>去掉大小设置中的空白，例如把 “1 gb” 规范成 “1gb”。</summary>
    private static string NormalizeSizeText(string value) =>
        string.Concat(value.Where(character => !char.IsWhiteSpace(character)));

    /// <summary>读取某个指令的所有值；save 这类指令可以合法地出现多行。</summary>
    private static List<string> GetDirectiveValues(string content, string directive)
    {
        var values = new List<string>();
        foreach (var rawLine in SplitConfigLines(content))
        {
            if (TryParseDirective(rawLine, out var name, out var value) &&
                string.Equals(name, directive, StringComparison.OrdinalIgnoreCase))
            {
                values.Add(ParseRedisValue(value));
            }
        }

        return values;
    }

    /// <summary>
    /// 按改动集合改写 redis.conf。
    /// save 特殊处理：可以有多行，也可能是一条 save ""，
    /// 所以先删掉全部旧行，再按规则列表插入新行。
    /// </summary>
    private static string ApplyCommonSettings(
        string content,
        IReadOnlyDictionary<string, string> changes,
        IReadOnlyList<RedisRdbSaveRule>? saveRules)
    {
        var lines = SplitConfigLines(content);

        foreach (var pair in changes)
        {
            SetDirectiveValue(lines, pair.Key, pair.Value);
        }

        if (saveRules is not null)
        {
            SetSaveRules(lines, saveRules);
        }

        return NormalizeLineEndings(string.Join('\n', lines));
    }

    /// <summary>
    /// 删除所有 save 行，并在原位置写入新的规则。
    /// 规则为空时写入 <c>save ""</c>，表示关闭 RDB 快照。
    /// </summary>
    private static void SetSaveRules(
        List<string> lines,
        IReadOnlyList<RedisRdbSaveRule> rules)
    {
        var indexes = FindDirectiveIndexes(lines, SaveDirective);
        var insertIndex = indexes.Count > 0 ? indexes[0] : lines.Count;

        for (var index = indexes.Count - 1; index >= 0; index--)
        {
            lines.RemoveAt(indexes[index]);
        }

        var newLines = RedisConfigValues
            .ToSaveConfigLines(rules)
            .Select(rule => rule.Length == 0 ? $"{SaveDirective} \"\"" : $"{SaveDirective} {rule}")
            .ToList();
        lines.InsertRange(Math.Min(insertIndex, lines.Count), newLines);
    }

    /// <summary>
    /// 配置写入或启动失败时，还原 redis.conf 并尽量恢复原来的运行状态。
    /// 原来在运行就重新启动旧配置，原来已停止就不留下临时进程。
    /// </summary>
    private async Task RestoreConfigAndStateAsync(
        InstalledService service,
        string configPath,
        string originalContent,
        int originalPort,
        bool wasRunning)
    {
        if (await IsRunningAsync(service))
        {
            await StopAsync(service);
        }

        await TryRestoreConfigAsync(configPath, originalContent);

        // 端口元数据必须和还原后的配置一起恢复，否则界面会显示一个并未生效的端口。
        if (service.Port != originalPort)
        {
            service.Port = originalPort;
            _repository.UpdateInstalledService(service);
        }

        if (wasRunning)
        {
            var restart = await StartAsync(service);
            if (!restart.Success)
            {
                AppLog.Warn($"还原 Redis 配置后重新启动失败：{restart.Message}");
            }
        }
    }

    /// <summary>保存 redis.conf。Redis 没有配置校验命令，语法问题会在下次启动时暴露。</summary>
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

        if (!FileSystemHelper.IsPathInside(normalizedPath, service.InstallPath))
        {
            return OperationResult.Fail("只允许编辑 Redis 安装目录内的配置文件。");
        }

        // 文本框可能带 BOM 或单个 \r 换行；Redis 能识别 CRLF，但 BOM 会破坏第一条指令。
        content = NormalizeLineEndings(content.TrimStart('\uFEFF'));
        string? originalContent = null;

        try
        {
            if (File.Exists(normalizedPath))
            {
                originalContent = await ReadConfigContentAsync(normalizedPath);
            }

            await WriteConfigAsync(normalizedPath, content);

            // 主配置里的 port 才是实际监听端口；服务停止时同步界面显示的端口。
            if (string.Equals(
                    normalizedPath,
                    Path.GetFullPath(GetConfigPath(service)),
                    StringComparison.OrdinalIgnoreCase) &&
                TryGetPort(content, out var parsedPort) &&
                parsedPort is >= 1 and <= 65535 &&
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
            AppLog.Error($"保存 Redis 配置失败：{normalizedPath}", ex);
            await TryRestoreConfigAsync(normalizedPath, originalContent);
            return OperationResult.Fail($"保存配置失败：{ex.Message}");
        }
    }

    /// <summary>
    /// Redis 不能在线重载整个配置文件。服务运行时直接重启进程，
    /// 服务停止时只提示下次启动生效。
    /// </summary>
    public async Task<OperationResult> ReloadAsync(InstalledService service)
    {
        if (!await IsRunningAsync(service))
        {
            return OperationResult.Ok("配置已保存。服务当前未运行，启动后会自动生效。");
        }

        var stopResult = await StopAsync(service);
        if (!stopResult.Success)
        {
            return OperationResult.Fail(
                "配置已保存，但重启前停止服务失败。" +
                Environment.NewLine + stopResult.Message);
        }

        var startResult = await StartAsync(service);
        return startResult.Success
            ? OperationResult.Ok("配置已保存，服务已重启，新配置已生效。")
            : OperationResult.Fail(
                "配置已保存，但服务重启失败。" +
                Environment.NewLine + startResult.Message);
    }

    // ------------------------------------------------------------ 密码

    /// <summary>
    /// 读取配置中保存的 Redis 密码。返回空字符串表示没有设置 requirepass；
    /// 配置文件不存在或读取失败时也返回空字符串，界面会显示“未设置密码”。
    /// </summary>
    public string GetConfiguredPassword(InstalledService service)
    {
        try
        {
            var configPath = GetConfigPath(service);
            if (!File.Exists(configPath))
            {
                return string.Empty;
            }

            return GetConfiguredPassword(File.ReadAllText(configPath));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"读取 Redis 密码失败：{service.InstallPath}，{ex.Message}");
            return string.Empty;
        }
    }

    /// <summary>校验新密码；返回 null 表示通过。空字符串表示清除密码。</summary>
    public static string? ValidatePassword(string? password)
    {
        password ??= string.Empty;
        if (password.Length > AppConstants.RedisPasswordMaxLength)
        {
            return $"Redis 密码不能超过 {AppConstants.RedisPasswordMaxLength} 个字符。";
        }

        if (password.Any(char.IsControl))
        {
            return "Redis 密码不能包含换行、制表符等控制字符。";
        }

        return null;
    }

    /// <summary>
    /// 修改 Redis 密码。
    /// 服务未运行时只写入 redis.conf；服务运行中会先写配置，再通过 redis-cli
    /// 执行 CONFIG SET requirepass，让新密码立即生效，无需重启。
    /// </summary>
    public async Task<OperationResult> ChangePasswordAsync(
        InstalledService service,
        string? currentPassword,
        string newPassword)
    {
        var passwordError = ValidatePassword(newPassword);
        if (passwordError is not null)
        {
            return OperationResult.Fail(passwordError);
        }

        var configPath = GetConfigPath(service);
        if (!File.Exists(configPath))
        {
            return OperationResult.Fail("未找到 redis.conf，无法修改密码。");
        }

        string originalContent;
        try
        {
            originalContent = await ReadConfigContentAsync(configPath);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"读取 Redis 配置失败：{ex.Message}");
        }

        var configPassword = GetConfiguredPassword(originalContent);
        var effectiveCurrentPassword = string.IsNullOrEmpty(currentPassword)
            ? configPassword
            : currentPassword;

        var updatedContent = SetPasswordInConfig(originalContent, newPassword);
        try
        {
            await WriteConfigAsync(configPath, updatedContent);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"写入 redis.conf 失败：{ex.Message}");
        }

        if (!await IsRunningAsync(service))
        {
            return OperationResult.Ok(
                string.IsNullOrEmpty(newPassword)
                    ? "密码已清除。服务当前未运行，下次启动后不再需要密码。"
                    : "密码已保存。服务当前未运行，下次启动后生效。");
        }

        // 运行中的实例必须同步修改内存里的密码，否则重启前配置和实际状态不一致。
        var setResult = await RunRedisClientAsync(
            service,
            ["CONFIG", "SET", RequirePassDirective, newPassword],
            effectiveCurrentPassword,
            AppConstants.RedisClientTimeoutMilliseconds);

        if (setResult.ExitCode != 0)
        {
            await TryRestoreConfigAsync(configPath, originalContent);
            return OperationResult.Fail(
                "修改运行中的 Redis 密码失败，配置已还原。" +
                Environment.NewLine +
                "请确认“当前密码”是否正确；如果密码已在外部被修改，请填写实际密码后重试。" +
                Environment.NewLine + TrimOutput(setResult.Output));
        }

        // 用新密码做一次 PING，确认实际登录凭据与配置一致。
        var verify = await RunRedisClientAsync(
            service,
            ["PING"],
            newPassword,
            AppConstants.RedisClientTimeoutMilliseconds);

        if (verify.ExitCode != 0 ||
            !verify.Output.Contains("PONG", StringComparison.OrdinalIgnoreCase))
        {
            // 验证失败时尽量把运行时密码改回原值，避免界面记录和实际状态继续分叉。
            await RunRedisClientAsync(
                service,
                ["CONFIG", "SET", RequirePassDirective, configPassword],
                newPassword,
                AppConstants.RedisClientTimeoutMilliseconds);
            await TryRestoreConfigAsync(configPath, originalContent);
            return OperationResult.Fail(
                "新密码已写入，但使用新密码验证失败，已尝试还原。" +
                Environment.NewLine + TrimOutput(verify.Output));
        }

        return OperationResult.Ok(
            string.IsNullOrEmpty(newPassword)
                ? "密码已清除并立即生效，Redis 现在允许无密码连接。"
                : "密码已修改并立即生效。");
    }

    // ------------------------------------------------------------ 安装收尾

    /// <summary>
    /// 安装尾声：创建 logs / data 目录，并按需生成或修补 redis.conf。
    /// 下载包通常自带 redis.conf，这里只把端口改成安装器分配的端口；
    /// 本地导入的旧目录如果没有配置，则生成一份最小可用配置。
    /// </summary>
    public async Task<OperationResult> PrepareInstallAsync(
        InstalledService service,
        IProgress<InstallProgressInfo>? progress,
        CancellationToken cancellationToken)
    {
        progress?.Report(new InstallProgressInfo(InstallPhase.Finalizing, "正在准备 Redis 配置…"));
        cancellationToken.ThrowIfCancellationRequested();

        var configPath = GetConfigPath(service);
        var configExisted = File.Exists(configPath);
        var warning = string.Empty;

        try
        {
            Directory.CreateDirectory(GetDefaultDataDirectory(service));
            Directory.CreateDirectory(
                Path.Combine(service.InstallPath, AppConstants.RedisLogsFolderName));

            string content;
            if (configExisted)
            {
                content = await ReadConfigContentAsync(configPath);
            }
            else
            {
                content = BuildDefaultConfig(service.Port);
            }

            var updated = ApplyInstallDefaults(content, service.Port, out var forcedSafeMode);
            if (forcedSafeMode)
            {
                warning = "已将 redis.conf 的 daemonize 改为 no：Windows 上以后台方式运行的 Redis 无法被 MyEnv 托管。";
            }

            if (!configExisted || !string.Equals(content, updated, StringComparison.Ordinal))
            {
                await WriteConfigAsync(configPath, updated);
            }

            // 配置里如果显式指定了 dir，确保该目录真实存在，否则 Redis 启动会失败。
            var dataDirectory = ResolveConfiguredDirectory(service, updated)
                                ?? GetDefaultDataDirectory(service);
            Directory.CreateDirectory(dataDirectory);

            var logPath = ResolveConfiguredLogPath(service, updated) ?? GetDefaultLogPath(service);
            var logDirectory = Path.GetDirectoryName(logPath);
            if (!string.IsNullOrWhiteSpace(logDirectory))
            {
                Directory.CreateDirectory(logDirectory);
            }

            var message = string.IsNullOrEmpty(warning)
                ? "Redis 配置已准备完成。"
                : warning;
            return string.IsNullOrEmpty(warning)
                ? OperationResult.Ok(message)
                : OperationResult.Warning(message);
        }
        catch (Exception ex)
        {
            AppLog.Error($"准备 Redis 配置失败：{service.InstallPath}", ex);
            return OperationResult.Fail($"准备 Redis 配置失败：{ex.Message}");
        }
    }

    // ------------------------------------------------------------ 启动辅助

    /// <summary>等待 Redis 进程开始监听端口，并用 redis-cli PING 确认可以正常响应。</summary>
    private async Task<(bool Ready, string? Error)> WaitForServerReadyAsync(
        InstalledService service,
        Process process,
        string password,
        int timeoutMilliseconds,
        CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMilliseconds);
        var portOpened = false;
        var clientMissing = !File.Exists(GetClientPath(service));

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (process.HasExited)
            {
                // 等异步输出回调读完最后几行错误信息。
                process.WaitForExit();
                return (false, $"redis-server 启动后立即退出（退出代码 {process.ExitCode}）。");
            }

            if (!portOpened && await CanConnectAsync(service.Port, 300, cancellationToken))
            {
                portOpened = true;
            }

            if (portOpened)
            {
                if (clientMissing)
                {
                    // 极少数精简包没有 redis-cli.exe；端口已监听就按启动成功处理。
                    return (true, null);
                }

                var ping = await RunRedisClientAsync(
                    service,
                    ["PING"],
                    password,
                    AppConstants.RedisClientTimeoutMilliseconds);

                if (ping.ExitCode == 0 &&
                    ping.Output.Contains("PONG", StringComparison.OrdinalIgnoreCase))
                {
                    return (true, null);
                }

                // 密码明显不正确时不必继续等待，直接给出可操作的提示。
                if (ping.Output.Contains("WRONGPASS", StringComparison.OrdinalIgnoreCase) ||
                    ping.Output.Contains("NOAUTH", StringComparison.OrdinalIgnoreCase) ||
                    ping.Output.Contains("invalid password", StringComparison.OrdinalIgnoreCase))
                {
                    return (false,
                        "Redis 已开始监听，但 redis.conf 中保存的密码无法通过认证。" +
                        "请通过“Redis 密码”重新设置密码。");
                }
            }

            await Task.Delay(AppConstants.RedisStartupPollIntervalMilliseconds, cancellationToken);
        }

        return (false,
            $"等待 {timeoutMilliseconds / 1000} 秒后仍未检测到 Redis 正常响应端口 {service.Port}。");
    }

    private static async Task<bool> CanConnectAsync(
        int port,
        int timeoutMilliseconds,
        CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeoutMilliseconds);

        try
        {
            await client.ConnectAsync(IPAddress.Loopback, port, timeoutSource.Token);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private async Task<(int ExitCode, string Output)> RunRedisClientAsync(
        InstalledService service,
        IReadOnlyList<string> arguments,
        string password,
        int timeoutMilliseconds)
    {
        var clientPath = GetClientPath(service);
        if (!File.Exists(clientPath))
        {
            return (-1, $"未找到 {AppConstants.RedisClientFileName}，无法执行 Redis 命令。");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = clientPath,
            WorkingDirectory = service.InstallPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        startInfo.ArgumentList.Add("-h");
        startInfo.ArgumentList.Add(AppConstants.RedisDefaultBindAddress);
        startInfo.ArgumentList.Add("-p");
        startInfo.ArgumentList.Add(service.Port.ToString());

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        // 密码不放在命令行里：redis-cli 支持从 REDISCLI_AUTH 环境变量读取，
        // 这样密码不会出现在任务管理器或其他进程可见的命令行参数中。
        if (!string.IsNullOrEmpty(password))
        {
            startInfo.Environment[AppConstants.RedisClientAuthEnvironmentVariable] = password;
        }

        try
        {
            using var process = new Process { StartInfo = startInfo };
            process.Start();

            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();

            using var timeoutSource = new CancellationTokenSource(timeoutMilliseconds);
            try
            {
                await process.WaitForExitAsync(timeoutSource.Token);
            }
            catch (OperationCanceledException)
            {
                KillProcessTree(process);
                return (-1, "执行 redis-cli 命令超时。");
            }

            var output = ((await outputTask) + Environment.NewLine + (await errorTask)).Trim();
            return (process.ExitCode, output);
        }
        catch (Exception ex)
        {
            AppLog.Error($"执行 redis-cli 命令失败：{clientPath}", ex);
            return (-1, ex.Message);
        }
    }

    private async Task<bool> WaitUntilStoppedAsync(
        InstalledService service,
        int timeoutMilliseconds)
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

    private List<Process> FindRedisProcesses(InstalledService service)
    {
        var result = new List<Process>();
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

    private static void KillProcessTree(Process process)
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
            AppLog.Warn($"强制结束 redis-server 进程失败：{ex.Message}");
        }
    }

    private static void EnsureRuntimeDirectories(
        InstalledService service,
        string configContent)
    {
        Directory.CreateDirectory(GetDefaultDataDirectory(service));
        Directory.CreateDirectory(
            Path.Combine(service.InstallPath, AppConstants.RedisLogsFolderName));

        var dataDirectory = ResolveConfiguredDirectory(service, configContent);
        if (!string.IsNullOrWhiteSpace(dataDirectory))
        {
            Directory.CreateDirectory(dataDirectory);
        }
    }

    private async Task<string> GetLogHintAsync(
        InstalledService service,
        string configContent)
    {
        try
        {
            var logPath = ResolveConfiguredLogPath(service, configContent) ??
                          GetDefaultLogPath(service);
            var lines = await LogTailReader.ReadLastLinesAsync(logPath, 20);
            return string.IsNullOrWhiteSpace(lines)
                ? string.Empty
                : Environment.NewLine + Environment.NewLine + "最近 Redis 日志：" +
                  Environment.NewLine + lines;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string BuildOutputHint(string output)
    {
        const int maxLength = 2000;
        if (string.IsNullOrWhiteSpace(output))
        {
            return string.Empty;
        }

        var trimmed = output.Length <= maxLength ? output : output[..maxLength] + "…";
        return Environment.NewLine + Environment.NewLine + trimmed;
    }

    private static string TrimOutput(string output)
    {
        const int maxLength = 2000;
        if (string.IsNullOrWhiteSpace(output))
        {
            return "（没有更多输出信息）";
        }

        return output.Length <= maxLength ? output : output[..maxLength] + "…";
    }

    // ------------------------------------------------------------ redis.conf

    private static string BuildDefaultConfig(int port)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# Generated by MyEnv. This Redis instance runs as a normal process,");
        builder.AppendLine("# not a Windows service.");
        builder.AppendLine($"{BindDirective} {AppConstants.RedisDefaultBindAddress}");
        builder.AppendLine($"{ProtectedModeDirective} yes");
        builder.AppendLine($"{PortDirective} {port}");
        builder.AppendLine($"{DaemonizeDirective} no");
        builder.AppendLine($"{LogFileDirective} \"{AppConstants.RedisDefaultLogRelativePath}\"");
        builder.AppendLine($"{DirDirective} \"{AppConstants.RedisDefaultDataRelativePath}\"");
        builder.AppendLine("appendonly no");
        builder.AppendLine("databases 16");
        builder.AppendLine("# requirepass 未设置：任何能访问该端口的本机程序都可以连接。");
        builder.AppendLine("# 可以在 MyEnv 的“Redis 密码”中设置密码。");
        return NormalizeLineEndings(builder.ToString());
    }

    /// <summary>
    /// 安装时为已有配置补上托管所需的最小设置：
    /// 端口、日志文件、数据目录和 daemonize。用户显式写过的其他选项保持不动。
    /// </summary>
    private static string ApplyInstallDefaults(
        string content,
        int port,
        out bool forcedSafeMode)
    {
        var lines = SplitConfigLines(content);
        forcedSafeMode = false;

        SetDirectiveValue(lines, PortDirective, port.ToString());
        SetDirectiveValueIfMissingOrEmpty(
            lines,
            LogFileDirective,
            $"\"{AppConstants.RedisDefaultLogRelativePath}\"");
        SetDirectiveValueIfMissingOrEmpty(
            lines,
            DirDirective,
            $"\"{AppConstants.RedisDefaultDataRelativePath}\"");

        // Windows 版 Redis 不支持真正的守护进程模式，daemonize yes 时进程可能立即退出。
        for (var index = 0; index < lines.Count; index++)
        {
            if (!TryParseDirective(lines[index], out var name, out var value) ||
                !string.Equals(name, DaemonizeDirective, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.Equals(value, "no", StringComparison.OrdinalIgnoreCase))
            {
                lines[index] = $"{DaemonizeDirective} no";
                forcedSafeMode = true;
            }
        }

        return NormalizeLineEndings(string.Join('\n', lines));
    }

    /// <summary>把配置中所有 port 指令改成新端口；没有 port 行时追加一行。</summary>
    public static string ReplacePortInConfig(string content, int port)
    {
        var lines = SplitConfigLines(content);
        SetDirectiveValue(lines, PortDirective, port.ToString());
        return NormalizeLineEndings(string.Join('\n', lines));
    }

    /// <summary>
    /// 读取配置中最后一个有效的 port。Redis 对重复指令采用“后者覆盖前者”，
    /// 所以不能只读第一个；port 0 表示关闭 TCP，按无效处理由调用方给出提示。
    /// </summary>
    public static bool TryGetPort(string content, out int port)
    {
        port = 0;
        var found = false;

        foreach (var rawLine in SplitConfigLines(content))
        {
            if (!TryParseDirective(rawLine, out var name, out var value) ||
                !string.Equals(name, PortDirective, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var firstToken = value.Split(
                [' ', '\t'],
                StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (int.TryParse(firstToken, out var parsed) && parsed is >= 0 and <= 65535)
            {
                port = parsed;
                found = true;
            }
        }

        return found && port is >= 1 and <= 65535;
    }

    private static string GetConfiguredPassword(string content)
    {
        if (TryGetLastDirectiveValue(content, RequirePassDirective, out var value))
        {
            return ParseRedisValue(value);
        }

        return string.Empty;
    }

    /// <summary>
    /// 更新配置中的 requirepass：新密码为空时删除所有 requirepass 行，
    /// 否则把现有行全部改为新密码；没有现成行时追加到文件末尾。
    /// </summary>
    private static string SetPasswordInConfig(string content, string newPassword)
    {
        var lines = SplitConfigLines(content);
        var indexes = FindDirectiveIndexes(lines, RequirePassDirective);

        if (string.IsNullOrEmpty(newPassword))
        {
            // 从后往前删除，避免索引变化。
            for (var index = indexes.Count - 1; index >= 0; index--)
            {
                lines.RemoveAt(indexes[index]);
            }
        }
        else
        {
            var line = $"{RequirePassDirective} {QuoteRedisValue(newPassword)}";
            if (indexes.Count == 0)
            {
                lines.Add(line);
            }
            else
            {
                foreach (var index in indexes)
                {
                    lines[index] = line;
                }
            }
        }

        return NormalizeLineEndings(string.Join('\n', lines));
    }

    private static void SetDirectiveValue(
        List<string> lines,
        string directive,
        string value)
    {
        var indexes = FindDirectiveIndexes(lines, directive);
        var line = $"{directive} {value}";

        if (indexes.Count == 0)
        {
            lines.Add(line);
            return;
        }

        foreach (var index in indexes)
        {
            lines[index] = line;
        }
    }

    /// <summary>只在指令缺失或值为空时写入默认值，避免覆盖用户显式设置。</summary>
    private static void SetDirectiveValueIfMissingOrEmpty(
        List<string> lines,
        string directive,
        string value)
    {
        var indexes = FindDirectiveIndexes(lines, directive);
        if (indexes.Count == 0)
        {
            lines.Add($"{directive} {value}");
            return;
        }

        // Redis 取最后一次出现的值。最后一行是空值时，前面的非空设置实际不生效，
        // 因此只在“最后一个值非空”时保留用户配置。
        var lastValue = ParseRedisValue(GetDirectiveValueOrEmpty(lines[indexes[^1]]));
        if (string.IsNullOrWhiteSpace(lastValue))
        {
            foreach (var index in indexes)
            {
                lines[index] = $"{directive} {value}";
            }
        }
    }

    private static List<int> FindDirectiveIndexes(List<string> lines, string directive)
    {
        var indexes = new List<int>();
        for (var index = 0; index < lines.Count; index++)
        {
            if (TryParseDirective(lines[index], out var name, out _) &&
                string.Equals(name, directive, StringComparison.OrdinalIgnoreCase))
            {
                indexes.Add(index);
            }
        }

        return indexes;
    }

    private static bool HasNonEmptyDirective(string content, string directive) =>
        TryGetLastDirectiveValue(content, directive, out var value) &&
        !string.IsNullOrWhiteSpace(ParseRedisValue(value));

    private static bool TryGetLastDirectiveValue(
        string content,
        string directive,
        out string value)
    {
        value = string.Empty;
        var found = false;

        foreach (var rawLine in SplitConfigLines(content))
        {
            if (TryParseDirective(rawLine, out var name, out var currentValue) &&
                string.Equals(name, directive, StringComparison.OrdinalIgnoreCase))
            {
                value = currentValue;
                found = true;
            }
        }

        return found;
    }

    /// <summary>
    /// 把一行解析成“指令名 + 值”。注释行和空行返回 false。
    /// Redis 配置使用空白分隔，不是 MySQL 的 key=value 形式。
    /// </summary>
    private static bool TryParseDirective(
        string rawLine,
        out string name,
        out string value)
    {
        name = string.Empty;
        value = string.Empty;

        var line = rawLine.Trim();
        if (line.Length == 0 || line[0] == '#')
        {
            return false;
        }

        var separator = line.IndexOfAny([' ', '\t']);
        if (separator < 0)
        {
            name = line;
            return true;
        }

        name = line[..separator];
        value = line[(separator + 1)..].Trim();
        return true;
    }

    private static string GetDirectiveValueOrEmpty(string rawLine) =>
        TryParseDirective(rawLine, out _, out var value) ? value : string.Empty;

    private static string? ResolveConfiguredLogPath(
        InstalledService service,
        string content)
    {
        if (!TryGetLastDirectiveValue(content, LogFileDirective, out var value))
        {
            return null;
        }

        var path = ParseRedisValue(value);
        return string.IsNullOrWhiteSpace(path)
            ? null
            : ResolveAgainstInstall(service, path);
    }

    private static string? ResolveConfiguredDirectory(
        InstalledService service,
        string content)
    {
        if (!TryGetLastDirectiveValue(content, DirDirective, out var value))
        {
            return null;
        }

        var path = ParseRedisValue(value);
        return string.IsNullOrWhiteSpace(path)
            ? null
            : ResolveAgainstInstall(service, path);
    }

    /// <summary>
    /// Redis 配置里的相对路径以进程工作目录（安装目录）为基准；
    /// 统一转成本地路径，方便日志窗口和目录创建使用。
    /// </summary>
    private static string ResolveAgainstInstall(InstalledService service, string path)
    {
        var normalized = path.Replace('/', Path.DirectorySeparatorChar);
        return Path.IsPathRooted(normalized)
            ? Path.GetFullPath(normalized)
            : Path.GetFullPath(Path.Combine(service.InstallPath, normalized));
    }

    /// <summary>
    /// 解析 Redis 配置值。只会用双引号包起来的字符串做反转义；
    /// 普通值原样返回，避免把路径中的反斜杠当成转义符。
    /// </summary>
    private static string ParseRedisValue(string value)
    {
        value = value.Trim();
        if (value.Length < 2 || value[0] != '"' || value[^1] != '"')
        {
            return value;
        }

        var inner = value[1..^1];
        var builder = new StringBuilder(inner.Length);
        for (var index = 0; index < inner.Length; index++)
        {
            var character = inner[index];
            if (character != '\\' || index + 1 >= inner.Length)
            {
                builder.Append(character);
                continue;
            }

            var escaped = inner[++index];
            builder.Append(escaped switch
            {
                'n' => '\n',
                'r' => '\r',
                't' => '\t',
                '\\' => '\\',
                '"' => '"',
                _ => escaped
            });
        }

        return builder.ToString();
    }

    /// <summary>把密码写成 Redis 配置支持的双引号字符串。</summary>
    private static string QuoteRedisValue(string value) =>
        "\"" + value
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    private static List<string> SplitConfigLines(string content) =>
        content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();

    private static string NormalizeLineEndings(string content) =>
        content.Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Replace("\n", "\r\n");

    // ------------------------------------------------------------ 文件读写

    private async Task<string> ReadConfigContentAsync(string configPath)
    {
        var bytes = await File.ReadAllBytesAsync(configPath);
        string content;

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            content = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            content = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            content = Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        }
        else
        {
            content = Encoding.UTF8.GetString(bytes);
        }

        // 个别编辑器会保留重复的 BOM 字符，解码后再清一次首部的 U+FEFF。
        var trimmed = content.TrimStart('\uFEFF');
        if (!string.Equals(content, trimmed, StringComparison.Ordinal))
        {
            await WriteConfigAsync(configPath, trimmed);
            content = trimmed;
        }

        return content;
    }

    private async Task WriteConfigAsync(string configPath, string content)
    {
        var directory = Path.GetDirectoryName(configPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllTextAsync(
            configPath,
            content,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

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
            AppLog.Error($"还原 Redis 配置文件失败：{configPath}", ex);
        }
    }

    private string ReadConfiguredPassword(InstalledService service) =>
        GetConfiguredPassword(service);
}
