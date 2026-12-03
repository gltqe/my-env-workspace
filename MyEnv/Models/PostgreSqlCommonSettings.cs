using MyEnv.Core;

namespace MyEnv.Models;

/// <summary>
/// PostgreSQL 常用配置表单的数据模型。
/// 这里的属性都是“用户在表单里看到的值”，保存时由 PostgreSqlService 转换成 postgresql.conf 的配置项。
/// 内存参数统一使用 PostgreSQL 支持的写法（例如 128MB），保存时保留用户输入的单位。
/// </summary>
public sealed class PostgreSqlCommonSettings
{
    /// <summary>
    /// 超级用户名。默认 postgres；保存时如果和数据库中现有的名称不同，
    /// PostgreSqlService 会真正执行 ALTER ROLE ... RENAME TO 重命名。
    /// </summary>
    public string SuperUserName { get; set; } = AppConstants.PostgreSqlSuperUserName;

    /// <summary>服务端口。</summary>
    public int Port { get; set; }

    /// <summary>最大连接数（max_connections）。</summary>
    public int MaxConnections { get; set; } = AppConstants.PostgreSqlDefaultMaxConnections;

    /// <summary>共享缓冲区大小（shared_buffers），例如 128MB。</summary>
    public string SharedBuffers { get; set; } = AppConstants.PostgreSqlDefaultSharedBuffers;

    /// <summary>每个排序 / 哈希操作可用的内存（work_mem），例如 4MB。</summary>
    public string WorkMem { get; set; } = AppConstants.PostgreSqlDefaultWorkMem;

    /// <summary>维护操作可用内存（maintenance_work_mem），例如 64MB。</summary>
    public string MaintenanceWorkMem { get; set; } = AppConstants.PostgreSqlDefaultMaintenanceWorkMem;

    /// <summary>查询规划器对系统缓存规模的估计（effective_cache_size），例如 4GB。</summary>
    public string EffectiveCacheSize { get; set; } = AppConstants.PostgreSqlDefaultEffectiveCacheSize;

    /// <summary>服务器时区（timezone），例如 Asia/Shanghai；留空表示使用系统时区。</summary>
    public string TimeZone { get; set; } = string.Empty;

    /// <summary>
    /// 慢查询阈值，单位毫秒（log_min_duration_statement）。
    /// -1 表示关闭；0 表示记录所有语句。
    /// </summary>
    public int LogMinDurationMilliseconds { get; set; } = -1;

    /// <summary>
    /// 超级用户密码。界面上是明文输入框：
    /// 读取时填入旧密码，留空表示“不修改”。
    /// </summary>
    public string PostgresPassword { get; set; } = string.Empty;

    /// <summary>
    /// 仅保存账号记录。勾选时超级用户名和密码只写入 MyEnv 本机保存的记录，
    /// 不连接数据库、不执行重命名或改密；适用于用户已在其他工具中改过账号的情况。
    /// </summary>
    public bool SaveAccountOnly { get; set; }

    /// <summary>创建一份内容相同、互不影响的副本，便于保存失败时回滚。</summary>
    public PostgreSqlCommonSettings Clone() => (PostgreSqlCommonSettings)MemberwiseClone();
}