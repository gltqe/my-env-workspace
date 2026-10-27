namespace MyEnv.Models;

/// <summary>
/// MySQL 某个版本的初始化设置草稿。
/// 密码不会以明文写进 JSON，只保存 DPAPI 加密后的 Base64 字符串。
/// </summary>
public sealed class MySqlSetupDraft
{
    public string Version { get; set; } = string.Empty;

    /// <summary>用户指定端口；null 表示自动分配。</summary>
    public int? Port { get; set; }

    public MySqlRootAccessScope RootAccessScope { get; set; } = MySqlRootAccessScope.LocalOnly;

    /// <summary>DPAPI 加密后的 root 密码；空字符串表示没有保存密码。</summary>
    public string ProtectedPassword { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
}

/// <summary>mysql-setup-drafts.json 的根对象。</summary>
public sealed class MySqlSetupDraftFile
{
    public List<MySqlSetupDraft> Drafts { get; set; } = [];
}

/// <summary>草稿读取结果；密码已经解密，只在内存中使用。</summary>
public sealed record MySqlSetupDraftSnapshot(
    int? Port,
    MySqlRootAccessScope RootAccessScope,
    string RootPassword)
{
    public bool HasPassword => !string.IsNullOrEmpty(RootPassword);
}
