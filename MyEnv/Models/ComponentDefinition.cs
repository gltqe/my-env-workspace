using Microsoft.UI.Xaml;
using MyEnv.Core;

namespace MyEnv.Models;

/// <summary>在线清单中的一个可安装版本。</summary>
public sealed class SupportedVersion
{
    public string Version { get; init; } = string.Empty;

    /// <summary>安装包的原始下载地址，代理地址在创建安装任务时单独解析。</summary>
    public string DownloadUrl { get; init; } = string.Empty;

    public string FileName { get; init; } = string.Empty;

    /// <summary>
    /// 该版本附带的 npm 版本（目前仅 Node.js 使用）。
    /// Node.js 安装包会把 npm 一起打包，安装页和语言页需要同时展示；
    /// 其他组件没有这个概念，保持为空字符串。
    /// </summary>
    public string NpmVersion { get; init; } = string.Empty;
}

/// <summary>
/// 组件中由代码拥有的元数据：图标、名称、官网、安装布局等。
/// 可安装的版本和下载地址全部来自在线清单，不在这里写死。
/// </summary>
public sealed class ComponentDefinition
{
    // XAML 类型信息需要无参构造，因此这里使用默认值而不是 required。
    // 实际数据全部来自 ComponentCatalog，创建后不会再修改。
    public string Id { get; init; } = string.Empty;

    public ComponentKind Kind { get; init; } = ComponentKind.Service;

    /// <summary>服务组件所属的左侧菜单分组；语言组件不使用该字段。</summary>
    public ServiceCategory Category { get; init; } = ServiceCategory.Database;

    public string DisplayName { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    /// <summary>Segoe Fluent Icons 字形，作为图标文件缺失时的兜底。</summary>
    public string Glyph { get; init; } = string.Empty;

    /// <summary>
    /// 组件图标在 Assets 目录中的相对路径，例如 “Assets/nginx.ico”。
    /// 图标来自各软件官网的 favicon，随程序打包，不在运行时访问网络。
    /// </summary>
    public string IconSource { get; init; } = string.Empty;

    public bool IsAvailable { get; init; } = true;

    public int SuggestedPortStart { get; init; } = 8080;

    public string? ExecutableRelativePath { get; init; }

    public string? ConfigRelativePath { get; init; }

    /// <summary>官方页面，用于服务页、安装页等展示官网入口。</summary>
    public string DownloadPageUrl { get; init; } = string.Empty;

    public Visibility IconImageVisibility =>
        ComponentIcon.HasAsset(IconSource) ? Visibility.Visible : Visibility.Collapsed;

    public Visibility IconGlyphVisibility =>
        ComponentIcon.HasAsset(IconSource) ? Visibility.Collapsed : Visibility.Visible;
}
