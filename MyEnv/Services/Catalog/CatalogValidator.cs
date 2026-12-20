using System.Text.Json;
using MyEnv.Models;

namespace MyEnv.Services.Catalog;

/// <summary>清单解析结果：成功时带全部已知组件的版本列表，失败时带可读原因。</summary>
public sealed record CatalogParseResult(
    bool Success,
    IReadOnlyDictionary<string, IReadOnlyList<SupportedVersion>> Components,
    string Error)
{
    public static CatalogParseResult Fail(string error) =>
        new(false, new Dictionary<string, IReadOnlyList<SupportedVersion>>(), error);
}

/// <summary>
/// 下载清单 v1 的严格校验器。
/// 只要清单中某个已知组件的条目格式错误，整份清单都不生效，避免出现“装到一半才发现数据坏了”。
/// 未知组件 ID 和未知字段会被忽略，便于以后向前兼容。
/// </summary>
public static class CatalogValidator
{
    private static readonly string[] SupportedArchiveSuffixes = [".zip", ".tar.gz", ".tgz"];

    public static CatalogParseResult Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return CatalogParseResult.Fail("清单内容为空。");
        }

        var text = json.TrimStart('\uFEFF');
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow
            });
        }
        catch (JsonException ex)
        {
            return CatalogParseResult.Fail($"清单不是有效的 JSON：{ex.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return CatalogParseResult.Fail("清单根节点必须是 JSON 对象。");
            }

            if (!root.TryGetProperty("schemaVersion", out var schemaElement) ||
                schemaElement.ValueKind != JsonValueKind.Number ||
                !schemaElement.TryGetInt32(out var schemaVersion))
            {
                return CatalogParseResult.Fail("清单缺少有效的 schemaVersion（当前需要整数 1）。");
            }

            if (schemaVersion != DownloadCatalogDefaults.SchemaVersion)
            {
                return CatalogParseResult.Fail(
                    $"清单格式版本不受支持：需要 {DownloadCatalogDefaults.SchemaVersion}，实际为 {schemaVersion}。");
            }

            if (!root.TryGetProperty("components", out var componentsElement) ||
                componentsElement.ValueKind != JsonValueKind.Array)
            {
                return CatalogParseResult.Fail("清单缺少 components 数组。");
            }

            // 进程内文件服务器（FTP / WebDAV）不需要下载安装，清单中出现也忽略。
            var supportedIds = ComponentCatalog.All
                .Where(item => item.IsAvailable && !ComponentCatalog.IsFileServer(item.Id))
                .Select(item => item.Id)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var result = new Dictionary<string, IReadOnlyList<SupportedVersion>>(StringComparer.OrdinalIgnoreCase);
            var componentIndex = 0;
            foreach (var componentElement in componentsElement.EnumerateArray())
            {
                componentIndex++;
                if (componentElement.ValueKind != JsonValueKind.Object)
                {
                    return CatalogParseResult.Fail($"components 第 {componentIndex} 项必须是对象。");
                }

                if (!componentElement.TryGetProperty("id", out var idElement) ||
                    idElement.ValueKind != JsonValueKind.String)
                {
                    return CatalogParseResult.Fail($"components 第 {componentIndex} 项缺少字符串 id。");
                }

                var componentId = (idElement.GetString() ?? string.Empty).Trim();
                if (componentId.Length == 0)
                {
                    return CatalogParseResult.Fail($"components 第 {componentIndex} 项的 id 为空。");
                }

                // 当前程序还不认识的组件直接跳过，以后代码支持后旧程序仍能读取同一份清单。
                if (!supportedIds.Contains(componentId))
                {
                    continue;
                }

                var canonicalId = ComponentCatalog.All
                    .First(item => string.Equals(item.Id, componentId, StringComparison.OrdinalIgnoreCase))
                    .Id;
                if (result.ContainsKey(canonicalId))
                {
                    return CatalogParseResult.Fail($"组件 {canonicalId} 在清单中重复出现。");
                }

                if (!componentElement.TryGetProperty("versions", out var versionsElement) ||
                    versionsElement.ValueKind != JsonValueKind.Array)
                {
                    return CatalogParseResult.Fail($"组件 {canonicalId} 缺少 versions 数组。");
                }

                var versions = new List<SupportedVersion>();
                var seenVersions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var versionIndex = 0;
                foreach (var versionElement in versionsElement.EnumerateArray())
                {
                    versionIndex++;
                    var prefix = $"组件 {canonicalId} 第 {versionIndex} 个版本";
                    var parsed = ParseVersion(versionElement, prefix, out var version);
                    if (!parsed.Success)
                    {
                        return CatalogParseResult.Fail(parsed.Error);
                    }

                    if (!seenVersions.Add(version!.Version))
                    {
                        return CatalogParseResult.Fail($"{prefix} 的版本号重复：{version.Version}");
                    }

                    versions.Add(version);
                }

                result[canonicalId] = versions;
            }

            return new CatalogParseResult(true, result, string.Empty);
        }
    }

    private static CatalogParseResult ParseVersion(
        JsonElement element,
        string prefix,
        out SupportedVersion? version)
    {
        version = null;
        if (element.ValueKind != JsonValueKind.Object)
        {
            return CatalogParseResult.Fail($"{prefix}必须是对象。");
        }

        if (!TryGetNonEmptyString(element, "version", out var versionText))
        {
            return CatalogParseResult.Fail($"{prefix}缺少有效的 version。");
        }

        versionText = versionText.Trim();
        if (!IsSafeVersionSegment(versionText))
        {
            return CatalogParseResult.Fail(
                $"{prefix}的 version 不能包含路径分隔符、通配符或非法文件名字符：{versionText}");
        }

        if (!TryGetNonEmptyString(element, "downloadUrl", out var downloadUrl))
        {
            return CatalogParseResult.Fail($"{prefix}（{versionText}）缺少有效的 downloadUrl。");
        }

        downloadUrl = downloadUrl.Trim();
        if (!DownloadUrlResolver.IsHttpUrl(downloadUrl, out _))
        {
            return CatalogParseResult.Fail(
                $"{prefix}（{versionText}）的 downloadUrl 必须是 http/https 绝对地址。");
        }

        if (!TryGetNonEmptyString(element, "fileName", out var fileName))
        {
            return CatalogParseResult.Fail($"{prefix}（{versionText}）缺少有效的 fileName。");
        }

        fileName = fileName.Trim();
        if (!IsSafeArchiveFileName(fileName))
        {
            return CatalogParseResult.Fail(
                $"{prefix}（{versionText}）的 fileName 必须是不带目录的压缩包文件名（支持 .zip、.tar.gz、.tgz）。");
        }

        var npmVersion = string.Empty;
        if (element.TryGetProperty("npmVersion", out var npmElement) &&
            npmElement.ValueKind != JsonValueKind.Null)
        {
            if (npmElement.ValueKind != JsonValueKind.String)
            {
                return CatalogParseResult.Fail($"{prefix}（{versionText}）的 npmVersion 必须是字符串。");
            }

            npmVersion = (npmElement.GetString() ?? string.Empty).Trim();
        }

        version = new SupportedVersion
        {
            Version = versionText,
            DownloadUrl = downloadUrl,
            FileName = fileName,
            NpmVersion = npmVersion
        };
        return new CatalogParseResult(true, new Dictionary<string, IReadOnlyList<SupportedVersion>>(), string.Empty);
    }

    private static bool TryGetNonEmptyString(JsonElement element, string name, out string value)
    {
        value = string.Empty;
        if (!element.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        value = (property.GetString() ?? string.Empty).Trim();
        return value.Length > 0;
    }

    private static bool IsSafeVersionSegment(string value)
    {
        if (value.Length is 0 or > 128 || value is "." or "..")
        {
            return false;
        }

        if (value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            return false;
        }

        // Windows 会悄悄去掉目录名末尾的点和空格，导致记录名与实际目录名不一致。
        return value[^1] != '.' && value[^1] != ' ';
    }

    private static bool IsSafeArchiveFileName(string value)
    {
        if (value is "." or ".." || value.EndsWith('.') || value.EndsWith(' ') ||
            value.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            value.Contains('/') || value.Contains('\\') ||
            !string.Equals(Path.GetFileName(value), value, StringComparison.Ordinal))
        {
            return false;
        }

        return SupportedArchiveSuffixes.Any(suffix =>
            value.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
    }
}
