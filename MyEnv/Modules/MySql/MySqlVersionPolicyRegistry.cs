namespace MyEnv.Modules.MySql;

/// <summary>
/// MySQL 版本策略注册表。
/// 按顺序匹配，找不到明确策略时使用最新的 9.x 策略：
/// 本地导入的未来版本至少可以按现代 MySQL 的默认行为尝试运行。
/// </summary>
public static class MySqlVersionPolicyRegistry
{
    private static readonly IMySqlVersionPolicy[] Policies =
    [
        new MySql57VersionPolicy(),
        new MySql80VersionPolicy(),
        new MySql90VersionPolicy()
    ];

    private static readonly IMySqlVersionPolicy Fallback = new MySql90VersionPolicy();

    public static IMySqlVersionPolicy Resolve(string? version)
    {
        if (Version.TryParse(version, out var parsed))
        {
            foreach (var policy in Policies)
            {
                if (policy.Matches(parsed))
                {
                    return policy;
                }
            }
        }

        return Fallback;
    }
}
