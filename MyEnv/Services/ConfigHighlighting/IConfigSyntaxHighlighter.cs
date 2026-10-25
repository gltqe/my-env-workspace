namespace MyEnv.Services.ConfigHighlighting;

/// <summary>
/// 一种配置格式的高亮策略。不同组件（Nginx / MySQL / Redis）需要不同的关键字集合，
/// 因此各自实现一份规则；编辑器只依赖这个接口，新增格式时不需要改对话框代码。
/// </summary>
public interface IConfigSyntaxHighlighter
{
    /// <summary>策略名称，仅用于调试和展示。</summary>
    string DisplayName { get; }

    /// <summary>按优先级排列的高亮规则。</summary>
    IReadOnlyList<ConfigHighlightRule> Rules { get; }
}
