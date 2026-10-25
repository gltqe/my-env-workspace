using System.Text;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>
/// 服务组件的统一入口：安装、启动、停止、改端口、卸载。
/// 目前真正实现的是 Nginx；以后新增 MySQL / Redis 时在这里按 ServiceId 分派即可。
/// </summary>
public sealed class ServiceManager
{
    private readonly AppRepository _repository;
    private readonly DownloadService _downloadService;
    private readonly NginxService _nginxService;
    private readonly PortService _portService;

    // 多个服务版本可以同时安装。分配端口时用这把小锁串行化，并把“已被本次安装占用、
    // 但还没写进安装记录”的端口放进集合，避免两个安装同时选中同一个端口。
    private readonly SemaphoreSlim _portReservationGate = new(1, 1);
    private readonly HashSet<int> _reservedPorts = [];

    public ServiceManager(
        AppRepository repository,
        DownloadService downloadService,
        NginxService nginxService,
        PortService portService)
    {
        _repository = repository;
        _downloadService = downloadService;
        _nginxService = nginxService;
        _portService = portService;
    }

    public Task<bool> IsRunningAsync(InstalledService service) =>
        IsNginx(service)
            ? _nginxService.IsRunningAsync(service)
            : Task.FromResult(false);

    public Task<OperationResult> StartAsync(InstalledService service) =>
        IsNginx(service)
            ? _nginxService.StartAsync(service)
            : Task.FromResult(OperationResult.Fail("该服务暂未支持启动操作。"));

    public Task<OperationResult> StopAsync(InstalledService service) =>
        IsNginx(service)
            ? _nginxService.StopAsync(service)
            : Task.FromResult(OperationResult.Fail("该服务暂未支持停止操作。"));

    /// <summary>
    /// 依次停止所有正在运行的服务，供“退出应用时停止所有服务”使用。
    /// 单个服务停止失败不会影响其他服务，返回值是失败项的描述列表。
    /// </summary>
    public async Task<IReadOnlyList<string>> StopAllRunningAsync()
    {
        var failures = new List<string>();

        foreach (var service in _repository.GetAllInstalledServices())
        {
            var displayName = ComponentCatalog.Find(service.ServiceId)?.DisplayName
                              ?? service.ServiceId;
            var label = $"{displayName} {service.Version}";

            try
            {
                if (!await IsRunningAsync(service))
                {
                    continue;
                }

                var result = await StopAsync(service);
                if (result.Success)
                {
                    AppLog.Info($"退出应用前已停止服务：{label}（{service.InstallPath}）");
                }
                else
                {
                    failures.Add($"{label}：{result.Message}");
                    AppLog.Warn($"退出应用前停止服务失败：{label}，{result.Message}");
                }
            }
            catch (Exception ex)
            {
                failures.Add($"{label}：{ex.Message}");
                AppLog.Error($"退出应用前停止服务失败：{label}", ex);
            }
        }

        return failures;
    }

    public Task<OperationResult> ChangePortAsync(InstalledService service, int newPort) =>
        IsNginx(service)
            ? _nginxService.ChangePortAsync(service, newPort)
            : Task.FromResult(OperationResult.Fail("该服务暂未支持修改端口。"));

    /// <summary>
    /// 安装一个服务版本。流程：选空闲端口 → 获取安装文件（官方下载或本地目录导入）
    /// → 写入端口配置 → 记录安装信息。官方源暂停时保留 .part 文件，下次继续。
    /// </summary>
    public async Task<OperationResult> InstallAsync(
        ComponentDefinition definition,
        SupportedVersion version,
        InstallSourceSelection source,
        IProgress<InstallProgressInfo>? progress,
        CancellationToken cancellationToken)
    {
        if (definition.Kind != ComponentKind.Service)
        {
            return OperationResult.Fail("该组件不是服务组件，无法安装到服务目录。");
        }

        if (!definition.IsAvailable)
        {
            return OperationResult.Fail($"{definition.DisplayName} 暂未支持安装。");
        }

        if (!IsNginxId(definition.Id))
        {
            return OperationResult.Fail($"当前版本仅支持安装 Nginx，{definition.DisplayName} 将在后续版本提供。");
        }

        if (ComponentCatalog.FindVersion(definition, version.Version) is null
            && source.Kind != InstallSourceKind.Local)
        {
            return OperationResult.Fail($"未知的版本：{version.Version}。");
        }

        if (_repository.IsVersionInstalled(definition.Id, version.Version))
        {
            return OperationResult.Fail($"{definition.DisplayName} {version.Version} 已经安装。");
        }

        var executableRelativePath = definition.ExecutableRelativePath
            ?? throw new InvalidOperationException("组件缺少可执行文件配置。");

        // 本地导入有两种方式：复制到 MyEnv 管理的安装目录，或直接使用用户选择的原目录。
        var copyToInstallDirectory = !source.IsInPlace;
        var targetDirectory = copyToInstallDirectory
            ? _repository.GetServiceInstallPath(definition, version)
            : AppPaths.NormalizeDirectory(source.Location);

        if (copyToInstallDirectory && Directory.Exists(targetDirectory))
        {
            return OperationResult.Fail(
                $"安装目录已存在，可能是上次安装残留：{targetDirectory}。请先手动清理该目录后重试。");
        }

        if (source.Kind == InstallSourceKind.Local)
        {
            if (!Directory.Exists(source.Location))
            {
                return OperationResult.Fail($"本地目录不存在：{source.Location}");
            }

            if (!File.Exists(Path.Combine(source.Location, executableRelativePath)))
            {
                return OperationResult.Fail(
                    $"所选目录中未找到 {executableRelativePath}，请重新选择 {definition.DisplayName} 根目录。");
            }
        }

        var targetCreated = false;
        int? reservedPort = null;

        try
        {
            progress?.Report(new InstallProgressInfo(InstallPhase.Preparing, "正在寻找可用端口…"));

            int? port;
            await _portReservationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                var usedPorts = _repository.GetAllInstalledServices()
                    .Where(item => item.Port is > 0 and <= 65535)
                    .Select(item => item.Port)
                    .ToHashSet();

                lock (_reservedPorts)
                {
                    usedPorts.UnionWith(_reservedPorts);
                }

                var startPort = definition.SuggestedPortStart > 0
                    ? definition.SuggestedPortStart
                    : AppConstants.NginxDefaultPortStart;

                port = await _portService
                    .FindFreePortAsync(startPort, usedPorts, cancellationToken)
                    .ConfigureAwait(false);

                if (port is int reserved)
                {
                    lock (_reservedPorts)
                    {
                        _reservedPorts.Add(reserved);
                    }

                    reservedPort = reserved;
                }
            }
            finally
            {
                _portReservationGate.Release();
            }

            if (port is null)
            {
                return OperationResult.Fail(
                    "没有找到可用端口，请先释放端口或检查网络配置。");
            }

            if (source.IsInPlace)
            {
                progress?.Report(new InstallProgressInfo(InstallPhase.Importing, "正在检查本地目录…"));
            }
            else if (source.Kind == InstallSourceKind.Local)
            {
                progress?.Report(new InstallProgressInfo(InstallPhase.Importing, "正在复制本地文件…"));
                await ArchiveInstaller.ImportDirectoryAsync(
                    source.Location,
                    targetDirectory,
                    executableRelativePath,
                    cancellationToken).ConfigureAwait(false);
                targetCreated = true;
            }
            else
            {
                var archivePath = DownloadCache.GetArchivePath(
                    _repository.CacheDirectory, definition, version, source.Location);

                progress?.Report(new InstallProgressInfo(
                    InstallPhase.Downloading,
                    $"正在下载 {definition.DisplayName} {version.Version}…"));

                var downloadProgress = new Progress<DownloadProgressInfo>(info =>
                    progress?.Report(new InstallProgressInfo(
                        InstallPhase.Downloading,
                        $"正在下载 {version.FileName}…",
                        info.ReceivedBytes,
                        info.TotalBytes,
                        info.BytesPerSecond)));

                await _downloadService.DownloadAsync(
                    source.Location,
                    archivePath,
                    downloadProgress,
                    cancellationToken).ConfigureAwait(false);

                cancellationToken.ThrowIfCancellationRequested();

                progress?.Report(new InstallProgressInfo(InstallPhase.Extracting, "正在解压安装包…"));
                await ArchiveInstaller.ExtractAsync(
                    archivePath,
                    targetDirectory,
                    executableRelativePath,
                    cancellationToken).ConfigureAwait(false);
                targetCreated = true;
            }

            progress?.Report(new InstallProgressInfo(InstallPhase.Finalizing, "正在写入默认端口配置…"));
            await ApplyDefaultPortAsync(
                targetDirectory,
                definition.ConfigRelativePath
                    ?? throw new InvalidOperationException("组件缺少配置文件配置。"),
                port.Value,
                cancellationToken).ConfigureAwait(false);

            var item = new InstalledService
            {
                ServiceId = definition.Id,
                Version = version.Version,
                InstallPath = targetDirectory,
                Port = port.Value,
                InstalledAt = DateTimeOffset.Now,
                SourceName = source.DisplayName,
                IsInPlace = source.IsInPlace
            };
            _repository.AddInstalledService(item);

            var modeText = source.IsInPlace ? "已登记原目录" : "安装完成";
            progress?.Report(new InstallProgressInfo(
                InstallPhase.Completed,
                $"{definition.DisplayName} {version.Version} {modeText}，端口 {port.Value}。"));
            return OperationResult.Ok(
                $"{definition.DisplayName} {version.Version} {modeText}，监听端口 {port.Value}。");
        }
        catch (OperationCanceledException)
        {
            // 暂停：如果目录已经产生，说明解压接近完成，直接清理成未安装状态；压缩包会保留用于续传。
            if (targetCreated && !_repository.IsVersionInstalled(definition.Id, version.Version))
            {
                await FileSystemHelper.DeleteDirectoryAsync(targetDirectory, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            progress?.Report(new InstallProgressInfo(InstallPhase.Paused, "已暂停，下次安装会继续下载。"));
            throw;
        }
        catch (Exception ex)
        {
            AppLog.Error($"安装服务失败：{definition.DisplayName} {version.Version}", ex);

            if (targetCreated && !_repository.IsVersionInstalled(definition.Id, version.Version))
            {
                await FileSystemHelper.DeleteDirectoryAsync(targetDirectory, CancellationToken.None)
                    .ConfigureAwait(false);
            }

            progress?.Report(new InstallProgressInfo(InstallPhase.Failed, ex.Message));
            return OperationResult.Fail($"安装失败：{ex.Message}");
        }
        finally
        {
            if (reservedPort is int port)
            {
                lock (_reservedPorts)
                {
                    _reservedPorts.Remove(port);
                }
            }
        }
    }

    /// <summary>
    /// 卸载服务。先停止服务，再删除安装目录，最后移除安装记录。
    /// 删除前会确认目录确实位于“服务安装根目录”内，避免误删其他位置。
    /// </summary>
    public async Task<OperationResult> UninstallAsync(
        InstalledService service,
        CancellationToken cancellationToken = default)
    {
        if (!IsNginx(service))
        {
            return OperationResult.Fail("该服务暂未支持卸载。");
        }

        var stopResult = await _nginxService.StopAsync(service);
        if (!stopResult.Success)
        {
            return OperationResult.Fail($"停止服务失败，卸载已取消。{Environment.NewLine}{stopResult.Message}");
        }

        // 清理旧版本可能创建的运行时目录联接，避免留下悬空链接。
        _nginxService.CleanupRuntimeLink(service);

        // 直接使用原目录导入的服务只移除记录，绝不能删除用户自己的文件。
        if (service.IsInPlace)
        {
            _repository.RemoveInstalledService(service);
            return OperationResult.Ok(
                $"已移除 {service.Version} 的安装记录。该版本直接使用原目录，文件未删除：{service.InstallPath}");
        }

        if (string.IsNullOrWhiteSpace(service.InstallPath) ||
            !FileSystemHelper.IsPathInside(service.InstallPath, _repository.ServicesInstallRoot))
        {
            return OperationResult.Fail(
                $"安装目录不在服务安装根目录内，为了安全已取消卸载：{service.InstallPath}");
        }

        var deleteResult = await FileSystemHelper.DeleteDirectoryAsync(service.InstallPath, cancellationToken);
        if (!deleteResult.Success || Directory.Exists(service.InstallPath))
        {
            return OperationResult.Fail(
                $"删除安装目录失败：{deleteResult.Message}。请确认没有程序占用该目录后重试。");
        }

        _repository.RemoveInstalledService(service);
        return OperationResult.Ok($"已卸载 {service.Version}。");
    }

    /// <summary>把解压后的 Nginx 默认 80 端口改成安装流程分配到的端口。</summary>
    private static async Task ApplyDefaultPortAsync(
        string installDirectory,
        string configRelativePath,
        int port,
        CancellationToken cancellationToken)
    {
        var configPath = Path.Combine(installDirectory, configRelativePath);
        if (!File.Exists(configPath))
        {
            throw new InvalidOperationException($"安装包中缺少配置文件：{configRelativePath}");
        }

        var originalContent = await File.ReadAllTextAsync(configPath, cancellationToken).ConfigureAwait(false);
        var updatedContent = NginxService.ReplaceListenPort(originalContent, port);

        if (!NginxService.TryGetFirstListenPort(updatedContent, out var parsedPort) || parsedPort != port)
        {
            throw new InvalidOperationException("默认配置中没有找到 listen 端口，无法自动设置端口。");
        }

        await File.WriteAllTextAsync(
            configPath,
            updatedContent,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            cancellationToken).ConfigureAwait(false);
    }

    private static bool IsNginx(InstalledService service) => IsNginxId(service.ServiceId);

    private static bool IsNginxId(string serviceId) =>
        string.Equals(serviceId, ComponentCatalog.NginxId, StringComparison.OrdinalIgnoreCase);
}
