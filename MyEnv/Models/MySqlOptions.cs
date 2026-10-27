namespace MyEnv.Models;

/// <summary>
/// 安装 MySQL 时的初始化选项。所有选项都是可选的：
/// 端口留空由程序自动分配，密码留空由界面自动生成。
/// </summary>
public sealed class MySqlInstallOptions : ComponentInstallOptions
{
    /// <summary>首次初始化时设置的 root 密码。本地导入已有 data 目录时不会使用。</summary>
    public string RootPassword { get; init; } = string.Empty;

    /// <summary>root 账号允许的连接来源。</summary>
    public MySqlRootAccessScope RootAccessScope { get; init; } = MySqlRootAccessScope.LocalOnly;

    /// <summary>是否填写了密码；用于区分“没填”和“允许空密码”。</summary>
    public bool HasPassword => !string.IsNullOrEmpty(RootPassword);
}
