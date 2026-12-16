using System.Net;
using System.Net.Http;
using System.Text;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services.Catalog;

/// <summary>一次抓取与校验的结果，供刷新和换源共用。</summary>
internal sealed record CatalogFetchResult(
    bool Success,
    string Error,
    CatalogSnapshot? Snapshot,
    string Document)
{
    public static CatalogFetchResult Fail(string error) => new(false, error, null, string.Empty);
}

/// <summary>
/// 在线版本清单服务：缓存读取、在线刷新、来源切换和状态通知。
/// 启动时只读缓存、不发网络请求；主窗口显示后再由界面触发后台刷新。
/// 刷新失败保留旧快照，换源成功后才会更新设置与当前快照。
/// </summary>
public sealed class CatalogService
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    private static readonly HttpClient Http = CreateHttpClient();

    private readonly AppRepository _repository;
    private readonly CatalogCacheStore _cacheStore;
    private readonly SemaphoreSlim _operationGate = new(1, 1);
    private int _initialRefreshStarted;

    public CatalogService(AppRepository repository)
    {
        _repository = repository;
        _cacheStore = new CatalogCacheStore(repository);
    }

    /// <summary>当前生效的清单快照；首次启动且没有缓存时可能为 null。</summary>
    public CatalogSnapshot? Current { get; private set; }

    /// <summary>当前来源位置；设置里的自定义来源无效时为 null。</summary>
    public CatalogSourceLocation? ActiveLocation { get; private set; }

    public bool IsRefreshing { get; private set; }

    /// <summary>当前来源最近一次失败原因；刷新成功后清空。换源失败不会污染当前来源的状态。</summary>
    public string? LastError { get; private set; }

    public event EventHandler? StateChanged;

    /// <summary>启动时同步从磁盘加载缓存，不访问网络。</summary>
    public void InitializeFromCache()
    {
        if (!DownloadCatalogDefaults.TryResolveSource(
                _repository.Settings,
                out var location,
                out var error))
        {
            ActiveLocation = null;
            LastError = error;
            return;
        }

        ActiveLocation = location;
        var entry = _cacheStore.Load(location!.CacheKey);
        if (entry is null)
        {
            return;
        }

        var parsed = CatalogValidator.Parse(entry.Document);
        if (!parsed.Success)
        {
            AppLog.Warn($"清单缓存无效，已忽略：{parsed.Error}");
            return;
        }

        Current = new CatalogSnapshot(
            location,
            entry.FetchedAt,
            CatalogProvenance.Cache,
            parsed.Components);
    }

    public IReadOnlyList<SupportedVersion> GetVersions(string componentId) =>
        Current?.GetVersions(componentId) ?? [];

    public SupportedVersion? FindVersion(string componentId, string version) =>
        Current?.FindVersion(componentId, version);

    /// <summary>应用启动后触发一次后台刷新；重复调用不会重复抓取。</summary>
    public async Task<OperationResult> RefreshOnStartupAsync()
    {
        if (Interlocked.Exchange(ref _initialRefreshStarted, 1) == 1)
        {
            return OperationResult.Ok();
        }

        if (!await _operationGate.WaitAsync(0).ConfigureAwait(false))
        {
            // 启动路由直接进入安装页时，页面可能已经发起刷新；等待并复用结果，不重复请求也不误报失败。
            await _operationGate.WaitAsync().ConfigureAwait(false);
            _operationGate.Release();
            if (!string.IsNullOrWhiteSpace(LastError))
            {
                return OperationResult.Fail(LastError);
            }

            return Current is not null
                ? OperationResult.Ok($"已更新 {Current.Source.DisplayName} 版本清单。")
                : OperationResult.Fail("无法获取在线版本清单。");
        }

        return await ExecuteRefreshAsync().ConfigureAwait(false);
    }

    /// <summary>刷新当前来源。失败时保留旧快照与旧缓存，只记录 LastError。</summary>
    public async Task<OperationResult> RefreshAsync()
    {
        if (!await _operationGate.WaitAsync(0).ConfigureAwait(false))
        {
            return OperationResult.Fail("版本清单正在刷新，请稍候。");
        }

        return await ExecuteRefreshAsync().ConfigureAwait(false);
    }

    /// <summary>在已经持有 _operationGate 的前提下执行刷新并发布状态。</summary>
    private async Task<OperationResult> ExecuteRefreshAsync()
    {
        IsRefreshing = true;
        RaiseState();
        var error = string.Empty;
        try
        {
            var location = ActiveLocation;
            if (location is null)
            {
                error = LastError ?? "当前没有可用的版本清单来源，请到设置中选择清单来源。";
                return OperationResult.Fail(error);
            }

            var fetch = await FetchAsync(location, _repository.Settings).ConfigureAwait(false);
            if (!fetch.Success || fetch.Snapshot is null)
            {
                error = fetch.Error;
                return OperationResult.Fail(error);
            }

            try
            {
                SaveCache(location.CacheKey, fetch.Snapshot.FetchedAt, fetch.Document);
            }
            catch (Exception ex)
            {
                error = $"写入清单缓存失败：{ex.Message}";
                AppLog.Warn($"写入下载清单缓存失败：{ex.Message}");
                return OperationResult.Fail(error);
            }

            Current = fetch.Snapshot;
            LastError = null;
            var sourceName = location.DisplayName;
            return OperationResult.Ok($"已更新 {sourceName} 版本清单。");
        }
        catch (Exception ex)
        {
            error = $"获取版本清单失败：{ex.Message}";
            AppLog.Warn(error);
            return OperationResult.Fail(error);
        }
        finally
        {
            if (error.Length > 0)
            {
                LastError = error;
            }

            IsRefreshing = false;
            _operationGate.Release();
            RaiseState();
        }
    }

    /// <summary>
    /// 切换到新的清单来源。先抓取并校验候选清单，再依次写缓存、保存设置；
    /// 任一步失败都会恢复旧缓存与旧设置，当前快照保持不变。
    /// </summary>
    public async Task<OperationResult> SwitchSourceAsync(
        CatalogSourceKind kind,
        string? customLocation = null)
    {
        if (!await _operationGate.WaitAsync(0).ConfigureAwait(false))
        {
            return OperationResult.Fail("版本清单正在刷新或切换，请稍候。");
        }

        IsRefreshing = true;
        RaiseState();
        try
        {
            if (!DownloadCatalogDefaults.TryResolveSource(kind, customLocation, out var location, out var resolveError) ||
                location is null)
            {
                return OperationResult.Fail(resolveError);
            }

            var fetch = await FetchAsync(location, _repository.Settings).ConfigureAwait(false);
            if (!fetch.Success || fetch.Snapshot is null)
            {
                return OperationResult.Fail(fetch.Error);
            }

            CatalogCacheEntry? previousCache = null;
            if (ActiveLocation is not null)
            {
                previousCache = _cacheStore.Load(ActiveLocation.CacheKey);
            }

            try
            {
                SaveCache(location.CacheKey, fetch.Snapshot.FetchedAt, fetch.Document);
            }
            catch (Exception ex)
            {
                RestoreCache(previousCache);
                return OperationResult.Fail($"写入清单缓存失败：{ex.Message}");
            }

            var settings = _repository.Settings;
            var oldKind = settings.CatalogSource;
            var oldCustom = settings.CustomCatalogLocation;
            settings.CatalogSource = kind;
            if (kind == CatalogSourceKind.Custom)
            {
                settings.CustomCatalogLocation = (customLocation ?? string.Empty).Trim().Trim('"');
            }

            var saveResult = _repository.SaveSettings();
            if (!saveResult.Success)
            {
                settings.CatalogSource = oldKind;
                settings.CustomCatalogLocation = oldCustom;
                RestoreCache(previousCache);
                return saveResult;
            }

            ActiveLocation = location;
            Current = fetch.Snapshot;
            LastError = null;
            return OperationResult.Ok($"已切换到 {location.DisplayName} 版本清单。");
        }
        catch (Exception ex)
        {
            AppLog.Warn($"切换版本清单来源失败：{ex.Message}");
            return OperationResult.Fail($"切换版本清单来源失败：{ex.Message}");
        }
        finally
        {
            IsRefreshing = false;
            _operationGate.Release();
            RaiseState();
        }
    }

    private async Task<CatalogFetchResult> FetchAsync(
        CatalogSourceLocation location,
        AppSettings settings)
    {
        byte[] bytes;
        try
        {
            if (location.LocationKind == CatalogLocationKind.LocalFile)
            {
                var fileInfo = new FileInfo(location.Location);
                if (!fileInfo.Exists)
                {
                    return CatalogFetchResult.Fail($"找不到自定义清单文件：{location.Location}");
                }

                if (fileInfo.Length > DownloadCatalogDefaults.MaxDocumentBytes)
                {
                    return CatalogFetchResult.Fail("清单文件超过 2 MB 大小限制。");
                }

                bytes = await File.ReadAllBytesAsync(location.Location).ConfigureAwait(false);
            }
            else
            {
                string requestUrl;
                try
                {
                    requestUrl = DownloadUrlResolver.ResolveRequestUrl(location.Location, settings);
                }
                catch (Exception ex)
                {
                    return CatalogFetchResult.Fail($"清单地址无效：{ex.Message}");
                }

                using var response = await Http.GetAsync(
                    requestUrl,
                    HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    return CatalogFetchResult.Fail(
                        $"下载清单失败：服务器返回 {(int)response.StatusCode} {response.ReasonPhrase}");
                }

                if (response.Content.Headers.ContentLength is > DownloadCatalogDefaults.MaxDocumentBytes)
                {
                    return CatalogFetchResult.Fail("清单内容超过 2 MB 大小限制。");
                }

                await using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
                using var buffer = new MemoryStream();
                var chunk = new byte[81920];
                int read;
                while ((read = await stream.ReadAsync(chunk).ConfigureAwait(false)) > 0)
                {
                    if (buffer.Length + read > DownloadCatalogDefaults.MaxDocumentBytes)
                    {
                        return CatalogFetchResult.Fail("清单内容超过 2 MB 大小限制。");
                    }

                    buffer.Write(chunk, 0, read);
                }

                bytes = buffer.ToArray();
            }
        }
        catch (Exception ex)
        {
            return CatalogFetchResult.Fail(
                location.LocationKind == CatalogLocationKind.LocalFile
                    ? $"读取自定义清单文件失败：{ex.Message}"
                    : $"下载清单失败：{ex.Message}");
        }

        if (bytes.Length > DownloadCatalogDefaults.MaxDocumentBytes)
        {
            return CatalogFetchResult.Fail("清单内容超过 2 MB 大小限制。");
        }

        string document;
        try
        {
            document = StrictUtf8.GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            return CatalogFetchResult.Fail("清单不是有效的 UTF-8 文本。");
        }

        var parsed = CatalogValidator.Parse(document);
        if (!parsed.Success)
        {
            return CatalogFetchResult.Fail(parsed.Error);
        }

        var provenance = location.LocationKind == CatalogLocationKind.LocalFile
            ? CatalogProvenance.LocalFile
            : CatalogProvenance.Remote;
        var snapshot = new CatalogSnapshot(
            location,
            DateTimeOffset.UtcNow,
            provenance,
            parsed.Components);
        return new CatalogFetchResult(true, string.Empty, snapshot, document);
    }

    private void SaveCache(string sourceKey, DateTimeOffset fetchedAt, string document)
    {
        _cacheStore.Save(new CatalogCacheEntry
        {
            SourceKey = sourceKey,
            FetchedAt = fetchedAt,
            Document = document
        });
    }

    private void RestoreCache(CatalogCacheEntry? previousCache)
    {
        try
        {
            if (previousCache is not null)
            {
                _cacheStore.Save(previousCache);
            }
            else
            {
                _cacheStore.Delete();
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"恢复旧清单缓存失败：{ex.Message}");
        }
    }

    private void RaiseState()
    {
        try
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"派发版本清单状态通知失败：{ex.Message}");
        }
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = true,
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(10)
        };
        var client = new HttpClient(handler)
        {
            Timeout = TimeSpan.FromSeconds(25)
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MyEnv/1.0");
        return client;
    }
}
