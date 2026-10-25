namespace MyEnv.Services.ConfigHighlighting;

/// <summary>没有专用规则的纯文本策略，用于未来接入但尚未定义关键字的配置格式。</summary>
public sealed class PlainTextConfigHighlighter : IConfigSyntaxHighlighter
{
    public string DisplayName => "纯文本";

    public IReadOnlyList<ConfigHighlightRule> Rules { get; } = [];
}
