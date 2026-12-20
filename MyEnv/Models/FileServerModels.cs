using MyEnv.Core;

namespace MyEnv.Models;

/// <summary>
/// 文件服务器（FTP / WebDAV）用户账号。
/// 密码以明文保存在本地配置文件中：FTP 与 HTTP Basic 认证都需要用明文校验；
/// 配置文件同时支持在应用内直接查看 / 编辑，因此不加密。
/// </summary>
public sealed class FileServerUser
{
    /// <summary>用户名（登录账号）。</summary>
    public string Username { get; set; } = string.Empty;

    /// <summary>登录密码。</summary>
    public string Password { get; set; } = string.Empty;

    /// <summary>
    /// 用户根目录（相对于服务器根目录）："/" 表示服务器根目录本身，
    /// "/public" 表示服务器根目录下的 public 子目录。
    /// </summary>
    public string RootDirectory { get; set; } = FileServerDefaults.DefaultUserRootDirectory;

    /// <summary>是否拥有写入权限（上传 / 删除 / 重命名 / 新建目录等）。</summary>
    public bool CanWrite { get; set; } = true;

    /// <summary>账号是否启用。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>复制一份，避免编辑界面直接修改正在使用的配置对象。</summary>
    public FileServerUser Clone() => new()
    {
        Username = Username,
        Password = Password,
        RootDirectory = RootDirectory,
        CanWrite = CanWrite,
        Enabled = Enabled
    };
}

/// <summary>FTP 服务配置（保存到数据根目录的 config/ftp.json）。</summary>
public sealed class FtpConfig
{
    public int Port { get; set; } = FtpDefaults.DefaultPort;
    public string BindAddress { get; set; } = FtpDefaults.DefaultBindAddress;

    /// <summary>是否同时监听 IPv6 地址（如 127.0.0.1 叠加 ::1、0.0.0.0 叠加 ::）。</summary>
    public bool BindIpv6 { get; set; }

    /// <summary>根目录绝对路径；留空使用数据根目录下的默认目录。</summary>
    public string RootDirectory { get; set; } = string.Empty;

    public int MaxConnections { get; set; } = FtpDefaults.DefaultMaxConnections;

    /// <summary>空闲超时（秒），0 表示不限制。</summary>
    public int IdleTimeoutSeconds { get; set; } = FtpDefaults.DefaultIdleTimeoutSeconds;

    /// <summary>被动模式（PASV）端口范围。</summary>
    public int PasvMinPort { get; set; } = FtpDefaults.DefaultPasvMinPort;
    public int PasvMaxPort { get; set; } = FtpDefaults.DefaultPasvMaxPort;

    public List<FileServerUser> Users { get; set; } = [];
}

/// <summary>WebDAV 服务配置（保存到数据根目录的 config/webdav.json）。</summary>
public sealed class WebDavConfig
{
    public int Port { get; set; } = WebDavDefaults.DefaultPort;
    public string BindAddress { get; set; } = WebDavDefaults.DefaultBindAddress;

    /// <summary>是否同时监听 IPv6 地址。</summary>
    public bool BindIpv6 { get; set; }

    /// <summary>访问路径前缀（URL 路径），默认 /webdav；填 / 表示根路径。</summary>
    public string PathPrefix { get; set; } = WebDavDefaults.DefaultPathPrefix;

    /// <summary>根目录绝对路径；留空使用数据根目录下的默认目录。</summary>
    public string RootDirectory { get; set; } = string.Empty;

    /// <summary>是否允许匿名只读访问（无需账号密码，仅可读取和列出目录）。</summary>
    public bool AllowAnonymousReadOnly { get; set; }

    public List<FileServerUser> Users { get; set; } = [];
}

/// <summary>文件服务器公共默认值与约束。</summary>
public static class FileServerDefaults
{
    public const string DefaultUsername = "admin";
    public const string DefaultPassword = "admin";
    public const string DefaultUserRootDirectory = "/";
    public const int MinPort = AppConstants.MinTcpPort;
    public const int MaxPort = AppConstants.MaxTcpPort;

    public const string BindLocalhostIpv4 = "127.0.0.1";
    public const string BindLocalhostName = "localhost";
    public const string BindAll = "0.0.0.0";
    public const string BindAllIpv6 = "[::]";
}

/// <summary>FTP 默认值与约束。</summary>
public static class FtpDefaults
{
    public const int DefaultPort = 21;
    public const string DefaultBindAddress = FileServerDefaults.BindLocalhostIpv4;
    public const int DefaultMaxConnections = 50;
    public const int MinMaxConnections = 1;
    public const int MaxMaxConnections = 1000;
    public const int DefaultIdleTimeoutSeconds = 300;
    public const int MinIdleTimeoutSeconds = 0;
    public const int MaxIdleTimeoutSeconds = 86400;
    public const int DefaultPasvMinPort = 50000;
    public const int DefaultPasvMaxPort = 50100;
    public const string RootFolderName = "ftp";
    public const string RootSubFolderName = "root";
}

/// <summary>WebDAV 默认值与约束。</summary>
public static class WebDavDefaults
{
    // 参考实现默认 8080，但本项目的 Nginx 默认从 8080 开始分配端口；
    // 这里改用 8081，避免同时使用 Nginx 与 WebDAV 时首次启动即端口冲突。
    public const int DefaultPort = 8081;
    public const string DefaultBindAddress = FileServerDefaults.BindLocalhostIpv4;
    public const string DefaultPathPrefix = "/webdav";
    public const string RootFolderName = "webdav";
    public const string RootSubFolderName = "root";
}
