using MyEnv.Core;

namespace MyEnv.Models;

/// <summary>
/// PostgreSQL 某个版本的初始化设置草稿。
/// 密码不会以明文写进 JSON，只保存 DPAPI 加密后的 Base64 字符串。
/// </summary>
public sealed class PostgreSqlSetupDraft
{
    public string Version { get; set; } = string.Empty;

    /// <summary>
    /// 首次初始化时使用的超级用户名。旧草稿没有这个字段时为空，按默认 postgres 处理。
    /// </summary>
    public string SuperUserName { get; set; } = string.Empty;

    /// <summary>用户指定端口；null 表示自动分配。</summary>
    public int? Port { get; set; }

    public PostgreSqlAccessScope AccessScope { get; set; } = PostgreSqlAccessScope.LocalOnly;

    /// <summary>DPAPI 加密后的超级用户密码；空字符串表示没有保存密码。</summary>
    public string ProtectedPassword { get; set; } = string.Empty;

    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
}

/// <summary>postgresql-setup-drafts.json 的根对象。</summary>
public sealed class PostgreSqlSetupDraftFile
{
    public List<PostgreSqlSetupDraft> Drafts { get; set; } = [];
}

/// <summary>草稿读取结果；密码已经解密，只在内存中使用。</summary>
/// <param name="Exists">该版本是否已经有保存的设置。</param>
public sealed record PostgreSqlSetupDraftSnapshot(
    bool Exists,
    int? Port,
    PostgreSqlAccessScope AccessScope,
    string PostgresPassword,
    string SuperUserName = AppConstants.PostgreSqlSuperUserName,
    DateTimeOffset? UpdatedAt = null)
{
    public bool HasPassword => !string.IsNullOrEmpty(PostgresPassword);
}