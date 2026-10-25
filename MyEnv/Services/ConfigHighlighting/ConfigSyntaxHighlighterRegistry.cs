using MyEnv.Models;

namespace MyEnv.Services.ConfigHighlighting;

/// <summary>
/// 按组件 Id 选择高亮策略。
/// 以后真正接入 MySQL、Redis 的配置编辑时，只需在这里确认映射，
/// 对应的关键字规则已经独立维护在各自的策略类里。
/// </summary>
public static class ConfigSyntaxHighlighterRegistry
{
    private static readonly IConfigSyntaxHighlighter Nginx = new NginxConfigHighlighter();

    private static readonly IConfigSyntaxHighlighter MySql = new MySqlConfigHighlighter();

    private static readonly IConfigSyntaxHighlighter Redis = new RedisConfigHighlighter();

    private static readonly IConfigSyntaxHighlighter PlainText = new PlainTextConfigHighlighter();

    public static IConfigSyntaxHighlighter Resolve(string? componentId) =>
        componentId?.ToLowerInvariant() switch
        {
            ComponentCatalog.NginxId => Nginx,
            ComponentCatalog.MysqlId => MySql,
            ComponentCatalog.RedisId => Redis,
            _ => PlainText
        };
}
