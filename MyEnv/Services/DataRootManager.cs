using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>
/// 数据根目录切换结果。Warning 表示目录已经切换，但还有需要用户手动处理的事项；
/// ExecutableRelocationScheduled 表示 MyEnv.exe 已安排在应用退出后迁移，
/// TargetExecutablePath 是它将要到达的新位置。
/// </summary>
public sealed record DataRootChangeOutcome(
    bool Success,
    string Message,
    string? Warning = null,
    bool ExecutableRelocationScheduled = false,
    string? TargetExecutablePath = null);

/// <summary>
/// 统一的数据根目录切换流程：设置页和安装页共用。
/// 负责检查正在运行的进程、迁移整棵数据目录，并在迁移后恢复已激活的 Java / Node.js 环境变量。
/// 这样两个入口不会出现“设置页会检查服务、安装页却直接搬目录”的差异。
/// </summary>
public sealed class DataRootManager
{
    private readonly AppRepository _repository;
    private readonly ServiceManager _serviceManager;
    private readonly JavaEnvironmentService _javaEnvironmentService;
    private readonly JavaScriptEnvironmentService _javaScriptEnvironmentService;
    private readonly InstallJobManager _installJobManager;
    private readonly IReadOnlyList<FileServers.IFileServerService> _fileServers;

    public DataRootManager(
        AppRepository repository,
        ServiceManager serviceManager,
        JavaEnvironmentService javaEnvironmentService,
        JavaScriptEnvironmentService javaScriptEnvironmentService,
        InstallJobManager installJobManager,
        IReadOnlyList<FileServers.IFileServerService>? fileServers = null)
    {
        _repository = repository;
        _serviceManager = serviceManager;
        _javaEnvironmentService = javaEnvironmentService;
        _javaScriptEnvironmentService = javaScriptEnvironmentService;
        _installJobManager = installJobManager;
        _fileServers = fileServers ?? [];
    }

    /// <summary>
    /// 无副作用检查迁移数据根目录所需的写入权限：目标存放目录、当前数据根父目录
    /// （移动旧目录需要修改父目录）、程序所在目录（写 data-root.json / 移动 exe），
    /// 以及用户环境变量（迁移后可能需要重新激活 Java / Node.js）。
    /// </summary>
    public AccessCheckResult CheckAccess(string path, bool moveExecutable = false)
    {
        string selected;
        string target;
        string targetExecutable;
        try
        {
            selected = AppPaths.NormalizeDirectory(path);
            target = AppPaths.ResolveDataRootSelection(selected);
            targetExecutable = AppRelocationService.GetTargetExecutablePath(target);
        }
        catch (Exception ex)
        {
            return AccessCheckResult.Failed($"数据根目录无效：{ex.Message}");
        }

        var checks = new List<AccessCheckResult>
        {
            AccessGuard.CheckDirectoryWritable(selected),
            AccessGuard.CheckDirectoryWritable(
                Path.GetDirectoryName(_repository.DataRoot) ?? _repository.DataRoot),
            AccessGuard.CheckDirectoryWritable(AppPaths.AppDirectory),
            AccessGuard.CheckUserEnvironmentWritable()
        };

        if (moveExecutable && !AppPaths.PathsEqual(targetExecutable, AppPaths.ExecutablePath))
        {
            var targetDirectory = Path.GetDirectoryName(targetExecutable);
            if (!string.IsNullOrWhiteSpace(targetDirectory))
            {
                checks.Add(AccessGuard.CheckDirectoryWritable(targetDirectory));
            }
        }

        return AccessGuard.Combine(checks.ToArray());
    }

    /// <summary>
    /// 切换数据根目录。moveExecutable 为 true 时，还会安排 MyEnv.exe 在应用退出后
    /// 移动到新 MyEnvHome 的上级目录，保证“程序和数据在一起”。
    /// exe 无法在运行中被移动，所以这里只登记计划；真正移动由退出后的辅助进程完成。
    /// executableRelocationSource 是触发迁移的任务说明（例如“MySQL 8.4.13”），
    /// 会写入迁移计划，供下载页提示“哪个版本勾选了迁移”。
    /// </summary>
    public async Task<DataRootChangeOutcome> ChangeAsync(
        string path,
        bool moveExecutable = false,
        string? executableRelocationSource = null,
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
                if (Directory.EnumerateFileSystemEntries(target).Any())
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

        // 进程内文件服务器（FTP / WebDAV）的配置、日志和默认根目录都在数据根目录内，运行中同样不能迁移。
        foreach (var server in _fileServers)
        {
            if (server.IsRunning)
            {
                runningServices.Add(server.ProtocolName);
            }
        }

        if (runningServices.Count > 0)
        {
            return new DataRootChangeOutcome(
                false,
                $"以下服务正在运行，请先停止后再修改数据根目录：{string.Join("、", runningServices)}");
        }

        var warnings = new List<string>();

        // exe 迁移有两种“不需要/不能移动”的情况：
        // 1. 当前不是单文件发布版：只移动 exe 会丢失旁边的 dll，必须让用户手动搬整个目录；
        // 2. exe 已经在新数据根目录旁边：没有移动的必要。
        var needsExecutableMove = false;
        string? targetExecutable = null;
        if (moveExecutable)
        {
            if (!AppRelocationService.IsSelfRelocationSupported)
            {
                warnings.Add(
                    "当前不是单文件发布版，只迁移了数据目录。"
                    + "如需让 MyEnv.exe 与数据位于同一目录，请手动移动整个程序目录。");
            }
            else
            {
                var executableCheck = AppRelocationService.ValidateTarget(target);
                if (!executableCheck.Success)
                {
                    // exe 目标位置不可用时直接中止：先搬数据再发现 exe 搬不了，
                    // 会留下“数据在新位置、程序在旧位置”的半完成状态。
                    return new DataRootChangeOutcome(false, executableCheck.Message);
                }

                try
                {
                    targetExecutable = AppRelocationService.GetTargetExecutablePath(target);
                    needsExecutableMove = !AppPaths.PathsEqual(
                        targetExecutable,
                        AppPaths.ExecutablePath);
                }
                catch (Exception ex)
                {
                    return new DataRootChangeOutcome(false, $"无法计算 MyEnv.exe 的新位置：{ex.Message}");
                }
            }
        }

        // 之前可能已经安排过一次 exe 迁移，但用户又改了数据根目录。
        // 旧计划指向的目录已经作废，必须先取消，否则退出后 exe 会被搬到错误的位置。
        var cancelResult = await AppRelocationService.CancelPendingRelocationAsync();
        if (!cancelResult.Success)
        {
            return new DataRootChangeOutcome(false, cancelResult.Message);
        }

        try
        {
            // 权限预检通过后才创建目标存放目录，避免用户拒绝提权时留下空目录。
            Directory.CreateDirectory(selected);
        }
        catch (Exception ex)
        {
            return new DataRootChangeOutcome(
                false,
                $"数据根目录无效或无法创建：{ex.Message}");
        }

        var result = await _repository.ChangeDataRootAsync(target, cancellationToken);
        if (!result.Success)
        {
            return new DataRootChangeOutcome(false, result.Message);
        }

        var relocationScheduled = false;
        if (needsExecutableMove)
        {
            var scheduleResult = await AppRelocationService.ScheduleAsync(
                target,
                executableRelocationSource);
            if (scheduleResult.Success)
            {
                relocationScheduled = true;
            }
            else
            {
                // 数据已经迁移成功，不能因为 exe 调度失败就整体报错。
                // 用 Warning 告诉用户 exe 仍停在原位置。
                warnings.Add(
                    $"数据目录已迁移，但 MyEnv.exe 无法自动迁移：{scheduleResult.Message}");
            }
        }

        var javaWarning = await ReactivateJavaEnvironmentAsync();
        if (!string.IsNullOrWhiteSpace(javaWarning))
        {
            warnings.Add(javaWarning);
        }

        var javaScriptWarning = await ReactivateJavaScriptEnvironmentAsync();
        if (!string.IsNullOrWhiteSpace(javaScriptWarning))
        {
            warnings.Add(javaScriptWarning);
        }

        return new DataRootChangeOutcome(
            true,
            result.Message,
            warnings.Count == 0 ? null : string.Join(Environment.NewLine, warnings),
            relocationScheduled,
            targetExecutable);
    }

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
            ComponentCatalog.IsJavaLanguageId(item.LanguageId)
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

    /// <summary>
    /// 数据整体搬走后，已激活 Node.js 的安装路径发生了变化，
    /// 需要按新路径重新写入用户 PATH，否则新开的终端仍指向旧目录。
    /// </summary>
    private async Task<string?> ReactivateJavaScriptEnvironmentAsync()
    {
        var activePath = _repository.RuntimeState.ActiveJavaScriptPath;
        if (string.IsNullOrWhiteSpace(activePath))
        {
            return null;
        }

        var language = _repository.GetAllInstalledLanguages().FirstOrDefault(item =>
            string.Equals(item.LanguageId, ComponentCatalog.JavaScriptId, StringComparison.OrdinalIgnoreCase)
            && AppPaths.PathsEqual(item.InstallPath, activePath));
        if (language is null)
        {
            return null;
        }

        var result = await _javaScriptEnvironmentService.ActivateAsync(language);
        return result.Success
            ? null
            : $"数据目录已迁移，但 Node.js 环境需要手动重新激活：{result.Message}";
    }
}
