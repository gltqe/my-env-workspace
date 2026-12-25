using System.Net;
using System.Security.Claims;
using System.Text.Json;
using FubarDev.FtpServer;
using FubarDev.FtpServer.AccountManagement;
using FubarDev.FtpServer.BackgroundTransfer;
using FubarDev.FtpServer.FileSystem;
using FubarDev.FtpServer.FileSystem.DotNet;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services;

namespace MyEnv.Services.FileServers;

/// <summary>
/// 进程内 FTP 服务器（基于 FubarDev.FtpServer 3.x，参考 daen-env 的实现）：
/// - 不依赖外部程序，不需要下载安装包，随应用启停；
/// - 配置保存在数据根目录的 config/ftp.json（端口、监听地址、根目录、最大连接数、空闲超时、被动端口范围、用户列表）；
/// - 每个用户可配置独立根目录（相对于服务器根目录）与读写 / 只读权限；
/// - 运行日志写入数据根目录的 logs/ftp.log，随数据根目录整体迁移。
/// </summary>
public sealed class FtpFileServerService : IFileServerService
{
    // FTP 登录凭据中携带用户根目录 / 写权限的自定义 Claim 类型。
    private const string ClaimWrite = "http://schemas.myenv.local/claims/ftp/write";
    private const string ClaimRoot = "http://schemas.myenv.local/claims/ftp/root";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly AppRepository _repository;
    private readonly PortService _portService;
    private readonly object _configLock = new();
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private FtpConfig? _config;
    private bool _running;
    private ServiceProvider? _serviceProvider;
    private IFtpServerHost? _host;
    private IFtpServer? _server;

    public FtpFileServerService(AppRepository repository, PortService portService)
    {
        _repository = repository;
        _portService = portService;
    }

    public string ComponentId => ComponentCatalog.FtpId;

    public string ProtocolName => "FTP";

    public string IconSource => "Assets/ftp.png";

    public string ConfigPath => Path.Combine(_repository.ConfigDirectory, AppConstants.FtpConfigFileName);

    public string LogPath => Path.Combine(_repository.LogDirectory, AppConstants.FtpLogFileName);

    public string DefaultRootDirectory =>
        Path.Combine(_repository.FileServersRoot, FtpDefaults.RootFolderName, FtpDefaults.RootSubFolderName);

    public event Action? StateChanged;

    public event Action? ConfigChanged;

    #region 配置读写

    /// <summary>确保配置已从磁盘加载（首次访问自动创建默认配置与默认账号 admin/admin）。</summary>
    private void EnsureConfigLoadedLocked()
    {
        if (_config is not null)
        {
            return;
        }

        var exists = File.Exists(ConfigPath);
        FtpConfig? loaded = null;
        if (exists)
        {
            try
            {
                loaded = JsonSerializer.Deserialize<FtpConfig>(File.ReadAllText(ConfigPath), JsonOptions);
            }
            catch
            {
                loaded = null;
            }
        }

        loaded ??= new FtpConfig();
        loaded.Users ??= [];
        if (loaded.Users.Count == 0 && !exists)
        {
            loaded.Users.Add(CreateDefaultUser());
        }

        NormalizeConfig(loaded);
        _config = loaded;

        if (!exists)
        {
            try
            {
                SaveConfigLocked();
            }
            catch
            {
                // 忽略首次写入失败，下次保存会重试
            }
        }
    }

    private static FileServerUser CreateDefaultUser() => new()
    {
        Username = FileServerDefaults.DefaultUsername,
        Password = FileServerDefaults.DefaultPassword,
        RootDirectory = FileServerDefaults.DefaultUserRootDirectory,
        CanWrite = true,
        Enabled = true
    };

    /// <summary>加载配置时把越界 / 损坏字段修正为合法值，保证服务可用。</summary>
    private static void NormalizeConfig(FtpConfig config)
    {
        if (!FileServerUtils.IsValidPort(config.Port))
        {
            config.Port = FtpDefaults.DefaultPort;
        }

        config.BindAddress = FileServerUtils.IsValidIpBindAddress(config.BindAddress)
            ? config.BindAddress.Trim()
            : FtpDefaults.DefaultBindAddress;

        config.MaxConnections = Math.Clamp(
            config.MaxConnections, FtpDefaults.MinMaxConnections, FtpDefaults.MaxMaxConnections);
        config.IdleTimeoutSeconds = Math.Clamp(
            config.IdleTimeoutSeconds, FtpDefaults.MinIdleTimeoutSeconds, FtpDefaults.MaxIdleTimeoutSeconds);

        if (!FileServerUtils.IsValidPort(config.PasvMinPort) ||
            !FileServerUtils.IsValidPort(config.PasvMaxPort) ||
            config.PasvMinPort > config.PasvMaxPort)
        {
            config.PasvMinPort = FtpDefaults.DefaultPasvMinPort;
            config.PasvMaxPort = FtpDefaults.DefaultPasvMaxPort;
        }

        config.Users ??= [];
        foreach (var user in config.Users)
        {
            user.Username = user.Username?.Trim() ?? string.Empty;
            user.Password ??= string.Empty;
            if (!FileServerUtils.TryNormalizeUserRootDirectory(user.RootDirectory, out var normalized))
            {
                normalized = FileServerDefaults.DefaultUserRootDirectory;
            }

            user.RootDirectory = normalized;
        }
    }

    private void SaveConfigLocked()
    {
        EnsureConfigLoadedLocked();
        Directory.CreateDirectory(_repository.ConfigDirectory);
        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(_config!, JsonOptions));
    }

    /// <summary>读取配置快照（用于启动服务）。</summary>
    private FtpConfig GetConfigSnapshot()
    {
        lock (_configLock)
        {
            EnsureConfigLoadedLocked();
            return new FtpConfig
            {
                Port = _config!.Port,
                BindAddress = _config.BindAddress,
                BindIpv6 = _config.BindIpv6,
                RootDirectory = _config.RootDirectory,
                MaxConnections = _config.MaxConnections,
                IdleTimeoutSeconds = _config.IdleTimeoutSeconds,
                PasvMinPort = _config.PasvMinPort,
                PasvMaxPort = _config.PasvMaxPort,
                Users = _config.Users.Select(u => u.Clone()).ToList()
            };
        }
    }

    public string BindAddress
    {
        get
        {
            lock (_configLock)
            {
                EnsureConfigLoadedLocked();
                return _config!.BindAddress;
            }
        }
    }

    public bool BindIpv6
    {
        get
        {
            lock (_configLock)
            {
                EnsureConfigLoadedLocked();
                return _config!.BindIpv6;
            }
        }
    }

    public int Port
    {
        get
        {
            lock (_configLock)
            {
                EnsureConfigLoadedLocked();
                return _config!.Port;
            }
        }
    }

    public int MaxConnections
    {
        get
        {
            lock (_configLock)
            {
                EnsureConfigLoadedLocked();
                return _config!.MaxConnections;
            }
        }
    }

    public int IdleTimeoutSeconds
    {
        get
        {
            lock (_configLock)
            {
                EnsureConfigLoadedLocked();
                return _config!.IdleTimeoutSeconds;
            }
        }
    }

    public int PasvMinPort
    {
        get
        {
            lock (_configLock)
            {
                EnsureConfigLoadedLocked();
                return _config!.PasvMinPort;
            }
        }
    }

    public int PasvMaxPort
    {
        get
        {
            lock (_configLock)
            {
                EnsureConfigLoadedLocked();
                return _config!.PasvMaxPort;
            }
        }
    }

    public string RootDirectory
    {
        get
        {
            string configured;
            lock (_configLock)
            {
                EnsureConfigLoadedLocked();
                configured = _config!.RootDirectory?.Trim() ?? string.Empty;
            }

            if (configured.Length == 0)
            {
                return DefaultRootDirectory;
            }

            try
            {
                return Path.GetFullPath(configured)
                    .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                return DefaultRootDirectory;
            }
        }
    }

    public bool IsRunning => Volatile.Read(ref _running);

    public int ActiveConnections => (int)(_server?.Statistics?.ActiveConnections ?? 0);

    public int UserCount => GetUsers().Count;

    public bool AllowAnonymousReadOnly => false;

    public IReadOnlyList<FileServerUser> GetUsers()
    {
        lock (_configLock)
        {
            EnsureConfigLoadedLocked();
            return _config!.Users.Select(u => u.Clone()).ToList();
        }
    }

    /// <summary>登录校验：用户名不区分大小写、密码区分大小写，且账号需启用。</summary>
    private FileServerUser? AuthenticateUser(string username, string password)
    {
        lock (_configLock)
        {
            EnsureConfigLoadedLocked();
            var user = _config!.Users.FirstOrDefault(u =>
                u.Enabled &&
                u.Username.Equals(username, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(u.Password, password, StringComparison.Ordinal));
            return user?.Clone();
        }
    }

    public void AddUser(FileServerUser user)
    {
        if (!FileServerUtils.IsValidUsername(user.Username, out var error))
        {
            throw new InvalidOperationException(error);
        }

        if (!FileServerUtils.TryNormalizeUserRootDirectory(user.RootDirectory, out var root))
        {
            throw new InvalidOperationException("用户根目录格式无效：使用 / 或以 / 开头的相对目录，如 /public。");
        }

        var name = user.Username.Trim();
        lock (_configLock)
        {
            EnsureConfigLoadedLocked();
            if (_config!.Users.Any(u => u.Username.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("用户名已存在。");
            }

            _config.Users.Add(new FileServerUser
            {
                Username = name,
                Password = user.Password ?? string.Empty,
                RootDirectory = root,
                CanWrite = user.CanWrite,
                Enabled = user.Enabled
            });
            SaveConfigLocked();
        }

        ConfigChanged?.Invoke();
    }

    public void UpdateUser(string originalUsername, FileServerUser user)
    {
        if (!FileServerUtils.IsValidUsername(user.Username, out var error))
        {
            throw new InvalidOperationException(error);
        }

        if (!FileServerUtils.TryNormalizeUserRootDirectory(user.RootDirectory, out var root))
        {
            throw new InvalidOperationException("用户根目录格式无效：使用 / 或以 / 开头的相对目录，如 /public。");
        }

        var newName = user.Username.Trim();
        lock (_configLock)
        {
            EnsureConfigLoadedLocked();
            var index = _config!.Users.FindIndex(u =>
                u.Username.Equals(originalUsername, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                throw new InvalidOperationException("用户不存在，可能已被删除。");
            }

            if (_config.Users.Any(u =>
                    !ReferenceEquals(u, _config.Users[index]) &&
                    u.Username.Equals(newName, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("用户名已存在。");
            }

            var existing = _config.Users[index];
            // 至少保留一个启用用户，避免服务启动后无人能登录。
            if (existing.Enabled && !user.Enabled &&
                _config.Users.Count(u => u.Enabled && !ReferenceEquals(u, existing)) == 0)
            {
                throw new InvalidOperationException("至少需要保留一个启用的账号。");
            }

            existing.Username = newName;
            existing.Password = user.Password ?? string.Empty;
            existing.RootDirectory = root;
            existing.CanWrite = user.CanWrite;
            existing.Enabled = user.Enabled;
            SaveConfigLocked();
        }

        ConfigChanged?.Invoke();
    }

    public void RemoveUser(string username)
    {
        if (FileServerUtils.IsProtectedAdmin(username))
        {
            throw new InvalidOperationException("内置管理员账号 admin 受保护，不能删除。");
        }

        lock (_configLock)
        {
            EnsureConfigLoadedLocked();
            var index = _config!.Users.FindIndex(u =>
                u.Username.Equals(username, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                return;
            }

            var existing = _config.Users[index];
            if (existing.Enabled && _config.Users.Count(u => u.Enabled && !ReferenceEquals(u, existing)) == 0)
            {
                throw new InvalidOperationException("至少需要保留一个启用的账号。");
            }

            _config.Users.RemoveAt(index);
            SaveConfigLocked();
        }

        ConfigChanged?.Invoke();
    }

    public void SetRootDirectory(string path)
    {
        if (!FileServerUtils.TryNormalizeRootDirectory(path, out var normalized, out var error))
        {
            throw new InvalidOperationException(error);
        }

        lock (_configLock)
        {
            EnsureConfigLoadedLocked();
            // 与默认目录一致时保存为空串，数据目录迁移后自动跟随新默认目录。
            _config!.RootDirectory = normalized.Equals(
                DefaultRootDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase)
                ? string.Empty
                : normalized;
            SaveConfigLocked();
        }

        ConfigChanged?.Invoke();
    }

    public string GetRawConfigText()
    {
        var snapshot = GetConfigSnapshot();
        return JsonSerializer.Serialize(snapshot, JsonOptions);
    }

    public void SaveRawConfigText(string content)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            throw new InvalidOperationException("配置内容不能为空。");
        }

        FtpConfig parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<FtpConfig>(content, JsonOptions)
                     ?? throw new InvalidOperationException("配置内容为空。");
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            throw new InvalidOperationException($"配置不是有效的 JSON：{ex.Message}");
        }

        parsed.Users ??= [];
        ValidateConfigStrict(parsed);

        lock (_configLock)
        {
            EnsureConfigLoadedLocked();
            _config = parsed;
            NormalizeConfig(_config);
            SaveConfigLocked();
        }

        ConfigChanged?.Invoke();
    }

    /// <summary>严格校验（用于原始配置文件保存）：非法值直接报错而不是静默修正。</summary>
    private static void ValidateConfigStrict(FtpConfig config)
    {
        if (!FileServerUtils.IsValidPort(config.Port))
        {
            throw new InvalidOperationException("端口必须在 1 到 65535 之间。");
        }

        if (!FileServerUtils.IsValidIpBindAddress(config.BindAddress))
        {
            throw new InvalidOperationException("监听地址必须是合法的 IP 地址（如 127.0.0.1 或 0.0.0.0）。");
        }

        if (config.MaxConnections < FtpDefaults.MinMaxConnections ||
            config.MaxConnections > FtpDefaults.MaxMaxConnections)
        {
            throw new InvalidOperationException(
                $"最大连接数必须在 {FtpDefaults.MinMaxConnections} 到 {FtpDefaults.MaxMaxConnections} 之间。");
        }

        if (config.IdleTimeoutSeconds < FtpDefaults.MinIdleTimeoutSeconds ||
            config.IdleTimeoutSeconds > FtpDefaults.MaxIdleTimeoutSeconds)
        {
            throw new InvalidOperationException(
                $"空闲超时必须在 {FtpDefaults.MinIdleTimeoutSeconds} 到 {FtpDefaults.MaxIdleTimeoutSeconds} 秒之间。");
        }

        if (!FileServerUtils.IsValidPort(config.PasvMinPort) ||
            !FileServerUtils.IsValidPort(config.PasvMaxPort) ||
            config.PasvMinPort > config.PasvMaxPort)
        {
            throw new InvalidOperationException("被动端口范围必须是合法端口且起始端口不大于结束端口。");
        }

        if (!string.IsNullOrWhiteSpace(config.RootDirectory) &&
            !Path.IsPathFullyQualified(config.RootDirectory.Trim()))
        {
            throw new InvalidOperationException("根目录必须是绝对路径或留空。");
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var user in config.Users)
        {
            if (!FileServerUtils.IsValidUsername(user.Username, out var error))
            {
                throw new InvalidOperationException($"用户名无效（{user.Username}）：{error}");
            }

            if (!seen.Add(user.Username.Trim()))
            {
                throw new InvalidOperationException($"用户名重复：{user.Username}。");
            }

            if (!FileServerUtils.TryNormalizeUserRootDirectory(user.RootDirectory, out _))
            {
                throw new InvalidOperationException($"用户 {user.Username} 的根目录无效：{user.RootDirectory}。");
            }
        }
    }

    /// <summary>更新常用配置（端口 / 监听地址 / 最大连接数 / 空闲超时 / 被动端口范围）。</summary>
    public void UpdateCommonConfig(
        int port, string bindAddress, bool bindIpv6, int maxConnections, int idleTimeoutSeconds,
        int pasvMinPort, int pasvMaxPort)
    {
        if (!FileServerUtils.IsValidPort(port))
        {
            throw new ArgumentOutOfRangeException(nameof(port), "端口必须在 1 到 65535 之间。");
        }

        if (!FileServerUtils.IsValidIpBindAddress(bindAddress))
        {
            throw new ArgumentException("监听地址必须是合法的 IP 地址（如 127.0.0.1 或 0.0.0.0）。", nameof(bindAddress));
        }

        if (maxConnections < FtpDefaults.MinMaxConnections || maxConnections > FtpDefaults.MaxMaxConnections)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maxConnections),
                $"最大连接数必须在 {FtpDefaults.MinMaxConnections} 到 {FtpDefaults.MaxMaxConnections} 之间。");
        }

        if (idleTimeoutSeconds < FtpDefaults.MinIdleTimeoutSeconds ||
            idleTimeoutSeconds > FtpDefaults.MaxIdleTimeoutSeconds)
        {
            throw new ArgumentOutOfRangeException(
                nameof(idleTimeoutSeconds),
                $"空闲超时必须在 {FtpDefaults.MinIdleTimeoutSeconds} 到 {FtpDefaults.MaxIdleTimeoutSeconds} 秒之间。");
        }

        if (!FileServerUtils.IsValidPort(pasvMinPort) || !FileServerUtils.IsValidPort(pasvMaxPort) ||
            pasvMinPort > pasvMaxPort)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pasvMinPort), "被动端口范围必须是合法端口且起始端口不大于结束端口。");
        }

        lock (_configLock)
        {
            EnsureConfigLoadedLocked();
            _config!.Port = port;
            _config.BindAddress = bindAddress.Trim();
            _config.BindIpv6 = bindIpv6;
            _config.MaxConnections = maxConnections;
            _config.IdleTimeoutSeconds = idleTimeoutSeconds;
            _config.PasvMinPort = pasvMinPort;
            _config.PasvMaxPort = pasvMaxPort;
            SaveConfigLocked();
        }

        ConfigChanged?.Invoke();
    }

    /// <summary>把配置整体恢复为指定的旧快照（保存后重启失败时回滚）。</summary>
    public void RestoreConfig(FtpConfig snapshot)
    {
        lock (_configLock)
        {
            EnsureConfigLoadedLocked();
            _config = snapshot;
            NormalizeConfig(_config);
            SaveConfigLocked();
        }

        ConfigChanged?.Invoke();
    }

    #endregion

    #region 启动 / 停止

    /// <summary>
    /// 把监听地址 + IPv6 开关转换为 FubarDev.FtpServer 的 ServerAddress：
    /// - 不启用 IPv6：直接使用 IPv4 地址；
    /// - 127.0.0.1 / localhost + IPv6：使用 localhost（同时监听 127.0.0.1 与 ::1）；
    /// - 0.0.0.0 / 局域网 IP + IPv6：使用 "*"（同时监听所有 IPv4 与 IPv6 地址）。
    /// </summary>
    public static string ResolveServerAddress(string bindAddress, bool ipv6)
    {
        var bind = bindAddress?.Trim() ?? string.Empty;
        if (!ipv6)
        {
            return bind;
        }

        if (bind.Contains(':'))
        {
            return bind;
        }

        if (bind.Equals(FileServerDefaults.BindLocalhostIpv4, StringComparison.OrdinalIgnoreCase) ||
            bind.Equals(FileServerDefaults.BindLocalhostName, StringComparison.OrdinalIgnoreCase))
        {
            return "localhost";
        }

        return "*";
    }

    public async Task StartAsync()
    {
        await _lifecycleLock.WaitAsync();
        try
        {
            if (IsRunning)
            {
                return;
            }

            var cfg = GetConfigSnapshot();
            if (!_portService.IsPortAvailable(cfg.Port) || FileServerUtils.IsPortOpen(cfg.Port))
            {
                throw new InvalidOperationException($"端口 {cfg.Port} 已被占用，请修改端口或先停止占用该端口的程序。");
            }

            var root = RootDirectory;
            Directory.CreateDirectory(root);
            var serverAddress = ResolveServerAddress(cfg.BindAddress, cfg.BindIpv6);

            var services = new ServiceCollection();
            services.AddLogging(builder =>
            {
                builder.SetMinimumLevel(LogLevel.Information);
                builder.AddProvider(new FileServerLoggerProvider(LogPath, LogLevel.Information));
            });
            services.AddFtpServer(builder => builder.EnableDefaultChecks());
            services.AddSingleton<IMembershipProvider>(new FtpMembershipProvider(this));
            services.AddSingleton<IFileSystemClassFactory>(new FtpFileSystemFactory(this));
            services.Configure<FtpServerOptions>(opt =>
            {
                opt.ServerAddress = serverAddress;
                opt.Port = cfg.Port;
                opt.MaxActiveConnections = cfg.MaxConnections;
                opt.ConnectionInactivityCheckInterval = TimeSpan.FromSeconds(30);
            });
            services.Configure<FtpConnectionOptions>(opt =>
            {
                opt.InactivityTimeout = cfg.IdleTimeoutSeconds > 0
                    ? TimeSpan.FromSeconds(cfg.IdleTimeoutSeconds)
                    : null;
            });
            services.Configure<SimplePasvOptions>(opt =>
            {
                opt.PasvMinPort = cfg.PasvMinPort;
                opt.PasvMaxPort = cfg.PasvMaxPort;
            });

            var provider = services.BuildServiceProvider();
            try
            {
                var host = provider.GetRequiredService<IFtpServerHost>();
                await host.StartAsync();
                _serviceProvider = provider;
                _host = host;
                _server = provider.GetService<IFtpServer>();
                Volatile.Write(ref _running, true);
            }
            catch (Exception ex)
            {
                try
                {
                    await provider.DisposeAsync();
                }
                catch
                {
                    // 忽略释放失败
                }

                FileServerLog.Error(LogPath, "FTP", $"启动失败：{ex.Message}");
                throw new InvalidOperationException(ex.Message, ex);
            }

            FileServerLog.Info(LogPath, "FTP",
                $"服务已启动：{serverAddress}:{cfg.Port}（绑定 {cfg.BindAddress}，IPv6={cfg.BindIpv6}），"
                + $"根目录 {root}，账号数 {cfg.Users.Count}");
            StateChanged?.Invoke();
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    public async Task StopAsync()
    {
        await _lifecycleLock.WaitAsync();
        try
        {
            if (!IsRunning)
            {
                return;
            }

            var host = _host;
            var provider = _serviceProvider;
            _host = null;
            _serviceProvider = null;
            _server = null;
            Volatile.Write(ref _running, false);

            try
            {
                if (host is not null)
                {
                    await host.StopAsync();
                }
            }
            catch (Exception ex)
            {
                FileServerLog.Warn(LogPath, "FTP", $"停止时出现警告：{ex.Message}");
            }
            finally
            {
                if (provider is not null)
                {
                    try
                    {
                        await provider.DisposeAsync();
                    }
                    catch
                    {
                        // 忽略释放失败
                    }
                }
            }

            FileServerLog.Info(LogPath, "FTP", "服务已停止");
            StateChanged?.Invoke();
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    #endregion

    #region 日志与连接信息

    public string ReadLogTail(int maxChars) => FileServerLog.ReadTail(LogPath, maxChars);

    public Task<string> ReadLogLinesAsync(int maxLines, CancellationToken cancellationToken = default) =>
        LogTailReader.ReadLastLinesAsync(LogPath, maxLines, cancellationToken);

    public void ClearLog() => FileServerLog.Clear(LogPath);

    public string GetConnectionHost()
    {
        var bind = BindAddress;
        if (bind.Equals(FileServerDefaults.BindAll, StringComparison.OrdinalIgnoreCase))
        {
            return FileServerDefaults.BindLocalhostIpv4;
        }

        return bind;
    }

    public string GetConnectionUrl()
    {
        var host = GetConnectionHost();
        if (host.Contains(':') && !host.StartsWith('['))
        {
            host = $"[{host}]";
        }

        return $"ftp://{host}:{Port}/";
    }

    #endregion

    #region FubarDev 集成：认证与文件系统

    /// <summary>FTP 登录认证：读取实时配置，成功后把用户根目录 / 权限写入 Claims 供文件系统工厂使用。</summary>
    private sealed class FtpMembershipProvider : IMembershipProvider
    {
        private readonly FtpFileServerService _service;

        public FtpMembershipProvider(FtpFileServerService service) => _service = service;

        public Task<MemberValidationResult> ValidateUserAsync(string username, string password)
        {
            var user = _service.AuthenticateUser(username, password);
            if (user is null)
            {
                FileServerLog.Warn(_service.LogPath, "FTP-Auth", $"用户 '{username}' 登录失败");
                return Task.FromResult(new MemberValidationResult(MemberValidationStatus.InvalidLogin));
            }

            var claims = new[]
            {
                new Claim(ClaimTypes.Name, user.Username),
                new Claim(FtpClaimTypes.HomePath, "/"),
                new Claim(FtpClaimTypes.UserId, "0"),
                new Claim(FtpClaimTypes.GroupId, "0"),
                new Claim(ClaimWrite, user.CanWrite ? "true" : "false"),
                new Claim(ClaimRoot, user.RootDirectory)
            };
            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, "Password"));
            FileServerLog.Info(_service.LogPath, "FTP-Auth",
                $"用户 '{user.Username}' 登录成功（根目录={user.RootDirectory}，可写={user.CanWrite}）");
            return Task.FromResult(new MemberValidationResult(MemberValidationStatus.AuthenticatedUser, principal));
        }
    }

    /// <summary>按用户 Claims 中的根目录与权限创建文件系统（只读用户使用只读包装器）。</summary>
    private sealed class FtpFileSystemFactory : IFileSystemClassFactory
    {
        private readonly FtpFileServerService _service;

        public FtpFileSystemFactory(FtpFileServerService service) => _service = service;

        public Task<IUnixFileSystem> Create(IAccountInformation accountInformation)
        {
            var principal = accountInformation.FtpUser;
            var username = principal?.Identity?.Name ?? string.Empty;
            var rootRelative = principal?.FindFirst(ClaimRoot)?.Value;
            var writable = !string.Equals(
                principal?.FindFirst(ClaimWrite)?.Value, "false", StringComparison.OrdinalIgnoreCase);

            var baseRoot = _service.RootDirectory;
            Directory.CreateDirectory(baseRoot);

            string userRoot;
            try
            {
                userRoot = FileServerUtils.ResolveUserRootDirectory(baseRoot, rootRelative);
            }
            catch
            {
                userRoot = baseRoot;
            }

            Directory.CreateDirectory(userRoot);

            IUnixFileSystem fileSystem = new DotNetFileSystem(userRoot, allowNonEmptyDirectoryDelete: true);
            if (!writable)
            {
                fileSystem = new ReadOnlyUnixFileSystem(fileSystem);
            }

            FileServerLog.Info(_service.LogPath, "FTP-FS",
                $"用户 '{username}' 挂载根目录 '{userRoot}'（可写={writable}）");
            return Task.FromResult(fileSystem);
        }
    }

    /// <summary>只读文件系统包装器：写操作统一抛出错误，由 FTP 服务端返回失败响应。</summary>
    private sealed class ReadOnlyUnixFileSystem : IUnixFileSystem
    {
        private readonly IUnixFileSystem _inner;

        public ReadOnlyUnixFileSystem(IUnixFileSystem inner) => _inner = inner;

        public IUnixDirectoryEntry Root => _inner.Root;

        public bool SupportsAppend => _inner.SupportsAppend;

        public bool SupportsNonEmptyDirectoryDelete => _inner.SupportsNonEmptyDirectoryDelete;

        public StringComparer FileSystemEntryComparer => _inner.FileSystemEntryComparer;

        public Task<IReadOnlyList<IUnixFileSystemEntry>> GetEntriesAsync(
            IUnixDirectoryEntry directoryEntry, CancellationToken cancellationToken) =>
            _inner.GetEntriesAsync(directoryEntry, cancellationToken);

        public Task<IUnixFileSystemEntry?> GetEntryByNameAsync(
            IUnixDirectoryEntry directoryEntry, string name, CancellationToken cancellationToken) =>
            _inner.GetEntryByNameAsync(directoryEntry, name, cancellationToken);

        public Task<Stream> OpenReadAsync(
            IUnixFileEntry fileEntry, long startPosition, CancellationToken cancellationToken) =>
            _inner.OpenReadAsync(fileEntry, startPosition, cancellationToken);

        public Task<IUnixFileSystemEntry> MoveAsync(
            IUnixDirectoryEntry parent, IUnixFileSystemEntry source, IUnixDirectoryEntry target,
            string fileName, CancellationToken cancellationToken) =>
            throw ReadOnlyError();

        public Task UnlinkAsync(IUnixFileSystemEntry entry, CancellationToken cancellationToken) =>
            throw ReadOnlyError();

        public Task<IUnixDirectoryEntry> CreateDirectoryAsync(
            IUnixDirectoryEntry targetDirectory, string directoryName, CancellationToken cancellationToken) =>
            throw ReadOnlyError();

        public Task<IBackgroundTransfer?> AppendAsync(
            IUnixFileEntry fileEntry, long? startPosition, Stream data, CancellationToken cancellationToken) =>
            throw ReadOnlyError();

        public Task<IBackgroundTransfer?> CreateAsync(
            IUnixDirectoryEntry targetDirectory, string fileName, Stream data, CancellationToken cancellationToken) =>
            throw ReadOnlyError();

        public Task<IBackgroundTransfer?> ReplaceAsync(
            IUnixFileEntry fileEntry, Stream data, CancellationToken cancellationToken) =>
            throw ReadOnlyError();

        public Task<IUnixFileSystemEntry> SetMacTimeAsync(
            IUnixFileSystemEntry entry, DateTimeOffset? modify, DateTimeOffset? access,
            DateTimeOffset? create, CancellationToken cancellationToken) =>
            throw ReadOnlyError();

        private static Exception ReadOnlyError() =>
            new FubarDev.FtpServer.FileSystem.Error.FileUnavailableException("权限不足：该账号为只读账号。");
    }

    #endregion
}
