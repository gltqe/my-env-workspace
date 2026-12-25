using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services;
using NWebDav.Server;
using NWebDav.Server.Http;
using NWebDav.Server.HttpListener;
using NWebDav.Server.Locking;
using NWebDav.Server.Stores;

namespace MyEnv.Services.FileServers;

/// <summary>
/// 进程内 WebDAV 服务器（基于 NWebDav.Server + HttpListener，参考 daen-env 的实现）：
/// - 不依赖外部程序，不需要下载安装包，随应用启停；
/// - 配置保存在数据根目录的 config/webdav.json；
/// - HTTP Basic 认证，支持按用户配置根目录与读写 / 只读权限，可选匿名只读访问；
/// - 运行日志写入数据根目录的 logs/webdav.log，随数据根目录整体迁移。
/// </summary>
public sealed class WebDavFileServerService : IFileServerService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly HashSet<string> WriteMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "PUT", "DELETE", "MKCOL", "MOVE", "COPY", "PROPPATCH", "LOCK", "UNLOCK", "POST"
    };

    private readonly AppRepository _repository;
    private readonly PortService _portService;
    private readonly object _configLock = new();
    private readonly SemaphoreSlim _lifecycleLock = new(1, 1);
    private readonly ConcurrentDictionary<string, WebDavDispatcher> _dispatchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<Task, byte> _inflight = new();

    private WebDavConfig? _config;
    private HttpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;
    private bool _running;
    private int _activeRequests;

    static WebDavFileServerService()
    {
        // NWebDav 内部日志只记录警告及以上，请求日志由本服务自行记录。
        NWebDav.Server.Logging.LoggerFactory.Factory = new FileWebDavLoggerFactory();
    }

    public WebDavFileServerService(AppRepository repository, PortService portService)
    {
        _repository = repository;
        _portService = portService;
        // NWebDav 的日志工厂是全局静态的，这里登记当前日志路径供内部警告 / 错误日志使用。
        LogPathStatic.Value = LogPath;
    }

    public string ComponentId => ComponentCatalog.WebDavId;

    public string ProtocolName => "WebDAV";

    public string IconSource => "Assets/webdav.png";

    public string ConfigPath => Path.Combine(_repository.ConfigDirectory, AppConstants.WebDavConfigFileName);

    public string LogPath => Path.Combine(_repository.LogDirectory, AppConstants.WebDavLogFileName);

    public string DefaultRootDirectory =>
        Path.Combine(_repository.FileServersRoot, WebDavDefaults.RootFolderName, WebDavDefaults.RootSubFolderName);

    public event Action? StateChanged;

    public event Action? ConfigChanged;

    #region 配置读写

    private void EnsureConfigLoadedLocked()
    {
        if (_config is not null)
        {
            return;
        }

        var exists = File.Exists(ConfigPath);
        WebDavConfig? loaded = null;
        if (exists)
        {
            try
            {
                loaded = JsonSerializer.Deserialize<WebDavConfig>(File.ReadAllText(ConfigPath), JsonOptions);
            }
            catch
            {
                loaded = null;
            }
        }

        loaded ??= new WebDavConfig();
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
                // 忽略首次写入失败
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

    private static void NormalizeConfig(WebDavConfig config)
    {
        if (!FileServerUtils.IsValidPort(config.Port))
        {
            config.Port = WebDavDefaults.DefaultPort;
        }

        config.BindAddress = FileServerUtils.IsValidWebDavBindAddress(config.BindAddress)
            ? config.BindAddress.Trim()
            : WebDavDefaults.DefaultBindAddress;
        if (!TryNormalizePathPrefix(config.PathPrefix, out var prefix))
        {
            prefix = WebDavDefaults.DefaultPathPrefix;
        }

        config.PathPrefix = prefix;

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

    private WebDavConfig GetConfigSnapshot()
    {
        lock (_configLock)
        {
            EnsureConfigLoadedLocked();
            return new WebDavConfig
            {
                Port = _config!.Port,
                BindAddress = _config.BindAddress,
                BindIpv6 = _config.BindIpv6,
                PathPrefix = _config.PathPrefix,
                RootDirectory = _config.RootDirectory,
                AllowAnonymousReadOnly = _config.AllowAnonymousReadOnly,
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

    /// <summary>当前访问路径前缀（规范化结果，如 /webdav 或 /）。</summary>
    public string PathPrefix
    {
        get
        {
            lock (_configLock)
            {
                EnsureConfigLoadedLocked();
                return TryNormalizePathPrefix(_config!.PathPrefix, out var normalized)
                    ? normalized
                    : WebDavDefaults.DefaultPathPrefix;
            }
        }
    }

    /// <summary>访问路径带结尾斜杠（根路径为 "/"，否则如 "/webdav/"）。</summary>
    public string PathWithTrailingSlash =>
        PathPrefix == "/" ? "/" : PathPrefix.TrimEnd('/') + "/";

    /// <summary>
    /// 规范化 WebDAV 访问路径前缀：
    /// - 空 / 仅空白 -&gt; 默认 /webdav；
    /// - 允许 "/" 表示根路径；
    /// - 统一为正斜杠开头、无结尾斜杠，如 /webdav 或 /files/webdav；
    /// - 每一段仅允许字母、数字、- _ . ~。
    /// </summary>
    public static bool TryNormalizePathPrefix(string? raw, out string normalized)
    {
        normalized = WebDavDefaults.DefaultPathPrefix;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        var text = raw.Trim().Replace('\\', '/');
        if (text == "/")
        {
            normalized = "/";
            return true;
        }

        text = "/" + text.Trim('/');
        if (text == "/")
        {
            normalized = "/";
            return true;
        }

        var segments = text.Split('/');
        var result = new List<string>();
        for (var i = 1; i < segments.Length; i++)
        {
            var segment = segments[i];
            if (segment.Length == 0)
            {
                return false;
            }

            if (segment is "." or "..")
            {
                return false;
            }

            foreach (var c in segment)
            {
                var ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') ||
                         (c >= '0' && c <= '9') || c is '-' or '_' or '.' or '~';
                if (!ok)
                {
                    return false;
                }
            }

            result.Add(segment);
        }

        normalized = "/" + string.Join("/", result);
        return true;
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

    public bool AllowAnonymousReadOnly
    {
        get
        {
            lock (_configLock)
            {
                EnsureConfigLoadedLocked();
                return _config!.AllowAnonymousReadOnly;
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

    public int ActiveConnections => Volatile.Read(ref _activeRequests);

    public int UserCount => GetUsers().Count;

    public IReadOnlyList<FileServerUser> GetUsers()
    {
        lock (_configLock)
        {
            EnsureConfigLoadedLocked();
            return _config!.Users.Select(u => u.Clone()).ToList();
        }
    }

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

            var existing = _config.Users[index];
            if (_config.Users.Any(u =>
                    !ReferenceEquals(u, existing) &&
                    u.Username.Equals(newName, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("用户名已存在。");
            }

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

        WebDavConfig parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<WebDavConfig>(content, JsonOptions)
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

    private static void ValidateConfigStrict(WebDavConfig config)
    {
        if (!FileServerUtils.IsValidPort(config.Port))
        {
            throw new InvalidOperationException("端口必须在 1 到 65535 之间。");
        }

        if (!FileServerUtils.IsValidWebDavBindAddress(config.BindAddress))
        {
            throw new InvalidOperationException("监听地址必须是 IPv4 地址或 localhost。");
        }

        if (!TryNormalizePathPrefix(config.PathPrefix, out _))
        {
            throw new InvalidOperationException("访问路径前缀只能包含字母、数字、'-'、'_'、'.'、'~'，并以 '/' 分隔。");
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

    /// <summary>更新常用配置（端口 / 监听地址 / 匿名只读 / 访问路径前缀）。</summary>
    public void UpdateCommonConfig(
        int port, string bindAddress, bool bindIpv6, bool allowAnonymousReadOnly, string pathPrefix)
    {
        if (!FileServerUtils.IsValidPort(port))
        {
            throw new ArgumentOutOfRangeException(nameof(port), "端口必须在 1 到 65535 之间。");
        }

        if (!FileServerUtils.IsValidWebDavBindAddress(bindAddress))
        {
            throw new ArgumentException("监听地址必须是 IPv4 地址或 localhost。", nameof(bindAddress));
        }

        if (!TryNormalizePathPrefix(pathPrefix, out var normalizedPrefix))
        {
            throw new ArgumentException(
                "访问路径前缀只能包含字母、数字、'-'、'_'、'.'、'~'，并以 '/' 分隔。", nameof(pathPrefix));
        }

        lock (_configLock)
        {
            EnsureConfigLoadedLocked();
            _config!.Port = port;
            _config.BindAddress = bindAddress.Trim();
            _config.BindIpv6 = bindIpv6;
            _config.PathPrefix = normalizedPrefix;
            _config.AllowAnonymousReadOnly = allowAnonymousReadOnly;
            SaveConfigLocked();
        }

        ConfigChanged?.Invoke();
    }

    /// <summary>把配置整体恢复为指定的旧快照（保存后重启失败时回滚）。</summary>
    public void RestoreConfig(WebDavConfig snapshot)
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

    /// <summary>按监听地址 + IPv6 开关生成 HttpListener 前缀列表（包含访问路径前缀）。</summary>
    private static List<string> BuildListenerPrefixes(
        string bindAddress, bool ipv6, int port, string pathPrefix)
    {
        var path = pathPrefix == "/" ? "/" : pathPrefix.TrimEnd('/') + "/";
        var hosts = new List<string>();
        if (bindAddress.Equals(FileServerDefaults.BindAll, StringComparison.OrdinalIgnoreCase))
        {
            hosts.Add("+");
        }
        else
        {
            if (bindAddress.Equals(FileServerDefaults.BindLocalhostName, StringComparison.OrdinalIgnoreCase))
            {
                hosts.Add("localhost");
            }
            else
            {
                hosts.Add(bindAddress);
            }

            if (ipv6)
            {
                if (bindAddress.Equals(FileServerDefaults.BindLocalhostIpv4, StringComparison.OrdinalIgnoreCase) ||
                    bindAddress.Equals(FileServerDefaults.BindLocalhostName, StringComparison.OrdinalIgnoreCase))
                {
                    hosts.Add("[::1]");
                }
                else
                {
                    hosts.Add("[::]");
                }
            }
        }

        return hosts
            .Select(h => $"http://{h}:{port}{path}")
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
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
            var pathPrefix = TryNormalizePathPrefix(cfg.PathPrefix, out var normalizedPrefix)
                ? normalizedPrefix
                : WebDavDefaults.DefaultPathPrefix;
            var prefixes = BuildListenerPrefixes(cfg.BindAddress, cfg.BindIpv6, cfg.Port, pathPrefix);

            var listener = new HttpListener();
            foreach (var prefix in prefixes)
            {
                listener.Prefixes.Add(prefix);
            }

            // 手动解析 Basic 认证：HttpListener 自带的 Basic 模式会把 401 响应的
            // WWW-Authenticate 强制改写为 Basic realm=""，手动处理可返回完整的 realm。
            listener.AuthenticationSchemes = AuthenticationSchemes.Anonymous;

            try
            {
                listener.Start();
            }
            catch (Exception ex)
            {
                try
                {
                    listener.Close();
                }
                catch
                {
                    // 忽略
                }

                var prefixText = string.Join(", ", prefixes);
                FileServerLog.Error(LogPath, "WebDAV", $"监听 {prefixText} 失败：{ex.Message}");
                var message = $"监听 {prefixText} 失败：{ex.Message}";
                if (ex is HttpListenerException { ErrorCode: 5 })
                {
                    message += " 访问被拒绝：请改用 127.0.0.1 / localhost，或以管理员身份运行 / 添加 URL ACL。";
                }

                throw new InvalidOperationException(message, ex);
            }

            var cts = new CancellationTokenSource();
            _listener = listener;
            _cts = cts;
            _acceptTask = Task.Run(() => AcceptLoopAsync(listener, cts.Token));
            Volatile.Write(ref _running, true);

            FileServerLog.Info(LogPath, "WebDAV",
                $"服务已启动：{string.Join(", ", prefixes)}（绑定 {cfg.BindAddress}，IPv6={cfg.BindIpv6}，路径 {pathPrefix}），"
                + $"根目录 {root}，账号数 {cfg.Users.Count}，匿名只读={cfg.AllowAnonymousReadOnly}");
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

            var listener = _listener;
            var cts = _cts;
            var acceptTask = _acceptTask;
            _listener = null;
            _cts = null;
            _acceptTask = null;
            Volatile.Write(ref _running, false);

            try
            {
                cts?.Cancel();
            }
            catch
            {
                // 忽略
            }

            try
            {
                listener?.Stop();
            }
            catch
            {
                // 忽略
            }

            try
            {
                listener?.Close();
            }
            catch
            {
                // 忽略
            }

            try
            {
                if (acceptTask is not null)
                {
                    await Task.WhenAny(acceptTask, Task.Delay(2000));
                }
            }
            catch
            {
                // 忽略
            }

            try
            {
                var tasks = _inflight.Keys.ToArray();
                if (tasks.Length > 0)
                {
                    await Task.WhenAny(Task.WhenAll(tasks), Task.Delay(2000));
                }
            }
            catch
            {
                // 忽略
            }

            try
            {
                cts?.Dispose();
            }
            catch
            {
                // 忽略
            }

            FileServerLog.Info(LogPath, "WebDAV", "服务已停止");
            StateChanged?.Invoke();
        }
        finally
        {
            _lifecycleLock.Release();
        }
    }

    #endregion

    #region 请求处理

    private async Task AcceptLoopAsync(HttpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync();
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (HttpListenerException)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                await Task.Delay(50);
                continue;
            }
            catch (Exception ex)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    break;
                }

                FileServerLog.Error(LogPath, "WebDAV", $"接收请求循环出错：{ex.Message}");
                await Task.Delay(100);
                continue;
            }

            var task = Task.Run(() => HandleContextAsync(context));
            _inflight[task] = 0;
            _ = task.ContinueWith(t => { _inflight.TryRemove(t, out _); }, TaskScheduler.Default);
        }
    }

    private async Task HandleContextAsync(HttpListenerContext context)
    {
        Interlocked.Increment(ref _activeRequests);
        var request = context.Request;
        var method = request.HttpMethod?.ToUpperInvariant() ?? string.Empty;
        string? authUser = null;
        try
        {
            var cfg = GetConfigSnapshot();
            FileServerUser? user = null;
            var anonymous = false;

            var authHeader = request.Headers["Authorization"];
            if (!string.IsNullOrWhiteSpace(authHeader))
            {
                if (!TryParseBasicAuth(authHeader, out var username, out var password))
                {
                    FileServerLog.Warn(LogPath, "WebDAV-Auth",
                        $"登录失败（认证头格式无效），来源 {request.RemoteEndPoint}");
                    SendUnauthorized(context);
                    return;
                }

                user = AuthenticateUser(username, password);
                if (user is null)
                {
                    FileServerLog.Warn(LogPath, "WebDAV-Auth",
                        $"用户 '{username}' 登录失败，来源 {request.RemoteEndPoint}");
                    SendUnauthorized(context);
                    return;
                }

                authUser = user.Username;
                FileServerLog.Info(LogPath, "WebDAV-Auth",
                    $"用户 '{user.Username}' 登录成功，来源 {request.RemoteEndPoint}");
            }
            else if (cfg.AllowAnonymousReadOnly)
            {
                anonymous = true;
                authUser = "anonymous";
            }
            else
            {
                SendUnauthorized(context);
                return;
            }

            var readOnly = anonymous || user is null || !user.CanWrite;
            if (readOnly && WriteMethods.Contains(method))
            {
                try
                {
                    context.Response.StatusCode = 403;
                    context.Response.StatusDescription = "Forbidden";
                    context.Response.Close();
                }
                catch
                {
                    // 忽略
                }

                FileServerLog.Warn(LogPath, "WebDAV",
                    $"{method} {request.RawUrl} 用户={authUser} -> 403（只读）");
                return;
            }

            var baseRoot = RootDirectory;
            Directory.CreateDirectory(baseRoot);
            var relativeRoot = user?.RootDirectory ?? FileServerDefaults.DefaultUserRootDirectory;
            var userRoot = FileServerUtils.ResolveUserRootDirectory(baseRoot, relativeRoot);
            Directory.CreateDirectory(userRoot);

            var dispatcher = GetDispatcher(userRoot);
            var principal = new GenericPrincipal(
                new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, authUser ?? string.Empty) },
                    anonymous ? "Anonymous" : "Basic"),
                Array.Empty<string>());
            var davContext = new PrincipalHttpContext(new HttpContext(context), principal);

            await dispatcher.DispatchRequestAsync(davContext);
            var status = context.Response.StatusCode;
            FileServerLog.Info(LogPath, "WebDAV",
                $"{method} {request.RawUrl} 用户={authUser} -> {status}");
        }
        catch (Exception ex)
        {
            FileServerLog.Error(LogPath, "WebDAV",
                $"请求处理出错 {method} {request.RawUrl}：{ex.Message}");
            try
            {
                context.Response.StatusCode = 500;
                context.Response.Close();
            }
            catch
            {
                // 忽略
            }
        }
        finally
        {
            Interlocked.Decrement(ref _activeRequests);
        }
    }

    /// <summary>解析 HTTP Basic 认证头（Base64 解码 user:password，按 UTF-8 处理）。</summary>
    private static bool TryParseBasicAuth(string header, out string username, out string password)
    {
        username = string.Empty;
        password = string.Empty;
        var text = header.Trim();
        if (!text.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var token = text["Basic ".Length..].Trim();
        if (token.Length == 0)
        {
            return false;
        }

        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(token));
            var colon = decoded.IndexOf(':');
            if (colon < 0)
            {
                return false;
            }

            username = decoded[..colon];
            password = decoded[(colon + 1)..];
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void SendUnauthorized(HttpListenerContext context)
    {
        try
        {
            context.Response.StatusCode = 401;
            context.Response.Headers["WWW-Authenticate"] = "Basic realm=\"MyEnv WebDAV\"";
            context.Response.Close();
        }
        catch
        {
            // 忽略
        }
    }

    /// <summary>把指定的登录用户 Principal 注入 NWebDav 请求上下文。</summary>
    private sealed class PrincipalHttpContext : IHttpContext
    {
        private readonly IHttpContext _inner;
        private readonly IHttpSession _session;

        public PrincipalHttpContext(IHttpContext inner, IPrincipal principal)
        {
            _inner = inner;
            _session = new FixedHttpSession(principal);
        }

        public IHttpRequest Request => _inner.Request;

        public IHttpResponse Response => _inner.Response;

        public IHttpSession Session => _session;

        public Task CloseAsync() => _inner.CloseAsync();

        private sealed class FixedHttpSession : IHttpSession
        {
            public FixedHttpSession(IPrincipal principal) => Principal = principal;

            public IPrincipal Principal { get; }
        }
    }

    private WebDavDispatcher GetDispatcher(string userRoot)
    {
        var prefix = PathPrefix;
        var root = userRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var key = root + "|" + prefix;
        return _dispatchers.GetOrAdd(key, _ =>
        {
            var store = new DiskStore(root, isWritable: true, new InMemoryLockingManager());
            return new WebDavDispatcher(new PrefixStore(store, prefix), new RequestHandlerFactory());
        });
    }

    /// <summary>
    /// 访问路径前缀存储包装器：
    /// 请求 URL 保留 /webdav 前缀（用于生成正确的 PROPFIND href / Destination 等），
    /// 委托给 DiskStore 前把前缀剥离，使文件位于存储根目录而不是 &lt;root&gt;\webdav 下。
    /// </summary>
    private sealed class PrefixStore : IStore
    {
        private readonly IStore _inner;
        private readonly string _prefix;

        public PrefixStore(IStore inner, string prefix)
        {
            _inner = inner;
            _prefix = prefix;
        }

        public Task<IStoreItem?> GetItemAsync(Uri uri, IHttpContext httpContext) =>
            _inner.GetItemAsync(StripPrefix(uri), httpContext);

        public Task<IStoreCollection?> GetCollectionAsync(Uri uri, IHttpContext httpContext) =>
            _inner.GetCollectionAsync(StripPrefix(uri), httpContext);

        private Uri StripPrefix(Uri uri)
        {
            if (_prefix == "/")
            {
                return uri;
            }

            var path = uri.AbsolutePath;
            string stripped;
            if (path.Equals(_prefix, StringComparison.OrdinalIgnoreCase))
            {
                stripped = "/";
            }
            else if (path.StartsWith(_prefix + "/", StringComparison.OrdinalIgnoreCase))
            {
                stripped = path[_prefix.Length..];
            }
            else
            {
                stripped = "/";
            }

            return new Uri(uri.GetLeftPart(UriPartial.Authority) + stripped + uri.Query);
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

        return $"http://{host}:{Port}{PathWithTrailingSlash}";
    }

    #endregion

    #region NWebDav 日志适配

    private sealed class FileWebDavLoggerFactory : NWebDav.Server.Logging.ILoggerFactory
    {
        public NWebDav.Server.Logging.ILogger CreateLogger(Type type) => new FileWebDavLogger(type.Name);
    }

    private sealed class FileWebDavLogger : NWebDav.Server.Logging.ILogger
    {
        private readonly string _name;

        public FileWebDavLogger(string name) => _name = name;

        public bool IsLogEnabled(NWebDav.Server.Logging.LogLevel logLevel) =>
            logLevel >= NWebDav.Server.Logging.LogLevel.Warning;

        public void Log(
            NWebDav.Server.Logging.LogLevel logLevel, Func<string> messageFunc, Exception? exception = null)
        {
            if (!IsLogEnabled(logLevel))
            {
                return;
            }

            var message = messageFunc();
            if (exception is not null)
            {
                message += " | " + exception.Message;
            }

            var level = logLevel switch
            {
                NWebDav.Server.Logging.LogLevel.Warning => "WARN",
                NWebDav.Server.Logging.LogLevel.Error => "ERROR",
                NWebDav.Server.Logging.LogLevel.Fatal => "FATAL",
                _ => "INFO"
            };
            var logPath = LogPathStatic.Value;
            if (!string.IsNullOrEmpty(logPath))
            {
                FileServerLog.Write(logPath, level, _name, message);
            }
        }
    }

    /// <summary>静态实例用于 NWebDav 静态日志工厂访问当前日志路径；AppHost 创建服务时写入。</summary>
    private static class LogPathStatic
    {
        public static string? Value;
    }

    #endregion
}
