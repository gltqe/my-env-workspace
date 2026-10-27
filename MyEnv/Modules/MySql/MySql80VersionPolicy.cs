namespace MyEnv.Modules.MySql;

/// <summary>
/// MySQL 8.x 的版本策略：
/// 使用服务器默认的 caching_sha2_password 和 utf8mb4_0900_ai_ci，
/// 支持 --validate-config，并关闭 X Protocol 避免多实例端口冲突。
/// </summary>
public sealed class MySql80VersionPolicy : IMySqlVersionPolicy
{
    public string Description => "MySQL 8.x";

    public bool Matches(Version version) => version.Major == 8;

    public string? PasswordPlugin => null;

    public string ServerCollation => "utf8mb4_0900_ai_ci";

    public string? DefaultAuthenticationPlugin => null;

    public bool DisablesXProtocol => true;

    public bool SupportsValidateConfig => true;

    // 8.x 在 Windows 上无法正确读取包含中文的 basedir / datadir。
    public bool RequiresAsciiPath => true;
}
