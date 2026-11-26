using MyEnv.Core;

namespace MyEnv.Models;

/// <summary>
/// 安装 PostgreSQL 时的初始化选项。所有选项都是可选的：
/// 端口留空由程序自动分配，密码留空由界面自动生成。
/// </summary>
public sealed class PostgreSqlInstallOptions : ComponentInstallOptions
{
    /// <summary>
    /// 首次初始化时创建的超级用户名，默认 postgres。
    /// 本地导入已有 data 目录时不会重命名，只会把这个名称记录到安装信息里。
    /// </summary>
    public string SuperUserName { get; init; } = AppConstants.PostgreSqlSuperUserName;

    /// <summary>首次初始化时设置的超级用户密码。本地导入已有 data 目录时不会使用。</summary>
    public string PostgresPassword { get; init; } = string.Empty;

    /// <summary>超级用户允许的连接来源。</summary>
    public PostgreSqlAccessScope AccessScope { get; init; } = PostgreSqlAccessScope.LocalOnly;

    /// <summary>是否填写了密码；用于区分“没填”和“允许空密码”。</summary>
    public bool HasPassword => !string.IsNullOrEmpty(PostgresPassword);
}