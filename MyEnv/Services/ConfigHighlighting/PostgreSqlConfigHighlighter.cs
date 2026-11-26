using System.Text.RegularExpressions;

namespace MyEnv.Services.ConfigHighlighting;

/// <summary>
/// PostgreSQL 配置（postgresql.conf / pg_hba.conf）高亮：
/// 等号左边的参数名、单引号字符串、布尔值、数字与大小单位，以及 # 行注释。
/// PostgreSQL 的注释只有 #，没有 MySQL 的节名和 -- 注释。
/// </summary>
public sealed class PostgreSqlConfigHighlighter : IConfigSyntaxHighlighter
{
    public string DisplayName => "PostgreSQL";

    public IReadOnlyList<ConfigHighlightRule> Rules { get; } =
    [
        new("'(?:[^'\\\\\\r\\n]|\\\\.)*'", ConfigSyntaxToken.String),
        new("\"(?:[^\"\\\\\\r\\n]|\\\\.)*\"", ConfigSyntaxToken.String),

        // 行注释：# 到行尾。放在字符串规则之后，引号内的 # 不会被当作注释。
        new("#[^\\r\\n]*", ConfigSyntaxToken.Comment),

        // 等号左边的参数名，例如 listen_addresses、shared_buffers。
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