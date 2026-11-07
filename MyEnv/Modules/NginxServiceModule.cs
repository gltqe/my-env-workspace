using System.Text;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services;
using MyEnv.Services.ConfigEditing;

namespace MyEnv.Modules;

/// <summary>
/// Nginx 服务模块：把现有 NginxService 包装成统一的模块接口。
/// 安装收尾只做一件事：把官方默认配置里的 80 端口改成安装器分配到的端口。
/// </summary>
public sealed class NginxServiceModule : IServiceModule
{
    private readonly NginxService _service;

    public NginxServiceModule(NginxService service)
    {
        _service = service;
    }

    public string ServiceId => ComponentCatalog.NginxId;

    public string DefaultExecutableFileName => AppConstants.NginxExecutableFileName;

    public string GetExecutableFileName(InstalledService service) =>
        _service.GetExecutableFileName(service);

    public Task<bool> IsRunningAsync(InstalledService service) => _service.IsRunningAsync(service);

    public Task<OperationResult> StartAsync(InstalledService service) => _service.StartAsync(service);

    public Task<OperationResult> StopAsync(InstalledService service) => _service.StopAsync(service);

    public async Task<OperationResult> StopForUninstallAsync(InstalledService service)
    {
        var result = await _service.StopAsync(service);
        if (result.Success)
        {
            // 清理旧版本为规避中文路径留下的目录联接。
            _service.CleanupRuntimeLink(service);
        }

        return result;
    }

    public void OnUninstalled(InstalledService service)
    {
        // Nginx 的日志、临时目录和 pid 都在安装目录内，随目录一起删除，没有额外数据要清理。
    }

    public Task<OperationResult> ChangePortAsync(InstalledService service, int newPort) =>
        _service.ChangePortAsync(service, newPort);

    public IConfigService GetConfigService(InstalledService service) => _service;

    public IReadOnlyList<LogFileInfo> GetLogFiles(InstalledService service) =>
        _service.GetLogFiles(service);

    public string? ValidateInstallOptions(
        InstallSourceSelection source,
        ComponentInstallOptions? options) => null;

    public async Task<OperationResult> FinalizeInstallAsync(
        InstalledService service,
        ComponentInstallOptions? options,
        IProgress<InstallProgressInfo>? progress,
        CancellationToken cancellationToken)
    {
        progress?.Report(new InstallProgressInfo(InstallPhase.Finalizing, "正在写入默认端口配置…"));

        var configPath = _service.GetConfigPath(service);
        if (!File.Exists(configPath))
        {
            throw new InvalidOperationException($"安装包中缺少配置文件：{configPath}");
        }

        var originalContent = await File.ReadAllTextAsync(configPath, cancellationToken)
            .ConfigureAwait(false);
        var updatedContent = NginxService.ReplaceListenPort(originalContent, service.Port);

        if (!NginxService.TryGetFirstListenPort(updatedContent, out var parsedPort) ||
            parsedPort != service.Port)
        {
            throw new InvalidOperationException("默认配置中没有找到 listen 端口，无法自动设置端口。");
        }

        await File.WriteAllTextAsync(
            configPath,
            updatedContent,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            cancellationToken).ConfigureAwait(false);

        return OperationResult.Ok();
    }
}
