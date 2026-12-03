namespace MyEnv.Models;

/// <summary>
/// 一个可切换的 npm 安装源（registry）。
/// 这些地址只是界面上的预设选项，实际写入的是用户目录下的 .npmrc，
/// 不依赖当前安装的是哪个 Node.js 版本。
/// </summary>
public sealed class NpmRegistry
{
    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Url { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;
}

/// <summary>
/// 内置的 npm 安装源清单。
/// 默认安装源是 npm 官方仓库，其余为国内常用镜像，方便下载速度慢时切换。
/// </summary>
public static class NpmRegistryCatalog
{
    public const string OfficialId = "npm-official";
    public const string TaobaoId = "npm-taobao";
    public const string TencentId = "npm-tencent";
    public const string HuaweiId = "npm-huawei";
    public const string TsinghuaId = "npm-tsinghua";

    public const string OfficialUrl = "https://registry.npmjs.org/";

    public static IReadOnlyList<NpmRegistry> All { get; } =
    [
        new NpmRegistry
        {
            Id = OfficialId,
            Name = "npm 官方源",
            Url = OfficialUrl,
            Description = "npm 官方公共仓库，包最全，国内访问可能较慢。"
        },
        new NpmRegistry
        {
            Id = TaobaoId,
            Name = "淘宝镜像",
            Url = "https://registry.npmmirror.com/",
            Description = "阿里云提供的 npmmirror 镜像，国内访问速度快。"
        },
        new NpmRegistry
        {
            Id = TencentId,
            Name = "腾讯云镜像",
            Url = "https://mirrors.cloud.tencent.com/npm/",
            Description = "腾讯云提供的 npm 镜像。"
        },
        new NpmRegistry
        {
            Id = HuaweiId,
            Name = "华为云镜像",
            Url = "https://repo.huaweicloud.com/repository/npm/",
            Description = "华为云提供的 npm 镜像。"
        },
        new NpmRegistry
        {
            Id = TsinghuaId,
            Name = "清华大学镜像",
            Url = "https://mirrors.tuna.tsinghua.edu.cn/npm/",
            Description = "清华大学 TUNA 提供的 npm 镜像。"
        }
    ];

    /// <summary>按地址查找预设安装源；当前地址不是预设值时返回 null（界面按自定义地址显示）。</summary>
    public static NpmRegistry? FindByUrl(string? url)
    {
        var normalized = NormalizeUrl(url);
        if (normalized.Length == 0)
        {
            return null;
        }

        return All.FirstOrDefault(item =>
            string.Equals(NormalizeUrl(item.Url), normalized, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>去掉首尾空白和末尾斜杠，避免 https://a/ 与 https://a 被当成两个地址。</summary>
    public static string NormalizeUrl(string? url) =>
        (url ?? string.Empty).Trim().TrimEnd('/');
}