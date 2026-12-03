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

    // 与 8.x / 9.x 一样，5.7 的 mysqld 在 Windows 上也会截断非 ASCII 的 argv[0]，
    // 中文安装路径下无法完成初始化，因此同样要求纯 ASCII 路径。
    public bool RequiresAsciiPath => true;
}
