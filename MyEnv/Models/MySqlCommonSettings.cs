using MyEnv.Core;

namespace MyEnv.Models;

/// <summary>
/// MySQL 常用配置表单的数据模型。
/// 这里的属性都是“用户在表单里看到的值”，保存时由 MySqlService 转换成 my.ini 的配置项。
/// </summary>
public sealed class MySqlCommonSettings
{
    /// <summary>服务端口。</summary>
    public int Port { get; set; }

    /// <summary>最大连接数（max_connections）。</summary>
    public int MaxConnections { get; set; } = AppConstants.MySqlDefaultMaxConnections;

    /// <summary>单个数据包的最大大小（max_allowed_packet），例如 64M。</summary>
    public string MaxAllowedPacket { get; set; } = AppConstants.MySqlDefaultMaxAllowedPacket;

    /// <summary>默认时区（default-time-zone），例如 +08:00；留空表示使用系统时区。</summary>
    public string DefaultTimeZone { get; set; } = string.Empty;

    /// <summary>服务器字符集（character-set-server），例如 utf8mb4。</summary>
    public string CharacterSet { get; set; } = AppConstants.MySqlDefaultCharacterSet;

    /// <summary>服务器排序规则（collation-server），例如 utf8mb4_0900_ai_ci。</summary>
    public string Collation { get; set; } = string.Empty;

    /// <summary>是否开启慢查询日志（slow_query_log）。</summary>
    public bool SlowQueryLog { get; set; }

    /// <summary>慢查询阈值，单位秒（long_query_time）。</summary>
    public double LongQueryTimeSeconds { get; set; } = AppConstants.MySqlDefaultLongQueryTimeSeconds;

    /// <summary>
    /// root 密码。界面上是明文输入框：
    /// 读取时填入旧密码，留空表示“不修改”（MySQL 的密码不能通过配置清空）。
    /// </summary>
    public string RootPassword { get; set; } = string.Empty;

    /// <summary>
    /// 仅保存账号记录。勾选时 root 密码只写入 MyEnv 本机保存的记录，
    /// 不连接数据库、不执行改密；适用于用户已在其他工具中改过密码的情况。
    /// </summary>
    public bool SaveAccountOnly { get; set; }

    /// <summary>创建一份内容相同、互不影响的副本，便于保存失败时回滚。</summary>
    public MySqlCommonSettings Clone() => (MySqlCommonSettings)MemberwiseClone();
}
