using Microsoft.UI.Xaml.Controls;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>
/// 安装任务的后台调度器。
/// 任务的生命周期由它持有，页面只负责“订阅并显示”，因此离开安装页不会取消安装；
/// 下载完成后解压、写入安装记录也会继续执行，不需要用户停留在 Java / Nginx 页面。
/// 允许同一组件或不同组件的多个版本同时安装，每个任务独立暂停、继续和取消。
/// </summary>
public sealed class InstallJobManager
{
    private readonly AppRepository _repository;
    private readonly ServiceManager _serviceManager;
    private readonly LanguageManager _languageManager;

    // 只由 UI 线程访问：任务都从界面按钮启动，状态变更也在 UI 线程回调。
    private readonly Dictionary<string, InstallJob> _jobs = new(StringComparer.OrdinalIgnoreCase);

    public InstallJobManager(
        AppRepository repository,
        ServiceManager serviceManager,
        LanguageManager languageManager)
    {
        _repository = repository;
        _serviceManager = serviceManager;
        _languageManager = languageManager;
    }

    /// <summary>某一版本的最新进度或阶段发生变化。</summary>
    public event EventHandler<InstallJob>? JobProgressChanged;

    /// <summary>任务进入运行、暂停、完成、失败或取消状态。</summary>
    public event EventHandler<InstallJob>? JobStateChanged;

    public InstallJob? Find(string componentId, string version) =>
        _jobs.TryGetValue(BuildKey(componentId, version), out var job) ? job : null;

    /// <summary>
    /// 是否有正在运行或已暂停的安装任务。
    /// 数据根目录迁移会移动安装目录，必须等这些任务结束后再执行。
    /// </summary>
    public bool HasActiveJobs =>
        _jobs.Values.Any(job =>
            job.State is InstallJobState.Running or InstallJobState.Paused);

    public IReadOnlyList<InstallJob> GetJobs(string componentId) =>
        _jobs.Values
            .Where(job => string.Equals(job.ComponentId, componentId, StringComparison.OrdinalIgnoreCase))
            .ToList();

    /// <summary>
    /// 返回当前保留的全部任务（运行中、已暂停、失败），按开始时间排序。
    /// 已完成 / 已取消的任务会被移除，因此这里不包含历史记录。
    /// </summary>
    public IReadOnlyList<InstallJob> GetAllJobs() =>
        _jobs.Values
            .OrderBy(job => job.StartedAt)
            .ToList();

    /// <summary>
    /// 开始一个新任务；如果同一版本已暂停，则直接用原来源继续。
    /// 已完成的版本会被调用方的“是否已安装”检查拦住，不会走到这里。
    /// restartAfterCompletion 用于“安装完成后需要自动退出并重启”的场景，
    /// 例如 MySQL 中文路径迁移时同步迁移了 MyEnv.exe。
    /// </summary>
    public InstallJob Start(
        ComponentDefinition definition,
        SupportedVersion version,
        InstallSourceSelection source,
        ComponentInstallOptions? installOptions = null,
        bool restartAfterCompletion = false)
    {
        var key = BuildKey(definition.Id, version.Version);
        if (_jobs.TryGetValue(key, out var existing))
        {
            if (existing.State == InstallJobState.Running)
            {
                return existing;
            }

            if (existing.State == InstallJobState.Paused)
            {
                Resume(existing);
                return existing;
            }

            // 失败 / 已取消的任务被新一次安装替换。
            _jobs.Remove(key);
        }

        var job = new InstallJob
        {
            Definition = definition,
            Version = version,
            Source = source,
            InstallOptions = installOptions,
            RestartAfterCompletion = restartAfterCompletion
        };

        _jobs[key] = job;
        Run(job);
        return job;
    }

    /// <summary>请求暂停。当前网络请求会中断，但已下载的 .part 文件保留，继续时会续传。</summary>
    public void Pause(InstallJob job)
    {
        if (job.State != InstallJobState.Running || job.PauseRequested)
        {
            return;
        }

        job.PauseRequested = true;
        job.Cancellation?.Cancel();
    }

    /// <summary>从暂停状态继续。始终使用任务创建时记录的来源，避免切换来源后续传错文件。</summary>
    public void Resume(InstallJob job)
    {
        if (job.State != InstallJobState.Paused)
        {
            return;
        }

        job.PauseRequested = false;
        job.CancelRequested = false;
        Run(job);
    }

    /// <summary>
    /// 取消下载任务，并删除该任务对应下载源的缓存（安装包、.part 断点和进度文件）。
    /// 运行中的任务先中断网络请求，等下载流释放后再删除；
    /// 暂停 / 失败的任务没有文件占用，立即删除并移除记录。
    /// 只想关闭进度区域、保留缓存时请使用 <see cref="Dismiss"/>。
    /// </summary>
    public void Cancel(InstallJob job)
    {
        if (job.State == InstallJobState.Running)
        {
            job.CancelRequested = true;
            job.Cancellation?.Cancel();
            return;
        }

        if (job.State is InstallJobState.Paused or InstallJobState.Failed)
        {
            _jobs.Remove(BuildKey(job.ComponentId, job.VersionNumber));
            job.State = InstallJobState.Canceled;
            job.Progress = new InstallProgressInfo(InstallPhase.Paused, "已取消。");
            DeleteCachedDownload(job);
            RaiseState(job);
        }
    }

    /// <summary>关闭失败 / 暂停任务的进度区域，只移除任务记录，保留下载缓存。</summary>
    public void Dismiss(InstallJob job) =>
        _jobs.Remove(BuildKey(job.ComponentId, job.VersionNumber));

    private async void Run(InstallJob job)
    {
        var generation = ++job.Generation;
        job.State = InstallJobState.Running;
        job.Cancellation = new CancellationTokenSource();
        var token = job.Cancellation.Token;

        // 从暂停继续时，上一次的进度阶段仍是“已暂停”；先换成准备状态，
        // 避免界面在第一批下载回调到达前短暂显示“继续下载”按钮。
        if (job.Progress.Phase is InstallPhase.Paused or InstallPhase.Failed or InstallPhase.Completed)
        {
            job.Progress = new InstallProgressInfo(
                InstallPhase.Preparing,
                job.Source.Kind == InstallSourceKind.Local ? "正在准备导入…" : "正在准备下载…");
        }

        // 页面可能在任务开始后才订阅；先广播一次让进度区域立即出现。
        RaiseState(job);

        var progress = new Progress<InstallProgressInfo>(info =>
        {
            // 暂停 / 取消后，上一轮仍可能有少量回调排队；只接受当前这一轮的数据。
            if (job.Generation != generation || job.State != InstallJobState.Running)
            {
                return;
            }

            job.Progress = info;
            RaiseProgress(job);
        });

        try
        {
            var result = job.Definition.Kind == ComponentKind.Service
                ? await _serviceManager.InstallAsync(
                    job.Definition, job.Version, job.Source, job.InstallOptions, progress, token)
                : await _languageManager.InstallAsync(
                    job.Definition, job.Version, job.Source, progress, token);

            if (job.CancelRequested)
            {
                // 取消请求与安装收尾同时到达时，安装器可能已经正常返回、不会再抛取消异常。
                // 失败结果按取消收尾；成功结果说明取消来得太晚，仍按成功处理，避免任务卡在“运行中”。
                if (!result.Success)
                {
                    job.Progress = new InstallProgressInfo(InstallPhase.Paused, "已取消。");
                    job.State = InstallJobState.Canceled;
                    _jobs.Remove(BuildKey(job.ComponentId, job.VersionNumber));
                    DeleteCachedDownload(job);
                    return;
                }
            }

            if (result.Success)
            {
                job.Progress = new InstallProgressInfo(InstallPhase.Completed, result.Message);
                job.State = InstallJobState.Completed;

                // 完成的任务不需要再恢复界面；页面通过本次事件展示“安装完成”。
                _jobs.Remove(BuildKey(job.ComponentId, job.VersionNumber));
                ShowToast(result.Message, InfoBarSeverity.Success);
            }
            else
            {
                job.Progress = new InstallProgressInfo(InstallPhase.Failed, result.Message);
                job.State = InstallJobState.Failed;
                ShowToast(result.Message, InfoBarSeverity.Error);
            }
        }
        catch (OperationCanceledException) when (job.PauseRequested)
        {
            job.Progress = new InstallProgressInfo(
                InstallPhase.Paused,
                "已暂停，下次安装会继续下载。");
            job.State = InstallJobState.Paused;
        }
        catch (OperationCanceledException)
        {
            // 用户点了“取消”：下载流已经退出，这时才能安全删除 .part / 安装包。
            job.Progress = new InstallProgressInfo(InstallPhase.Paused, "已取消。");
            job.State = InstallJobState.Canceled;
            _jobs.Remove(BuildKey(job.ComponentId, job.VersionNumber));
            DeleteCachedDownload(job);
        }
        catch (Exception ex)
        {
            AppLog.Error($"安装 {job.Definition.DisplayName} {job.VersionNumber} 失败", ex);
            job.Progress = new InstallProgressInfo(InstallPhase.Failed, $"安装失败：{ex.Message}");
            job.State = InstallJobState.Failed;
            ShowToast(job.Progress.Message, InfoBarSeverity.Error);
        }
        finally
        {
            job.Cancellation?.Dispose();
            job.Cancellation = null;
            job.PauseRequested = false;
            job.CancelRequested = false;
            RaiseState(job);
        }
    }

    /// <summary>
    /// 通知订阅者任务状态变化。
    /// Run 是 async void，订阅者异常若直接抛出会终止进程，
    /// 这里兜底捕获，只掉一次通知，不影响安装任务本身。
    /// </summary>
    private void RaiseState(InstallJob job)
    {
        try
        {
            JobStateChanged?.Invoke(this, job);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"派发安装状态通知失败：{ex.Message}");
        }
    }

    private void RaiseProgress(InstallJob job)
    {
        try
        {
            JobProgressChanged?.Invoke(this, job);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"派发安装进度通知失败：{ex.Message}");
        }
    }

    /// <summary>任务可能在后台线程结束；Toast 控件只能在 UI 线程操作。</summary>
    private static void ShowToast(string message, InfoBarSeverity severity)
    {
        var shell = App.Shell;
        if (shell is null)
        {
            return;
        }

        shell.DispatcherQueue.TryEnqueue(() => App.ShowToast(message, severity));
    }

    /// <summary>
    /// 删除一次下载安装对应的缓存文件。
    /// 本地导入没有下载缓存，直接跳过；删除失败只记警告，不能影响取消操作本身。
    /// </summary>
    private void DeleteCachedDownload(InstallJob job)
    {
        if (job.Source.Kind != InstallSourceKind.Download)
        {
            return;
        }

        try
        {
            var archivePath = DownloadCache.GetArchivePath(
                _repository.CacheDirectory,
                job.Definition,
                job.Version,
                job.Source.Location);

            ArchiveInstaller.DeleteCachedArchive(archivePath);
            AppLog.Info($"已清理取消下载的缓存：{archivePath}");
        }
        catch (Exception ex)
        {
            AppLog.Warn($"清理取消下载的缓存失败：{ex.Message}");
        }
    }

    private static string BuildKey(string componentId, string version) =>
        $"{componentId}\u001F{version}";
}
