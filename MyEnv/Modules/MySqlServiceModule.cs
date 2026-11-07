using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services;
using MyEnv.Services.ConfigEditing;

namespace MyEnv.Modules;

/// <summary>
/// MySQL 服务模块：把现有 MySqlService 包装成统一的模块接口。
/// MySQL 的初始化、端口写入、root 密码设置都在 PrepareInstallAsync 中完成。
/// </summary>
public sealed class MySqlServiceModule : IServiceModule
{
    private readonly MySqlService _service;
    private readonly MySqlSetupDraftStore _setupDrafts;

    public MySqlServiceModule(MySqlService service, MySqlSetupDraftStore setupDrafts)
    {
        _service = service;
        _setupDrafts = setupDrafts;
    }

    public string ServiceId => ComponentCatalog.MysqlId;

    public string DefaultExecutableFileName => AppConstants.MySqlExecutableFileName;

    public string GetExecutableFileName(InstalledService service) =>
        _service.GetExecutableFileName(service);

    public Task<bool> IsRunningAsync(InstalledService service) => _service.IsRunningAsync(service);

    public Task<OperationResult> StartAsync(InstalledService service) => _service.StartAsync(service);

    public Task<OperationResult> StopAsync(InstalledService service) => _service.StopAsync(service);

    public Task<OperationResult> StopForUninstallAsync(InstalledService service) =>
        _service.StopForUninstallAsync(service);

    public void OnUninstalled(InstalledService service)
    {
        // 卸载后清掉该版本的初始化草稿（其中包含 DPAPI 加密的 root 密码），
        // 下次重新安装会重新收集端口、连接范围和密码。
        _setupDrafts.Remove(service.Version);
    }

    public Task<OperationResult> ChangePortAsync(InstalledService service, int newPort) =>
        _service.ChangePortAsync(service, newPort);

    public IConfigService GetConfigService(InstalledService service) => _service;

    public IReadOnlyList<LogFileInfo> GetLogFiles(InstalledService service) =>
        _service.GetLogFiles(service);

    public string? ValidateInstallOptions(
        InstallSourceSelection source,
        ComponentInstallOptions? options)
    {
        // 本地导入的目录如果已经有 data，会沿用原密码，不需要强制填写。
        var needsInitialization = source.Kind != InstallSourceKind.Local
                                  || !MySqlService.HasInitializedData(source.Location);
        if (!needsInitialization)
        {
            return null;
        }

        return options is MySqlInstallOptions mySqlOptions
            ? MySqlService.ValidatePassword(mySqlOptions.RootPassword)
            : "首次初始化 MySQL 必须设置 root 密码。";
    }

    public Task<OperationResult> FinalizeInstallAsync(
        InstalledService service,
        ComponentInstallOptions? options,
        IProgress<InstallProgressInfo>? progress,
        CancellationToken cancellationToken) =>
        _service.PrepareInstallAsync(
            service,
            options as MySqlInstallOptions ?? new MySqlInstallOptions(),
            progress,
            cancellationToken);
}
