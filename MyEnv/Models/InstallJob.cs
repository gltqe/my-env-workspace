namespace MyEnv.Models;

/// <summary>后台安装任务的状态。</summary>
public enum InstallJobState
{
    Running,
    Paused,
    Completed,
    Failed,
    Canceled
}

/// <summary>
/// 一次安装任务。任务由 InstallJobManager 长期持有，不依赖安装页是否打开，
/// 因此切换页面、返回主菜单都不会中断下载或安装。
/// </summary>
public sealed class InstallJob
{
    public required ComponentDefinition Definition { get; init; }

    public required SupportedVersion Version { get; init; }

    /// <summary>任务开始时冻结的下载包信息，暂停、继续或重试都沿用同一地址。</summary>
    public required InstallPackage Package { get; init; }

    /// <summary>组件专用安装选项；没有专用选项的组件为 null。</summary>
    public ComponentInstallOptions? InstallOptions { get; init; }

    /// <summary>
    /// 安装成功后是否自动退出并重启应用。用于数据根目录迁移时同步迁移 MyEnv.exe：
    /// 安装任务结束后才能安全退出，由隐藏的辅助进程移动 exe 并重新启动。
    /// </summary>
    public bool RestartAfterCompletion { get; init; }

    public string ComponentId => Definition.Id;

    public string VersionNumber => Version.Version;

    public DateTimeOffset StartedAt { get; init; } = DateTimeOffset.Now;

    public InstallJobState State { get; internal set; } = InstallJobState.Running;

    /// <summary>最近一次进度。页面重新打开时用它直接恢复进度条。</summary>
    public InstallProgressInfo Progress { get; internal set; } =
        new(InstallPhase.Preparing, "正在准备…");

    internal CancellationTokenSource? Cancellation { get; set; }

    internal bool PauseRequested { get; set; }

    internal bool CancelRequested { get; set; }

    /// <summary>每次开始 / 继续都递增，用来忽略上一轮已经过期的进度回调。</summary>
    internal int Generation { get; set; }
}
