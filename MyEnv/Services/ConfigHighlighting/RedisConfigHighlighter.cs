using System.Text.RegularExpressions;

namespace MyEnv.Services.ConfigHighlighting;

/// <summary>
/// Redis 配置（redis.conf）高亮：行首指令名、布尔值、数字、字符串，
/// 以及单独成行的 # 注释。
/// </summary>
public sealed class RedisConfigHighlighter : IConfigSyntaxHighlighter
{
    public string DisplayName => "Redis";

    public IReadOnlyList<ConfigHighlightRule> Rules { get; } =
    [
        new("\"(?:[^\"\\\\\\r\\n]|\\\\.)*\"", ConfigSyntaxToken.String),
        new("'(?:[^'\\\\\\r\\n]|\\\\.)*'", ConfigSyntaxToken.String),

        // Redis 的注释一般从行首（允许缩进）开始。
        new(
            "^[ \\t]*#[^\\r\\n]*",
            ConfigSyntaxToken.Comment,
            RegexOptions.Multiline),

        // 行首第一个单词是指令名，例如 bind、port、maxmemory。
        new(
            "(?<=^[ \\t]*)[A-Za-z][A-Za-z0-9_.-]*",
            ConfigSyntaxToken.Directive,
            RegexOptions.Multiline),

        new(
            "\\b(?:yes|no|on|off|true|false)\\b",
            ConfigSyntaxToken.Value,
            RegexOptions.IgnoreCase),

        new("\\b-?\\d+(?:\\.\\d+)?\\b", ConfigSyntaxToken.Number)
    ];
}
