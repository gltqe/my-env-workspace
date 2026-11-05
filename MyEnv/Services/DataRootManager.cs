using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>数据根目录切换结果。Warning 表示目录已经切换，但还有需要用户手动处理的事项。</summary>
public sealed record DataRootChangeOutcome(
    bool Success,
    string Message,
    string? Warning = null);

/// <summary>
/// 统一的数据根目录切换流程：设置页和安装页共用。
/// 负责检查正在运行的进程、迁移整棵数据目录，并在迁移后恢复已激活的 Java 环境变量。
/// 这样两个入口不会出现“设置页会检查服务、安装页却直接搬目录”的差异。
/// </summary>
public sealed class DataRootManager
{
    private readonly AppRepository _repository;
    private readonly ServiceManager _serviceManager;
    private readonly JavaEnvironmentService _javaEnvironmentService;
    private readonly InstallJobManager _installJobManager;

    public DataRootManager(
        AppRepository repository,
        ServiceManager serviceManager,
        JavaEnvironmentService javaEnvironmentService,
        InstallJobManager installJobManager)
    {
        _repository = repository;
        _serviceManager = serviceManager;
        _javaEnvironmentService = javaEnvironmentService;
        _installJobManager = installJobManager;
    }

    public async Task<DataRootChangeOutcome> ChangeAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        string selected;
        string target;
        try
        {
            // 用户选中的是“存放位置”，真正的数据根目录固定是它下面的 MyEnvHome；
            // 如果选中的目录本身就叫 MyEnvHome，则直接使用，避免出现 MyEnvHome\MyEnvHome。
            selected = AppPaths.NormalizeDirectory(path);
            target = AppPaths.ResolveDataRootSelection(selected);
            Directory.CreateDirectory(selected);
        }
        catch (Exception ex)
        {
            return new DataRootChangeOutcome(
                false,
                $"数据根目录无效或无法创建：{ex.Message}");
        }

        // 用户重新选择了当前数据根目录（或它所在的上级目录）时，按“没有变化”处理。
        if (AppPaths.PathsEqual(selected, _repository.DataRoot) ||
            AppPaths.PathsEqual(target, _repository.DataRoot))
        {
            return new DataRootChangeOutcome(true, "数据根目录未发生变化。");
        }

        // 目标 MyEnvHome 必须不存在或为空。父目录里有其他文件没关系，
        // 因为所有数据都会收进 MyEnvHome，不会和用户已有文件混在一起。
        if (Directory.Exists(target))
        {
            try
            {
                var entries = Directory
                    .EnumerateFileSystemEntries(target)
                    .Where(entry => !IsDataRootPointer(entry))
                    .ToList();

                if (entries.Count > 0)
                {
                    return new DataRootChangeOutcome(
                        false,
                        $"所选目录下已经存在非空的 MyEnvHome：{target}。"
                        + "请选择其他目录，或先把该 MyEnvHome 备份并移走后再试。");
                }
            }
            catch (Exception ex)
            {
                return new DataRootChangeOutcome(
                    false,
                    $"无法检查所选目录下的 MyEnvHome：{ex.Message}");
            }
        }

        // 安装任务会把文件写入旧目录；迁移期间移动目录会让任务失败或留下半成品。
        if (_installJobManager.HasActiveJobs)
        {
            return new DataRootChangeOutcome(
                false,
                "有安装任务正在进行或已暂停。请等待任务完成或取消后再迁移数据根目录。");
        }

        var runningServices = new List<string>();
        foreach (var service in _repository.GetAllInstalledServices())
        {
            if (await _serviceManager.IsRunningAsync(service))
            {
                var displayName = ComponentCatalog.Find(service.ServiceId)?.DisplayName
                                  ?? service.ServiceId;
                runningServices.Add($"{displayName} {service.Version}");
            }
        }

        if (runningServices.Count > 0)
        {
            return new DataRootChangeOutcome(
                false,
                $"以下服务正在运行，请先停止后再修改数据根目录：{string.Join("、", runningServices)}");
        }

        var result = await _repository.ChangeDataRootAsync(target, cancellationToken);
        if (!result.Success)
        {
            return new DataRootChangeOutcome(false, result.Message);
        }

        var warning = await ReactivateJavaEnvironmentAsync();
        return new DataRootChangeOutcome(true, result.Message, warning);
    }

    /// <summary>
    /// 默认 MyEnvHome 下有一个 data-root.json 指针文件，它表示“数据在别处”。
    /// 判断目录是否为空时要忽略它，否则永远无法切回默认目录。
    /// </summary>
    private static bool IsDataRootPointer(string path) =>
        AppPaths.PathsEqual(path, AppPaths.DataRootPointerFilePath);

    /// <summary>
    /// 数据整体搬走后，已激活 Java 的安装路径发生了变化，
    /// 需要按新路径重新写入 JAVA_HOME 和用户 PATH，否则新开的终端仍指向旧目录。
    /// </summary>
    private async Task<string?> ReactivateJavaEnvironmentAsync()
    {
        var activePath = _repository.RuntimeState.ActiveJavaPath;
        if (string.IsNullOrWhiteSpace(activePath))
        {
            return null;
        }

        var language = _repository.GetAllInstalledLanguages().FirstOrDefault(item =>
            string.Equals(item.LanguageId, ComponentCatalog.JavaId, StringComparison.OrdinalIgnoreCase)
            && AppPaths.PathsEqual(item.InstallPath, activePath));
        if (language is null)
        {
            return null;
        }

        var result = await _javaEnvironmentService.ActivateAsync(language);
        return result.Success
            ? null
            : $"数据目录已迁移，但 Java 环境需要手动重新激活：{result.Message}";
    }
}
