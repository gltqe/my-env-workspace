using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.ViewModels;

/// <summary>
/// “下载”页面和概览卡片中的一条任务。
/// 直接包装后台的 InstallJob，进度事件到达时调用 UpdateFromJob，
/// 不复制任务状态，避免界面和真实任务不一致。
/// </summary>
public sealed partial class DownloadTaskItem : ObservableObject
{
    public DownloadTaskItem(InstallJob job)
    {
        Job = job;

        // partial property 不能带字段初始值，原来写在字段上的默认值改到这里
        StatusText = string.Empty;
        StatusMessage = string.Empty;
        DetailText = string.Empty;
        ProgressPercent = string.Empty;
        IsProgressIndeterminate = true;

        // 组件图标优先使用官网 favicon，没有图标文件时退回字体图标。
        var icon = ComponentIcon.CreateImageSource(job.Definition.IconSource);
        IconSource = icon;
        IconImageVisibility = icon is null ? Visibility.Collapsed : Visibility.Visible;
        IconGlyphVisibility = icon is null ? Visibility.Visible : Visibility.Collapsed;

        UpdateFromJob();
    }

    /// <summary>
    /// 对应的后台任务。设为 internal，避免 XAML 类型信息生成器把它当成可在 XAML 中
    /// 创建的类型（InstallJob 使用 required init 属性，不能无参构造）。
    /// </summary>
    internal InstallJob Job { get; }

    public string ComponentName => Job.Definition.DisplayName;

    public string Version => Job.VersionNumber;

    public string SourceText => Job.Source.DisplayName;

    public string Glyph => Job.Definition.Glyph;

    public ImageSource? IconSource { get; }

    public Visibility IconImageVisibility { get; }

    public Visibility IconGlyphVisibility { get; }

    [ObservableProperty]
    public partial string StatusText { get; set; }

    [ObservableProperty]
    public partial string StatusMessage { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    public partial string DetailText { get; set; }

    public bool HasDetail => !string.IsNullOrWhiteSpace(DetailText);

    [ObservableProperty]
    public partial string ProgressPercent { get; set; }

    [ObservableProperty]
    public partial double ProgressValue { get; set; }

    [ObservableProperty]
    public partial bool IsProgressIndeterminate { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPauseResume))]
    [NotifyPropertyChangedFor(nameof(PauseResumeText))]
    [NotifyPropertyChangedFor(nameof(CanCancel))]
    [NotifyPropertyChangedFor(nameof(CancelText))]
    [NotifyPropertyChangedFor(nameof(CanRetry))]
    public partial bool IsRunning { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPauseResume))]
    [NotifyPropertyChangedFor(nameof(PauseResumeText))]
    [NotifyPropertyChangedFor(nameof(CanCancel))]
    [NotifyPropertyChangedFor(nameof(CancelText))]
    [NotifyPropertyChangedFor(nameof(CanRetry))]
    public partial bool IsPaused { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanPauseResume))]
    [NotifyPropertyChangedFor(nameof(PauseResumeText))]
    [NotifyPropertyChangedFor(nameof(CanCancel))]
    [NotifyPropertyChangedFor(nameof(CancelText))]
    [NotifyPropertyChangedFor(nameof(CanRetry))]
    public partial bool IsFailed { get; set; }

    /// <summary>运行中和暂停中的任务可以暂停 / 继续。</summary>
    public bool CanPauseResume => IsRunning || IsPaused;

    public string PauseResumeText => IsRunning ? "暂停" : "继续";

    /// <summary>运行中、暂停中和失败的任务都可以取消；失败任务取消即移除记录。</summary>
    public bool CanCancel => IsRunning || IsPaused || IsFailed;

    public string CancelText => IsFailed ? "移除" : "取消";

    /// <summary>失败的任务可以按原来源重新开始。</summary>
    public bool CanRetry => IsFailed;

    /// <summary>根据最新的 InstallJob 刷新所有显示字段。</summary>
    public void UpdateFromJob()
    {
        var info = Job.Progress;

        IsRunning = Job.State == InstallJobState.Running;
        IsPaused = Job.State == InstallJobState.Paused;
        IsFailed = Job.State == InstallJobState.Failed;

        StatusText = BuildStatusText(Job);
        StatusMessage = info.Message;

        var percentage = info.Percentage;
        IsProgressIndeterminate = percentage is null;
        ProgressValue = percentage ?? 0;
        ProgressPercent = percentage is double value ? $"{Math.Round(value)}%" : string.Empty;

        DetailText = BuildDetail(info);
    }

    private static string BuildStatusText(InstallJob job) => job.State switch
    {
        InstallJobState.Running => job.Progress.Phase switch
        {
            InstallPhase.Preparing => "准备中",
            InstallPhase.Downloading => "正在下载",
            InstallPhase.Extracting => "正在解压",
            InstallPhase.Importing => "正在导入",
            InstallPhase.Finalizing => "正在完成",
            _ => "进行中"
        },
        InstallJobState.Paused => "已暂停",
        InstallJobState.Failed => "失败",
        InstallJobState.Completed => "已完成",
        InstallJobState.Canceled => "已取消",
        _ => "未知状态"
    };

    /// <summary>
    /// 下载阶段额外显示已下载大小和实时速度；
    /// 解压、导入等阶段只保留进度消息，避免出现“0 B/s”这种误导信息。
    /// </summary>
    private static string BuildDetail(InstallProgressInfo info)
    {
        if (info.Phase != InstallPhase.Downloading)
        {
            return string.Empty;
        }

        var sizeText = info.ReceivedBytes is long received
            ? info.TotalBytes is long total && total > 0
                ? $"{FormatHelper.FormatBytes(received)} / {FormatHelper.FormatBytes(total)}"
                : FormatHelper.FormatBytes(received)
            : string.Empty;

        if (info.BytesPerSecond <= 0)
        {
            return sizeText;
        }

        var speedText = FormatHelper.FormatSpeed(info.BytesPerSecond);
        return string.IsNullOrEmpty(sizeText) ? speedText : $"{sizeText} · {speedText}";
    }
}
