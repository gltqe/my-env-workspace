using CommunityToolkit.Mvvm.ComponentModel;
using MyEnv.Models;

namespace MyEnv.ViewModels;

/// <summary>
/// 安装页版本列表中的一项。
/// 除了“是否已安装”，还保存这一行的安装进度，让进度条直接显示在对应版本下方。
/// </summary>
public sealed partial class InstallVersionItem : ObservableObject
{
    public InstallVersionItem(SupportedVersion version)
    {
        Version = version;
    }

    /// <summary>版本合集里的定义，用于展示版本号和“推荐”标记。</summary>
    public SupportedVersion Version { get; }

    public string VersionNumber => Version.Version;

    public bool IsRecommended => Version.IsRecommended;

    /// <summary>当前下载源中这个版本的下载信息；该来源没有这个版本时为 null。</summary>
    public SupportedVersion? Download { get; private set; }

    public bool IsAvailableInSource => Download is not null;

    public string ButtonText => IsInstalled
        ? "已安装"
        : IsPaused
            ? "已暂停"
            : IsBusy
                ? "安装中"
                : !IsAvailableInSource
                    ? "该源暂无"
                    : "安装";

    public bool CanInstall => !IsInstalled && !IsBusy && !IsPaused && IsAvailableInSource;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText))]
    [NotifyPropertyChangedFor(nameof(CanInstall))]
    private bool _isInstalled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText))]
    [NotifyPropertyChangedFor(nameof(CanInstall))]
    private bool _isBusy;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ButtonText))]
    [NotifyPropertyChangedFor(nameof(CanInstall))]
    private bool _isPaused;

    /// <summary>切换下载源后更新这一行对应的下载信息。</summary>
    public void SetDownload(SupportedVersion? download)
    {
        if (ReferenceEquals(Download, download))
        {
            return;
        }

        Download = download;
        OnPropertyChanged(nameof(IsAvailableInSource));
        OnPropertyChanged(nameof(ButtonText));
        OnPropertyChanged(nameof(CanInstall));
    }

    // ------------------------------------------------------------ 安装进度
    // 这些属性只在“这一行正在安装或刚安装完”时有意义，显示状态由 ShowProgress 控制。

    [ObservableProperty]
    private bool _showProgress;

    [ObservableProperty]
    private string _progressTitle = string.Empty;

    [ObservableProperty]
    private string _progressMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProgressDetail))]
    private string _progressDetail = string.Empty;

    public bool HasProgressDetail => !string.IsNullOrWhiteSpace(ProgressDetail);

    [ObservableProperty]
    private string _progressPercent = string.Empty;

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private bool _isProgressIndeterminate = true;

    [ObservableProperty]
    private bool _isProgressRingActive;

    [ObservableProperty]
    private bool _showPauseResume;

    [ObservableProperty]
    private string _pauseResumeText = "暂停";

    [ObservableProperty]
    private bool _canPauseResume = true;

    [ObservableProperty]
    private string _cancelButtonText = "取消";

    [ObservableProperty]
    private bool _canCancel = true;

    /// <summary>开始一次新的安装：清空上一轮进度并显示“正在安装”。</summary>
    public void BeginProgress(string title)
    {
        ShowProgress = true;
        ProgressTitle = title;
        ProgressMessage = "正在准备…";
        ProgressDetail = string.Empty;
        ProgressPercent = string.Empty;
        ProgressValue = 0;
        IsProgressIndeterminate = true;
        IsProgressRingActive = true;
        ShowPauseResume = false;
        PauseResumeText = "暂停";
        CanPauseResume = true;
        CancelButtonText = "取消";
        CanCancel = true;
        IsPaused = false;
    }

    /// <summary>关闭这一行的进度区域，回到普通的版本行。</summary>
    public void HideProgress()
    {
        ShowProgress = false;
        IsPaused = false;
    }
}
