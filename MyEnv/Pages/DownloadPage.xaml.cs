using System.Collections.ObjectModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MyEnv.Core;
using MyEnv.Models;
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

    private void PauseResumeButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DownloadTaskItem item })
        {
            return;
        }

        if (item.Job.State == InstallJobState.Running)
        {
            _host.InstallJobManager.Pause(item.Job);
        }
        else
        {
            _host.InstallJobManager.Resume(item.Job);
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DownloadTaskItem item })
        {
            return;
        }

        // 失败任务没有可取消的下载，“取消”即移除这条记录。
        if (item.Job.State == InstallJobState.Failed)
        {
            _host.InstallJobManager.Dismiss(item.Job);
            ReloadTasks();
            return;
        }

        _host.InstallJobManager.Cancel(item.Job);
    }

    private void RetryButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: DownloadTaskItem item })
        {
            return;
        }

        // 失败任务保留原组件、版本和来源，重新开始下载；已下载的 .part 文件仍可续传。
        _host.InstallJobManager.Start(
            item.Job.Definition,
            item.Job.Version,
            item.Job.Source,
            item.Job.InstallOptions);
        ReloadTasks();
    }
}
