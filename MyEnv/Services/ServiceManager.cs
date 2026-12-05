using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Modules;
using MyEnv.Services.ConfigEditing;

namespace MyEnv.Services;

/// <summary>
/// 服务组件的统一入口：安装、启动、停止、改端口、卸载。
/// 每个组件自己的行为由 IServiceModule 实现；本类只负责通用的下载、解压、
/// 端口分配、版本核对和安装记录，不再按组件 Id 写 if/else 分支。
/// </summary>
public sealed class ServiceManager
{
    private readonly AppRepository _repository;
    private readonly DownloadService _downloadService;
    private readonly PortService _portService;
    private readonly ServiceModuleRegistry _modules;

    // 多个服务版本可以同时安装。分配端口时用这把小锁串行化，并把“已被本次安装占用、
    // 但还没写进安装记录”的端口放进集合，避免两个安装同时选中同一个端口。
    private readonly SemaphoreSlim _portReservationGate = new(1, 1);
    private readonly HashSet<int> _reservedPorts = [];

    public ServiceManager(
        AppRepository repository,
        DownloadService downloadService,
        PortService portService,
        ServiceModuleRegistry modules)
    {
        _repository = repository;
        _downloadService = downloadService;
        _portService = portService;
        _modules = modules;
    }

    // ------------------------------------------------------------ 运行管理

    public Task<bool> IsRunningAsync(InstalledService service) =>
        _modules.Find(service)?.IsRunningAsync(service) ?? Task.FromResult(false);

    /// <summary>
    /// 一次性检查多个服务的运行状态，返回“安装记录 Id → 是否运行”。
    /// 所有版本共享同一份进程快照，避免列表页每轮刷新都按版本重复枚举系统进程。
    /// </summary>
    public Task<IReadOnlyDictionary<string, bool>> GetRunningStatesAsync(
        IReadOnlyList<InstalledService> services) =>
        Task.Run<IReadOnlyDictionary<string, bool>>(() =>
        {
            var entries = services
                .Select(service => (Service: service, Module: _modules.Find(service)))
                .ToList();

            var snapshot = ProcessSnapshot.Capture(
                entries
                    .Where(entry => entry.Module is not null)
                    .Select(entry => entry.Module!.GetProcessName(entry.Service)));

            return entries.ToDictionary(
                entry => entry.Service.Id,
                entry => entry.Module is not null && entry.Module.IsRunning(entry.Service, snapshot));
        });

    public Task<OperationResult> StartAsync(InstalledService service) =>
        _modules.Find(service)?.StartAsync(service)
        ?? Task.FromResult(OperationResult.Fail("该服务暂未支持启动操作。"));

    public Task<OperationResult> StopAsync(InstalledService service) =>
        _modules.Find(service)?.StopAsync(service)
        ?? Task.FromResult(OperationResult.Fail("该服务暂未支持停止操作。"));

    /// <summary>配置编辑窗口使用的保存 / 校验实现。</summary>
    public IConfigService? GetConfigService(InstalledService service) =>
        _modules.Find(service)?.GetConfigService(service);

    public IReadOnlyList<LogFileInfo> GetLogFiles(InstalledService service) =>
        _modules.Find(service)?.GetLogFiles(service) ?? [];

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
        _modules.Find(service)?.ChangePortAsync(service, newPort)
        ?? Task.FromResult(OperationResult.Fail("该服务暂未支持修改端口。"));

    /// <summary>
    /// 当前已被安装任务预留、但还没写进安装记录的端口。
    /// 安装页计算“建议端口”时要把这些端口一并排除，否则正在下载的版本会与
    /// 已预留的端口冲突。
    /// </summary>
    public IReadOnlyCollection<int> GetReservedPorts()
    {
        lock (_reservedPorts)
        {
            return _reservedPorts.ToList();
        }
    }

    // ------------------------------------------------------------ 安装

    /// <summary>
    /// 安装一个服务版本。流程：校验组件选项 → 分配 / 校验端口 → 获取安装文件
    /// （官方下载或本地目录导入）→ 核对实际文件版本 → 由组件模块完成收尾 → 记录安装信息。
    /// 官方源暂停时保留 .part 文件，下次继续。
    /// </summary>
    public async Task<OperationResult> InstallAsync(
        ComponentDefinition definition,
        SupportedVersion version,
        InstallSourceSelection source,
        ComponentInstallOptions? installOptions,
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

        var module = _modules.Find(definition.Id);
        if (module is null)
        {
            return OperationResult.Fail(
                $"当前版本仅支持安装 {_modules.SupportedDisplayNames}，" +
                $"{definition.DisplayName} 将在后续版本提供。");
        }

        var optionsError = module.ValidateInstallOptions(source, installOptions);
        if (optionsError is not null)
        {
            return OperationResult.Fail(optionsError);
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
        // 复制 / 下载安装时允许用户为组件单独指定安装目录（例如 MySQL 需要纯英文路径）。
        var copyToInstallDirectory = !source.IsInPlace;
        var hasCustomInstallDirectory = copyToInstallDirectory &&
                                        !string.IsNullOrWhiteSpace(installOptions?.InstallDirectory);
        var targetDirectory = copyToInstallDirectory
            ? GetTargetInstallDirectory(definition, version, installOptions?.InstallDirectory)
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
            progress?.Report(new InstallProgressInfo(InstallPhase.Preparing, "正在检查端口…"));

            var (port, portError) = await ReservePortAsync(
                definition.SuggestedPortStart,
                installOptions?.Port,
                cancellationToken).ConfigureAwait(false);

            if (port is null)
            {
                return OperationResult.Fail(portError ?? "没有找到可用端口，请先释放端口或检查网络配置。");
            }

            reservedPort = port;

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

            // 解压 / 复制后直接运行组件的版本命令，核对目录里的确实是请求的版本。
            // 这一步专门用于防止缓存串包或用户选错目录，导致“记录 9.7.4、实际 8.4.13”这类问题。
            var (versionError, actualVersion) = await VerifyInstalledVersionAsync(
                definition,
                targetDirectory,
                version.Version,
                progress,
                cancellationToken).ConfigureAwait(false);

            if (versionError is not null)
            {
                throw new InvalidOperationException(versionError);
            }

            var item = new InstalledService
            {
                ServiceId = definition.Id,
                Version = version.Version,
                InstallPath = targetDirectory,
                ExecutableFileName = module.DefaultExecutableFileName,
                Port = port.Value,
                InstalledAt = DateTimeOffset.Now,
                SourceName = source.DisplayName,
                IsInPlace = source.IsInPlace,
                IsCustomInstallPath = hasCustomInstallDirectory
            };

            progress?.Report(new InstallProgressInfo(InstallPhase.Finalizing, "正在完成安装…"));
            var finalizeResult = await module.FinalizeInstallAsync(
                item,
                installOptions,
                progress,
                cancellationToken).ConfigureAwait(false);

            if (!finalizeResult.Success)
            {
                throw new InvalidOperationException(finalizeResult.Message);
            }

            _repository.AddInstalledService(item);

            var modeText = source.IsInPlace ? "已登记原目录" : "安装完成";
            var versionForMessage = string.IsNullOrWhiteSpace(actualVersion)
                ? version.Version
                : actualVersion;
            progress?.Report(new InstallProgressInfo(
                InstallPhase.Completed,
                $"{definition.DisplayName} {versionForMessage} {modeText}，端口 {port.Value}。"));
            return OperationResult.Ok(
                $"{definition.DisplayName} {versionForMessage} {modeText}，监听端口 {port.Value}。");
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
    /// 计算复制 / 下载安装的目标目录。
    /// 未指定时使用数据根目录下的默认位置；指定时必须是绝对路径，并且不能与数据根目录重叠。
    /// </summary>
    private string GetTargetInstallDirectory(
        ComponentDefinition definition,
        SupportedVersion version,
        string? customDirectory)
    {
        if (string.IsNullOrWhiteSpace(customDirectory))
        {
            return _repository.GetServiceInstallPath(definition, version);
        }

        var target = AppPaths.NormalizeDirectory(customDirectory);
        if (FileSystemHelper.IsPathInside(target, _repository.DataRoot) ||
            FileSystemHelper.IsPathInside(_repository.DataRoot, target))
        {
            // 自定义目录和数据根目录不能互相包含，否则数据迁移、删除和卸载会互相影响。
            throw new InvalidOperationException(
                $"自定义安装目录不能位于 MyEnvHome 数据根目录内，也不能是它的上级目录：{target}");
        }

        return target;
    }

    /// <summary>
    /// 分配端口：用户填了端口就校验并占用它，没填就从推荐端口开始寻找空闲端口。
    /// 校验范围包括系统监听、已安装服务记录和本次同时进行的其他安装。
    /// </summary>
    private async Task<(int? Port, string? Error)> ReservePortAsync(
        int suggestedPortStart,
        int? requestedPort,
        CancellationToken cancellationToken)
    {
        await _portReservationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var usedPorts = _repository.GetAllInstalledServices()
                .Where(item => item.Port is >= AppConstants.MinTcpPort and <= AppConstants.MaxTcpPort)
                .Select(item => item.Port)
                .ToHashSet();

            lock (_reservedPorts)
            {
                usedPorts.UnionWith(_reservedPorts);
            }

            if (requestedPort is int requested)
            {
                if (requested is < AppConstants.MinTcpPort or > AppConstants.MaxTcpPort)
                {
                    return (null, $"端口必须是 {AppConstants.MinTcpPort} 到 {AppConstants.MaxTcpPort} 之间的整数。");
                }

                if (usedPorts.Contains(requested))
                {
                    return (null, $"端口 {requested} 已被其他已安装服务使用，请换一个端口。");
                }

                if (!_portService.IsPortAvailable(requested))
                {
                    var owners = await _portService.GetPortOwnersAsync(requested).ConfigureAwait(false);
                    return (null,
                        $"端口 {requested} 已被占用，无法安装。{Environment.NewLine}{PortService.DescribeOwners(owners)}");
                }

                lock (_reservedPorts)
                {
                    _reservedPorts.Add(requested);
                }

                return (requested, null);
            }

            var startPort = suggestedPortStart > 0
                ? suggestedPortStart
                : AppConstants.NginxDefaultPortStart;

            var port = await _portService
                .FindFreePortAsync(startPort, usedPorts, cancellationToken)
                .ConfigureAwait(false);

            if (port is null)
            {
                return (null, "没有找到可用端口，请先释放端口或检查网络配置。");
            }

            lock (_reservedPorts)
            {
                _reservedPorts.Add(port.Value);
            }

            return (port, null);
        }
        finally
        {
            _portReservationGate.Release();
        }
    }

    /// <summary>
    /// 运行组件自带的版本命令，核对目标目录中的实际版本。
    /// 检测不出来时只记录日志并继续（部分环境缺少运行库，初始化阶段还会再验证）；
    /// 检测出来但与请求版本不一致时直接取消安装。
    /// </summary>
    private static async Task<(string? Error, string? ActualVersion)> VerifyInstalledVersionAsync(
        ComponentDefinition definition,
        string directory,
        string expectedVersion,
        IProgress<InstallProgressInfo>? progress,
        CancellationToken cancellationToken)
    {
        var detector = LocalVersionDetectorRegistry.Find(definition.Id);
        if (detector is null)
        {
            return (null, null);
        }

        progress?.Report(new InstallProgressInfo(
            InstallPhase.Finalizing,
            $"正在核对 {definition.DisplayName} 程序文件版本…"));

        var result = await detector.DetectAsync(definition, directory, cancellationToken)
            .ConfigureAwait(false);

        if (!result.Success)
        {
            AppLog.Warn(
                $"无法核对 {definition.DisplayName} 实际版本：{result.Detail}；目录：{directory}");
            return (null, null);
        }

        if (!VersionText.Matches(result.Version, expectedVersion))
        {
            return (
                $"{definition.DisplayName} 实际文件版本为 {result.Version}，"
                + $"与要安装的 {expectedVersion} 不一致，已取消安装。"
                + Environment.NewLine
                + "请清理下载缓存后重试，或确认本地导入选择的目录是否正确。",
                result.Version);
        }

        progress?.Report(new InstallProgressInfo(
            InstallPhase.Finalizing,
            $"已核对实际版本 {result.Version}。"));
        return (null, result.Version);
    }

    // ------------------------------------------------------------ 卸载

    /// <summary>
    /// 卸载服务。先由组件模块停止服务，再删除安装目录，最后移除安装记录。
    /// 删除前会确认目录确实位于“服务安装根目录”内，避免误删其他位置。
    /// </summary>
    public async Task<OperationResult> UninstallAsync(
        InstalledService service,
        CancellationToken cancellationToken = default)
    {
        var module = _modules.Find(service);
        if (module is null)
        {
            return OperationResult.Fail("该服务暂未支持卸载。");
        }

        var stopResult = await module.StopForUninstallAsync(service);
        if (!stopResult.Success)
        {
            return OperationResult.Fail($"停止服务失败，卸载已取消。{Environment.NewLine}{stopResult.Message}");
        }

        // 直接使用原目录导入的服务只移除记录，绝不能删除用户自己的文件。
        if (service.IsInPlace)
        {
            _repository.RemoveInstalledService(service);
            NotifyUninstalled(module, service);
            CleanupVersionCache(service.ServiceId, service.Version);
            return OperationResult.Ok(
                $"已移除 {service.Version} 的安装记录。该版本直接使用原目录，文件未删除：{service.InstallPath}");
        }

        // 默认安装目录必须在服务安装根目录内；用户自定义目录由 MyEnv 在安装时创建，
        // 记录中带有 IsCustomInstallPath 标记，也允许卸载时删除。
        var insideServicesRoot = FileSystemHelper.IsPathInside(
            service.InstallPath,
            _repository.ServicesInstallRoot);
        var canDeleteCustomDirectory = service.IsCustomInstallPath &&
                                       IsSafeCustomInstallDirectory(service.InstallPath);

        if (string.IsNullOrWhiteSpace(service.InstallPath) ||
            (!insideServicesRoot && !canDeleteCustomDirectory))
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
        NotifyUninstalled(module, service);
        CleanupVersionCache(service.ServiceId, service.Version);
        return OperationResult.Ok($"已卸载 {service.Version}。");
    }

    /// <summary>
    /// 删除卸载版本留下的下载缓存。缓存删除失败不影响卸载结果，只记录日志。
    /// </summary>
    private void CleanupVersionCache(string componentId, string version)
    {
        try
        {
            ArchiveCacheMaintenance.DeleteVersionCache(_repository.CacheDirectory, componentId, version);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"清理 {componentId} {version} 的下载缓存失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 通知组件做卸载收尾。组件自身的清理失败不应让用户看到“卸载失败”——
    /// 安装记录和目录此时已经处理完毕，这里只记录警告。
    /// </summary>
    private static void NotifyUninstalled(IServiceModule module, InstalledService service)
    {
        try
        {
            module.OnUninstalled(service);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"卸载 {service.Version} 后清理组件关联数据失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 自定义安装目录只允许删除“MyEnv 创建的专用目录”，不能是磁盘根目录或数据根目录本身。
    /// 安装时目标目录必须不存在，因此这里再挡一层误改记录导致的大范围删除。
    /// </summary>
    private bool IsSafeCustomInstallDirectory(string path)
    {
        try
        {
            var normalized = AppPaths.NormalizeDirectory(path);
            var root = Path.GetPathRoot(normalized);
            if (string.IsNullOrWhiteSpace(root))
            {
                return false;
            }

            var trimmedRoot = root.TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar);
            if (string.Equals(normalized, trimmedRoot, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(normalized, _repository.DataRoot, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            // 必须至少比盘符根目录多一层目录名，例如 D:\MyEnv\mysql\9.7.4。
            return normalized.Length > trimmedRoot.Length + 1;
        }
        catch
        {
            return false;
        }
    }
}
