using MyEnv.Models;

namespace MyEnv.Services.ConfigEditing;

/// <summary>
/// 配置编辑窗口依赖的最小服务接口。
/// 编辑器只关心“保存、校验、是否运行、保存后如何生效”，
/// 具体是 Nginx 的 reload 还是 MySQL 的重启，由各自的服务实现决定。
/// </summary>
public interface IConfigService
{
    /// <summary>是否有多个配置文件。为 false 时隐藏“新建 / 删除”和“未加载”提示。</summary>
    bool SupportsMultipleConfigFiles { get; }

    /// <summary>“保存并…”按钮的文案，例如“保存并重载”“保存并重启”。</summary>
    string SaveAndReloadButtonText { get; }

    Task<OperationResult> SaveConfigFileAsync(
        InstalledService service,
        string configPath,
        string content);

    Task<bool> IsRunningAsync(InstalledService service);

    /// <summary>让已保存的配置生效。服务未运行时直接返回成功。</summary>
    Task<OperationResult> ReloadAsync(InstalledService service);
}
