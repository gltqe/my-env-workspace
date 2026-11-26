using MyEnv.Models;

namespace MyEnv.Services.ConfigHighlighting;

/// <summary>
/// 按组件 Id 选择高亮策略。Nginx、MySQL、Redis 各有独立的关键字规则；
/// 未注册的组件回退到纯文本，避免把未知格式染成错误颜色。
/// </summary>
public static class ConfigSyntaxHighlighterRegistry
{
    private static readonly IConfigSyntaxHighlighter Nginx = new NginxConfigHighlighter();

    private static readonly IConfigSyntaxHighlighter MySql = new MySqlConfigHighlighter();

    private static readonly IConfigSyntaxHighlighter PostgreSql = new PostgreSqlConfigHighlighter();

    private static readonly IConfigSyntaxHighlighter Redis = new RedisConfigHighlighter();

    private static readonly IConfigSyntaxHighlighter PlainText = new PlainTextConfigHighlighter();

    public static IConfigSyntaxHighlighter Resolve(string? componentId) =>
        componentId?.ToLowerInvariant() switch
        {
            ComponentCatalog.NginxId => Nginx,
            ComponentCatalog.MysqlId => MySql,
            ComponentCatalog.PostgreSqlId => PostgreSql,
            ComponentCatalog.RedisId => Redis,
            _ => PlainText
        };
}
