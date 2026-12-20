using MyEnv.Core;

namespace MyEnv.Models;

/// <summary>
/// 项目内置的组件元数据目录。
/// 这里只保留代码拥有的名称、图标、官网、安装布局等信息；
/// 可安装的版本和下载地址全部来自在线 JSON 清单（CatalogService）。
/// </summary>
public static class ComponentCatalog
{
    public const string NginxId = "nginx";
    public const string MysqlId = "mysql";
    public const string PostgreSqlId = "postgresql";
    public const string RedisId = "redis";
    public const string FtpId = "ftp";
    public const string WebDavId = "webdav";
    public const string JavaOpenJdkId = "java-openjdk";
    public const string JavaOracleId = "java-oracle";
    public const string JavaZuluId = "java-zulu";
    public const string JavaScriptId = "javascript";
    public const string PythonId = "python";
    public const string RustId = "rust";

    /// <summary>Java 家族的三个来源 ID。共享同一套 JAVA_HOME / PATH 环境变量。</summary>
    public static IReadOnlyList<string> JavaFamilyIds { get; } =
        [JavaOpenJdkId, JavaOracleId, JavaZuluId];

    public static readonly ComponentDefinition Nginx = new()
    {
        Id = NginxId,
        Kind = ComponentKind.Service,
        Category = ServiceCategory.WebServer,
        DisplayName = "Nginx",
        Description = "高性能 HTTP 服务器与反向代理",
        Glyph = "\uE774",
        IconSource = "Assets/nginx.ico",
        IsAvailable = true,
        SuggestedPortStart = 8080,
        ExecutableRelativePath = "nginx.exe",
        ConfigRelativePath = Path.Combine("conf", "nginx.conf"),
        DownloadPageUrl = "https://nginx.org/en/download.html"
    };

    public static readonly ComponentDefinition Mysql = new()
    {
        Id = MysqlId,
        Kind = ComponentKind.Service,
        Category = ServiceCategory.Database,
        DisplayName = "MySQL",
        Description = "关系型数据库（手动进程，不注册 Windows 服务）",
        Glyph = "\uE8F1",
        IconSource = "Assets/mysql.ico",
        IsAvailable = true,
        SuggestedPortStart = 3306,
        ExecutableRelativePath = Path.Combine("bin", "mysqld.exe"),
        ConfigRelativePath = "my.ini",
        DownloadPageUrl = "https://dev.mysql.com/downloads/mysql/"
    };

    public static readonly ComponentDefinition PostgreSql = new()
    {
        Id = PostgreSqlId,
        Kind = ComponentKind.Service,
        Category = ServiceCategory.Database,
        DisplayName = "PostgreSQL",
        Description = "关系型数据库（手动进程，不注册 Windows 服务）",
        Glyph = "\uE8F1",
        IconSource = "Assets/postgresql.png",
        IsAvailable = true,
        SuggestedPortStart = AppConstants.PostgreSqlDefaultPort,
        ExecutableRelativePath = Path.Combine(
            AppConstants.PostgreSqlBinFolderName,
            AppConstants.PostgreSqlExecutableFileName),
        ConfigRelativePath = Path.Combine(
            AppConstants.PostgreSqlDataFolderName,
            AppConstants.PostgreSqlConfigFileName),
        DownloadPageUrl = "https://www.enterprisedb.com/download-postgresql-binaries"
    };

    public static readonly ComponentDefinition Redis = new()
    {
        Id = RedisId,
        Kind = ComponentKind.Service,
        Category = ServiceCategory.Database,
        DisplayName = "Redis",
        Description = "高性能内存键值缓存（社区维护的 Windows 构建）",
        Glyph = "\uE945",
        IconSource = "Assets/redis.ico",
        IsAvailable = true,
        SuggestedPortStart = 6379,
        ExecutableRelativePath = "redis-server.exe",
        ConfigRelativePath = "redis.conf",
        DownloadPageUrl = "https://github.com/redis-windows/redis-windows"
    };

    /// <summary>
    /// FTP 文件服务器：参考 daen-env 的进程内实现（FubarDev.FtpServer）。
    /// 不需要下载安装包，随应用启动 / 停止，配置、账号和日志保存在数据根目录内。
    /// </summary>
    public static readonly ComponentDefinition Ftp = new()
    {
        Id = FtpId,
        Kind = ComponentKind.Service,
        Category = ServiceCategory.FileServer,
        DisplayName = "FTP",
        Description = "进程内 FTP 文件服务器，支持多账号与独立根目录",
        Glyph = "\uE8B7",
        IconSource = "Assets/ftp.png",
        IsAvailable = true,
        SuggestedPortStart = FtpDefaults.DefaultPort,
        DownloadPageUrl = "https://github.com/FubarDevelopment/FtpServer"
    };

    /// <summary>
    /// WebDAV 文件服务器：参考 daen-env 的进程内实现（NWebDav.Server + HttpListener）。
    /// HTTP Basic 认证，支持按用户配置根目录、只读权限和可选匿名只读访问。
    /// </summary>
    public static readonly ComponentDefinition WebDav = new()
    {
        Id = WebDavId,
        Kind = ComponentKind.Service,
        Category = ServiceCategory.FileServer,
        DisplayName = "WebDAV",
        Description = "进程内 WebDAV 文件服务器，支持 HTTP Basic 认证与只读账号",
        Glyph = "\uE8B7",
        IconSource = "Assets/webdav.png",
        IsAvailable = true,
        SuggestedPortStart = WebDavDefaults.DefaultPort,
        DownloadPageUrl = "https://github.com/zeljkoavramovic/nwebdav"
    };

    public static readonly ComponentDefinition JavaOpenJdk = new()
    {
        Id = JavaOpenJdkId,
        Kind = ComponentKind.Language,
        DisplayName = "OpenJDK",
        Description = "OpenJDK 官方参考实现",
        Glyph = "\uE943",
        IconSource = "Assets/openjdk.ico",
        IsAvailable = true,
        ExecutableRelativePath = Path.Combine("bin", "java.exe"),
        DownloadPageUrl = "https://jdk.java.net/archive/"
    };

    public static readonly ComponentDefinition JavaOracle = new()
    {
        Id = JavaOracleId,
        Kind = ComponentKind.Language,
        DisplayName = "OracleJDK",
        Description = "Oracle 官方 JDK 构建",
        Glyph = "\uE943",
        IconSource = "Assets/oraclejdk.ico",
        IsAvailable = true,
        ExecutableRelativePath = Path.Combine("bin", "java.exe"),
        DownloadPageUrl = "https://www.oracle.com/java/technologies/downloads/"
    };

    public static readonly ComponentDefinition JavaZulu = new()
    {
        Id = JavaZuluId,
        Kind = ComponentKind.Language,
        DisplayName = "ZuluJDK",
        Description = "Azul Zulu 构建的 OpenJDK",
        Glyph = "\uE943",
        IconSource = "Assets/zulujdk.png",
        IsAvailable = true,
        ExecutableRelativePath = Path.Combine("bin", "java.exe"),
        DownloadPageUrl = "https://www.azul.com/downloads/?package=jdk#zulu"
    };

    public static readonly ComponentDefinition JavaScript = new()
    {
        Id = JavaScriptId,
        Kind = ComponentKind.Language,
        DisplayName = "Node.js",
        Description = "Node.js 多版本环境管理（自带 npm）",
        Glyph = "\uE943",
        IconSource = "Assets/nodejs.svg",
        IsAvailable = true,
        ExecutableRelativePath = "node.exe",
        DownloadPageUrl = "https://nodejs.org/en/download"
    };

    public static readonly ComponentDefinition Python = new()
    {
        Id = PythonId,
        Kind = ComponentKind.Language,
        DisplayName = "Python",
        Description = "Python 解释器环境（即将支持）",
        Glyph = "\uE943",
        IconSource = "Assets/python.ico",
        IsAvailable = false,
        DownloadPageUrl = "https://www.python.org/"
    };

    public static readonly ComponentDefinition Rust = new()
    {
        Id = RustId,
        Kind = ComponentKind.Language,
        DisplayName = "Rust",
        Description = "Rust 工具链环境（即将支持）",
        Glyph = "\uE943",
        IconSource = "Assets/rust.png",
        IsAvailable = false,
        DownloadPageUrl = "https://www.rust-lang.org/"
    };

    public static IReadOnlyList<ComponentDefinition> All { get; } =
    [
        Nginx, Mysql, PostgreSql, Redis, Ftp, WebDav,
        JavaOpenJdk, JavaOracle, JavaZulu,
        JavaScript, Python, Rust
    ];

    public static IReadOnlyList<ComponentDefinition> Services { get; } =
        All.Where(item => item.Kind == ComponentKind.Service).ToList();

    /// <summary>只包含需要下载安装包的外部服务组件（排除进程内文件服务器）。</summary>
    public static IReadOnlyList<ComponentDefinition> InstallableServices { get; } =
        Services.Where(item => item.Category != ServiceCategory.FileServer).ToList();

    /// <summary>判断组件是否为进程内文件服务器（FTP / WebDAV），它不需要下载安装。</summary>
    public static bool IsFileServer(string? id) =>
        !string.IsNullOrWhiteSpace(id) &&
        Find(id) is { Category: ServiceCategory.FileServer };

    public static IReadOnlyList<ComponentDefinition> Languages { get; } =
        All.Where(item => item.Kind == ComponentKind.Language).ToList();

    public static ComponentDefinition? Find(string? id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : All.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));

    public static bool IsJavaLanguageId(string? id) =>
        !string.IsNullOrWhiteSpace(id)
        && JavaFamilyIds.Contains(id, StringComparer.OrdinalIgnoreCase);

    /// <summary>判断某个 ID 是否是当前支持的组件（服务或已开放安装的语言）。</summary>
    public static bool SupportsId(string? id) =>
        Find(id) is { IsAvailable: true };
}
