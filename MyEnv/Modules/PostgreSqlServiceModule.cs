using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services;
using MyEnv.Services.ConfigEditing;

namespace MyEnv.Modules;

/// <summary>
/// PostgreSQL 服务模块：把 PostgreSqlService 包装成统一的模块接口。
/// initdb、超级用户、监听范围和端口写入都在 FinalizeInstallAsync 中完成。
/// </summary>
public sealed class PostgreSqlServiceModule : IServiceModule
{
    private readonly PostgreSqlService _service;
    private readonly PostgreSqlSetupDraftStore _setupDrafts;

    public PostgreSqlServiceModule(
        PostgreSqlService service,
        PostgreSqlSetupDraftStore setupDrafts)
    {
        _service = service;
        _setupDrafts = setupDrafts;
    }

    public string ServiceId => ComponentCatalog.PostgreSqlId;

    public string DefaultExecutableFileName => AppConstants.PostgreSqlExecutableFileName;

    public string GetExecutableFileName(InstalledService service) =>
        _service.GetExecutableFileName(service);

    public Task<bool> IsRunningAsync(InstalledService service) => _service.IsRunningAsync(service);

    public Task<OperationResult> StartAsync(InstalledService service) => _service.StartAsync(service);

    public Task<OperationResult> StopAsync(InstalledService service) => _service.StopAsync(service);

    public Task<OperationResult> StopForUninstallAsync(InstalledService service) =>
        _service.StopForUninstallAsync(service);

    public void OnUninstalled(InstalledService service)
    {
        // 卸载后清掉该版本的初始化草稿（其中包含 DPAPI 加密的超级用户密码），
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
        var postgreSqlOptions = options as PostgreSqlInstallOptions;

        // 超级用户名校验不区分是否首次初始化：本地导入已有 data 时，
        // 填写的名称会作为该实例现有账号记录下来。
        if (postgreSqlOptions is not null &&
            PostgreSqlService.ValidateSuperUserName(postgreSqlOptions.SuperUserName)
                is string userNameError)
        {
            return userNameError;
        }

        // 本地导入的目录如果已经有 data，会沿用原密码，不需要强制填写。
        var needsInitialization = source.Kind != InstallSourceKind.Local
                                  || !PostgreSqlService.HasInitializedData(source.Location);
        if (!needsInitialization)
        {
            return null;
        }

        return postgreSqlOptions is not null
            ? PostgreSqlService.ValidatePassword(postgreSqlOptions.PostgresPassword)
            : "首次初始化 PostgreSQL 必须设置超级用户密码。";
    }

    public Task<OperationResult> FinalizeInstallAsync(
        InstalledService service,
        ComponentInstallOptions? options,
        IProgress<InstallProgressInfo>? progress,
        CancellationToken cancellationToken) =>
        _service.PrepareInstallAsync(
            service,
            options as PostgreSqlInstallOptions ?? new PostgreSqlInstallOptions(),
            progress,
            cancellationToken);
}