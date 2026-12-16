using System.Text.Json;
using MyEnv.Core;

namespace MyEnv.Services.Catalog;

/// <summary>清单缓存文件结构：保存原始 JSON 文本和它对应的来源、获取时间，加载时会重新校验。</summary>
public sealed class CatalogCacheEntry
{
    public string SourceKey { get; set; } = string.Empty;

    public DateTimeOffset FetchedAt { get; set; }

    public string Document { get; set; } = string.Empty;
}

/// <summary>
/// 在线清单的本地缓存。文件放在 config/ 下，不会被下载缓存清理任务删除；
/// 路径每次从 AppRepository 读取，数据根目录迁移后自然跟随到新位置。
/// </summary>
public sealed class CatalogCacheStore
{
    public const string CacheFileName = "download-catalog-cache.json";

    private readonly AppRepository _repository;

    public CatalogCacheStore(AppRepository repository)
    {
        _repository = repository;
    }

    public string FilePath => Path.Combine(_repository.ConfigDirectory, CacheFileName);

    /// <summary>读取与指定来源匹配的缓存；文件缺失、损坏或属于其他来源时返回 null。</summary>
    public CatalogCacheEntry? Load(string sourceKey)
    {
        if (!File.Exists(FilePath))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(FilePath);
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            var entry = JsonSerializer.Deserialize<CatalogCacheEntry>(json, JsonFile.Options);
            if (entry is null ||
                string.IsNullOrWhiteSpace(entry.Document) ||
                !string.Equals(entry.SourceKey, sourceKey, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return entry;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"读取下载清单缓存失败：{FilePath}，{ex.Message}");
            return null;
        }
    }

    public void Save(CatalogCacheEntry entry) => JsonFile.Save(FilePath, entry);

    public void Delete()
    {
        if (File.Exists(FilePath))
        {
            File.Delete(FilePath);
        }
    }
}
