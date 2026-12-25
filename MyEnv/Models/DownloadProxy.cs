namespace MyEnv.Models;

/// <summary>
/// 下载代理配置。代理站把原始下载地址直接拼接在代理前缀后面，例如：
/// https://gh-proxy.org/https://github.com/owner/repo/releases/download/...
/// 以后接入新的代理站时，在 <see cref="DownloadProxyCatalog.All"/> 中增加一条配置即可。
/// </summary>
public sealed class DownloadProxy
{
    /// <summary>设置中保存的稳定标识。</summary>
    public string Id { get; init; } = string.Empty;

    /// <summary>界面上显示的名称，例如“gh-proxy.org”。</summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>代理前缀，必须以“/”结尾。</summary>
    public string BaseUrl { get; init; } = string.Empty;

    /// <summary>把原始下载地址转换为代理地址（前缀 + 原始地址）。</summary>
    public string Wrap(string originalUrl) => $"{BaseUrl}{originalUrl}";
}

/// <summary>项目内置的下载代理清单。是否使用、以及作用于哪些地址由设置和解析器决定。</summary>
public static class DownloadProxyCatalog
{
    // 各线路的稳定 ID：设置文件里保存的是 ID，不是地址，所以以后换域名只改 BaseUrl 即可。
    // 默认线路沿用老的 "gh-proxy" ID，老设置无需迁移。
    public const string GhProxyId = "gh-proxy";
    public const string GhProxyV4Id = "gh-proxy-v4";
    public const string GhProxyV6Id = "gh-proxy-v6";
    public const string GhProxyCdnId = "gh-proxy-cdn";

    /// <summary>gh-proxy 主线路（默认）：在原始 GitHub 地址前拼接 https://gh-proxy.org/。</summary>
    public static readonly DownloadProxy GhProxy = new()
    {
        Id = GhProxyId,
        DisplayName = "gh-proxy.org",
        BaseUrl = "https://gh-proxy.org/"
    };

    /// <summary>gh-proxy IPv4 线路：在原始 GitHub 地址前拼接 https://v4.gh-proxy.org/。</summary>
    public static readonly DownloadProxy GhProxyV4 = new()
    {
        Id = GhProxyV4Id,
        DisplayName = "v4.gh-proxy.org",
        BaseUrl = "https://v4.gh-proxy.org/"
    };

    /// <summary>gh-proxy IPv6 线路：在原始 GitHub 地址前拼接 https://v6.gh-proxy.org/。</summary>
    public static readonly DownloadProxy GhProxyV6 = new()
    {
        Id = GhProxyV6Id,
        DisplayName = "v6.gh-proxy.org",
        BaseUrl = "https://v6.gh-proxy.org/"
    };

    /// <summary>gh-proxy CDN 线路：在原始 GitHub 地址前拼接 https://cdn.gh-proxy.org/。</summary>
    public static readonly DownloadProxy GhProxyCdn = new()
    {
        Id = GhProxyCdnId,
        DisplayName = "cdn.gh-proxy.org",
        BaseUrl = "https://cdn.gh-proxy.org/"
    };

    /// <summary>
    /// 全部内置线路。顺序即设置页下拉框的显示顺序，也是未选择或设置损坏时的回退顺序：
    /// 第一条（gh-proxy.org）为默认线路。
    /// </summary>
    public static IReadOnlyList<DownloadProxy> All { get; } = [GhProxy, GhProxyV4, GhProxyV6, GhProxyCdn];

    public static DownloadProxy? Find(string? id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : All.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>把未知或空的代理 ID 收敛为默认代理（第一条线路），避免设置损坏后无法下载。</summary>
    public static string NormalizeId(string? id) => Find(id)?.Id ?? GhProxyId;
}
