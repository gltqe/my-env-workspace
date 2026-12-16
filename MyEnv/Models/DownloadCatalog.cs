namespace MyEnv.Models;

/// <summary>清单来源：两个内置源和用户自定义位置。</summary>
public enum CatalogSourceKind
{
    GitHub,
    Gitee,
    Custom
}

/// <summary>自定义清单是远程地址还是本地 JSON 文件。</summary>
public enum CatalogLocationKind
{
    Remote,
    LocalFile
}

/// <summary>当前快照的数据来源：在线下载、本地文件或上次成功的缓存。</summary>
public enum CatalogProvenance
{
    Remote,
    LocalFile,
    Cache
}

/// <summary>解析并规范化后的清单来源位置。</summary>
public sealed record CatalogSourceLocation(
    CatalogSourceKind Kind,
    string Location,
    CatalogLocationKind LocationKind,
    string DisplayName)
{
    /// <summary>该来源对应的缓存键，使用原始位置而不是代理地址。</summary>
    public string CacheKey => Location;
}

/// <summary>一次成功解析得到的不可变版本清单。</summary>
public sealed record CatalogSnapshot(
    CatalogSourceLocation Source,
    DateTimeOffset FetchedAt,
    CatalogProvenance Provenance,
    IReadOnlyDictionary<string, IReadOnlyList<SupportedVersion>> Components)
{
    public IReadOnlyList<SupportedVersion> GetVersions(string componentId) =>
        Components.TryGetValue(componentId, out var versions) ? versions : [];

    public SupportedVersion? FindVersion(string componentId, string version) =>
        GetVersions(componentId).FirstOrDefault(item =>
            string.Equals(item.Version, version, StringComparison.OrdinalIgnoreCase));
}

/// <summary>在线清单的固定约定：内置地址、版本号、大小限制与来源位置解析。</summary>
public static class DownloadCatalogDefaults
{
    public const int SchemaVersion = 1;

    public const int MaxDocumentBytes = 2 * 1024 * 1024;

    public const string GitHubLocation =
        "https://raw.githubusercontent.com/gltqe/my-env-workspace/master/catalog/download-catalog.json";

    public const string GiteeLocation =
        "https://gitee.com/gltqe/my-env-workspace/raw/master/catalog/download-catalog.json";

    public const string GitHubDisplayName = "GitHub";
    public const string GiteeDisplayName = "Gitee";
    public const string CustomDisplayName = "自定义";

    public static string GetBuiltInLocation(CatalogSourceKind kind) => kind switch
    {
        CatalogSourceKind.GitHub => GitHubLocation,
        CatalogSourceKind.Gitee => GiteeLocation,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "该来源没有内置地址。")
    };

    /// <summary>按设置解析当前清单来源的位置。</summary>
    public static bool TryResolveSource(
        AppSettings settings,
        out CatalogSourceLocation? location,
        out string error) =>
        TryResolveSource(settings.CatalogSource, settings.CustomCatalogLocation, out location, out error);

    public static bool TryResolveSource(
        CatalogSourceKind kind,
        string? customLocation,
        out CatalogSourceLocation? location,
        out string error)
    {
        location = null;
        error = string.Empty;

        if (!Enum.IsDefined(kind))
        {
            error = "清单来源无效。";
            return false;
        }

        if (kind is CatalogSourceKind.GitHub or CatalogSourceKind.Gitee)
        {
            location = new CatalogSourceLocation(
                kind,
                GetBuiltInLocation(kind),
                CatalogLocationKind.Remote,
                kind == CatalogSourceKind.GitHub ? GitHubDisplayName : GiteeDisplayName);
            return true;
        }

        var value = (customLocation ?? string.Empty).Trim().Trim('"');
        if (value.Length == 0)
        {
            error = "请填写自定义清单的在线地址或本地 JSON 文件路径。";
            return false;
        }

        var looksLikeHttp = value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                            || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
        if (looksLikeHttp)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
                (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
                string.IsNullOrWhiteSpace(uri.Host))
            {
                error = "自定义清单的在线地址必须是有效的 http/https 地址。";
                return false;
            }

            location = new CatalogSourceLocation(
                CatalogSourceKind.Custom,
                uri.AbsoluteUri,
                CatalogLocationKind.Remote,
                CustomDisplayName);
            return true;
        }

        if (!Path.IsPathFullyQualified(value))
        {
            error = "自定义清单必须是 http/https 在线地址或本地 JSON 文件的绝对路径。";
            return false;
        }

        try
        {
            var fullPath = Path.GetFullPath(value);
            location = new CatalogSourceLocation(
                CatalogSourceKind.Custom,
                fullPath,
                CatalogLocationKind.LocalFile,
                CustomDisplayName);
            return true;
        }
        catch (Exception ex)
        {
            error = $"自定义清单文件路径无效：{ex.Message}";
            return false;
        }
    }
}
