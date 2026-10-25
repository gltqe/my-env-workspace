using System.Text.RegularExpressions;

namespace MyEnv.Services.ConfigHighlighting;

/// <summary>
/// Nginx 配置高亮：指令名（server、location、listen…）、常见开关值、
/// 变量（$host）、字符串、数字和 # 注释。
/// </summary>
public sealed class NginxConfigHighlighter : IConfigSyntaxHighlighter
{
    public string DisplayName => "Nginx";

    public IReadOnlyList<ConfigHighlightRule> Rules { get; } =
    [
        // 字符串必须排在注释前面：双引号里的 # 不是注释。
        new("\"(?:[^\"\\\\\\r\\n]|\\\\.)*\"", ConfigSyntaxToken.String),
        new("'(?:[^'\\\\\\r\\n]|\\\\.)*'", ConfigSyntaxToken.String),
        new("#[^\\r\\n]*", ConfigSyntaxToken.Comment),

        // 变量：$host、$remote_addr 等。
        new("\\$[A-Za-z_][A-Za-z0-9_]*", ConfigSyntaxToken.Variable),

        // 行首（允许缩进）的第一个单词是指令名。
        new(
            "(?<=^[ \\t]*)[A-Za-z_][A-Za-z0-9_]*",
            ConfigSyntaxToken.Directive,
            RegexOptions.Multiline),

        // 常见开关值。
        new(
            "\\b(?:on|off|yes|no|true|false)\\b",
            ConfigSyntaxToken.Value,
            RegexOptions.IgnoreCase),

        // 端口、超时时间、大小等数字，允许 10s、128k 这类单位后缀。
        new("\\b\\d+(?:\\.\\d+)?[kKmMgG]?\\b", ConfigSyntaxToken.Number)
    ];
}
