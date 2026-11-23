using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Modules.MySql;
using MyEnv.Services.ConfigEditing;

namespace MyEnv.Services;

/// <summary>
/// MySQL 的安装、运行与账号管理。
///
/// 设计约束（与需求一致）：
/// 1. 不注册 Windows 服务，也不使用 net start；全部通过我们自己启动 / 停止 mysqld 进程。
/// 2. 数据目录固定放在安装目录的 data 下，卸载时删除安装目录即可零残留。
/// 3. 所有进程匹配都限定在当前安装目录内，多个版本可以同时安装、同时运行。
/// 4. MySQL 8.4 / 9.7 在 Windows 上无法读取包含中文的安装路径。安装页会提示用户选择
///    纯英文目录或迁移整个 MyEnvHome；如果用户仍选择直接安装，初始化/启动会给出明确错误。
/// </summary>
public sealed class MySqlService : IConfigService
{
    // mysqld 启动成功后写进错误日志的“就绪”行，例如：
    //   ... mysqld.exe: ready for connections. Version: '9.7.4'  socket: ''  port: 3308 ...
    // 端口必须从日志里读，而不是假定等于配置值：配置里重复的 [mysqld] / port
    // 会让 MySQL 实际监听端口与界面记录不一致。
    private static readonly Regex ReadyForConnectionsRegex = new(
        @"ready for connections.*?\bport:\s*(?<port>\d+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // 启动阶段出现这些关键字时，mysqld 基本都会退出或无法继续初始化；
    // 命中后立即结束等待，不必把 60 秒总超时耗完。
    private static readonly string[] MySqlStartupFatalMarkers =
    [
        "Aborting",
        "Can't start server",
        "Do you already have another mysqld server",
        "Failed to set datadir",
        "unknown variable",
        "unknown option",
        "Fatal error"
    ];

    // SELECT VERSION(); 的默认输出是“VERSION()”表头，下一行才是版本号。
    private static readonly Regex ServerVersionRegex = new(
        @"VERSION\(\)\s*(?<version>\d+\.\d+\.\d+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // 常用配置表单读写的 [mysqld] 选项名。集中定义，避免写入和解析两处拼错。
    private const string MaxConnectionsOption = "max_connections";
    private const string MaxAllowedPacketOption = "max_allowed_packet";
    private const string CharacterSetOption = "character-set-server";
    private const string CollationOption = "collation-server";
    private const string DefaultTimeZoneOption = "default-time-zone";
    private const string SlowQueryLogOption = "slow_query_log";
    private const string LongQueryTimeOption = "long_query_time";

    private readonly AppRepository _repository;
    private readonly PortService _portService;

    public MySqlService(AppRepository repository, PortService portService)
    {
        _repository = repository;
        _portService = portService;
    }

    // IConfigService：my.ini 是单文件配置，不支持 include，也没有“未加载”的概念。
    public bool SupportsMultipleConfigFiles => false;

    // MySQL 不支持在线重载 my.ini，保存后只能重启进程让配置生效。
    public string SaveAndReloadButtonText => "保存并重启";

    public string GetExecutableFileName(InstalledService service)
    {
        var fileName = string.IsNullOrWhiteSpace(service.ExecutableFileName)
            ? AppConstants.MySqlExecutableFileName
            : service.ExecutableFileName.Trim();
        return Path.GetFileName(fileName);
    }

    public string GetExecutablePath(InstalledService service) =>
        Path.Combine(
            service.InstallPath,
            AppConstants.MySqlBinFolderName,
            GetExecutableFileName(service));

    /// <summary>
    /// 安装目录是否满足该 MySQL 版本的路径要求。
    /// 5.7 支持中文路径；8.4 / 9.7 只接受纯 ASCII 路径。
    /// </summary>
    public static bool IsPathSupported(string version, string path) =>
        !MySqlVersionPolicyRegistry.Resolve(version).RequiresAsciiPath ||
        IsAsciiPath(path);

    /// <summary>路径是否只包含 ASCII 字符。</summary>
    public static bool IsAsciiPath(string path) =>
        path.All(character => character <= 0x7F);

    /// <summary>生成给用户看的“路径不可用”说明，安装和启动共用。</summary>
    public static string BuildUnsupportedPathMessage(string version, string path) =>
        $"MySQL {version} 无法从包含中文或其他非 ASCII 字符的目录运行：" +
        Environment.NewLine + path + Environment.NewLine +
        "请在安装时选择纯英文安装目录，或把 MyEnvHome 数据根目录迁移到英文路径后重新安装。";

    public string GetConfigPath(InstalledService service) =>
        Path.Combine(service.InstallPath, AppConstants.MySqlConfigFileName);

    public string GetDataDirectory(InstalledService service) =>
        Path.Combine(service.InstallPath, AppConstants.MySqlDataFolderName);

    /// <summary>安装目录内的临时文件目录，对应 my.ini 的 tmpdir。</summary>
    public string GetTempDirectory(InstalledService service) =>
        Path.Combine(service.InstallPath, AppConstants.MySqlTempFolderName);

    /// <summary>data 目录中是否存在初始化后的系统库目录；存在即认为实例已经建库。</summary>
    public static bool HasInitializedData(string installPath) =>
        Directory.Exists(
            Path.Combine(
                installPath,
                AppConstants.MySqlDataFolderName,
                AppConstants.MySqlSystemDatabaseFolderName));

    /// <summary>校验用户输入的 root 密码；返回 null 表示通过。</summary>
    public static string? ValidatePassword(string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return "请输入 root 密码。";
        }

        if (password.Length < AppConstants.MySqlPasswordMinLength)
        {
            return $"root 密码至少需要 {AppConstants.MySqlPasswordMinLength} 个字符。";
        }

        if (password.Length > AppConstants.MySqlPasswordMaxLength)
        {
            return $"root 密码不能超过 {AppConstants.MySqlPasswordMaxLength} 个字符。";
        }

        if (password.Any(char.IsControl))
        {
            return "root 密码不能包含换行、制表符等控制字符。";
        }

        return null;
    }

    /// <summary>
    /// 用户没有填写密码时生成一个随机强密码。
    /// 使用加密安全的随机数，字符集去掉了引号、反斜杠等需要 SQL 转义的字符。
    /// </summary>
    public static string GenerateDefaultPassword()
    {
        var alphabet = AppConstants.MySqlGeneratedPasswordAlphabet;
        var characters = new char[AppConstants.MySqlGeneratedPasswordLength];

        for (var index = 0; index < characters.Length; index++)
        {
            characters[index] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
        }

        return new string(characters);
    }

    public IReadOnlyList<LogFileInfo> GetLogFiles(InstalledService service)
    {
        var dataDirectory = GetDataDirectory(service);
        try
        {
            if (Directory.Exists(dataDirectory))
            {
                var files = Directory
                    .EnumerateFiles(
                        dataDirectory,
                        "*" + AppConstants.MySqlErrorLogExtension,
                        SearchOption.TopDirectoryOnly)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .Select(path => new LogFileInfo($"错误日志 ({Path.GetFileName(path)})", path))
                    .ToList();

                if (files.Count > 0)
                {
                    return files;
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"枚举 MySQL 日志失败：{dataDirectory}，{ex.Message}");
        }

        // 还没有日志时给出默认路径，日志窗口会显示“文件不存在”而不是空白。
        return
        [
            new LogFileInfo("错误日志", GetDefaultErrorLogPath(service))
        ];
    }

    /// <summary>
    /// mysqld 默认错误日志的文件名。MySQL 在 Windows 上默认使用“计算机名.err”，
    /// 启动参数和日志窗口都按同一规则计算，避免生成的日志与实际展示的路径不一致。
    /// </summary>
    private static string GetDefaultErrorLogFileName() =>
        Environment.MachineName + AppConstants.MySqlErrorLogExtension;

    private string GetDefaultErrorLogPath(InstalledService service) =>
        Path.Combine(GetDataDirectory(service), GetDefaultErrorLogFileName());

    // ------------------------------------------------------------ 运行状态

    public Task<bool> IsRunningAsync(InstalledService service) =>
        Task.Run(() =>
        {
            var processes = FindMySqlProcesses(service);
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

        if (!HasInitializedData(service.InstallPath))
        {
            return OperationResult.Fail(
                "MySQL 数据目录尚未初始化。请卸载后重新安装，或通过“本地导入”导入一个已经初始化的实例。");
        }

        var configPath = GetConfigPath(service);
        if (!File.Exists(configPath))
        {
            await WriteDefaultConfigAsync(service);
        }

        // 配置文件的 [mysqld] 端口才是真正监听的端口；外部修改配置后在这里同步界面端口。
        // ReadConfigContentAsync 会顺便纠正 BOM / UTF-16 等会导致 mysqld 直接退出的编码问题。
        try
        {
            var content = await ReadConfigContentAsync(configPath);
            if (TryGetServerPort(content, out var configPort) && configPort != service.Port)
            {
                service.Port = configPort;
                _repository.UpdateInstalledService(service);
            }
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"读取 MySQL 配置失败：{ex.Message}");
        }

        if (service.Port is < 1 or > 65535)
        {
            return OperationResult.Fail("MySQL 端口无效，请先修改端口后再启动。");
        }

        if (!_portService.IsPortAvailable(service.Port))
        {
            var owners = await _portService.GetPortOwnersAsync(service.Port);
            return OperationResult.Fail(
                $"端口 {service.Port} 已被占用，无法启动。{Environment.NewLine}{PortService.DescribeOwners(owners)}");
        }

        if (!EnsureRuntimeRoot(service, out var runtimeRoot, out var pathError))
        {
            return OperationResult.Fail(pathError);
        }

        try
        {
            // mysqld 的临时表、排序文件默认写到系统临时目录；先补齐安装目录内的 tmp 目录和 tmpdir，
            // 老版本安装的实例也会在下次启动时自动修正。
            await EnsureLocalTempAsync(service);

            // MySQL 8.x 提供 --validate-config；5.7 没有这个参数，只能直接启动。
            if (MySqlVersionPolicyRegistry.Resolve(service.Version).SupportsValidateConfig)
            {
                var validation = await RunMySqlProcessAsync(
                    service,
                    runtimeRoot,
                    BuildRuntimeArguments(service, runtimeRoot)
                        .Append("--validate-config")
                        .ToList(),
                    AppConstants.ConfigTestTimeoutMilliseconds,
                    CancellationToken.None);

                if (validation.ExitCode != 0)
                {
                    return OperationResult.Fail(
                        "MySQL 配置校验失败，请先检查配置文件（建议另存为 UTF-8 无 BOM）。" +
                        Environment.NewLine + Environment.NewLine + TrimOutput(validation.Output));
                }
            }

            var output = new ProcessOutputCollector();

            // 在启动进程之前先记住错误日志的末尾位置：之后只读取本次启动新增的内容，
            // 避免把上一次运行的“ready for connections”误判为本次启动成功。
            var logMonitor = new MySqlStartupLogMonitor(GetDefaultErrorLogPath(service));
            logMonitor.CaptureStartPosition();

            var process = StartServerProcess(service, runtimeRoot, output);
            if (process is null)
            {
                return OperationResult.Fail("无法启动 mysqld 进程。");
            }

            using (process)
            {
                var (ready, readyError) = await WaitForServerReadyAsync(
                    service,
                    process,
                    logMonitor,
                    AppConstants.MySqlStartTimeoutMilliseconds,
                    CancellationToken.None);

                if (!ready)
                {
                    KillProcessTree(process);
                    return OperationResult.Fail(
                        $"MySQL 启动失败：{readyError}" +
                        BuildStartFailureDetail(output.ToString()) +
                        await GetErrorLogHintAsync(service));
                }
            }

            return OperationResult.Ok($"MySQL 已启动，监听端口 {service.Port}。");
        }
        catch (Exception ex)
        {
            AppLog.Error($"启动 MySQL 失败：{service.InstallPath}", ex);
            return OperationResult.Fail($"启动 MySQL 失败：{ex.Message}");
        }
    }

    public async Task<OperationResult> StopAsync(InstalledService service)
    {
        if (!await IsRunningAsync(service))
        {
            return OperationResult.Ok("服务已经停止。");
        }

        // 先尝试通过 mysqladmin 正常关闭，让 InnoDB 完成刷盘；
        // 不知道密码（本地导入的已有实例）或密码已被外部修改时，退回强制结束进程。
        var credential = ReadStoredCredential(service);
        await TryShutdownWithAdminAsync(service, credential);

        if (await WaitUntilStoppedAsync(service, AppConstants.MySqlStopTimeoutMilliseconds))
        {
            return OperationResult.Ok("服务已停止。");
        }

        var remaining = FindMySqlProcesses(service);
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
            : OperationResult.Fail("未能停止 MySQL，可能仍有进程占用文件，请稍后重试。");
    }

    /// <summary>停止进程，用于卸载流程。</summary>
    public async Task<OperationResult> StopForUninstallAsync(InstalledService service) =>
        await StopAsync(service);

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
            return OperationResult.Fail("未找到 my.ini，请先重新安装或恢复配置文件。");
        }

        string originalContent;
        try
        {
            originalContent = await ReadConfigContentAsync(configPath);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"读取 MySQL 配置失败：{ex.Message}");
        }

        var updatedContent = ReplacePortInConfig(originalContent, newPort);
        try
        {
            await WriteConfigAsync(configPath, updatedContent);

            var validation = await ValidateConfigIfSupportedAsync(service);
            if (!validation.Success)
            {
                await WriteConfigAsync(configPath, originalContent);
                return OperationResult.Fail(
                    "新端口的配置未通过 MySQL 校验，已还原原配置。" +
                    Environment.NewLine + validation.Message);
            }

            service.Port = newPort;
            _repository.UpdateInstalledService(service);
            return OperationResult.Ok($"端口已修改为 {newPort}，启动服务后生效。");
        }
        catch (Exception ex)
        {
            AppLog.Error($"修改 MySQL 端口失败：{configPath}", ex);
            try
            {
                await WriteConfigAsync(configPath, originalContent);
            }
            catch
            {
                // 还原失败时保留原始异常。
            }

            return OperationResult.Fail($"修改端口失败：{ex.Message}");
        }
    }

    // ------------------------------------------------------------ 常用配置表单

    /// <summary>
    /// 读取常用配置表单的初始值。
    /// my.ini 中缺失的项返回 MySQL 的常见默认值，用户不修改就不会写回配置；
    /// root 密码来自本机加密凭据，读取失败（例如本地导入的实例）时显示为空。
    /// </summary>
    public async Task<(MySqlCommonSettings Settings, string? Error)> LoadCommonSettingsAsync(
        InstalledService service)
    {
        var settings = new MySqlCommonSettings
        {
            Port = service.Port,
            RootPassword = ReadStoredCredential(service) ?? string.Empty
        };

        var configPath = GetConfigPath(service);
        if (!File.Exists(configPath))
        {
            return (settings, "未找到 my.ini，请先重新安装或恢复配置文件。");
        }

        try
        {
            var content = await ReadConfigContentAsync(configPath);
            ApplyParsedSettings(settings, content, service);
            return (settings, null);
        }
        catch (Exception ex)
        {
            return (settings, $"读取 MySQL 配置失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 保存常用配置表单。流程与“保存并重启”一致，但会把所有失败都收回来：
    /// 1. 先校验输入，避免把明显错误的值写进 my.ini；
    /// 2. 服务运行时先停止，写入配置并通过 --validate-config 校验；
    /// 3. 原来在运行，或本次需要改密码时，自动启动服务验证新配置；
    /// 4. 启动或改密码失败时还原旧配置并尽量恢复到原来的运行状态。
    /// 密码留空表示不修改；修改密码使用本机凭据里的旧密码。
    /// </summary>
    public async Task<OperationResult> SaveCommonSettingsAsync(
        InstalledService service,
        MySqlCommonSettings settings)
    {
        if (ValidateCommonSettings(settings) is string validationError)
        {
            return OperationResult.Fail(validationError);
        }

        var configPath = GetConfigPath(service);
        if (!File.Exists(configPath))
        {
            return OperationResult.Fail("未找到 my.ini，请先重新安装或恢复配置文件。");
        }

        // MySQL 的密码不能通过配置清空，所以空输入框统一表示“不修改”。
        // 只有真正输入了不同的新密码，才需要检查账号范围和后续的改密流程。
        var storedPassword = ReadStoredCredential(service) ?? string.Empty;
        var passwordChanged = !string.IsNullOrEmpty(settings.RootPassword) &&
                              !string.Equals(settings.RootPassword, storedPassword, StringComparison.Ordinal);

        if (passwordChanged &&
            service.MySqlRootAccessScope == MySqlRootAccessScope.Unknown)
        {
            return OperationResult.Fail(
                "这个实例的 root 账号范围未知（通常是本地导入的实例），无法安全地只修改密码。" +
                "请先使用“修改密码”功能，选择允许的连接范围并设置密码。");
        }

        string originalContent;
        try
        {
            originalContent = await ReadConfigContentAsync(configPath);
        }
        catch (Exception ex)
        {
            return OperationResult.Fail($"读取 MySQL 配置失败：{ex.Message}");
        }

        var original = new MySqlCommonSettings
        {
            Port = service.Port,
            RootPassword = storedPassword
        };
        ApplyParsedSettings(original, originalContent, service);

        var portChanged = settings.Port != original.Port;

        if (portChanged)
        {
            if (!_portService.IsPortAvailable(settings.Port))
            {
                var owners = await _portService.GetPortOwnersAsync(settings.Port);
                return OperationResult.Fail(
                    $"端口 {settings.Port} 已被占用，请更换端口。" +
                    Environment.NewLine + PortService.DescribeOwners(owners));
            }
        }

        var changes = BuildCommonSettingsChanges(settings, original);
        if (changes.Count == 0 && !portChanged)
        {
            if (!passwordChanged)
            {
                return OperationResult.Ok("配置未发生变化。");
            }

            var passwordOnlyResult = await ChangeRootPasswordAsync(
                service,
                null,
                settings.RootPassword,
                service.MySqlRootAccessScope);
            return passwordOnlyResult.Success
                ? OperationResult.Ok(
                    passwordOnlyResult.Message + Environment.NewLine + "其他配置未发生变化。")
                : passwordOnlyResult;
        }

        var wasRunning = await IsRunningAsync(service);
        var startedForPassword = false;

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

        var updatedContent = ApplyServerOptionsInConfig(originalContent, changes);
        if (portChanged)
        {
            // 端口同时要更新 [client] 段，沿用现有“修改端口”的处理方式。
            updatedContent = ReplacePortInConfig(updatedContent, settings.Port);
        }

        try
        {
            await WriteConfigAsync(configPath, updatedContent);

            var validation = await ValidateConfigIfSupportedAsync(service);
            if (!validation.Success)
            {
                await RestoreConfigAndStateAsync(service, configPath, originalContent, original.Port, wasRunning);
                return OperationResult.Fail(
                    "新配置没有通过 MySQL 校验，已还原原配置。" +
                    Environment.NewLine + validation.Message);
            }

            if (portChanged)
            {
                service.Port = settings.Port;
                _repository.UpdateInstalledService(service);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error($"保存 MySQL 常用配置失败：{configPath}", ex);
            await RestoreConfigAndStateAsync(service, configPath, originalContent, original.Port, wasRunning);
            return OperationResult.Fail($"保存 MySQL 常用配置失败：{ex.Message}");
        }

        // 密码修改和启动验证都需要一个正在运行的实例。
        if (wasRunning || passwordChanged)
        {
            startedForPassword = !wasRunning;
            var startResult = await StartAsync(service);
            if (!startResult.Success)
            {
                await RestoreConfigAndStateAsync(service, configPath, originalContent, original.Port, wasRunning);
                return OperationResult.Fail(
                    "新配置已写入，但服务无法启动，已还原原配置。" +
                    Environment.NewLine + startResult.Message);
            }
        }

        if (passwordChanged)
        {
            var passwordResult = await ChangeRootPasswordAsync(
                service,
                null,
                settings.RootPassword,
                service.MySqlRootAccessScope);
            if (!passwordResult.Success)
            {
                await RestoreConfigAndStateAsync(service, configPath, originalContent, original.Port, wasRunning);
                return OperationResult.Fail(
                    "root 密码修改失败，常用配置已一并还原。" +
                    Environment.NewLine + passwordResult.Message);
            }
        }

        if (startedForPassword)
        {
            await StopAsync(service);
        }

        var summary = BuildCommonSettingsSummary(settings, changes.Count, portChanged, passwordChanged);
        var stateText = wasRunning
            ? " 服务已按新配置重启。"
            : startedForPassword
                ? " 密码已更新，服务已恢复为停止状态。"
                : " 服务当前未运行，启动后生效。";
        return OperationResult.Ok(summary + stateText);
    }

    /// <summary>把界面上的值转换成 my.ini 需要改动的选项；只包含真正变化的项。</summary>
    private static Dictionary<string, string?> BuildCommonSettingsChanges(
        MySqlCommonSettings settings,
        MySqlCommonSettings original)
    {
        var changes = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);

        if (settings.MaxConnections != original.MaxConnections)
        {
            changes[MaxConnectionsOption] = settings.MaxConnections.ToString(CultureInfo.InvariantCulture);
        }

        // 配置文件里不能出现 "64 M" 这种带空格的写法，保存前统一去掉空白。
        var packet = NormalizeSizeText(settings.MaxAllowedPacket);
        if (!string.Equals(packet, NormalizeSizeText(original.MaxAllowedPacket), StringComparison.OrdinalIgnoreCase))
        {
            changes[MaxAllowedPacketOption] = packet;
        }

        var characterSet = settings.CharacterSet.Trim();
        if (!string.Equals(characterSet, original.CharacterSet.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            changes[CharacterSetOption] = characterSet;
        }

        var collation = settings.Collation.Trim();
        if (!string.Equals(collation, original.Collation.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            changes[CollationOption] = collation;
        }

        var timeZone = settings.DefaultTimeZone.Trim();
        if (!string.Equals(timeZone, original.DefaultTimeZone.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            // 空字符串表示删除 default-time-zone，让 MySQL 回到使用系统时区。
            changes[DefaultTimeZoneOption] = timeZone.Length == 0 ? null : timeZone;
        }

        if (settings.SlowQueryLog != original.SlowQueryLog)
        {
            changes[SlowQueryLogOption] = settings.SlowQueryLog ? "1" : "0";
        }

        if (Math.Abs(settings.LongQueryTimeSeconds - original.LongQueryTimeSeconds) > 0.0001)
        {
            changes[LongQueryTimeOption] =
                settings.LongQueryTimeSeconds.ToString("0.###", CultureInfo.InvariantCulture);
        }

        return changes;
    }

    /// <summary>构造“保存成功”的提示，只列出用户实际改动的类别。</summary>
    private static string BuildCommonSettingsSummary(
        MySqlCommonSettings settings,
        int parameterCount,
        bool portChanged,
        bool passwordChanged)
    {
        var parts = new List<string>();
        if (portChanged)
        {
            parts.Add($"端口 {settings.Port}");
        }

        if (parameterCount > 0)
        {
            parts.Add("常用参数");
        }

        if (passwordChanged)
        {
            parts.Add("root 密码");
        }

        return $"已保存{string.Join("、", parts)}。";
    }

    /// <summary>校验常用配置表单；返回 null 表示通过。对话框在关闭前也会调用，避免无效值被提交。</summary>
    public static string? ValidateCommonSettings(MySqlCommonSettings settings)
    {
        if (settings.Port is < 1 or > 65535)
        {
            return "端口必须在 1 到 65535 之间。";
        }

        if (settings.MaxConnections is < 1 or > AppConstants.MySqlMaxConnectionsLimit)
        {
            return $"最大连接数必须在 1 到 {AppConstants.MySqlMaxConnectionsLimit} 之间。";
        }

        if (!TryParseByteSize(settings.MaxAllowedPacket, out var packetBytes))
        {
            return "最大数据包格式不正确。可以填写 64M、512M 或纯数字（单位字节）。";
        }

        if (packetBytes is < AppConstants.MySqlMaxAllowedPacketMinBytes or > AppConstants.MySqlMaxAllowedPacketMaxBytes)
        {
            return $"最大数据包必须在 1KB 到 1GB 之间，当前填写的是 {settings.MaxAllowedPacket.Trim()}。";
        }

        if (!IsValidIdentifier(settings.CharacterSet))
        {
            return "字符集只能包含字母、数字和下划线，例如 utf8mb4。";
        }

        if (!IsValidIdentifier(settings.Collation))
        {
            return "排序规则只能包含字母、数字和下划线，例如 utf8mb4_0900_ai_ci。";
        }

        if (!IsValidTimeZone(settings.DefaultTimeZone))
        {
            return "时区格式不正确。可以留空（使用系统时区）、填写 +08:00 这样的偏移，或 SYSTEM。";
        }

        if (settings.LongQueryTimeSeconds < 0 ||
            settings.LongQueryTimeSeconds > AppConstants.MySqlLongQueryTimeMaxSeconds)
        {
            return $"慢查询阈值必须在 0 到 {AppConstants.MySqlLongQueryTimeMaxSeconds} 秒之间。";
        }

        if (!string.IsNullOrEmpty(settings.RootPassword))
        {
            return ValidatePassword(settings.RootPassword);
        }

        return null;
    }

    private static bool IsValidIdentifier(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return value.All(character =>
            character is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_');
    }

    /// <summary>
    /// 校验 default-time-zone 的常用写法：空、SYSTEM、+08:00 偏移、Asia/Shanghai 这样的名称。
    /// 命名时区需要服务器提前导入时区表，否则启动校验会给出更明确的错误。
    /// </summary>
    private static bool IsValidTimeZone(string? value)
    {
        var text = value?.Trim() ?? string.Empty;
        if (text.Length == 0 || string.Equals(text, "SYSTEM", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (text[0] is '+' or '-')
        {
            return Regex.IsMatch(text, @"^[+-](0\d|1[0-3]):[0-5]\d$|^[+-]14:00$");
        }

        return Regex.IsMatch(text, @"^[A-Za-z_]+(/[A-Za-z_]+)?$");
    }

    /// <summary>
    /// 把 64M、512M、1048576 这样的写法换算成字节数。
    /// 支持 K / M / G 后缀（不区分大小写，可带 B），与 MySQL 的配置写法一致。
    /// </summary>
    public static bool TryParseByteSize(string? text, out long bytes)
    {
        bytes = 0;
        var value = text?.Trim() ?? string.Empty;
        if (value.Length == 0)
        {
            return false;
        }

        var multiplier = 1L;
        if (value.EndsWith("KB", StringComparison.OrdinalIgnoreCase))
        {
            multiplier = 1024L;
            value = value[..^2].TrimEnd();
        }
        else if (value.EndsWith("MB", StringComparison.OrdinalIgnoreCase))
        {
            multiplier = 1024L * 1024;
            value = value[..^2].TrimEnd();
        }
        else if (value.EndsWith("GB", StringComparison.OrdinalIgnoreCase))
        {
            multiplier = 1024L * 1024 * 1024;
            value = value[..^2].TrimEnd();
        }
        else
        {
            var suffix = char.ToUpperInvariant(value[^1]);
            if (suffix is 'K' or 'M' or 'G')
            {
                multiplier = suffix switch
                {
                    'K' => 1024L,
                    'M' => 1024L * 1024,
                    _ => 1024L * 1024 * 1024
                };
                value = value[..^1].TrimEnd();
            }
            else if (suffix == 'B')
            {
                value = value[..^1].TrimEnd();
            }
        }

        if (!decimal.TryParse(
                value,
                NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out var number) ||
            number <= 0)
        {
            return false;
        }

        try
        {
            bytes = checked((long)(number * multiplier));
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    /// <summary>把 my.ini 中的值填入表单对象；缺失项保留模型里的默认值。</summary>
    private static void ApplyParsedSettings(
        MySqlCommonSettings settings,
        string content,
        InstalledService service)
    {
        settings.Port = TryGetServerPort(content, out var port) ? port : service.Port;

        if (TryGetServerOption(content, MaxConnectionsOption, out var maxConnections) &&
            int.TryParse(maxConnections, NumberStyles.Integer, CultureInfo.InvariantCulture, out var connections) &&
            connections is >= 1 and <= AppConstants.MySqlMaxConnectionsLimit)
        {
            settings.MaxConnections = connections;
        }

        if (TryGetServerOption(content, MaxAllowedPacketOption, out var packet) &&
            packet.Length > 0)
        {
            settings.MaxAllowedPacket = packet;
        }

        if (TryGetServerOption(content, CharacterSetOption, out var characterSet) &&
            IsValidIdentifier(characterSet))
        {
            settings.CharacterSet = characterSet;
        }

        if (TryGetServerOption(content, CollationOption, out var collation) &&
            IsValidIdentifier(collation))
        {
            settings.Collation = collation;
        }
        else
        {
            // my.ini 没写排序规则时，实际生效的是版本策略里的服务器默认排序规则。
            settings.Collation = MySqlVersionPolicyRegistry.Resolve(service.Version).ServerCollation;
        }

        if (TryGetServerOption(content, DefaultTimeZoneOption, out var timeZone))
        {
            settings.DefaultTimeZone = timeZone;
        }

        if (TryGetServerOption(content, SlowQueryLogOption, out var slowQueryLog))
        {
            settings.SlowQueryLog = IsTruthy(slowQueryLog);
        }

        if (TryGetServerOption(content, LongQueryTimeOption, out var longQueryTime) &&
            double.TryParse(
                longQueryTime,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var seconds) &&
            seconds >= 0)
        {
            settings.LongQueryTimeSeconds = seconds;
        }

        // 读取到异常值时保留界面默认值，用户看到后可以直接改成合法值。
        if (settings.MaxAllowedPacket.Length == 0)
        {
            settings.MaxAllowedPacket = AppConstants.MySqlDefaultMaxAllowedPacket;
        }

        if (settings.CharacterSet.Length == 0)
        {
            settings.CharacterSet = AppConstants.MySqlDefaultCharacterSet;
        }
    }

    private static bool IsTruthy(string value) =>
        string.Equals(value, "1", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(value, "ON", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(value, "TRUE", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 读取 [mysqld] 段中某个选项的最后一次出现。
    /// MySQL 对重复选项采用“后者覆盖前者”，并且选项名里的 - 和 _ 等价。
    /// </summary>
    public static bool TryGetServerOption(string content, string optionName, out string value)
    {
        value = string.Empty;
        var target = NormalizeOptionName(optionName);
        var inMySqldSection = false;
        var found = false;

        foreach (var rawLine in SplitConfigLines(content))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';'))
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                inMySqldSection = string.Equals(line, "[mysqld]", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!inMySqldSection || !TrySplitOption(line, out var name, out var rawValue))
            {
                continue;
            }

            if (!string.Equals(NormalizeOptionName(name), target, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            value = Unquote(StripInlineComment(rawValue));
            found = true;
        }

        return found;
    }

    /// <summary>
    /// 更新 [mysqld] 段中的若干选项：
    /// 每个选项的所有旧行都会被删除，然后在段首插入一行新值；
    /// 值为 null 表示删除该选项。其它配置行和注释保持原样。
    /// </summary>
    public static string ApplyServerOptionsInConfig(
        string content,
        IReadOnlyDictionary<string, string?> options)
    {
        if (options.Count == 0)
        {
            return content;
        }

        var normalizedOptions = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in options)
        {
            normalizedOptions[NormalizeOptionName(pair.Key)] = pair.Value;
        }

        var lines = SplitConfigLines(content);
        var inMySqldSection = false;
        var result = new List<string>(lines.Count + normalizedOptions.Count);

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith('[') && trimmed.EndsWith(']'))
            {
                inMySqldSection = string.Equals(trimmed, "[mysqld]", StringComparison.OrdinalIgnoreCase);
                result.Add(line);
                continue;
            }

            if (inMySqldSection &&
                TrySplitOption(trimmed, out var name, out _) &&
                normalizedOptions.ContainsKey(NormalizeOptionName(name)))
            {
                continue;
            }

            result.Add(line);
        }

        var additions = normalizedOptions
            .Where(pair => pair.Value is not null)
            .Select(pair => $"{pair.Key}={pair.Value}")
            .ToList();

        if (additions.Count > 0)
        {
            var sectionIndex = result.FindIndex(line =>
                string.Equals(line.Trim(), "[mysqld]", StringComparison.OrdinalIgnoreCase));

            if (sectionIndex >= 0)
            {
                result.InsertRange(sectionIndex + 1, additions);
            }
            else
            {
                result.InsertRange(0, ["[mysqld]", .. additions, string.Empty]);
            }
        }

        return NormalizeLineEndings(string.Join('\n', result));
    }

    private static bool TrySplitOption(string line, out string name, out string value)
    {
        name = string.Empty;
        value = string.Empty;
        var separator = line.IndexOf('=');
        if (separator <= 0)
        {
            return false;
        }

        name = line[..separator].Trim();
        value = line[(separator + 1)..].Trim();
        return name.Length > 0;
    }

    private static string NormalizeOptionName(string name) =>
        name.Trim().Replace('_', '-');

    /// <summary>去掉大小设置中的空白，例如把 “64 MB” 规范成 “64MB”。</summary>
    private static string NormalizeSizeText(string value) =>
        string.Concat(value.Where(character => !char.IsWhiteSpace(character)));

    private static string StripInlineComment(string value)
    {
        var commentIndex = value.IndexOfAny(['#', ';']);
        return commentIndex >= 0 ? value[..commentIndex].Trim() : value.Trim();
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
    /// 配置写入或启动失败时，还原 my.ini 和端口元数据，并尽量恢复原来的运行状态：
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
                AppLog.Warn($"还原 MySQL 配置后重新启动失败：{restart.Message}");
            }
        }
    }

    /// <summary>保存 my.ini；8.x 会先执行 --validate-config，失败时自动还原。</summary>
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
            return OperationResult.Fail("只允许编辑 MySQL 安装目录内的配置文件。");
        }

        // 编辑器里粘贴的内容可能带 BOM 字符，写盘前统一清掉；换行统一为 CRLF。
        content = NormalizeLineEndings(content.TrimStart('\uFEFF'));
        string? originalContent = null;

        try
        {
            if (File.Exists(normalizedPath))
            {
                originalContent = await ReadConfigContentAsync(normalizedPath);
            }

            await WriteConfigAsync(normalizedPath, content);

            var validation = await ValidateConfigIfSupportedAsync(service);
            if (!validation.Success)
            {
                await TryRestoreConfigAsync(normalizedPath, originalContent);
                return OperationResult.Fail(
                    "配置未通过 MySQL 校验，修改未保存。" +
                    Environment.NewLine + validation.Message);
            }

            // 主配置的 [mysqld] 端口才是界面显示的端口；服务停止时同步这个元数据。
            if (string.Equals(
                    normalizedPath,
                    Path.GetFullPath(GetConfigPath(service)),
                    StringComparison.OrdinalIgnoreCase) &&
                TryGetServerPort(content, out var parsedPort) &&
                parsedPort != service.Port &&
                !await IsRunningAsync(service))
            {
                service.Port = parsedPort;
                _repository.UpdateInstalledService(service);
            }

            return OperationResult.Ok(
                MySqlVersionPolicyRegistry.Resolve(service.Version).SupportsValidateConfig
                    ? "配置已保存并通过校验。"
                    : "配置已保存。");
        }
        catch (Exception ex)
        {
            AppLog.Error($"保存 MySQL 配置失败：{normalizedPath}", ex);
            await TryRestoreConfigAsync(normalizedPath, originalContent);
            return OperationResult.Fail($"保存配置失败：{ex.Message}");
        }
    }

    /// <summary>
    /// MySQL 不能像 Nginx 那样在线重载 my.ini。服务运行时直接重启进程，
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

    // ------------------------------------------------------------ 安装初始化

    /// <summary>
    /// 安装尾声：生成 / 更新 my.ini，首次安装时初始化数据目录并设置 root 密码。
    /// 本地导入已有 data 目录时只保留原数据，不会重置密码。
    /// </summary>
    public async Task<OperationResult> PrepareInstallAsync(
        InstalledService service,
        MySqlInstallOptions options,
        IProgress<InstallProgressInfo>? progress,
        CancellationToken cancellationToken)
    {
        var configPath = GetConfigPath(service);
        var dataDirectory = GetDataDirectory(service);
        var dataExistedBefore = Directory.Exists(dataDirectory);
        var dataHadEntries = dataExistedBefore &&
                             Directory.EnumerateFileSystemEntries(dataDirectory).Any();
        var configExistedBefore = File.Exists(configPath);
        var initialized = HasInitializedData(service.InstallPath);

        try
        {
            if (initialized)
            {
                progress?.Report(new InstallProgressInfo(
                    InstallPhase.Finalizing,
                    "检测到已有数据目录，正在保留原有实例…"));

                if (!configExistedBefore)
                {
                    await WriteDefaultConfigAsync(service);
                }
                else
                {
                    await EnsurePortInConfigAsync(service);
                }

                // 本地导入的实例也要把临时文件限制在安装目录内。
                await EnsureLocalTempAsync(service);

                // 已有实例的 root 账号范围无法安全推断，只能沿用；密码也许是从其他
                // MyEnv 安装目录复制过来的，凭据文件仍在 data 下，可以尝试读取。
                service.MySqlRootAccessScope = MySqlRootAccessScope.Unknown;
                service.HasStoredMySqlRootPassword = ReadStoredCredential(service) is not null;
                service.MySqlActualVersion = string.Empty;

                return OperationResult.Ok(
                    "检测到已有 data 数据目录，已保留原有数据与 root 密码。");
            }

            var passwordError = ValidatePassword(options.RootPassword);
            if (passwordError is not null)
            {
                return OperationResult.Fail(
                    passwordError +
                    " 如果本地目录中已有 data 数据目录，则无需填写密码；首次初始化必须设置密码。");
            }

            if (!configExistedBefore)
            {
                await WriteDefaultConfigAsync(service);
            }
            else
            {
                await EnsurePortInConfigAsync(service);
            }

            if (!EnsureRuntimeRoot(service, out var runtimeRoot, out var pathError))
            {
                return OperationResult.Fail(pathError);
            }

            // tmpdir 必须在配置校验和初始化建库之前真实存在，
            // 否则 mysqld 会在第一次使用临时文件时才发现路径不可用。
            await EnsureLocalTempAsync(service);

            // 8.x / 9.x 支持 --validate-config，在初始化数据目录之前先让 mysqld 检查一遍 my.ini。
            // 这样配置语法或编码有问题时会得到明确提示，而不是在建库阶段只看到
            // “Fatal error in defaults handling” 后留下一个半成品目录。
            var configValidation = await ValidateConfigIfSupportedAsync(service);
            if (!configValidation.Success)
            {
                CleanupFailedInstall(service, configExistedBefore, dataHadEntries);
                return OperationResult.Fail(
                    "MySQL 配置校验失败，安装已取消。请检查 my.ini 的语法；" +
                    "如果文件来自其他编辑器，请另存为 UTF-8（无 BOM）。" +
                    Environment.NewLine + Environment.NewLine + configValidation.Message);
            }

            progress?.Report(new InstallProgressInfo(
                InstallPhase.Finalizing,
                "正在初始化 MySQL 数据目录…"));

            if (!Directory.Exists(dataDirectory))
            {
                Directory.CreateDirectory(dataDirectory);
            }

            var initArguments = new List<string>(BuildRuntimeArguments(service, runtimeRoot));
            initArguments.Add("--initialize-insecure");
            initArguments.Add("--console");

            var initResult = await RunMySqlProcessAsync(
                service,
                runtimeRoot,
                initArguments,
                AppConstants.MySqlInitializeTimeoutMilliseconds,
                cancellationToken);

            if (initResult.ExitCode != 0 || !HasInitializedData(service.InstallPath))
            {
                CleanupFailedInstall(service, configExistedBefore, dataHadEntries);
                return OperationResult.Fail(
                    "初始化 MySQL 数据目录失败。" +
                    Environment.NewLine +
                    "如果上方输出包含“Found option without preceding group”，通常表示 my.ini 带有 BOM 或编码不正确。" +
                    Environment.NewLine + Environment.NewLine + TrimOutput(initResult.Output));
            }

            progress?.Report(new InstallProgressInfo(
                InstallPhase.Finalizing,
                "正在首次启动 MySQL 并设置 root 密码…"));

            var startResult = await StartAsync(service);
            if (!startResult.Success)
            {
                CleanupFailedInstall(service, configExistedBefore, dataHadEntries);
                return startResult;
            }

            var setupCompleted = false;
            try
            {
                var (applyResult, actualVersion) = await ApplyRootCredentialsAsync(
                    service,
                    options.RootPassword,
                    options.RootAccessScope,
                    cancellationToken);

                if (!applyResult.Success)
                {
                    return applyResult;
                }

                StoreCredential(service, options.RootPassword);
                service.MySqlRootAccessScope = options.RootAccessScope;
                service.HasStoredMySqlRootPassword = ReadStoredCredential(service) is not null;
                service.MySqlActualVersion = actualVersion ?? string.Empty;
                _repository.UpdateInstalledService(service);

                progress?.Report(new InstallProgressInfo(
                    InstallPhase.Finalizing,
                    "root 密码已设置，正在停止临时实例…"));

                var stopResult = await StopAsync(service);
                if (!stopResult.Success)
                {
                    await ForceStopAsync(service);
                }

                setupCompleted = true;
                var versionText = string.IsNullOrWhiteSpace(actualVersion)
                    ? string.Empty
                    : $"（服务器版本 {actualVersion}）";
                return OperationResult.Ok(
                    options.RootAccessScope == MySqlRootAccessScope.AnyHost
                        ? $"已初始化数据目录，root 密码已设置，允许从任意主机连接{versionText}。"
                        : $"已初始化数据目录，root 密码已设置，仅允许本机连接{versionText}。");
            }
            finally
            {
                // 任何一步失败都要确保临时启动的 mysqld 不会留在后台；
                // 停止后再清理本次生成的数据，避免边运行边删除文件。
                if (await IsRunningAsync(service))
                {
                    await ForceStopAsync(service);
                }

                if (!setupCompleted)
                {
                    CleanupFailedInstall(service, configExistedBefore, dataHadEntries);
                }
            }
        }
        catch (OperationCanceledException)
        {
            await ForceStopAsync(service);
            CleanupFailedInstall(service, configExistedBefore, dataHadEntries);
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Error($"初始化 MySQL 失败：{service.InstallPath}", ex);
            await ForceStopAsync(service);
            CleanupFailedInstall(service, configExistedBefore, dataHadEntries);
            return OperationResult.Fail($"初始化 MySQL 失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 修改 root 密码和允许连接的来源范围。
    /// 服务未运行时会在操作期间临时启动，完成后再恢复为停止状态。
    /// 不同 MySQL 版本的认证插件不同：5.7 显式使用 mysql_native_password，
    /// 8.4 / 9.7 使用默认的 caching_sha2_password。
    /// </summary>
    public async Task<OperationResult> ChangeRootPasswordAsync(
        InstalledService service,
        string? currentPassword,
        string newPassword,
        MySqlRootAccessScope accessScope)
    {
        var passwordError = ValidatePassword(newPassword);
        if (passwordError is not null)
        {
            return OperationResult.Fail(passwordError);
        }

        if (accessScope == MySqlRootAccessScope.Unknown)
        {
            return OperationResult.Fail("请选择 root 允许连接的来源范围。");
        }

        var startedByUs = false;
        if (!await IsRunningAsync(service))
        {
            var startResult = await StartAsync(service);
            if (!startResult.Success)
            {
                return OperationResult.Fail(
                    "修改密码需要先启动 MySQL，但启动失败。" +
                    Environment.NewLine + startResult.Message);
            }

            startedByUs = true;
        }

        try
        {
            var effectiveCurrentPassword = !string.IsNullOrEmpty(currentPassword)
                ? currentPassword
                : ReadStoredCredential(service) ?? string.Empty;

            var (applyResult, actualVersion) = await ApplyRootCredentialsAsync(
                service,
                newPassword,
                accessScope,
                CancellationToken.None,
                effectiveCurrentPassword);

            if (!applyResult.Success)
            {
                return applyResult;
            }

            StoreCredential(service, newPassword);
            service.MySqlRootAccessScope = accessScope;
            service.HasStoredMySqlRootPassword = ReadStoredCredential(service) is not null;
            service.MySqlActualVersion = actualVersion ?? service.MySqlActualVersion;
            _repository.UpdateInstalledService(service);

            var scopeText = accessScope == MySqlRootAccessScope.AnyHost
                ? "root 现在允许从任意主机连接（%）"
                : "root 现在仅允许本机连接（127.0.0.1）";
            return OperationResult.Ok($"root 密码已修改，{scopeText}。");
        }
        finally
        {
            if (startedByUs)
            {
                await StopAsync(service);
            }
        }
    }

    // ------------------------------------------------------------ 启动辅助

    private static bool EnsureRuntimeRoot(
        InstalledService service,
        out string runtimeRoot,
        out string error)
    {
        runtimeRoot = AppPaths.NormalizeDirectory(service.InstallPath);
        error = string.Empty;

        if (IsPathSupported(service.Version, runtimeRoot))
        {
            return true;
        }

        error = BuildUnsupportedPathMessage(service.Version, runtimeRoot);
        return false;
    }

    private Process? StartServerProcess(
        InstalledService service,
        string runtimeRoot,
        ProcessOutputCollector output)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = Path.Combine(
                runtimeRoot,
                AppConstants.MySqlBinFolderName,
                GetExecutableFileName(service)),
            WorkingDirectory = runtimeRoot,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var argument in BuildRuntimeArguments(service, runtimeRoot))
        {
            startInfo.ArgumentList.Add(argument);
        }

        // 不要使用 --console：Windows 上它会覆盖错误日志文件设置，data 目录里不会生成 .err，
        // 日志窗口和启动失败提示都读不到内容。显式写到安装目录的 data 下，既能让日志窗口查看，
        // 也能在启动失败时由 GetErrorLogHintAsync 读取最后几行。
        startInfo.ArgumentList.Add(
            $"--log-error={ToMySqlDirectory(runtimeRoot)}{AppConstants.MySqlDataFolderName}/{GetDefaultErrorLogFileName()}");

        var process = new Process { StartInfo = startInfo };
        process.OutputDataReceived += (_, args) => output.Append(args.Data);
        process.ErrorDataReceived += (_, args) => output.Append(args.Data);
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        return process;
    }

    /// <summary>
    /// mysqld 的公共运行参数。所有路径都使用安装目录的绝对路径；
    /// 调用前已经由 EnsureRuntimeRoot 确认该版本支持这个路径。
    /// </summary>
    private static List<string> BuildRuntimeArguments(
        InstalledService service,
        string runtimeRoot)
    {
        // 注意结尾斜杠：下面的参数都是“目录 + 文件名”直接拼接的，
        // EnsureRuntimeRoot 返回的路径去掉了结尾分隔符，若这里不补回，
        // mysqld 会去找 .../9.7.4my.ini 这种不存在的文件并提示
        // “Fatal error in defaults handling. Program aborted!”。
        var root = ToMySqlDirectory(runtimeRoot);
        return
        [
            $"--defaults-file={root}{AppConstants.MySqlConfigFileName}",
            $"--basedir={root}",
            $"--datadir={root}{AppConstants.MySqlDataFolderName}"
        ];
    }

    private async Task<(bool Ready, string? Error)> WaitForServerReadyAsync(
        InstalledService service,
        Process process,
        MySqlStartupLogMonitor logMonitor,
        int timeoutMilliseconds,
        CancellationToken cancellationToken)
    {
        var startedAt = DateTime.UtcNow;
        var deadline = startedAt.AddMilliseconds(timeoutMilliseconds);
        var lastProgressAt = startedAt;

        while (DateTime.UtcNow < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (process.HasExited)
            {
                // 等异步输出回调把最后几行读完。
                process.WaitForExit();
                return (false, $"mysqld 启动后立即退出（退出代码 {process.ExitCode}）。");
            }

            // mysqld 在 Windows 上不往 stdout 写启动过程，真正有用的信息在错误日志里。
            // 边等边读日志，可以立刻发现“实际端口不一致”或致命错误，而不是干等到超时。
            var newLines = logMonitor.ReadNewLines();
            if (newLines.Count > 0)
            {
                lastProgressAt = DateTime.UtcNow;
                var logError = InspectStartupLog(service.Port, newLines, out var logReady);
                if (logReady)
                {
                    return (true, null);
                }

                if (logError is not null)
                {
                    return (false, logError);
                }
            }

            if (await CanConnectAsync(service.Port, 500, cancellationToken))
            {
                return (true, null);
            }

            // 日志长时间没有新增、端口也没有起来，通常是进程卡住或日志路径不可写；
            // 提前失败并给出原因，避免用户对着按钮等满 60 秒。
            if (DateTime.UtcNow - lastProgressAt >=
                TimeSpan.FromMilliseconds(AppConstants.MySqlStartupNoProgressTimeoutMilliseconds))
            {
                return (false,
                    $"启动后 {AppConstants.MySqlStartupNoProgressTimeoutMilliseconds / 1000} 秒内没有新的日志输出，" +
                    $"也没有检测到端口 {service.Port} 监听，已提前停止等待。");
            }

            await Task.Delay(AppConstants.MySqlStartupLogPollIntervalMilliseconds, cancellationToken);
        }

        return (false, $"等待 {timeoutMilliseconds / 1000} 秒后仍未检测到 MySQL 监听端口 {service.Port}。");
    }

    /// <summary>
    /// 检查本次启动新增的日志行：
    /// 1. 出现“ready for connections”且端口一致 → 启动成功；
    /// 2. 实际端口与配置不一致，或端口为 0（没有开启 TCP）→ 立刻失败；
    /// 3. 出现致命关键字 → 立刻失败，并把日志行带回界面。
    /// </summary>
    private static string? InspectStartupLog(
        int expectedPort,
        IReadOnlyList<string> lines,
        out bool ready)
    {
        ready = false;
        string? error = null;

        foreach (var line in lines)
        {
            var match = ReadyForConnectionsRegex.Match(line);
            if (match.Success)
            {
                var actualPort = int.Parse(match.Groups["port"].Value);
                if (actualPort == expectedPort)
                {
                    ready = true;
                }
                else if (actualPort == 0)
                {
                    // 端口 0 表示 mysqld 启动了但没有开启 TCP 监听，
                    // 常见原因是配置里写了 skip-networking，这不是端口冲突。
                    error =
                        "MySQL 已启动，但没有开启 TCP 监听（实际端口为 0）。" +
                        Environment.NewLine +
                        "请检查 my.ini 中是否设置了 skip-networking 或 port=0。";
                }
                else
                {
                    error =
                        $"MySQL 实际监听的端口是 {actualPort}，与配置端口 {expectedPort} 不一致。" +
                        Environment.NewLine +
                        "请检查 my.ini 中是否存在重复的 [mysqld] 段或 port 配置，然后重新保存端口。";
                }

                continue;
            }

            if (error is not null)
            {
                continue;
            }

            if (MySqlStartupFatalMarkers.Any(marker =>
                    line.Contains(marker, StringComparison.OrdinalIgnoreCase)))
            {
                error = $"mysqld 启动时报告错误：{TrimLogLine(line)}";
            }
        }

        return error;
    }

    private static string TrimLogLine(string line)
    {
        const int maxLength = 300;
        var trimmed = line.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength] + "…";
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

    private async Task TryShutdownWithAdminAsync(
        InstalledService service,
        string? password)
    {
        var clientRoot = AppPaths.NormalizeDirectory(service.InstallPath);
        var adminPath = Path.Combine(
            clientRoot,
            AppConstants.MySqlBinFolderName,
            AppConstants.MySqlAdminFileName);

        if (!File.Exists(adminPath))
        {
            return;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = adminPath,
            WorkingDirectory = clientRoot,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        // --no-defaults 必须是第一个参数，否则客户端可能读取系统级的 my.ini。
        foreach (var argument in new[]
                 {
                     "--no-defaults",
                     "--protocol=TCP",
                     "-h", "127.0.0.1",
                     "-P", service.Port.ToString(),
                     "-u", "root",
                     "--connect-timeout=5"
                 })
        {
            startInfo.ArgumentList.Add(argument);
        }

        // 密码不放在命令行里：有凭据时通过 MYSQL_PWD 传给客户端；
        // 没有凭据时用 --password= 显式表示空密码，避免 mysqladmin 弹出交互提示。
        if (password is null)
        {
            startInfo.ArgumentList.Add("--password=");
        }
        else
        {
            startInfo.Environment["MYSQL_PWD"] = password;
        }

        startInfo.ArgumentList.Add("shutdown");

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return;
            }

            using var timeoutSource = new CancellationTokenSource(AppConstants.ProcessStopWaitMilliseconds);
            try
            {
                await process.WaitForExitAsync(timeoutSource.Token);
            }
            catch (OperationCanceledException)
            {
                KillProcessTree(process);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"mysqladmin 关闭 MySQL 失败：{ex.Message}");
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

    private async Task ForceStopAsync(InstalledService service)
    {
        var processes = FindMySqlProcesses(service);
        try
        {
            foreach (var process in processes)
            {
                KillProcessTree(process);
            }
        }
        finally
        {
            foreach (var process in processes)
            {
                process.Dispose();
            }
        }

        await WaitUntilStoppedAsync(service, AppConstants.ProcessStopWaitMilliseconds);
    }

    private List<Process> FindMySqlProcesses(InstalledService service)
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
                if (IsExecutableInsideInstall(executablePath, service))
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

    /// <summary>判断进程可执行文件是否位于当前安装目录内。</summary>
    private static bool IsExecutableInsideInstall(
        string? executablePath,
        InstalledService service)
    {
        return !string.IsNullOrWhiteSpace(executablePath) &&
               FileSystemHelper.IsPathInside(executablePath, service.InstallPath);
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
            AppLog.Warn($"强制结束 mysqld 进程失败：{ex.Message}");
        }
    }

    // ------------------------------------------------------------ 账号与 SQL

    private async Task<(OperationResult Result, string? ActualVersion)> ApplyRootCredentialsAsync(
        InstalledService service,
        string newPassword,
        MySqlRootAccessScope accessScope,
        CancellationToken cancellationToken,
        string currentPassword = "")
    {
        var sql = BuildRootCredentialSql(service.Version, newPassword, accessScope);
        var result = await RunMysqlClientAsync(service, sql, currentPassword, cancellationToken);

        if (result.ExitCode != 0)
        {
            return (
                OperationResult.Fail(
                    "设置 root 密码失败。" +
                    Environment.NewLine +
                    "如果这是本地导入的已有实例，或 root 密码在外部被修改过，请填写当前密码后重试。" +
                    Environment.NewLine + Environment.NewLine + TrimOutput(result.Output)),
                null);
        }

        // 用新密码再连接一次，确认账号确实可用，避免保存了密码却无法登录。
        var verify = await RunMysqlClientAsync(
            service,
            "SELECT CURRENT_USER();",
            newPassword,
            cancellationToken);

        if (verify.ExitCode != 0)
        {
            return (
                OperationResult.Fail(
                    "root 密码已写入，但使用新密码验证登录失败。" +
                    Environment.NewLine + TrimOutput(verify.Output)),
                null);
        }

        // 除了登录成功，还要确认服务器实际版本与安装记录一致。
        // 这一步可以拦住“目录是 9.7.4、安装记录却写成 8.4.13”这类会导致后续操作全部错位的问题。
        var versionQuery = await RunMysqlClientAsync(
            service,
            "SELECT VERSION();",
            newPassword,
            cancellationToken);

        if (versionQuery.ExitCode != 0)
        {
            return (
                OperationResult.Fail(
                    "root 密码验证成功，但读取 MySQL 服务器版本失败。" +
                    Environment.NewLine + TrimOutput(versionQuery.Output)),
                null);
        }

        var actualVersion = ExtractServerVersion(versionQuery.Output);
        if (string.IsNullOrWhiteSpace(actualVersion))
        {
            return (
                OperationResult.Fail(
                    "root 密码验证成功，但无法从服务器输出中识别版本号。" +
                    Environment.NewLine + TrimOutput(versionQuery.Output)),
                null);
        }

        if (!VersionText.Matches(actualVersion, service.Version))
        {
            return (
                OperationResult.Fail(
                    $"MySQL 实际运行的版本为 {actualVersion}，与安装记录的 {service.Version} 不一致。" +
                    Environment.NewLine +
                    "这通常说明安装包与安装记录不匹配。为避免数据目录被错误版本初始化，已取消本次安装。"),
                actualVersion);
        }

        return (OperationResult.Ok("root 账号设置成功。"), actualVersion);
    }

    /// <summary>从 mysql 客户端的 SELECT VERSION(); 输出中提取版本号。</summary>
    private static string? ExtractServerVersion(string output)
    {
        var match = ServerVersionRegex.Match(output);
        return match.Success ? match.Groups["version"].Value : VersionText.Normalize(output);
    }

    /// <summary>
    /// 生成设置密码与来源范围的 SQL。
    /// 密码使用 SQL 字符串转义，避免单引号 / 反斜杠破坏语句；
    /// 账号范围只允许 LocalOnly / AnyHost 两个固定分支，不接受来自界面的任意 SQL。
    /// </summary>
    private static string BuildRootCredentialSql(
        string version,
        string newPassword,
        MySqlRootAccessScope accessScope)
    {
        var password = QuoteSqlString(newPassword);
        var policy = MySqlVersionPolicyRegistry.Resolve(version);
        var plugin = string.IsNullOrWhiteSpace(policy.PasswordPlugin)
            ? string.Empty
            : $" WITH {policy.PasswordPlugin}";

        var builder = new StringBuilder();
        builder.AppendLine($"ALTER USER 'root'@'localhost' IDENTIFIED{plugin} BY '{password}';");

        if (accessScope == MySqlRootAccessScope.AnyHost)
        {
            builder.AppendLine(
                $"CREATE USER IF NOT EXISTS 'root'@'%' IDENTIFIED{plugin} BY '{password}';");
            builder.AppendLine($"ALTER USER 'root'@'%' IDENTIFIED{plugin} BY '{password}';");
            builder.AppendLine(
                "GRANT ALL PRIVILEGES ON *.* TO 'root'@'%' WITH GRANT OPTION;");
        }
        else
        {
            // 只保留本机账号：删除可能存在的任意主机账号。
            builder.AppendLine("DROP USER IF EXISTS 'root'@'%';");
        }

        builder.AppendLine("FLUSH PRIVILEGES;");
        return builder.ToString();
    }

    private static string QuoteSqlString(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("'", "\\'", StringComparison.Ordinal);

    private async Task<(int ExitCode, string Output)> RunMysqlClientAsync(
        InstalledService service,
        string sql,
        string password,
        CancellationToken cancellationToken)
    {
        var clientRoot = AppPaths.NormalizeDirectory(service.InstallPath);
        var clientPath = Path.Combine(
            clientRoot,
            AppConstants.MySqlBinFolderName,
            AppConstants.MySqlClientFileName);

        if (!File.Exists(clientPath))
        {
            return (-1, $"未找到 {AppConstants.MySqlClientFileName}，无法执行账号设置。");
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = clientPath,
            WorkingDirectory = clientRoot,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        AddClientArguments(startInfo, service.Port);

        if (string.IsNullOrEmpty(password))
        {
            startInfo.ArgumentList.Add("--password=");
        }
        else
        {
            startInfo.Environment["MYSQL_PWD"] = password;
        }

        try
        {
            using var process = new Process { StartInfo = startInfo };
            process.Start();

            await process.StandardInput.WriteAsync(sql);
            await process.StandardInput.FlushAsync(cancellationToken);
            process.StandardInput.Close();

            var outputTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);

            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(AppConstants.MySqlClientTimeoutMilliseconds);

            try
            {
                await process.WaitForExitAsync(timeoutSource.Token);
            }
            catch (OperationCanceledException)
            {
                KillProcessTree(process);
                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                return (-1, "执行 MySQL 命令超时。");
            }

            var output = ((await outputTask) + Environment.NewLine + (await errorTask)).Trim();
            return (process.ExitCode, output);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Error($"执行 MySQL 客户端命令失败：{clientPath}", ex);
            return (-1, ex.Message);
        }
    }

    private static void AddClientArguments(ProcessStartInfo startInfo, int port)
    {
        // --no-defaults 必须放在第一个参数，避免客户端读取系统级的 my.ini。
        foreach (var argument in new[]
                 {
                     "--no-defaults",
                     "--protocol=TCP",
                     "-h", "127.0.0.1",
                     "-P", port.ToString(),
                     "-u", "root",
                     "--default-character-set=utf8mb4",
                     "--connect-timeout=10"
                 })
        {
            startInfo.ArgumentList.Add(argument);
        }
    }

    // ------------------------------------------------------------ my.ini

    private async Task WriteDefaultConfigAsync(InstalledService service)
    {
        var content = BuildDefaultConfig(service.Version, service.Port, service.InstallPath);
        await WriteConfigAsync(GetConfigPath(service), content);
    }

    private static string BuildDefaultConfig(string version, int port, string installPath)
    {
        // 版本差异集中在策略类里：字符集排序规则、认证插件、X Protocol 是否关闭。
        var policy = MySqlVersionPolicyRegistry.Resolve(version);
        var builder = new StringBuilder();
        builder.AppendLine("# Generated by MyEnv. Data stays in the local data folder.");
        builder.AppendLine("# This MySQL instance runs as a normal process, not a Windows service.");
        builder.AppendLine("[mysqld]");
        builder.AppendLine($"port={port}");

        // 显式指定安装目录内的 tmpdir，避免临时表 / 排序文件写到系统临时目录。
        builder.AppendLine($"tmpdir=\"{BuildTempDirectoryOptionValue(installPath)}\"");
        builder.AppendLine("character-set-server=utf8mb4");
        builder.AppendLine($"collation-server={policy.ServerCollation}");
        builder.AppendLine("default-storage-engine=INNODB");

        if (!string.IsNullOrWhiteSpace(policy.DefaultAuthenticationPlugin))
        {
            // 5.7 默认就是 mysql_native_password，这里显式写出，便于用户理解版本差异。
            builder.AppendLine(
                $"default_authentication_plugin={policy.DefaultAuthenticationPlugin}");
        }

        if (policy.DisablesXProtocol)
        {
            // 关闭 X Protocol（默认 33060），避免同时运行多个 MySQL 版本时端口冲突。
            builder.AppendLine("mysqlx=0");
        }

        builder.AppendLine();
        builder.AppendLine("[client]");
        builder.AppendLine($"port={port}");
        builder.AppendLine("default-character-set=utf8mb4");
        return NormalizeLineEndings(builder.ToString());
    }

    /// <summary>my.ini 中 tmpdir 的值：正斜杠、不带结尾斜杠，调用方负责加引号。</summary>
    private static string BuildTempDirectoryOptionValue(string installPath) =>
        ToMySqlPath(Path.Combine(installPath, AppConstants.MySqlTempFolderName)).TrimEnd('/');

    /// <summary>
    /// 确保安装目录内存在 tmp 目录，并让 my.ini 的 [mysqld] 段声明 tmpdir。
    /// 用户已经显式设置 tmpdir 时不覆盖（避免改动用户意图），但目录仍会创建。
    /// 对旧版本安装的实例也会在下次启动时补齐，保证临时文件不落到系统临时目录。
    /// </summary>
    private async Task EnsureLocalTempAsync(InstalledService service)
    {
        Directory.CreateDirectory(GetTempDirectory(service));

        var configPath = GetConfigPath(service);
        if (!File.Exists(configPath))
        {
            return;
        }

        var content = await ReadConfigContentAsync(configPath);
        var updated = EnsureTempDirInConfig(
            content,
            BuildTempDirectoryOptionValue(service.InstallPath));
        if (!string.Equals(content, updated, StringComparison.Ordinal))
        {
            await WriteConfigAsync(configPath, updated);
        }
    }

    /// <summary>
    /// 在 [mysqld] 段补上 tmpdir；已有 tmpdir 时原样返回，不覆盖用户配置。
    /// 与端口处理一样按行解析，避免 CRLF 的 \r 影响行尾判断。
    /// </summary>
    public static string EnsureTempDirInConfig(string content, string tempDirectory)
    {
        var lines = SplitConfigLines(content);
        var mySqldIndex = -1;
        var inMySqldSection = false;
        var hasTempDir = false;

        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index].Trim();
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                inMySqldSection = string.Equals(line, "[mysqld]", StringComparison.OrdinalIgnoreCase);
                if (inMySqldSection && mySqldIndex < 0)
                {
                    mySqldIndex = index;
                }

                continue;
            }

            if (inMySqldSection && IsTempDirAssignment(line))
            {
                hasTempDir = true;
            }
        }

        if (hasTempDir)
        {
            return content;
        }

        var optionLine = $"tmpdir=\"{tempDirectory}\"";
        if (mySqldIndex >= 0)
        {
            lines.Insert(mySqldIndex + 1, optionLine);
        }
        else
        {
            lines.InsertRange(0, ["[mysqld]", optionLine, string.Empty]);
        }

        return NormalizeLineEndings(string.Join('\n', lines));
    }

    private static bool IsTempDirAssignment(string line)
    {
        if (line.Length == 0)
        {
            return false;
        }

        var separator = line.IndexOf('=');
        return separator > 0 &&
               string.Equals(line[..separator].Trim(), "tmpdir", StringComparison.OrdinalIgnoreCase);
    }

    private async Task EnsurePortInConfigAsync(InstalledService service)
    {
        var configPath = GetConfigPath(service);
        var content = await ReadConfigContentAsync(configPath);
        var updated = ReplacePortInConfig(content, service.Port);
        if (!string.Equals(content, updated, StringComparison.Ordinal))
        {
            await WriteConfigAsync(configPath, updated);
        }
    }

    /// <summary>
    /// 把配置中所有 port= 行改成新端口，并保证 [mysqld] 段里一定有一行 port。
    /// 必须按行处理：Windows 配置使用 CRLF，正则的 $ 只能匹配到 \n 之前，
    /// 行尾的 \r 会让 port=3306 匹配失败，进而误判“没有 port”并插入重复的 [mysqld]。
    /// </summary>
    public static string ReplacePortInConfig(string content, int port)
    {
        var lines = SplitConfigLines(content);
        var mySqldIndex = -1;
        var inMySqldSection = false;
        var mySqldHasPort = false;

        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index].Trim();
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                inMySqldSection = string.Equals(line, "[mysqld]", StringComparison.OrdinalIgnoreCase);
                if (inMySqldSection)
                {
                    mySqldIndex = index;
                }

                continue;
            }

            if (!IsPortAssignment(line))
            {
                continue;
            }

            lines[index] = $"port={port}";
            if (inMySqldSection)
            {
                mySqldHasPort = true;
            }
        }

        if (!mySqldHasPort)
        {
            if (mySqldIndex >= 0)
            {
                lines.Insert(mySqldIndex + 1, $"port={port}");
            }
            else
            {
                lines.InsertRange(0, ["[mysqld]", $"port={port}", string.Empty]);
            }
        }

        return NormalizeLineEndings(string.Join('\n', lines));
    }

    /// <summary>
    /// 读取 [mysqld] 下最后出现的 port。MySQL 对重复的选项或重复的段采用
    /// “后者覆盖前者”；只读第一个会出现“界面显示 3308、实际监听 3306”的问题。
    /// 没有 [mysqld] 段时退回到最后一个 port。
    /// </summary>
    public static bool TryGetServerPort(string content, out int port)
    {
        port = 0;
        var inMySqldSection = false;
        int? mySqldPort = null;
        int? anyPort = null;

        foreach (var rawLine in SplitConfigLines(content))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';'))
            {
                continue;
            }

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                inMySqldSection = string.Equals(line, "[mysqld]", StringComparison.OrdinalIgnoreCase);
                continue;
            }

            if (!TryParsePortValue(line, out var value))
            {
                continue;
            }

            anyPort = value;
            if (inMySqldSection)
            {
                mySqldPort = value;
            }
        }

        if (mySqldPort is int serverPort)
        {
            port = serverPort;
            return true;
        }

        if (anyPort is int fallbackPort)
        {
            port = fallbackPort;
            return true;
        }

        return false;
    }

    /// <summary>按行拆分配置，统一成 \n，避免 CRLF / 单独 CR 影响判断。</summary>
    private static List<string> SplitConfigLines(string content) =>
        content.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').ToList();

    private static bool IsPortAssignment(string line)
    {
        if (line.Length == 0 || line.StartsWith('#') || line.StartsWith(';'))
        {
            return false;
        }

        var separator = line.IndexOf('=');
        return separator > 0 &&
               string.Equals(line[..separator].Trim(), "port", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryParsePortValue(string line, out int port)
    {
        port = 0;
        if (!IsPortAssignment(line))
        {
            return false;
        }

        var separator = line.IndexOf('=');
        var value = line[(separator + 1)..].Trim();

        // MySQL 允许在值后面写 # 或 ; 注释，解析时要先去掉。
        var commentIndex = value.IndexOfAny(['#', ';']);
        if (commentIndex >= 0)
        {
            value = value[..commentIndex].Trim();
        }

        return int.TryParse(value, out port) && port is >= 1 and <= 65535;
    }

    // ------------------------------------------------------------ 通用工具

    private async Task<(bool Success, string Message)> ValidateConfigIfSupportedAsync(
        InstalledService service)
    {
        if (!MySqlVersionPolicyRegistry.Resolve(service.Version).SupportsValidateConfig)
        {
            return (true, string.Empty);
        }

        if (!EnsureRuntimeRoot(service, out var runtimeRoot, out var pathError))
        {
            return (false, pathError);
        }

        var result = await RunMySqlProcessAsync(
            service,
            runtimeRoot,
            BuildRuntimeArguments(service, runtimeRoot).Append("--validate-config").ToList(),
            AppConstants.ConfigTestTimeoutMilliseconds,
            CancellationToken.None);

        return result.ExitCode == 0
            ? (true, string.Empty)
            : (false, TrimOutput(result.Output));
    }

    private async Task<(int ExitCode, string Output)> RunMySqlProcessAsync(
        InstalledService service,
        string runtimeRoot,
        IReadOnlyList<string> arguments,
        int timeoutMilliseconds,
        CancellationToken cancellationToken)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = Path.Combine(
                runtimeRoot,
                AppConstants.MySqlBinFolderName,
                GetExecutableFileName(service)),
            WorkingDirectory = runtimeRoot,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null)
            {
                return (-1, $"无法启动 {GetExecutableFileName(service)}。");
            }

            var outputTask = process.StandardOutput.ReadToEndAsync();
            var errorTask = process.StandardError.ReadToEndAsync();

            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutSource.CancelAfter(timeoutMilliseconds);

            try
            {
                await process.WaitForExitAsync(timeoutSource.Token);
            }
            catch (OperationCanceledException)
            {
                KillProcessTree(process);
                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }

                return (-1, "执行 MySQL 命令超时。");
            }

            var output = ((await outputTask) + Environment.NewLine + (await errorTask)).Trim();
            return (process.ExitCode, output);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return (-1, ex.Message);
        }
    }

    /// <summary>
    /// 读取 my.ini，并在发现 BOM / UTF-16 编码时立即重写为 MySQL 能接受的 UTF-8（无 BOM）。
    /// MySQL 不会跳过文件开头的 BOM，会报
    /// “Found option without preceding group in config file ... Fatal error in defaults handling”，
    /// 所以不能只在写入时保证无 BOM，用户手动编辑过的旧文件也要在读取时纠正。
    /// </summary>
    private async Task<string> ReadConfigContentAsync(string configPath)
    {
        var bytes = await File.ReadAllBytesAsync(configPath);
        string content;
        var needsRewrite = false;

        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            content = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            needsRewrite = true;
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
        {
            content = Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            needsRewrite = true;
        }
        else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
        {
            content = Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            needsRewrite = true;
        }
        else
        {
            // 没有 BOM 时按 UTF-8 解析。即使文件使用本地编码，非 ASCII 内容也只会出现在注释里，
            // 不影响 MySQL 解析选项，这里不做额外转码，避免改动用户文件。
            content = Encoding.UTF8.GetString(bytes);
        }

        // 个别编辑器会保留重复的 BOM 字符，解码后再清一次首部的 U+FEFF。
        content = content.TrimStart('\uFEFF');
        if (needsRewrite)
        {
            await WriteConfigAsync(configPath, content);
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
            AppLog.Error($"还原 MySQL 配置文件失败：{configPath}", ex);
        }
    }

    private static string NormalizeLineEndings(string content) =>
        content.Replace("\r\n", "\n")
            .Replace('\r', '\n')
            .Replace("\n", "\r\n");

    private static string ToMySqlPath(string path) =>
        path.Replace('\\', '/');

    /// <summary>
    /// 把目录转成 mysqld 参数里使用的形式：正斜杠，并且保证以 “/” 结尾。
    /// mysqld 的参数是 "目录 + 文件名" 直接拼接的，缺少结尾斜杠会产生错误路径。
    /// </summary>
    private static string ToMySqlDirectory(string path) =>
        ToMySqlPath(path).TrimEnd('/') + '/';

    private string GetCredentialPath(InstalledService service) =>
        Path.Combine(
            GetDataDirectory(service),
            AppConstants.MySqlCredentialFileName);

    private string? ReadStoredCredential(InstalledService service) =>
        ProtectedSecretStore.TryRead(GetCredentialPath(service));

    /// <summary>
    /// 读取安装时加密保存的 root 密码，供服务页“查看 root 密码”使用。
    /// 没有保存过、凭据文件被删除或当前 Windows 用户无法解密时返回 null；
    /// 这是一个只读操作，不会启动服务，也不会修改任何文件。
    /// </summary>
    public string? TryGetStoredRootPassword(InstalledService service) =>
        ReadStoredCredential(service);

    /// <summary>
    /// 只更新本机加密保存的 root 密码记录，不连接数据库、不启动服务。
    /// 适用于用户已经在其他工具里改过密码、只想让 MyEnv 记住新密码的情况。
    /// 真正的数据库密码不会发生变化，因此不会校验“当前数据库密码”。
    /// </summary>
    public OperationResult StoreRootPassword(InstalledService service, string newPassword)
    {
        var passwordError = ValidatePassword(newPassword);
        if (passwordError is not null)
        {
            return OperationResult.Fail(passwordError);
        }

        var path = GetCredentialPath(service);
        if (!ProtectedSecretStore.TryWrite(path, newPassword))
        {
            return OperationResult.Fail(
                "密码记录保存失败：无法写入凭据文件，请检查安装目录是否可写。");
        }

        service.HasStoredMySqlRootPassword = File.Exists(path);
        _repository.UpdateInstalledService(service);
        return OperationResult.Ok(
            "root 密码记录已更新。此次操作没有连接数据库，实际数据库密码未被修改。");
    }

    private void StoreCredential(InstalledService service, string password)
    {
        var path = GetCredentialPath(service);
        ProtectedSecretStore.TryWrite(path, password);
        service.HasStoredMySqlRootPassword = File.Exists(path);
    }

    /// <summary>安装失败时清理本次创建的 data / my.ini，避免在用户目录里留下半成品。</summary>
    private static void CleanupFailedInstall(
        InstalledService service,
        bool configExistedBefore,
        bool dataHadEntries)
    {
        try
        {
            if (!configExistedBefore)
            {
                FileSystemHelper.TryDeleteFile(
                    Path.Combine(service.InstallPath, AppConstants.MySqlConfigFileName));
            }

            if (!dataHadEntries)
            {
                var dataDirectory = Path.Combine(
                    service.InstallPath,
                    AppConstants.MySqlDataFolderName);
                if (Directory.Exists(dataDirectory))
                {
                    FileSystemHelper.TryDeleteDirectory(dataDirectory);
                }
            }

            // tmp 是本次安装创建的辅助目录；只有为空时才删除，
            // 避免误删本地导入实例中用户自己放进去的文件。
            var tempDirectory = Path.Combine(
                service.InstallPath,
                AppConstants.MySqlTempFolderName);
            if (Directory.Exists(tempDirectory) &&
                !Directory.EnumerateFileSystemEntries(tempDirectory).Any())
            {
                FileSystemHelper.TryDeleteDirectory(tempDirectory);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"清理 MySQL 安装残留失败：{service.InstallPath}，{ex.Message}");
        }
    }

    private async Task<string> GetErrorLogHintAsync(InstalledService service)
    {
        try
        {
            var dataDirectory = GetDataDirectory(service);
            if (!Directory.Exists(dataDirectory))
            {
                return string.Empty;
            }

            var logFile = Directory
                .EnumerateFiles(dataDirectory, "*.err", SearchOption.TopDirectoryOnly)
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();

            if (logFile is null)
            {
                return string.Empty;
            }

            var lines = await LogTailReader.ReadLastLinesAsync(logFile, 20);
            return string.IsNullOrWhiteSpace(lines)
                ? string.Empty
                : Environment.NewLine + Environment.NewLine + "最近 MySQL 错误日志：" +
                  Environment.NewLine + lines;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string BuildStartFailureDetail(string consoleOutput) =>
        string.IsNullOrWhiteSpace(consoleOutput)
            ? string.Empty
            : Environment.NewLine + Environment.NewLine + "启动输出：" +
              Environment.NewLine + TrimOutput(consoleOutput);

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

/// <summary>收集后台进程的 stdout / stderr，限制总长度，避免异常输出无限增长。</summary>
internal sealed class ProcessOutputCollector
{
    private const int MaxLength = 64 * 1024;
    private readonly StringBuilder _builder = new();
    private readonly object _gate = new();

    public void Append(string? line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return;
        }

        lock (_gate)
        {
            if (_builder.Length >= MaxLength)
            {
                return;
            }

            _builder.AppendLine(line);
        }
    }

    public override string ToString()
    {
        lock (_gate)
        {
            return _builder.ToString().Trim();
        }
    }
}

/// <summary>
/// 增量读取 mysqld 错误日志。只读取“启动进程之后新增”的内容，
/// 避免把上一次运行的“ready for connections”误当成本次启动成功。
/// 读取时允许共享读写，服务正在写日志不会造成占用。
/// </summary>
internal sealed class MySqlStartupLogMonitor
{
    private readonly string _filePath;
    private readonly StringBuilder _pendingLine = new();
    private long _offset;

    public MySqlStartupLogMonitor(string filePath)
    {
        _filePath = filePath;
    }

    /// <summary>启动 mysqld 之前调用，记录当前日志末尾位置。</summary>
    public void CaptureStartPosition()
    {
        try
        {
            _offset = File.Exists(_filePath) ? new FileInfo(_filePath).Length : 0;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"读取 MySQL 错误日志大小失败：{_filePath}，{ex.Message}");
            _offset = 0;
        }
    }

    /// <summary>读取并返回新增的完整日志行；没有新内容时返回空列表。</summary>
    public IReadOnlyList<string> ReadNewLines()
    {
        string text;
        try
        {
            if (!File.Exists(_filePath))
            {
                return [];
            }

            using var stream = new FileStream(
                _filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            // 日志被删除后重建时长度会小于原位置，此时从头读取。
            if (stream.Length < _offset)
            {
                _offset = 0;
            }

            stream.Seek(_offset, SeekOrigin.Begin);

            // detectEncodingFromByteOrderMarks：MySQL 日志可能有 BOM，也可能没有；
            // StreamReader 会自动识别。
            using var reader = new StreamReader(
                stream,
                Encoding.UTF8,
                detectEncodingFromByteOrderMarks: true);
            text = reader.ReadToEnd();
            _offset = stream.Position;
        }
        catch (Exception ex)
        {
            // 日志读不到不能影响启动流程：端口检测仍然继续工作。
            AppLog.Warn($"读取 MySQL 启动日志失败：{_filePath}，{ex.Message}");
            return [];
        }

        if (text.Length == 0)
        {
            return [];
        }

        // 日志按行写入，但两次读取之间可能只写入了半行；未完成的最后一段留到下次拼接。
        var lines = new List<string>();
        var combined = _pendingLine + text;
        _pendingLine.Clear();

        var segments = combined.Split('\n');
        for (var index = 0; index < segments.Length - 1; index++)
        {
            lines.Add(segments[index].TrimEnd('\r'));
        }

        if (segments[^1].Length > 0)
        {
            _pendingLine.Append(segments[^1].TrimEnd('\r'));
        }

        return lines;
    }
}
