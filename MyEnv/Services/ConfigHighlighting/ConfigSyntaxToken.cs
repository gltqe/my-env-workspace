namespace MyEnv.Services.ConfigHighlighting;

/// <summary>
/// 配置文本中被高亮的语义类型。
/// 规则只负责判断“这是什么”，具体颜色由 <see cref="ConfigSyntaxPalette"/> 按明暗主题决定。
/// </summary>
public enum ConfigSyntaxToken
{
    /// <summary>注释，例如 Nginx 的 # 注释、MySQL 的 -- 与 /* */ 注释。</summary>
    Comment,

    /// <summary>指令名或配置键，例如 server、listen、max_connections。</summary>
    Directive,

    /// <summary>常见开关值，例如 on / off / true / false。</summary>
    Value,

    /// <summary>引号包裹的字符串。</summary>
    String,

    /// <summary>数字及带单位的大小，例如 8080、128M。</summary>
    Number,

    /// <summary>节名，例如 MySQL 的 [mysqld]。</summary>
    Section,

    /// <summary>变量，例如 Nginx 的 $host、$remote_addr。</summary>
    Variable
}
