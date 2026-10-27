namespace MyEnv.Modules.MySql;

/// <summary>
/// MySQL 9.x 的版本策略：认证插件、排序规则和行为与 8.x 基本一致，
/// 但单独成类，后续 9.x 出现差异时只需要改这里，不会误伤 8.x。
/// </summary>
public sealed class MySql90VersionPolicy : IMySqlVersionPolicy
{
    public string Description => "MySQL 9.x";

    public bool Matches(Version version) => version.Major >= 9;

    public string? PasswordPlugin => null;

    public string ServerCollation => "utf8mb4_0900_ai_ci";

    public string? DefaultAuthenticationPlugin => null;

    public bool DisablesXProtocol => true;

    public bool SupportsValidateConfig => true;

    // 9.x 与 8.x 一样，Windows 版无法正确读取中文路径。
    public bool RequiresAsciiPath => true;
}
