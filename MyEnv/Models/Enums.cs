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
/// 服务组件在左侧菜单中的分组：
/// 数据库（MySQL / PostgreSQL / Redis）、Web 服务（Nginx）、文件服务（FTP / WebDAV）。
/// </summary>
public enum ServiceCategory
{
    Database,
    WebServer,
    FileServer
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
    Finalizing,
    Completed,
    Paused,
    Failed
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
    AnyHost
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
    AnyHost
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
