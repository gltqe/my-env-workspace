namespace MyEnv.Models;

/// <summary>
/// 下载代理配置。
/// 部分网络环境访问 GitHub Release 直链不稳定，代理站通常的做法是
/// 把原始下载地址直接拼接在代理前缀后面，例如：
/// https://gh-proxy.org/https://github.com/owner/repo/releases/download/...
/// 以后接入新的代理站时，在 <see cref="DownloadProxies"/> 中增加一条配置即可。
/// </summary>
public sealed class DownloadProxy
{
    /// <summary>界面上显示的名称，例如“gh-proxy”。</summary>
    public string DisplayName { get; init; } = string.Empty;

    /// <summary>代理前缀，必须以“/”结尾。</summary>
    public string BaseUrl { get; init; } = string.Empty;

    /// <summary>把原始下载地址转换为代理地址（前缀 + 原始地址）。</summary>
    public string Wrap(string originalUrl) => $"{BaseUrl}{originalUrl}";
}

/// <summary>
/// 项目内置的下载代理清单。
/// 只有确实需要代理的下载源才引用这里的配置，直连来源保持原样。
/// </summary>
public static class DownloadProxies
{
    /// <summary>
    /// gh-proxy：GitHub Release 加速代理。
    /// 用法：在原始地址前拼接 https://gh-proxy.org/，
    /// 例如 https://gh-proxy.org/https://github.com/...
    /// </summary>
    public static readonly DownloadProxy GhProxy = new()
    {
        DisplayName = "gh-proxy",
        BaseUrl = "https://gh-proxy.org/"
    };
}
