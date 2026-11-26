using MyEnv.Core;

namespace MyEnv.Models;

/// <summary>已安装的一个服务版本。一个版本实例拥有独立端口和安装目录。</summary>
public sealed class InstalledService
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string ServiceId { get; set; } = string.Empty;

    public string Version { get; set; } = string.Empty;

    public string InstallPath { get; set; } = string.Empty;

    /// <summary>
    /// 主程序文件名（例如 nginx.exe）。默认值兼容旧数据；用户重命名后在这里持久化，
    /// 之后启动、停止、进程匹配都使用这个名称。
    /// </summary>
    public string ExecutableFileName { get; set; } = AppConstants.NginxExecutableFileName;

    public int Port { get; set; }

    public DateTimeOffset InstalledAt { get; set; } = DateTimeOffset.Now;

    public string SourceName { get; set; } = string.Empty;

    /// <summary>本地导入时是否直接使用原目录。为 true 时卸载只移除记录，不删除文件。</summary>
    public bool IsInPlace { get; set; }

    /// <summary>
    /// 安装目录是否是用户在安装时指定的（不在数据根目录的 services 下）。
    /// 这类目录由 MyEnv 创建并独占使用，卸载时允许删除；直接使用原目录的导入不会设置此标记。
    /// </summary>
    public bool IsCustomInstallPath { get; set; }

    // ---------------- MySQL 专用字段 ----------------
    // 其他服务的安装记录不会用到这些字段，反序列化旧数据时它们保持默认值。

    /// <summary>root 允许的连接来源。Unknown 表示本地导入的已有实例，未读取到原配置。</summary>
    public MySqlRootAccessScope MySqlRootAccessScope { get; set; } = MySqlRootAccessScope.Unknown;

    /// <summary>是否在 data 目录中保存了用 DPAPI 加密的 root 密码。</summary>
    public bool HasStoredMySqlRootPassword { get; set; }

    /// <summary>
    /// 初始化完成后从 SELECT VERSION() 读到的服务器实际版本。
    /// 旧记录或本地导入的已有实例可能为空，界面会提示“未记录”。
    /// </summary>
    public string MySqlActualVersion { get; set; } = string.Empty;

    // ---------------- PostgreSQL 专用字段 ----------------
    // 其他服务的安装记录不会用到这些字段，反序列化旧数据时它们保持默认值。

    /// <summary>
    /// 该实例的超级用户名。初始化时由 initdb 创建，之后可在常用配置中重命名。
    /// 旧记录可能为空，此时按默认的 postgres 处理。
    /// </summary>
    public string PostgreSqlSuperUserName { get; set; } = string.Empty;

    /// <summary>超级用户允许的连接来源。Unknown 表示本地导入的已有实例，未读取到原配置。</summary>
    public PostgreSqlAccessScope PostgreSqlAccessScope { get; set; } = PostgreSqlAccessScope.Unknown;

    /// <summary>是否在 data 目录中保存了用 DPAPI 加密的超级用户密码。</summary>
    public bool HasStoredPostgreSqlPassword { get; set; }

    /// <summary>
    /// 初始化完成后从 SHOW server_version 读到的服务器实际版本。
    /// 旧记录或本地导入的已有实例可能为空，界面会提示“未记录”。
    /// </summary>
    public string PostgreSqlActualVersion { get; set; } = string.Empty;
}

/// <summary>已安装的一个语言环境版本。</summary>
public sealed class InstalledLanguage
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string LanguageId { get; set; } = string.Empty;

    public string Version { get; set; } = string.Empty;

    public string InstallPath { get; set; } = string.Empty;

    public DateTimeOffset InstalledAt { get; set; } = DateTimeOffset.Now;

    public string SourceName { get; set; } = string.Empty;

    /// <summary>本地导入时是否直接使用原目录。为 true 时卸载只移除记录，不删除文件。</summary>
    public bool IsInPlace { get; set; }
}
