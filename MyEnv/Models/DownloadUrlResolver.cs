namespace MyEnv.Models;

/// <summary>一次地址解析的结果：原始地址、最终请求地址和用于界面展示的来源名。</summary>
public sealed record ResolvedDownloadAddress(
    string OriginalUrl,
    string RequestUrl,
    bool UsedProxy,
    string DisplayName);

/// <summary>
/// 安装包和清单共用的下载地址解析器。
/// 只有 GitHub 域名下的地址才会按设置套用代理前缀；其他地址保持直连。
/// </summary>
public static class DownloadUrlResolver
{
    private const string ProxyNameSeparator = " · ";

    /// <summary>判断主机是否属于 GitHub：github.com 及其子域，以及 *.githubusercontent.com。</summary>
    public static bool IsGitHubHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var normalized = host.Trim().TrimEnd('.').ToLowerInvariant();
        return normalized == "github.com"
               || normalized.EndsWith(".github.com", StringComparison.Ordinal)
               || normalized.EndsWith(".githubusercontent.com", StringComparison.Ordinal);
    }

    public static bool IsHttpUrl(string? value, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        if (!Uri.TryCreate(value.Trim(), UriKind.Absolute, out var parsed))
        {
            return false;
        }

        if (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps)
        {
            return false;
        }

        uri = parsed;
        return !string.IsNullOrWhiteSpace(parsed.Host);
    }

    /// <summary>按当前设置解析原始下载地址，并生成展示名（主机名，走代理时追加代理名）。</summary>
    public static ResolvedDownloadAddress Resolve(string originalUrl, AppSettings settings)
    {
        if (!IsHttpUrl(originalUrl, out var uri) || uri is null)
        {
            throw new InvalidOperationException($"下载地址无效：{originalUrl}");
        }

        var host = uri.Host;
        var proxy = settings.UseGitHubDownloadProxy && IsGitHubHost(host)
            ? DownloadProxyCatalog.Find(settings.GitHubProxyId)
            : null;

        var original = uri.AbsoluteUri;
        var usedProxy = proxy is not null;
        var requestUrl = usedProxy ? proxy!.Wrap(original) : original;
        var displayName = usedProxy
            ? $"{host}{ProxyNameSeparator}{proxy!.DisplayName}"
            : host;

        return new ResolvedDownloadAddress(original, requestUrl, usedProxy, displayName);
    }

    /// <summary>只取最终请求地址，供在线清单获取等不需要展示名的场景使用。</summary>
    public static string ResolveRequestUrl(string originalUrl, AppSettings settings) =>
        Resolve(originalUrl, settings).RequestUrl;
}
