namespace MyEnv.Models;

/// <summary>
/// 下载代理配置。代理站把原始下载地址直接拼接在代理前缀后面，例如：
/// https://gh-proxy.com/https://github.com/owner/repo/releases/download/...
/// 以后接入新的代理站时，在 <see cref="DownloadProxyCatalog.All"/> 中增加一条配置即可。
/// </summary>
public sealed class DownloadProxy
{
    /// <summary>设置中保存的稳定标识。</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>界面上显示的名称，例如“gh-proxy”。</summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>代理前缀，必须以“/”结尾。</summary>
    public string BaseUrl { get; init; } = string.Empty;

    /// <summary>把原始下载地址转换为代理地址（前缀 + 原始地址）。</summary>
    public string Wrap(string originalUrl) => $"{BaseUrl}{originalUrl}";
}

/// <summary>项目内置的下载代理清单。是否使用、以及作用于哪些地址由设置和解析器决定。</summary>
public static class DownloadProxyCatalog
{
    public const string GhProxyId = "gh-proxy";

    /// <summary>
    /// gh-proxy：GitHub 加速代理，用法为在原始地址前拼接 https://gh-proxy.com/。
    /// </summary>
    public static readonly DownloadProxy GhProxy = new()
    {
        Id = GhProxyId,
        DisplayName = "gh-proxy",
        BaseUrl = "https://gh-proxy.com/"
    };

    public static IReadOnlyList<DownloadProxy> All { get; } = [GhProxy];

    public static DownloadProxy? Find(string? id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : All.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>把未知或空的代理 ID 收敛为默认代理，避免设置损坏后无法下载。</summary>
    public static string NormalizeId(string? id) => Find(id)?.Id ?? GhProxyId;
}
