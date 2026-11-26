namespace MyEnv.Models;

/// <summary>应用外观主题，跟随系统表示不强制覆盖。</summary>
public enum AppThemeMode
{
    System,
    Light,
    Dark
}

/// <summary>窗口与托盘使用的系统材质。</summary>
public enum BackdropKind
{
    Mica,
    Acrylic
}

/// <summary>点击窗口关闭按钮时的行为。</summary>
public enum CloseBehavior
{
    Exit,
    MinimizeToTray
}

/// <summary>组件大类：服务组件或语言环境。</summary>
public enum ComponentKind
{
    Service,
    Language
}

/// <summary>
/// 下载缓存（安装包和未完成下载）的保留策略。
/// 每次应用启动时检查一次，在后台按文件的最后修改时间清理过期缓存，不会阻塞主线程。
/// </summary>
public enum ArchiveRetentionPolicy
{
    /// <summary>每次启动时清空缓存目录中的下载文件。</summary>
    DeleteImmediately,

    /// <summary>保留 3 天。</summary>
    Keep3Days,

    /// <summary>保留 7 天。</summary>
    Keep7Days,

    /// <summary>保留 30 天。</summary>
    Keep30Days,

    /// <summary>保留 150 天。</summary>
    Keep150Days,

    /// <summary>不自动删除任何缓存。</summary>
    Never
}

/// <summary>服务运行状态。</summary>
public enum ServiceRunState
{
    Stopped,
    Running
}

/// <summary>安装流程所在的阶段。</summary>
public enum InstallPhase
{
    Preparing,
    Downloading,
    Extracting,
    Importing,
    Finalizing,
    Completed,
    Paused,
    Failed
}

/// <summary>安装来源类型：从下载源下载或从本地目录导入。</summary>
public enum InstallSourceKind
{
    Download,
    Local
}

/// <summary>
/// 下载源的性质。界面只负责展示，下载流程不区分类型。
/// </summary>
public enum DownloadSourceType
{
    /// <summary>软件官网发布的原始安装包。</summary>
    Official,

    /// <summary>软件厂商（非官网主站）发布的构建，例如 Microsoft OpenJDK。</summary>
    Vendor,

    /// <summary>GitHub 仓库的 Release 资源。</summary>
    GitHub,

    /// <summary>第三方镜像站。</summary>
    Mirror
}

/// <summary>本地导入时文件的处理方式：复制到安装目录，或直接使用用户选择的原目录。</summary>
public enum LocalImportMode
{
    CopyToInstallDirectory,
    UseSourceDirectory
}

/// <summary>
/// MySQL root 账号允许连接的来源范围。
/// LocalOnly 对应只保留 root@localhost（本机连接），AnyHost 会额外创建 root@'%'。
/// </summary>
public enum MySqlRootAccessScope
{
    /// <summary>仅允许本机连接（127.0.0.1 / localhost）。</summary>
    LocalOnly,

    /// <summary>允许任意主机连接（root@'%'）。</summary>
    AnyHost,

    /// <summary>本地导入的已有实例，未读取到原有的账号配置，只能沿用。</summary>
    Unknown
}

/// <summary>
/// PostgreSQL postgres 账号允许连接的来源范围。
/// LocalOnly 对应 listen_addresses='localhost' 且 pg_hba 只允许回环地址；
/// AnyHost 会监听所有网卡，并在 pg_hba 中增加 0.0.0.0/0 与 ::/0 规则。
/// </summary>
public enum PostgreSqlAccessScope
{
    /// <summary>仅允许本机连接（127.0.0.1 / ::1）。</summary>
    LocalOnly,

    /// <summary>允许任意主机连接。</summary>
    AnyHost,

    /// <summary>本地导入的已有实例，未读取到原有的连接范围，只能沿用。</summary>
    Unknown
}

/// <summary>Redis 达到 maxmemory 后使用的内存淘汰策略。</summary>
public enum RedisMaxMemoryPolicy
{
    NoEviction,
    AllKeysLru,
    AllKeysLfu,
    AllKeysRandom,
    VolatileLru,
    VolatileLfu,
    VolatileRandom,
    VolatileTtl
}

/// <summary>Redis 日志级别。</summary>
public enum RedisLogLevel
{
    Debug,
    Verbose,
    Notice,
    Warning
}
