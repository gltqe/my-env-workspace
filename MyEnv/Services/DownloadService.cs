using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>
/// 支持断点续传的下载器。
/// 大文件会切成多个区间并发下载（多连接可以突破“单连接被限速”的瓶颈），
/// 小文件或服务器不支持 Range 时自动退回单连接下载。
/// 下载过程写入 .part 文件，并在旁边记录 .part.json 进度文件，暂停或应用退出后可以继续。
/// </summary>
public sealed class DownloadService
{
    private const string PartSuffix = ".part";
    private const string PartStateSuffix = ".part.json";
    private const string TempStateSuffix = ".tmp";

    // 探测请求只需要 1 个字节，用来确认服务器是否支持 Range 以及文件总大小。
    private const int ProbeRangeLength = 0;

    private static readonly Lazy<HttpClient> HttpClientFactory = new(CreateHttpClient);

    public async Task DownloadAsync(
        string url,
        string destinationPath,
        IProgress<DownloadProgressInfo>? progress,
        CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new InvalidOperationException("下载地址必须是有效的 HTTP 或 HTTPS 链接。");
        }

        var directory = Path.GetDirectoryName(destinationPath);
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new InvalidOperationException("无法确定下载目录。");
        }

        Directory.CreateDirectory(directory);

        // 已经完整下载过就直接复用，方便在解压失败后重试。
        if (File.Exists(destinationPath))
        {
            var length = new FileInfo(destinationPath).Length;
            progress?.Report(new DownloadProgressInfo(length, length, 0));
            return;
        }

        var partPath = destinationPath + PartSuffix;
        var statePath = destinationPath + PartStateSuffix;

        var probe = await ProbeAsync(uri, cancellationToken).ConfigureAwait(false);
        if (probe.CanUseMultipleConnections)
        {
            await DownloadWithSegmentsAsync(
                uri, partPath, statePath, destinationPath, probe, progress, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        // 分段下载会把 .part 预分配成完整长度，这种文件不能当作“已下载字节数”来续传。
        // 没有进度文件时说明是旧的单连接断点，可以继续使用。
        DiscardSegmentedProgress(partPath, statePath);

        await DownloadSingleConnectionAsync(uri, partPath, destinationPath, progress, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// 分段下载入口：如果分段数据失效（服务器文件变化）则清空重来一次，
    /// 仍然不行就退回单连接，宁可慢一点也要保证能下载完成。
    /// </summary>
    private static async Task DownloadWithSegmentsAsync(
        Uri uri,
        string partPath,
        string statePath,
        string destinationPath,
        DownloadProbe probe,
        IProgress<DownloadProgressInfo>? progress,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                await DownloadSegmentsCoreAsync(
                    uri, partPath, statePath, destinationPath, probe, progress, cancellationToken)
                    .ConfigureAwait(false);
                return;
            }
            catch (RangeNotSupportedException)
            {
                // 服务器实际上不接受 Range 请求，直接走单连接。
                break;
            }
            catch (DownloadRestartRequiredException)
            {
                // 断点数据与服务器上的文件对不上，清空后重来。
            }

            DeleteSegmentedProgress(partPath, statePath);
        }

        // 分段失败时 .part 可能已被预分配成完整长度，必须强制删除，
        // 否则单连接会把“文件长度”误当成已下载字节数。
        DeleteSegmentedProgress(partPath, statePath);
        await DownloadSingleConnectionAsync(uri, partPath, destinationPath, progress, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task DownloadSegmentsCoreAsync(
        Uri uri,
        string partPath,
        string statePath,
        string destinationPath,
        DownloadProbe probe,
        IProgress<DownloadProgressInfo>? progress,
        CancellationToken cancellationToken)
    {
        var totalLength = probe.Length!.Value;
        var plan = DownloadPlan.Create(totalLength);
        var state = LoadOrCreateState(uri, partPath, statePath, plan, probe);

        EnsurePartFileLength(partPath, plan);

        var counters = new DownloadCounters { Received = state.Received.Sum(value => value) };
        var initialReceived = counters.Received;
        var stopwatch = Stopwatch.StartNew();

        progress?.Report(new DownloadProgressInfo(initialReceived, totalLength, 0));

        using var progressCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var progressTask = ReportProgressAsync(
            counters,
            initialReceived,
            totalLength,
            progress,
            () => SaveState(statePath, state),
            progressCts.Token);

        try
        {
            using (var handle = File.OpenHandle(
                       partPath, FileMode.Open, FileAccess.Write, FileShare.Read, FileOptions.Asynchronous))
            using (var workersCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                // 让多个工作线程从同一个队列里取分段：快的工作线程会自动接手剩余分段，
                // 避免“固定均分”时某一条慢连接拖住整体进度。
                var nextChunk = -1;

                async Task WorkerAsync()
                {
                    var buffer = ArrayPool<byte>.Shared.Rent(AppConstants.DownloadBufferSize);
                    try
                    {
                        while (true)
                        {
                            workersCts.Token.ThrowIfCancellationRequested();

                            var index = Interlocked.Increment(ref nextChunk);
                            if (index >= plan.ChunkCount)
                            {
                                return;
                            }

                            await DownloadChunkWithRetryAsync(
                                uri, handle, state, plan, index, counters, buffer, workersCts.Token)
                                .ConfigureAwait(false);
                        }
                    }
                    finally
                    {
                        ArrayPool<byte>.Shared.Return(buffer);
                    }
                }

                var workerCount = Math.Min(AppConstants.DownloadMaxConnections, plan.ChunkCount);
                var workers = Enumerable.Range(0, workerCount).Select(_ => WorkerAsync()).ToArray();

                try
                {
                    await Task.WhenAll(workers).ConfigureAwait(false);
                }
                catch
                {
                    // 某个分段失败时立即取消其它分段，避免继续占用带宽。
                    workersCts.Cancel();
                    try
                    {
                        await Task.WhenAll(workers).ConfigureAwait(false);
                    }
                    catch
                    {
                        // 这里只是等待其它分段退出，原始异常会被重新抛出。
                    }

                    throw;
                }
            }

            // 只有每个分段的长度都对上，才算真正下载完成。
            for (var index = 0; index < plan.ChunkCount; index++)
            {
                if (state.Received[index] != plan.GetChunkLength(index))
                {
                    throw new IOException("下载未完成：部分分段没有取回完整数据，请重试。");
                }
            }
        }
        finally
        {
            progressCts.Cancel();
            await progressTask.ConfigureAwait(false);

            // 暂停、取消或失败时也要把分段进度写盘，下次可以接着下载。
            SaveState(statePath, state);
        }

        var elapsed = stopwatch.Elapsed.TotalSeconds;
        progress?.Report(new DownloadProgressInfo(
            totalLength,
            totalLength,
            elapsed <= 0 ? 0 : (totalLength - initialReceived) / elapsed));

        File.Move(partPath, destinationPath, overwrite: true);
        FileSystemHelper.TryDeleteFile(statePath);
    }

    private static async Task DownloadChunkWithRetryAsync(
        Uri uri,
        SafeFileHandle handle,
        DownloadState state,
        DownloadPlan plan,
        int index,
        DownloadCounters counters,
        byte[] buffer,
        CancellationToken cancellationToken)
    {
        var chunkStart = (long)index * plan.ChunkSize;
        var chunkLength = plan.GetChunkLength(index);

        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                await DownloadChunkOnceAsync(
                    uri, handle, state, plan, index, chunkStart, chunkLength, counters, buffer, cancellationToken)
                    .ConfigureAwait(false);
                return;
            }
            catch (RangeNotSupportedException)
            {
                // 需要切换下载方式，不在分段内部重试。
                throw;
            }
            catch (DownloadRestartRequiredException)
            {
                // 断点数据失效，交给外层清空重来。
                throw;
            }
            catch (Exception ex) when (IsRetryable(ex))
            {
                if (attempt >= AppConstants.DownloadMaxRetryAttempts)
                {
                    throw new IOException($"下载失败：{ex.Message}", ex);
                }
            }

            await Task.Delay(GetRetryDelayMilliseconds(attempt), cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task DownloadChunkOnceAsync(
        Uri uri,
        SafeFileHandle handle,
        DownloadState state,
        DownloadPlan plan,
        int index,
        long chunkStart,
        long chunkLength,
        DownloadCounters counters,
        byte[] buffer,
        CancellationToken cancellationToken)
    {
        var written = state.Received[index];
        if (written >= chunkLength)
        {
            return;
        }

        var requestStart = chunkStart + written;
        var requestEnd = chunkStart + chunkLength - 1;

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Range = new RangeHeaderValue(requestStart, requestEnd);
        if (CreateIfRangeHeader(state) is { } ifRange)
        {
            // If-Range 让服务器在文件已经变化时返回完整内容（200），从而避免把新旧文件拼在一起。
            request.Headers.IfRange = ifRange;
        }

        using var response = await HttpClientFactory.Value
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.OK)
        {
            // 发了 Range 仍然返回 200：服务器不支持分段，或文件已被替换。
            throw new RangeNotSupportedException("服务器不支持分段下载。");
        }

        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable)
        {
            throw new DownloadRestartRequiredException("续传位置已失效。");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"下载失败：服务器返回 HTTP {(int)response.StatusCode} {response.ReasonPhrase}。",
                null,
                response.StatusCode);
        }

        if (response.StatusCode != HttpStatusCode.PartialContent)
        {
            throw new RangeNotSupportedException("服务器没有返回分段数据。");
        }

        var contentRange = response.Content.Headers.ContentRange;
        if (contentRange?.From != requestStart || contentRange.Length != plan.TotalLength)
        {
            throw new DownloadRestartRequiredException("服务器上的文件已变化。");
        }

        await using var stream = await response.Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);

        while (written < chunkLength)
        {
            var readSize = (int)Math.Min(buffer.Length, chunkLength - written);
            var read = await ReadWithStallTimeoutAsync(stream, buffer, readSize, cancellationToken)
                .ConfigureAwait(false);

            if (read <= 0)
            {
                throw new IOException("连接提前结束，稍后会从断点继续。");
            }

            // 每个分段写入自己的偏移位置，互不覆盖，也不需要下载完再拼接。
            await RandomAccess.WriteAsync(
                handle, buffer.AsMemory(0, read), chunkStart + written, cancellationToken)
                .ConfigureAwait(false);

            written += read;
            state.Received[index] = written;
            Interlocked.Add(ref counters.Received, read);
        }
    }

    private static async Task DownloadSingleConnectionAsync(
        Uri uri,
        string partPath,
        string destinationPath,
        IProgress<DownloadProgressInfo>? progress,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                await DownloadSingleConnectionOnceAsync(
                    uri, partPath, destinationPath, progress, cancellationToken)
                    .ConfigureAwait(false);
                return;
            }
            catch (Exception ex) when (IsRetryable(ex))
            {
                if (attempt >= AppConstants.DownloadMaxRetryAttempts)
                {
                    throw new IOException($"下载失败：{ex.Message}", ex);
                }
            }

            await Task.Delay(GetRetryDelayMilliseconds(attempt), cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task DownloadSingleConnectionOnceAsync(
        Uri uri,
        string partPath,
        string destinationPath,
        IProgress<DownloadProgressInfo>? progress,
        CancellationToken cancellationToken)
    {
        var existingLength = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (existingLength > 0)
        {
            request.Headers.Range = new RangeHeaderValue(existingLength, null);
        }

        using var response = await HttpClientFactory.Value
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.RequestedRangeNotSatisfiable && existingLength > 0)
        {
            // 本地 .part 比服务器文件还长，删除后从头开始。
            FileSystemHelper.TryDeleteFile(partPath);
            throw new IOException("断点文件已失效，将从头重新下载。");
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"下载失败：服务器返回 HTTP {(int)response.StatusCode} {response.ReasonPhrase}。",
                null,
                response.StatusCode);
        }

        var isResuming = response.StatusCode == HttpStatusCode.PartialContent && existingLength > 0;
        var totalBytes = response.Content.Headers.ContentRange?.Length
                         ?? (isResuming
                             ? existingLength + response.Content.Headers.ContentLength
                             : response.Content.Headers.ContentLength);

        var fileMode = isResuming ? FileMode.Append : FileMode.Create;
        if (!isResuming)
        {
            existingLength = 0;
        }

        await using var fileStream = new FileStream(
            partPath,
            fileMode,
            FileAccess.Write,
            FileShare.Read,
            AppConstants.DownloadBufferSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);

        await using var httpStream = await response.Content
            .ReadAsStreamAsync(cancellationToken)
            .ConfigureAwait(false);

        var buffer = ArrayPool<byte>.Shared.Rent(AppConstants.DownloadBufferSize);
        try
        {
            var totalReceived = existingLength;
            var initialBytes = existingLength;
            var stopwatch = Stopwatch.StartNew();
            var lastReport = TimeSpan.Zero;

            progress?.Report(new DownloadProgressInfo(totalReceived, totalBytes, 0));

            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var read = await ReadWithStallTimeoutAsync(
                    httpStream, buffer, buffer.Length, cancellationToken)
                    .ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                await fileStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                totalReceived += read;

                if (stopwatch.Elapsed - lastReport >=
                    TimeSpan.FromMilliseconds(AppConstants.DownloadProgressIntervalMilliseconds))
                {
                    lastReport = stopwatch.Elapsed;
                    var speed = stopwatch.Elapsed.TotalSeconds <= 0
                        ? 0
                        : (totalReceived - initialBytes) / stopwatch.Elapsed.TotalSeconds;
                    progress?.Report(new DownloadProgressInfo(totalReceived, totalBytes, speed));
                }
            }

            await fileStream.FlushAsync(cancellationToken).ConfigureAwait(false);

            if (totalBytes is > 0 && totalReceived < totalBytes.Value)
            {
                // 连接提前结束：抛出可重试错误，下一轮会从 .part 继续。
                throw new IOException(
                    $"下载未完成：已收到 {FormatBytes(totalReceived)}，预期 {FormatBytes(totalBytes.Value)}。");
            }

            // 必须先释放文件句柄，否则紧接着的 File.Move 会因文件仍被占用而失败。
            await fileStream.DisposeAsync().ConfigureAwait(false);

            var finalSpeed = stopwatch.Elapsed.TotalSeconds <= 0
                ? 0
                : (totalReceived - initialBytes) / stopwatch.Elapsed.TotalSeconds;
            progress?.Report(new DownloadProgressInfo(totalReceived, totalBytes ?? totalReceived, finalSpeed));

            File.Move(partPath, destinationPath, overwrite: true);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// 读取数据，并给“一个字节都收不到”加上超时。
    /// 网络卡死时抛出 <see cref="TimeoutException"/>，由上层重新连接并从断点继续。
    /// </summary>
    private static async Task<int> ReadWithStallTimeoutAsync(
        Stream stream,
        byte[] buffer,
        int count,
        CancellationToken cancellationToken)
    {
        using var readCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        readCts.CancelAfter(TimeSpan.FromSeconds(AppConstants.DownloadStallTimeoutSeconds));

        try
        {
            return await stream.ReadAsync(buffer.AsMemory(0, count), readCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("下载长时间没有收到数据，已重新连接。");
        }
    }

    /// <summary>
    /// 探测服务器是否支持 Range，并拿到文件总大小与校验信息。
    /// 探测失败不影响正常下载，按单连接处理。
    /// </summary>
    private static async Task<DownloadProbe> ProbeAsync(Uri uri, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Range = new RangeHeaderValue(ProbeRangeLength, ProbeRangeLength);


            using var response = await HttpClientFactory.Value
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            var etag = response.Headers.ETag?.ToString();
            var lastModified = response.Content.Headers.LastModified?.ToString("R", CultureInfo.InvariantCulture);

            if (response.StatusCode == HttpStatusCode.PartialContent)
            {
                var range = response.Content.Headers.ContentRange;
                return new DownloadProbe(range?.Length, true, etag, lastModified);
            }

            if (response.IsSuccessStatusCode)
            {
                return new DownloadProbe(response.Content.Headers.ContentLength, false, etag, lastModified);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested
                                   && ex is HttpRequestException or IOException)
        {
            // 探测只是优化，失败时继续用单连接下载。
        }

        return new DownloadProbe(null, false, null, null);
    }

    private static DownloadState LoadOrCreateState(
        Uri uri,
        string partPath,
        string statePath,
        DownloadPlan plan,
        DownloadProbe probe)
    {
        DownloadState? state = null;
        if (File.Exists(statePath))
        {
            try
            {
                state = JsonSerializer.Deserialize<DownloadState>(File.ReadAllText(statePath));
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                // 进度文件损坏时按“没有断点”处理。
            }
        }

        var partLength = File.Exists(partPath) ? new FileInfo(partPath).Length : 0;
        if (state is not null && IsStateUsable(state, uri, plan, probe, partLength))
        {
            return state;
        }

        FileSystemHelper.TryDeleteFile(partPath);
        FileSystemHelper.TryDeleteFile(statePath);

        return new DownloadState
        {
            Url = uri.AbsoluteUri,
            TotalLength = plan.TotalLength,
            ETag = probe.ETag,
            LastModified = probe.LastModified,
            ChunkSize = plan.ChunkSize,
            Received = new long[plan.ChunkCount]
        };
    }

    private static bool IsStateUsable(
        DownloadState state,
        Uri uri,
        DownloadPlan plan,
        DownloadProbe probe,
        long partLength)
    {
        if (!string.Equals(state.Url, uri.AbsoluteUri, StringComparison.Ordinal) ||
            state.TotalLength != plan.TotalLength ||
            state.ChunkSize != plan.ChunkSize ||
            state.Received.Length != plan.ChunkCount ||
            !string.Equals(state.ETag, probe.ETag, StringComparison.Ordinal) ||
            !string.Equals(state.LastModified, probe.LastModified, StringComparison.Ordinal) ||
            partLength > plan.TotalLength)
        {
            return false;
        }

        for (var index = 0; index < plan.ChunkCount; index++)
        {
            var received = state.Received[index];
            if (received < 0 || received > plan.GetChunkLength(index))
            {
                return false;
            }

            // 进度文件记录的数据必须真实存在于 .part 中，否则说明文件被外部截断过。
            if (received > 0 && (long)index * plan.ChunkSize + received > partLength)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>把 .part 预分配到完整长度，后续分段可以按偏移直接写入。</summary>
    private static void EnsurePartFileLength(string partPath, DownloadPlan plan)
    {
        using var stream = new FileStream(partPath, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
        if (stream.Length != plan.TotalLength)
        {
            stream.SetLength(plan.TotalLength);
        }
    }

    /// <summary>
    /// 只在存在进度文件时丢弃 .part：没有进度文件说明是旧的单连接断点，
    /// 那个文件长度就是真实的已下载字节数，可以继续使用。
    /// </summary>
    private static void DiscardSegmentedProgress(string partPath, string statePath)
    {
        if (!File.Exists(statePath))
        {
            return;
        }

        DeleteSegmentedProgress(partPath, statePath);
    }

    /// <summary>强制删除分段下载的 .part 与进度文件。</summary>
    private static void DeleteSegmentedProgress(string partPath, string statePath)
    {
        FileSystemHelper.TryDeleteFile(partPath);
        FileSystemHelper.TryDeleteFile(statePath);
        FileSystemHelper.TryDeleteFile(statePath + TempStateSuffix);
    }

    private static void SaveState(string statePath, DownloadState state)
    {
        try
        {
            var tempPath = statePath + TempStateSuffix;
            File.WriteAllText(tempPath, JsonSerializer.Serialize(state));
            File.Move(tempPath, statePath, overwrite: true);
        }
        catch (Exception)
        {
            // 进度文件只用于加速续传；写失败不应中断正在进行的下载。
        }
    }

    private static async Task ReportProgressAsync(
        DownloadCounters counters,
        long initialReceived,
        long totalLength,
        IProgress<DownloadProgressInfo>? progress,
        Action saveState,
        CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var lastSave = TimeSpan.Zero;

        try
        {
            while (true)
            {
                await Task.Delay(
                    AppConstants.DownloadProgressIntervalMilliseconds,
                    cancellationToken).ConfigureAwait(false);

                var received = Interlocked.Read(ref counters.Received);
                var elapsed = stopwatch.Elapsed.TotalSeconds;
                progress?.Report(new DownloadProgressInfo(
                    received,
                    totalLength,
                    elapsed <= 0 ? 0 : (received - initialReceived) / elapsed));

                // 进度写盘比界面刷新慢，按更长间隔保存即可。
                if (stopwatch.Elapsed - lastSave >=
                    TimeSpan.FromMilliseconds(AppConstants.DownloadStateSaveIntervalMilliseconds))
                {
                    lastSave = stopwatch.Elapsed;
                    saveState();
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 下载完成、暂停或取消时正常结束。
        }
    }

    /// <summary>
    /// If-Range 只接受强校验器：弱 ETag（以 W/ 开头）不能用于判断文件是否变化，
    /// 这时退回 Last-Modified；两者都没有就不发 If-Range。
    /// </summary>
    private static RangeConditionHeaderValue? CreateIfRangeHeader(DownloadState state)
    {
        if (state.ETag is { Length: > 0 } etag && !etag.StartsWith("W/", StringComparison.Ordinal))
        {
            try
            {
                return new RangeConditionHeaderValue(EntityTagHeaderValue.Parse(etag));
            }
            catch (FormatException)
            {
                // 服务器返回的 ETag 格式不规范，忽略它。
            }
        }

        if (state.LastModified is { Length: > 0 } lastModified &&
            DateTimeOffset.TryParse(
                lastModified,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var value))
        {
            return new RangeConditionHeaderValue(value);
        }

        return null;
    }

    private static bool IsRetryable(Exception exception) => exception switch
    {
        TimeoutException => true,
        IOException => true,
        HttpRequestException { StatusCode: null } => true,
        HttpRequestException { StatusCode: { } status } => IsTransientStatus(status),
        _ => false
    };

    private static bool IsTransientStatus(HttpStatusCode status) => status is
        HttpStatusCode.RequestTimeout or
        HttpStatusCode.TooManyRequests or
        HttpStatusCode.InternalServerError or
        HttpStatusCode.BadGateway or
        HttpStatusCode.ServiceUnavailable or
        HttpStatusCode.GatewayTimeout;

    private static int GetRetryDelayMilliseconds(int attempt)
    {
        // 800ms、1.6s、3.2s、6.4s……最多等 10 秒。
        var delay = AppConstants.DownloadRetryBaseDelayMilliseconds * (1 << Math.Min(attempt, 3));
        return Math.Min(delay, 10_000);
    }

    private static HttpClient CreateHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            // 安装包本身已经是压缩格式，再协商压缩只会增加解压开销，
            // 而且按压缩后的长度做 Range 切片会破坏文件。
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(AppConstants.DownloadConnectTimeoutSeconds),
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),

            // 分段下载需要同时占用多条连接，连接池上限要留出余量。
            MaxConnectionsPerServer = AppConstants.DownloadMaxConnections + 2,
            EnableMultipleHttp2Connections = true,
            KeepAlivePingDelay = TimeSpan.FromSeconds(30),
            KeepAlivePingTimeout = TimeSpan.FromSeconds(10),
            KeepAlivePingPolicy = HttpKeepAlivePingPolicy.WithActiveRequests,
            UseProxy = true
        };

        var client = new HttpClient(handler)
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("MyEnv/1.0 (Windows)");
        return client;
    }

    private static string FormatBytes(long bytes) => FormatHelper.FormatBytes(bytes);

    /// <summary>一次分段下载计划：固定分段大小，分段数量随文件大小自动增加。</summary>
    private sealed record DownloadPlan(int ChunkSize, int ChunkCount, long TotalLength)
    {
        public static DownloadPlan Create(long totalLength)
        {
            // 按最大连接数均分；单段不小于 1 MB，也不超过 4 MB。
            var chunkSize = (int)Math.Clamp(
                totalLength / AppConstants.DownloadMaxConnections,
                AppConstants.DownloadMinChunkSizeBytes,
                AppConstants.DownloadChunkSizeBytes);

            var chunkCount = (int)((totalLength + chunkSize - 1) / chunkSize);
            return new DownloadPlan(chunkSize, chunkCount, totalLength);
        }

        public long GetChunkLength(int index) =>
            Math.Min(ChunkSize, TotalLength - (long)index * ChunkSize);
    }

    /// <summary>分段下载的进度文件，JSON 序列化后保存在 .part.json 中。</summary>
    private sealed class DownloadState
    {
        public string Url { get; set; } = string.Empty;

        public long TotalLength { get; set; }

        public string? ETag { get; set; }

        public string? LastModified { get; set; }

        public int ChunkSize { get; set; }

        /// <summary>每个分段已经写入的字节数。</summary>
        public long[] Received { get; set; } = [];
    }

    /// <summary>服务器探测结果。</summary>
    private sealed record DownloadProbe(
        long? Length,
        bool SupportsRange,
        string? ETag,
        string? LastModified)
    {
        public bool CanUseMultipleConnections =>
            SupportsRange &&
            Length is long length &&
            length >= AppConstants.DownloadMultiConnectionThresholdBytes;
    }

    /// <summary>多个分段共享的已下载字节数，供进度上报使用。</summary>
    private sealed class DownloadCounters
    {
        public long Received;
    }

    private sealed class RangeNotSupportedException(string message) : Exception(message);

    private sealed class DownloadRestartRequiredException(string message) : Exception(message);
}
