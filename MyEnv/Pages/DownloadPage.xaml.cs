using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services;
using MyEnv.ViewModels;

namespace MyEnv.Pages;

/// <summary>
/// 下载中心：集中查看所有后台安装任务。
/// 任务由 InstallJobManager 长期持有，本页只负责订阅并转发暂停 / 继续 / 取消 / 重试操作，
/// 因此离开本页不会影响下载。
/// </summary>
public sealed partial class DownloadPage : Page
{
    private readonly AppHost _host;

    public ObservableCollection<DownloadTaskItem> Tasks { get; } = [];

    public DownloadPage()
    {
        InitializeComponent();

        _host = AppHost.Current
            ?? throw new InvalidOperationException("应用尚未完成初始化。");
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        // 只在页面显示期间订阅，离开后不再接收进度事件。
        _host.InstallJobManager.JobStateChanged += OnJobStateChanged;
        _host.InstallJobManager.JobProgressChanged += OnJobProgressChanged;
        ReloadTasks();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);

        _host.InstallJobManager.JobStateChanged -= OnJobStateChanged;
        _host.InstallJobManager.JobProgressChanged -= OnJobProgressChanged;
    }

    /// <summary>重新读取任务列表。任务数量少，整体重建最简单，也不会出现残留项。</summary>
    private void ReloadTasks()
    {
        Tasks.Clear();
        foreach (var job in _host.InstallJobManager.GetAllJobs())
        {
            Tasks.Add(new DownloadTaskItem(job));
        }

        var isEmpty = Tasks.Count == 0;
        EmptyStatePanel.Visibility = isEmpty ? Visibility.Visible : Visibility.Collapsed;
        TaskList.Visibility = isEmpty ? Visibility.Collapsed : Visibility.Visible;

        UpdateRelocationNotice();
    }

    /// <summary>
    /// 更新页面顶部的“MyEnv.exe 迁移等待中”提示。
    ///
    /// 勾选“将 MyEnv.exe 同步迁移到此文件夹下”后，数据目录会立刻迁移，
    /// 但 exe 不能在下载 / 安装期间移动，只能等任务完成、应用退出后再由辅助进程搬走。
    /// 这里用常驻提示（而不是一闪而过的 Toast）告诉用户：
    /// 1. 是哪个组件版本勾选了迁移；
    /// 2. exe 还没迁移，需要等什么。
    /// </summary>
    private void UpdateRelocationNotice()
    {
        // 正常情况下最多只有一个：有活动任务时，DataRootManager 会拒绝新的目录迁移。
        var flaggedJob = _host.InstallJobManager.GetAllJobs()
            .FirstOrDefault(job => job.RestartAfterCompletion
                && job.State is InstallJobState.Running or InstallJobState.Paused);

        // 失败的任务会保留在列表里，可以据此给出比“已完成”更准确的说明。
        var failedFlaggedJob = flaggedJob is null
            ? _host.InstallJobManager.GetAllJobs()
                .FirstOrDefault(job => job.RestartAfterCompletion
                    && job.State == InstallJobState.Failed)
            : null;

        var pendingSource = AppRelocationService.GetPendingRelocationSource();

        // 没有待执行的 exe 迁移计划时不显示。
        // 如果计划来自设置页（没有安装来源）且当前没有安装任务，也不在下载页显示：
        // 本页只解释“下载 / 安装任务为什么要等”。
        if (!AppRelocationService.HasPendingRelocation ||
            (flaggedJob is null && string.IsNullOrWhiteSpace(pendingSource)))
        {
            RelocationNoticeBar.IsOpen = false;
            return;
        }

        var source = flaggedJob is not null
            ? $"{flaggedJob.Definition.DisplayName} {flaggedJob.VersionNumber}"
            : failedFlaggedJob is not null
                ? $"{failedFlaggedJob.Definition.DisplayName} {failedFlaggedJob.VersionNumber}"
                : pendingSource!;

        if (flaggedJob is not null)
        {
            // 下载 / 安装还在进行：明确说明数据已迁移、exe 尚未迁移，以及还要等什么。
            RelocationNoticeBar.Title = "MyEnv.exe 迁移等待中";
            RelocationNoticeBar.Message =
                $"{source} 已勾选“将 MyEnv.exe 同步迁移到此文件夹下”。"
                + "数据目录已经迁移，但 MyEnv.exe 不能在下载 / 安装期间移动，"
                + "需要等该任务完成后自动重启并迁移。"
                + (flaggedJob.State == InstallJobState.Paused
                    ? "该任务当前已暂停，继续并完成后才会迁移。"
                    : "请保持应用运行。");
        }
        else if (failedFlaggedJob is not null)
        {
            // 触发迁移的任务失败了：不会自动重启，计划保留到用户退出应用。
            RelocationNoticeBar.Title = "MyEnv.exe 迁移待完成";
            RelocationNoticeBar.Message =
                $"{source} 的安装未完成，MyEnv.exe 迁移将在退出应用后执行。"
                + "可以重新下载该版本；如果重试成功且没有其他失败任务，"
                + "应用会在任务结束后自动重启并完成迁移。";
        }
        else
        {
            var activeCount = _host.InstallJobManager.GetAllJobs()
                .Count(job => job.State is InstallJobState.Running or InstallJobState.Paused);

            if (activeCount > 0)
            {
                // 触发迁移的任务已结束（完成或取消），但还有其他任务在跑。
                // 这里不判断它是否成功：当前逻辑要求所有任务都成功结束才自动重启。
                RelocationNoticeBar.Title = "MyEnv.exe 迁移等待中";
                RelocationNoticeBar.Message =
                    $"{source} 的 MyEnv.exe 迁移已排队。"
                    + $"还有 {activeCount} 个下载任务正在进行；"
                    + "只有所有任务都成功结束，应用才会自动重启并完成迁移，"
                    + "否则将在退出应用后执行。";
            }
            else
            {
                // 没有其他任务：可能马上自动重启，也可能不会再重启（失败 / 取消 / 稍后）。
                RelocationNoticeBar.Title = "MyEnv.exe 迁移待完成";
                RelocationNoticeBar.Message =
                    $"{source} 的 MyEnv.exe 迁移已排队，将在应用自动重启或退出后完成。";
            }
        }

        RelocationNoticeBar.IsOpen = true;
    }

    private void OnJobProgressChanged(object? sender, InstallJob job)
    {
        var item = Tasks.FirstOrDefault(candidate => ReferenceEquals(candidate.Job, job));
        if (item is null)
        {
            // 任务可能是在其他页面启动的，第一次收到进度时补充到列表。
            ReloadTasks();
            return;
        }

        item.UpdateFromJob();
    }

    private void OnJobStateChanged(object? sender, InstallJob job)
    {
        // 完成 / 取消的任务会被移出管理器，状态变化也可能新增任务，统一重载最稳妥。
        ReloadTasks();
    }

    private async void PauseResumeButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DownloadTaskItem item })
        {
            return;
        }

        if (item.Job.State == InstallJobState.Running)
        {
            _host.InstallJobManager.Pause(item.Job);
            return;
        }

        if (item.Job.State != InstallJobState.Paused)
        {
            ReloadTasks();
            return;
        }

        // 继续任务会重新写安装目录和缓存，先确认权限。
        if (await ElevationService.EnsureInstallAccessAsync(
                item.Job.Definition,
                item.Job.Package.ToSupportedVersion(),
                item.Job.InstallOptions,
                _host.Repository,
                "继续安装失败",
                XamlRoot) != AccessDecision.Proceed)
        {
            return;
        }

        if (item.Job.State != InstallJobState.Paused)
        {
            ReloadTasks();
            return;
        }

        _host.InstallJobManager.Resume(item.Job);
        ReloadTasks();
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DownloadTaskItem item })
        {
            return;
        }

        // 失败任务没有可继续的下载，“移除”只删除任务记录，保留下载缓存供重新下载续传。
        if (item.Job.State == InstallJobState.Failed)
        {
            _host.InstallJobManager.Dismiss(item.Job);
            ReloadTasks();
            return;
        }

        _host.InstallJobManager.Cancel(item.Job);
    }

    private async void RetryButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DownloadTaskItem item })
        {
            return;
        }

        if (item.Job.State != InstallJobState.Failed)
        {
            ReloadTasks();
            return;
        }

        if (await ElevationService.EnsureInstallAccessAsync(
                item.Job.Definition,
                item.Job.Package.ToSupportedVersion(),
                item.Job.InstallOptions,
                _host.Repository,
                "重新安装失败",
                XamlRoot) != AccessDecision.Proceed)
        {
            return;
        }

        if (item.Job.State != InstallJobState.Failed)
        {
            ReloadTasks();
            return;
        }

        // 失败任务保留原组件、版本和来源，重新开始下载；已下载的 .part 文件仍可续传。
        // 也要保留“完成后迁移 exe”的标记，否则续传成功后不会自动重启完成迁移。
        _host.InstallJobManager.Start(
            item.Job.Definition,
            item.Job.Version,
            item.Job.Package,
            item.Job.InstallOptions,
            item.Job.RestartAfterCompletion);
        ReloadTasks();
    }
}
