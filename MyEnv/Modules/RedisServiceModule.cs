using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services;
using MyEnv.Services.ConfigEditing;

namespace MyEnv.Modules;

/// <summary>
/// Redis 服务模块：把 RedisService 包装成统一的模块接口。
/// 安装收尾负责准备 logs / data 目录，并生成或修补 redis.conf。
/// </summary>
public sealed class RedisServiceModule : IServiceModule
{
    private readonly RedisService _service;

    public RedisServiceModule(RedisService service)
    {
        _service = service;
    }

    public string ServiceId => ComponentCatalog.RedisId;

    public string DefaultExecutableFileName => AppConstants.RedisExecutableFileName;

    public string GetExecutableFileName(InstalledService service) =>
        _service.GetExecutableFileName(service);

    public Task<bool> IsRunningAsync(InstalledService service) => _service.IsRunningAsync(service);

    public Task<OperationResult> StartAsync(InstalledService service) => _service.StartAsync(service);

    public Task<OperationResult> StopAsync(InstalledService service) => _service.StopAsync(service);

    public Task<OperationResult> StopForUninstallAsync(InstalledService service) =>
        _service.StopForUninstallAsync(service);

    public void OnUninstalled(InstalledService service)
    {
        // Redis 的配置、日志和数据都在安装目录内，随目录一起删除，没有额外数据要清理。
    }

    public Task<OperationResult> ChangePortAsync(InstalledService service, int newPort) =>
        _service.ChangePortAsync(service, newPort);

    public IConfigService GetConfigService(InstalledService service) => _service;

    public IReadOnlyList<LogFileInfo> GetLogFiles(InstalledService service) =>
        _service.GetLogFiles(service);

    public string? ValidateInstallOptions(
        InstallSourceSelection source,
        ComponentInstallOptions? options) => null;

    public Task<OperationResult> FinalizeInstallAsync(
        InstalledService service,
        ComponentInstallOptions? options,
        IProgress<InstallProgressInfo>? progress,
        CancellationToken cancellationToken) =>
        _service.PrepareInstallAsync(service, progress, cancellationToken);
}
