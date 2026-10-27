namespace MyEnv.Modules.MySql;

/// <summary>
/// MySQL 5.7 的版本策略：
/// 使用 mysql_native_password 和 utf8mb4_unicode_ci，不支持 --validate-config。
/// </summary>
public sealed class MySql57VersionPolicy : IMySqlVersionPolicy
{
    public string Description => "MySQL 5.7";

    public bool Matches(Version version) => version.Major == 5;

    public string? PasswordPlugin => "mysql_native_password";

    public string ServerCollation => "utf8mb4_unicode_ci";

    public string? DefaultAuthenticationPlugin => "mysql_native_password";

    public bool DisablesXProtocol => false;

    public bool SupportsValidateConfig => false;

    // 5.7 可以正常读取中文路径，不需要限制安装目录。
    public bool RequiresAsciiPath => false;
}
