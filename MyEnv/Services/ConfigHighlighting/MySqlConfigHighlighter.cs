using System.Text.RegularExpressions;

namespace MyEnv.Services.ConfigHighlighting;

/// <summary>
/// MySQL 配置（my.ini / my.cnf）高亮：节名 [mysqld]、等号左边的配置键、
/// 布尔值、数字与大小单位、字符串，以及 #、--、/* */ 三种注释。
/// </summary>
public sealed class MySqlConfigHighlighter : IConfigSyntaxHighlighter
{
    public string DisplayName => "MySQL";

    public IReadOnlyList<ConfigHighlightRule> Rules { get; } =
    [
        new("\"(?:[^\"\\\\\\r\\n]|\\\\.)*\"", ConfigSyntaxToken.String),
        new("'(?:[^'\\\\\\r\\n]|\\\\.)*'", ConfigSyntaxToken.String),

        // MySQL 的行注释：# 任意位置到行尾；-- 后必须跟空白，与官方规则一致。
        new("#[^\\r\\n]*", ConfigSyntaxToken.Comment),
        new("--[ \\t][^\\r\\n]*", ConfigSyntaxToken.Comment),

        // 块注释允许跨行。
        new("/\\*.*?\\*/", ConfigSyntaxToken.Comment, RegexOptions.Singleline),

        // 节名：[mysqld]、[client] 等。
        new(
            "^[ \\t]*\\[[^\\]\\r\\n]+\\]",
            ConfigSyntaxToken.Section,
            RegexOptions.Multiline),

        // 等号左边的键名。
        new(
            "(?<=^[ \\t]*)[A-Za-z_][A-Za-z0-9_.-]*(?=[ \\t]*=)",
            ConfigSyntaxToken.Directive,
            RegexOptions.Multiline),

        new(
            "\\b(?:on|off|true|false|yes|no)\\b",
            ConfigSyntaxToken.Value,
            RegexOptions.IgnoreCase),

        new(
            "\\b\\d+(?:\\.\\d+)?[kKmMgGtTpPeE]?\\b",
            ConfigSyntaxToken.Number)
    ];
}
