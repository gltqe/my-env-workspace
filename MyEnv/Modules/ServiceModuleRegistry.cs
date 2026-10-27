using MyEnv.Models;

namespace MyEnv.Modules;

/// <summary>
/// 服务模块注册表：按组件 Id 查找实现。
/// ServiceManager 只依赖这个接口，不再写“如果是 Nginx … 如果是 MySQL …”的分支。
/// </summary>
public sealed class ServiceModuleRegistry
{
    private readonly IReadOnlyList<IServiceModule> _modules;

    public ServiceModuleRegistry(IEnumerable<IServiceModule> modules)
    {
        _modules = modules.ToList();
    }

    public IServiceModule? Find(string? serviceId) =>
        string.IsNullOrWhiteSpace(serviceId)
            ? null
            : _modules.FirstOrDefault(module =>
                string.Equals(module.ServiceId, serviceId, StringComparison.OrdinalIgnoreCase));

    public IServiceModule? Find(InstalledService service) => Find(service.ServiceId);

    /// <summary>用于“暂未支持”提示的组件名称列表，例如 “Nginx、MySQL”。</summary>
    public string SupportedDisplayNames =>
        string.Join(
            "、",
            _modules.Select(module =>
                ComponentCatalog.Find(module.ServiceId)?.DisplayName ?? module.ServiceId));
}
