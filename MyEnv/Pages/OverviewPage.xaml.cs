using System.Collections.ObjectModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.ViewModels;

namespace MyEnv.Pages;

/// <summary>
/// 概览页：展示服务与语言环境的整体状态，以及当前正在运行的服务实例。
/// 页面停留期间每 5 秒自动刷新一次，离开页面后停止，避免后台无意义消耗。
/// </summary>
public sealed partial class OverviewPage : Page, IRefreshablePage
{
    private readonly AppHost _host;
    private readonly DispatcherQueueTimer _refreshTimer;
    private bool _isRefreshing;

    public ObservableCollection<ServiceVersionItem> RunningServices { get; } = [];

    /// <summary>概览页“正在下载”卡片中显示的任务，最多展示固定数量。</summary>
    public ObservableCollection<DownloadTaskItem> DownloadTasks { get; } = [];

    public OverviewPage()
    {
        InitializeComponent();

        _host = AppHost.Current
            ?? throw new InvalidOperationException("应用尚未完成初始化。");

        _refreshTimer = DispatcherQueue.CreateTimer();
        _refreshTimer.Interval = TimeSpan.FromMilliseconds(AppConstants.OverviewRefreshIntervalMilliseconds);
        _refreshTimer.Tick += async (_, _) => await RefreshAsync();
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        // 下载进度变化频繁，用事件即时更新概览卡片，不等待 5 秒轮询。
        _host.InstallJobManager.JobStateChanged += OnDownloadStateChanged;
        _host.InstallJobManager.JobProgressChanged += OnDownloadProgressChanged;

        RefreshDownloadTasks();
        await RefreshAsync();
        _refreshTimer.Start();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);

        _host.InstallJobManager.JobStateChanged -= OnDownloadStateChanged;
        _host.InstallJobManager.JobProgressChanged -= OnDownloadProgressChanged;
        _refreshTimer.Stop();
    }

    private async Task RefreshAsync()
    {
        if (_isRefreshing)
        {
            return;
        }

        _isRefreshing = true;
        try
        {
            var services = _host.Repository.GetAllInstalledServices();
            var states = await Task.WhenAll(services.Select(async service => (
                Service: service,
                IsRunning: await _host.ServiceManager.IsRunningAsync(service))));

            var running = states
                .Where(state => state.IsRunning)
                .Select(state => state.Service)
                .ToList();

            RunningServiceCountText.Text = running.Count.ToString();
            InstalledServiceCountText.Text = services.Count.ToString();
            InstalledLanguageCountText.Text = _host.Repository.GetAllInstalledLanguages().Count.ToString();

            var activeJavaVersion = _host.Repository.RuntimeState.ActiveJavaVersion;
            ActiveJavaText.Text = string.IsNullOrWhiteSpace(activeJavaVersion) ? "未设置" : activeJavaVersion;
            ActiveJavaHintText.Text = string.IsNullOrWhiteSpace(activeJavaVersion)
                ? "可在语言环境页切换"
                : "当前 JAVA_HOME 版本";

            UpdateRunningList(running);
        }
        catch (Exception ex)
        {
            AppLog.Error("刷新概览页失败", ex);
            App.ShowToast($"刷新概览失败：{ex.Message}", InfoBarSeverity.Error);
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    /// <summary>
    /// 只显示进行中和已暂停的任务；失败任务在“下载”页面单独处理。
    /// 任务集合没变时只刷新进度，避免每次进度回调都重建卡片导致闪烁。
    /// </summary>
    private void RefreshDownloadTasks()
    {
        var activeJobs = _host.InstallJobManager.GetAllJobs()
            .Where(job => job.State is InstallJobState.Running or InstallJobState.Paused)
            .Take(AppConstants.OverviewDownloadItemLimit)
            .ToList();

        if (!DownloadTasks.Select(item => item.Job).SequenceEqual(activeJobs))
        {
            DownloadTasks.Clear();
            foreach (var job in activeJobs)
            {
                DownloadTasks.Add(new DownloadTaskItem(job));
            }
        }
        else
        {
            foreach (var item in DownloadTasks)
            {
                item.UpdateFromJob();
            }
        }

        DownloadSection.Visibility = DownloadTasks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnDownloadProgressChanged(object? sender, InstallJob job)
    {
        var item = DownloadTasks.FirstOrDefault(candidate => ReferenceEquals(candidate.Job, job));
        if (item is null)
        {
            // 任务可能是在其他页面刚启动的，第一次收到进度时补进卡片。
            RefreshDownloadTasks();
            return;
        }

        item.UpdateFromJob();
    }

    private void OnDownloadStateChanged(object? sender, InstallJob job) => RefreshDownloadTasks();

    private void ViewDownloads_Click(object sender, RoutedEventArgs e)
    {
        App.Shell?.NavigateToDownloads();
    }

    private void UpdateRunningList(IReadOnlyList<InstalledService> running)
    {
        var currentIds = RunningServices.Select(item => item.Model.Id).ToList();
        var newIds = running.Select(item => item.Id).ToList();

        if (!currentIds.SequenceEqual(newIds))
        {
            RunningServices.Clear();
            foreach (var service in running)
            {
                RunningServices.Add(new ServiceVersionItem(service) { IsRunning = true });
            }
        }
        else
        {
            // 服务列表没变，只刷新状态和端口，避免界面闪烁。
            foreach (var item in RunningServices)
            {
                item.IsRunning = true;
                item.NotifyPortChanged();
            }
        }

        var hasRunning = RunningServices.Count > 0;
        RunningServicesList.Visibility = hasRunning ? Visibility.Visible : Visibility.Collapsed;
        EmptyStateCard.Visibility = hasRunning ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshAsync();
    }

    /// <summary>后台安装 / 卸载完成后由主窗口调用，立即刷新概览上的计数和运行列表。</summary>
    public Task RefreshFromExternalChangeAsync() => RefreshAsync();

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: InstalledService service })
        {
            FileSystemHelper.OpenInExplorer(service.InstallPath);
        }
    }

    private async void StopService_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: InstalledService service } button)
        {
            return;
        }

        button.IsEnabled = false;
        try
        {
            var result = await _host.ServiceManager.StopAsync(service);
            if (!result.Success)
            {
                App.ShowToast($"停止服务失败：{result.Message}", InfoBarSeverity.Error);
            }
        }
        finally
        {
            button.IsEnabled = true;
            await RefreshAsync();
        }
    }

    private void GoToServices_Click(object sender, RoutedEventArgs e)
    {
        var settings = _host.Repository.Settings;
        var firstEnabled = settings.ServiceOrder
            .FirstOrDefault(id => settings.EnabledServiceIds.Contains(id, StringComparer.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(firstEnabled))
        {
            App.Shell?.NavigateToComponent(firstEnabled);
        }
        else
        {
            App.Shell?.NavigateToSettings();
        }
    }
}
