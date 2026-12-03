using MyEnv.Models;
using MyEnv.Services;

namespace MyEnv.Modules;

/// <summary>
/// 一个语言环境（Java、Node.js、Python 等）的模块接口。
/// 安装 / 卸载的通用文件流程由 LanguageManager 负责，
/// 切换环境变量这类与具体语言相关的操作由模块实现。
/// </summary>
public interface ILanguageModule
{
    string LanguageId { get; }

    bool IsActive(InstalledLanguage language);

    /// <summary>
    /// 找出系统 PATH 中会抢占该版本的其他可执行文件目录。
    /// 界面在切换前调用它提示用户手动清理，返回空表示可以安全切换。
    /// </summary>
    IReadOnlyList<SystemPathConflict> GetSystemPathConflicts(InstalledLanguage language);

    Task<OperationResult> ActivateAsync(
        InstalledLanguage language,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// 从系统环境变量中移除该版本。返回 null 表示没有需要提醒的问题，
    /// 返回字符串表示卸载可以继续，但需要提示用户。
    /// </summary>
    Task<string?> RemoveFromEnvironmentAsync(
        InstalledLanguage language,
        CancellationToken cancellationToken = default);
}
