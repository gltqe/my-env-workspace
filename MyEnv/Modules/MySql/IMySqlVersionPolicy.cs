namespace MyEnv.Modules.MySql;

/// <summary>
/// MySQL 不同大版本的差异策略。
/// 5.7、8.x、9.x 在认证插件、字符集排序规则和配置校验参数上并不相同，
/// 把这些差异集中到各自的策略类里，避免在安装、改密码等流程里散落大量 if/else。
/// </summary>
public interface IMySqlVersionPolicy
{
    /// <summary>便于日志和界面识别的策略说明。</summary>
    string Description { get; }

    /// <summary>该策略匹配哪个版本。由注册表按顺序挑选第一个匹配项。</summary>
    bool Matches(Version version);

    /// <summary>根账号使用的认证插件；null 表示使用服务器默认插件。</summary>
    string? PasswordPlugin { get; }

    /// <summary>默认字符集使用的排序规则。</summary>
    string ServerCollation { get; }

    /// <summary>是否需要在 my.ini 中显式写 default_authentication_plugin。</summary>
    string? DefaultAuthenticationPlugin { get; }

    /// <summary>是否需要关闭 X Protocol（默认端口 33060），避免多实例端口冲突。</summary>
    bool DisablesXProtocol { get; }

    /// <summary>是否支持 mysqld --validate-config。5.7 没有这个参数。</summary>
    bool SupportsValidateConfig { get; }

    /// <summary>
    /// 是否要求安装目录只包含 ASCII 字符。
    /// MySQL 所有支持版本在 Windows 上都无法正确读取中文路径，因此默认都要求 ASCII。
    /// </summary>
    bool RequiresAsciiPath { get; }
}
