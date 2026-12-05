using System.IO;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services.ConfigEditing;

namespace MyEnv.Modules;

/// <summary>
/// 一个服务组件（Nginx、MySQL 等）的完整模块接口。
/// 通用的下载、解压、端口分配由 ServiceManager 统一处理，
/// 各组件自己的运行、配置、安装收尾逻辑由对应模块实现，新增组件时不再修改 ServiceManager 的分支。
/// </summary>
public interface IServiceModule
{
    /// <summary>对应 ComponentCatalog 中的组件 Id。</summary>
    string ServiceId { get; }

    /// <summary>新安装记录默认使用的可执行文件名（例如 nginx.exe、mysqld.exe）。</summary>
    string DefaultExecutableFileName { get; }

    /// <summary>取当前安装记录实际使用的可执行文件名（可能被用户重命名）。</summary>
    string GetExecutableFileName(InstalledService service);

    Task<bool> IsRunningAsync(InstalledService service);

    /// <summary>
    /// 批量检查运行状态时使用的进程名（可执行文件名去掉扩展名）。
    /// 各组件都是按进程名匹配，默认实现即可满足，特殊组件可以覆盖。
    /// </summary>
    string GetProcessName(InstalledService service) =>
        Path.GetFileNameWithoutExtension(GetExecutableFileName(service));

    /// <summary>
    /// 用共享的进程快照判断服务是否在运行。
    /// 列表页同一轮要刷新多个版本，共享快照可以避免每个版本都做一次全量进程枚举。
    /// 只用于展示状态；启动 / 停止等关键操作仍然使用 IsRunningAsync 实时判断。
    /// </summary>
    bool IsRunning(InstalledService service, ProcessSnapshot snapshot) =>
        snapshot.IsRunningInDirectory(GetProcessName(service), service.InstallPath);

    Task<OperationResult> StartAsync(InstalledService service);

    Task<OperationResult> StopAsync(InstalledService service);

    /// <summary>卸载前的停止逻辑。有些组件需要额外释放资源，不能只调 StopAsync。</summary>
    Task<OperationResult> StopForUninstallAsync(InstalledService service);

    /// <summary>
    /// 卸载成功后的组件收尾：此时安装记录和安装目录已经处理完毕。
    /// 用于清理组件保存在 MyEnv 配置目录里的关联数据（例如 MySQL 的初始化设置草稿），
    /// 不要在这里删除用户自己的文件；清理失败不会影响卸载结果。
    /// </summary>
    void OnUninstalled(InstalledService service);

    Task<OperationResult> ChangePortAsync(InstalledService service, int newPort);

    /// <summary>配置编辑窗口使用的保存 / 校验实现；没有配置文件时返回 null。</summary>
    IConfigService? GetConfigService(InstalledService service);

    IReadOnlyList<LogFileInfo> GetLogFiles(InstalledService service);

    /// <summary>
    /// 安装前校验组件专用选项。返回 null 表示通过，否则返回给用户看的错误信息。
    /// </summary>
    string? ValidateInstallOptions(
        InstallSourceSelection source,
        ComponentInstallOptions? options);

    /// <summary>
    /// 文件已经复制 / 解压到目标目录后的组件专用收尾（写端口配置、初始化数据目录等）。
    /// </summary>
    Task<OperationResult> FinalizeInstallAsync(
        InstalledService service,
        ComponentInstallOptions? options,
        IProgress<InstallProgressInfo>? progress,
        CancellationToken cancellationToken);
}
