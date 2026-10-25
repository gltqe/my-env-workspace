using System.Text.RegularExpressions;

namespace MyEnv.Services.ConfigHighlighting;

/// <summary>
/// 一条高亮规则：用正则找出需要着色的文本，并标记它的语义类型。
/// 规则按声明顺序生效，先命中的区间不会被后面的规则重复着色，
/// 这样注释和字符串里的关键字就不会被误判。
/// </summary>
public sealed class ConfigHighlightRule
{
    public ConfigHighlightRule(
        string pattern,
        ConfigSyntaxToken token,
        RegexOptions options = RegexOptions.None)
    {
        Pattern = new Regex(
            pattern,
            options | RegexOptions.Compiled | RegexOptions.CultureInvariant);
        Token = token;
    }

    public Regex Pattern { get; }

    public ConfigSyntaxToken Token { get; }
}
