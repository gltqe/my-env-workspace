using Microsoft.UI.Xaml;
using MyEnv.Core;

namespace MyEnv.Models;

/// <summary>可供安装的一个版本。下载地址可能是官方直链，也可能是经过代理的地址。</summary>
public sealed class SupportedVersion
{
    public string Version { get; init; } = string.Empty;

    public string DownloadUrl { get; init; } = string.Empty;

    public string FileName { get; init; } = string.Empty;

    /// <summary>
    /// 该版本附带的 npm 版本（目前仅 Node.js 使用）。
    /// Node.js 安装包会把 npm 一起打包，安装页和语言页需要同时展示；
    /// 其他组件没有这个概念，保持为空字符串。
    /// </summary>
    public string NpmVersion { get; init; } = string.Empty;

    public bool IsRecommended { get; init; }
}

/// <summary>
/// 一个可供选择的下载源。
/// 例如：Nginx 官网、Java 官方归档、Microsoft OpenJDK、Adoptium 的 GitHub 仓库。
/// 每个来源可以提供的版本不同，因此版本列表挂在来源下面，而不是组件下面。
/// 同一个仓库也可以有直连和代理两种来源；代理通过 <see cref="Proxy"/> 声明。
/// </summary>
public sealed class DownloadSource
{
    /// <summary>代理来源显示名的分隔符，例如“redis-windows · gh-proxy”。</summary>
    private const string ProxyNameSeparator = " · ";

    public string Id { get; init; } = string.Empty;

    /// <summary>
    /// 来源自身名称，例如“官方源”“Microsoft OpenJDK”“redis-windows”。
    /// 界面展示请使用 <see cref="DisplayName"/>，走代理时会自动补上代理名。
    /// </summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>
    /// 下载地址使用的代理；为 null 表示直连。
    /// 代理来源的显示名称会追加“ · 代理名”，例如“redis-windows · gh-proxy”，
    /// 让用户在选择来源时一眼分辨直连和代理。
    /// </summary>
    public DownloadProxy? Proxy { get; init; }

    /// <summary>
    /// 界面上显示的名称。命名约定：
    /// 直连来源显示名称本身；走代理时显示“名称 · 代理名”。
    /// </summary>
    public string DisplayName =>
        Proxy is null ? Name : $"{Name}{ProxyNameSeparator}{Proxy.DisplayName}";

    /// <summary>来源站点或平台，例如“nginx.org”“GitHub”。</summary>
    public string Provider { get; init; } = string.Empty;

    /// <summary>来源的简短说明，显示在来源卡片下方。</summary>
    public string Description { get; init; } = string.Empty;

    /// <summary>Segoe Fluent Icons 字形，用于没有官方图标时兜底。</summary>
    public string IconGlyph { get; init; } = string.Empty;

    /// <summary>
    /// 来源图标在 Assets 目录中的相对路径，例如 “Assets/github.svg”。
    /// 图标全部随程序打包，不在运行时访问网络。
    /// </summary>
    public string IconSource { get; init; } = string.Empty;

    public DownloadSourceType Type { get; init; } = DownloadSourceType.Official;

    /// <summary>来源主页，供用户手动查看或下载。为空时不显示链接。</summary>
    public string HomePageUrl { get; init; } = string.Empty;

    /// <summary>没有用户选择记录时的默认来源。</summary>
    public bool IsDefault { get; init; }

    public IReadOnlyList<SupportedVersion> Versions { get; init; } = [];

    /// <summary>
    /// 计算某个版本的实际下载地址。
    /// 直连来源直接返回原始地址；走代理时自动套上代理前缀，
    /// 避免在版本清单里手写代理地址、忘记同步两处。
    /// </summary>
    public string ResolveDownloadUrl(SupportedVersion version) =>
        Proxy is null ? version.DownloadUrl : Proxy.Wrap(version.DownloadUrl);

    /// <summary>来源类型的中文标签，直接用于界面展示。</summary>
    public string TypeLabel => Type switch
    {
        DownloadSourceType.Official => "官方",
        DownloadSourceType.Vendor => "厂商",
        DownloadSourceType.GitHub => "GitHub",
        DownloadSourceType.Mirror => "镜像",
        _ => "来源"
    };

    /// <summary>有官方图标时显示图片，没有时回退到字体图标。</summary>
    // 图标文件可能暂时缺失（例如从仓库直接调试运行），此时自动退回字体图标。
    public Visibility IconImageVisibility =>
        ComponentIcon.HasAsset(IconSource) ? Visibility.Visible : Visibility.Collapsed;

    public Visibility IconGlyphVisibility =>
        ComponentIcon.HasAsset(IconSource) ? Visibility.Collapsed : Visibility.Visible;
}

/// <summary>
/// 组件定义。服务组件和语言环境共用一套结构，通过 Kind 区分；
/// IsAvailable 标记当前版本是否真正支持安装。
/// </summary>
public sealed class ComponentDefinition
{
    private IReadOnlyList<SupportedVersion>? _versions;

    // XAML 类型信息需要无参构造，因此这里使用默认值而不是 required。
    // 实际数据全部来自 ComponentCatalog，创建后不会再修改。
    public string Id { get; init; } = string.Empty;

    public ComponentKind Kind { get; init; } = ComponentKind.Service;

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

    /// <summary>
    /// 配置文件由安装程序生成（例如 MySQL 的 my.ini）。
    /// 本地导入时不要求目录里已经存在该文件，安装流程会补写一份默认配置。
    /// </summary>
    public bool ConfigIsGenerated { get; init; }

    /// <summary>官方下载页面，用于服务页等只展示官网入口的位置。</summary>
    public string DownloadPageUrl { get; init; } = string.Empty;

    public IReadOnlyList<DownloadSource> DownloadSources { get; init; } = [];

    /// <summary>
    /// 所有来源提供的版本合集（按版本号去重，保留第一个来源的定义）。
    /// 安装页用它展示完整版本列表，再按当前来源判断某个版本是否可选。
    /// </summary>
    public IReadOnlyList<SupportedVersion> Versions => _versions ??= DownloadSources
        .SelectMany(source => source.Versions)
        .GroupBy(version => version.Version, StringComparer.OrdinalIgnoreCase)
        .Select(group => group.First())
        .ToList();
}
