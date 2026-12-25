using System.Collections.ObjectModel;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MyEnv.Core;
using MyEnv.Dialogs;
using MyEnv.Models;
using MyEnv.Services;
using MyEnv.ViewModels;

namespace MyEnv.Pages;

/// <summary>
/// 概览页：展示服务与语言环境的整体状态、快捷启动、资源占用（运行中服务 CPU / 内存
/// 与 MyEnvHome 磁盘占用）以及当前正在运行的服务实例。
/// 页面停留期间每 5 秒自动刷新一次，离开页面后停止，避免后台无意义消耗。
/// </summary>
public sealed partial class OverviewPage : Page, IRefreshablePage
{
    private readonly AppHost _host;
    private readonly DispatcherQueueTimer _refreshTimer;
    private readonly ServiceResourceMonitor _resourceMonitor = new();
    private DateTime _lastDiskScanAt = DateTime.MinValue;
    private long? _cachedDiskUsageBytes;
    private bool _isDiskScanning;
    private bool _isRefreshing;
    private bool _isActive;

    public ObservableCollection<ServiceVersionItem> RunningServices { get; } = [];

    /// <summary>概览页“快捷启动”卡片的服务列表。</summary>
    public ObservableCollection<QuickLaunchItem> QuickLaunchItems { get; } = [];

    /// <summary>概览页“正在下载”卡片中显示的任务，最多展示固定数量。</summary>
    public ObservableCollection<DownloadTaskItem> DownloadTasks { get; } = [];

    public OverviewPage()
    {
        InitializeComponent();

        _host = AppHost.Current
            ?? throw new InvalidOperationException("应用尚未完成初始化。");

        DiskUsageHint.Text =
            $"MyEnvHome 数据根目录（{_host.Repository.DataRoot}）占用的磁盘空间，" +
            $"每 {AppConstants.OverviewDiskUsageRefreshIntervalMilliseconds / 1000} 秒自动重新统计。";

        _refreshTimer = DispatcherQueue.CreateTimer();
        _refreshTimer.Interval = TimeSpan.FromMilliseconds(AppConstants.OverviewRefreshIntervalMilliseconds);
        _refreshTimer.Tick += OnRefreshTimerTick;
    }

    protected override async void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        _isActive = true;

        // 下载进度变化频繁，用事件即时更新概览卡片，不等待 5 秒轮询。
        _host.InstallJobManager.JobStateChanged += OnDownloadStateChanged;
        _host.InstallJobManager.JobProgressChanged += OnDownloadProgressChanged;

        RefreshDownloadTasks();
        await RefreshAsync();

        // 刷新期间用户可能已经切走页面；只有页面仍然可见时才启动定时器，
        // 否则会出现“页面已离开、定时器却还在后台轮询”的泄漏。
        if (_isActive)
        {
            _refreshTimer.Start();
        }
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);

        _isActive = false;
        _host.InstallJobManager.JobStateChanged -= OnDownloadStateChanged;
        _host.InstallJobManager.JobProgressChanged -= OnDownloadProgressChanged;
        _refreshTimer.Stop();
        _refreshTimer.Tick -= OnRefreshTimerTick;
    }

    private async void OnRefreshTimerTick(DispatcherQueueTimer sender, object args) =>
        await RefreshAsync();

    private async Task RefreshAsync(bool forceDiskScan = false)
    {
        if (_isRefreshing)
        {
            return;
        }

        _isRefreshing = true;
        try
        {
            var services = _host.Repository.GetAllInstalledServices();

            // 一次采集共享的进程快照再逐个匹配，避免已安装版本多时重复枚举系统进程。
            var runningStates = await _host.ServiceManager.GetRunningStatesAsync(services);
            var running = services
                .Where(service => runningStates.TryGetValue(service.Id, out var isRunning) && isRunning)
                .ToList();

            // CPU / 内存采样涉及进程枚举和系统调用，放到后台线程执行，避免卡住界面。
            var targets = services
                .Select(service => (Service: service, ProcessName: _host.ServiceManager.GetProcessName(service)))
                .ToList();
            var usage = await Task.Run(() => _resourceMonitor.Sample(targets));

            RunningServiceCountText.Text = running.Count.ToString();
            InstalledServiceCountText.Text = services.Count.ToString();
            InstalledLanguageCountText.Text = _host.Repository.GetAllInstalledLanguages().Count.ToString();

            UpdateResourceCards(running, usage);
            UpdateQuickLaunch(services, runningStates, usage);
            UpdateRunningList(running, usage);

            // 磁盘统计比较耗时，按间隔节流并在后台执行，不阻塞上面的状态刷新。
            _ = UpdateDiskUsageAsync(forceDiskScan);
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

    /// <summary>刷新 CPU / 内存占用卡片：统计所有运行中服务实例的合计占用。</summary>
    private void UpdateResourceCards(
        IReadOnlyList<InstalledService> running,
        IReadOnlyDictionary<string, ServiceResourceUsage> usage)
    {
        double totalCpu = 0;
        long totalMemory = 0;
        foreach (var service in running)
        {
            var value = usage.TryGetValue(service.Id, out var found) ? found : ServiceResourceUsage.Zero;
            totalCpu += value.CpuPercent;
            totalMemory += value.MemoryBytes;
        }

        totalCpu = Math.Clamp(totalCpu, 0, 100);
        CpuUsageText.Text = $"{totalCpu:0.0}%";
        CpuUsageBar.Value = totalCpu;
        MemoryUsageText.Text = FormatHelper.FormatBytes(totalMemory);
    }

    /// <summary>异步统计并显示 MyEnvHome 数据根目录占用的磁盘空间。</summary>
    private async Task UpdateDiskUsageAsync(bool force)
    {
        if (_isDiskScanning)
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (!force &&
            _cachedDiskUsageBytes.HasValue &&
            now - _lastDiskScanAt <
            TimeSpan.FromMilliseconds(AppConstants.OverviewDiskUsageRefreshIntervalMilliseconds))
        {
            DiskUsageText.Text = FormatHelper.FormatBytes(_cachedDiskUsageBytes.Value);
            return;
        }

        _isDiskScanning = true;
        try
        {
            if (!_cachedDiskUsageBytes.HasValue)
            {
                DiskUsageText.Text = "统计中…";
            }

            var bytes = await FileSystemHelper.CalculateDirectorySizeAsync(_host.Repository.DataRoot);
            _cachedDiskUsageBytes = bytes;
            _lastDiskScanAt = DateTime.UtcNow;
            DiskUsageText.Text = FormatHelper.FormatBytes(bytes);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"统计 MyEnvHome 磁盘占用失败：{ex.Message}");
            if (!_cachedDiskUsageBytes.HasValue)
            {
                DiskUsageText.Text = "--";
            }
        }
        finally
        {
            _isDiskScanning = false;
        }
    }

    /// <summary>只显示进行中和已暂停的任务；失败任务在“下载”页面单独处理。</summary>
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

    private static string FormatServiceUsage(
        IReadOnlyDictionary<string, ServiceResourceUsage> usage,
        string serviceId)
    {
        var value = usage.TryGetValue(serviceId, out var found) ? found : ServiceResourceUsage.Zero;
        return $"CPU {value.CpuPercent:0.0}% · 内存 {FormatHelper.FormatBytes(value.MemoryBytes)}";
    }

    private void UpdateRunningList(
        IReadOnlyList<InstalledService> running,
        IReadOnlyDictionary<string, ServiceResourceUsage> usage)
    {
        var currentIds = RunningServices.Select(item => item.Model.Id).ToList();
        var newIds = running.Select(item => item.Id).ToList();

        if (!currentIds.SequenceEqual(newIds))
        {
            RunningServices.Clear();
            foreach (var service in running)
            {
                RunningServices.Add(new ServiceVersionItem(service)
                {
                    IsRunning = true,
                    UsageText = FormatServiceUsage(usage, service.Id)
                });
            }
        }
        else
        {
            // 服务列表没变，只刷新状态、端口和资源占用，避免界面闪烁。
            foreach (var item in RunningServices)
            {
                item.IsRunning = true;
                item.NotifyPortChanged();
                item.UsageText = FormatServiceUsage(usage, item.Model.Id);
            }
        }

        var hasRunning = RunningServices.Count > 0;
        RunningServicesList.Visibility = hasRunning ? Visibility.Visible : Visibility.Collapsed;
        EmptyStateCard.Visibility = hasRunning ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// 刷新快捷启动列表：只显示仍然存在的已安装服务，按设置中的顺序排列；
    /// 列表顺序变化时才重建，否则原地刷新运行状态与资源占用，避免闪烁。
    /// </summary>
    private void UpdateQuickLaunch(
        IReadOnlyList<InstalledService> services,
        IReadOnlyDictionary<string, bool> runningStates,
        IReadOnlyDictionary<string, ServiceResourceUsage> usage)
    {
        var byId = services.ToDictionary(service => service.Id, StringComparer.OrdinalIgnoreCase);
        var targetServices = new List<InstalledService>();
        foreach (var id in _host.Repository.Settings.QuickLaunchServiceIds)
        {
            if (byId.TryGetValue(id, out var service) &&
                targetServices.All(existing => !ReferenceEquals(existing, service)))
            {
                targetServices.Add(service);
            }
        }

        var sameItems = QuickLaunchItems.Count == targetServices.Count &&
                        QuickLaunchItems.Zip(targetServices).All(
                            pair => ReferenceEquals(pair.First.Model, pair.Second));
        if (!sameItems)
        {
            QuickLaunchItems.Clear();
            foreach (var service in targetServices)
            {
                var item = new QuickLaunchItem(service);
                ApplyQuickLaunchState(item, runningStates, usage);
                QuickLaunchItems.Add(item);
            }
        }
        else
        {
            foreach (var item in QuickLaunchItems)
            {
                ApplyQuickLaunchState(item, runningStates, usage);
            }
        }

        var hasItems = QuickLaunchItems.Count > 0;
        QuickLaunchList.Visibility = hasItems ? Visibility.Visible : Visibility.Collapsed;
        QuickLaunchEmptyCard.Visibility = hasItems ? Visibility.Collapsed : Visibility.Visible;
    }

    private static void ApplyQuickLaunchState(
        QuickLaunchItem item,
        IReadOnlyDictionary<string, bool> runningStates,
        IReadOnlyDictionary<string, ServiceResourceUsage> usage)
    {
        item.IsRunning = runningStates.TryGetValue(item.Model.Id, out var isRunning) && isRunning;
        item.UpdateUsage(usage.TryGetValue(item.Model.Id, out var value) ? value : ServiceResourceUsage.Zero);
    }

    private async void ManageQuickLaunchButton_Click(object sender, RoutedEventArgs e)
    {
        var services = _host.Repository.GetAllInstalledServices();
        var dialog = new QuickLaunchDialog(services, _host.Repository.Settings.QuickLaunchServiceIds)
        {
            XamlRoot = XamlRoot
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        _host.Repository.Settings.QuickLaunchServiceIds = dialog.GetSelectedServiceIds().ToList();
        var saveResult = _host.Repository.SaveSettings();
        if (!saveResult.Success)
        {
            App.ShowToast(saveResult.Message, InfoBarSeverity.Error);
            return;
        }

        await RefreshAsync();
    }

    private void NavigateQuickLaunchButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: InstalledService service })
        {
            App.Shell?.NavigateToComponent(service.ServiceId);
        }
    }

    private async void ToggleQuickLaunchButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: InstalledService service })
        {
            return;
        }

        var item = QuickLaunchItems.FirstOrDefault(candidate =>
            string.Equals(candidate.Model.Id, service.Id, StringComparison.OrdinalIgnoreCase));
        if (item is null || item.IsBusy)
        {
            return;
        }

        if (await ElevationService.EnsureAccessAsync(
                AccessGuard.CheckDirectoryWritable(service.InstallPath),
                "操作服务失败",
                XamlRoot) != AccessDecision.Proceed)
        {
            return;
        }

        item.IsBusy = true;
        try
        {
            var wasRunning = await _host.ServiceManager.IsRunningAsync(service);
            var result = wasRunning
                ? await _host.ServiceManager.StopAsync(service)
                : await _host.ServiceManager.StartAsync(service);

            if (result.Success)
            {
                App.ShowToast(result.Message);
            }
            else
            {
                App.ShowToast(
                    $"{(wasRunning ? "停止" : "启动")}服务失败：{result.Message}",
                    InfoBarSeverity.Error);
            }
        }
        catch (Exception ex)
        {
            App.ShowToast($"操作服务失败：{ex.Message}", InfoBarSeverity.Error);
        }
        finally
        {
            item.IsBusy = false;
            await RefreshAsync();
        }
    }

    private async void RemoveQuickLaunchButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: InstalledService service })
        {
            return;
        }

        var settings = _host.Repository.Settings;
        if (settings.QuickLaunchServiceIds.RemoveAll(id =>
                string.Equals(id, service.Id, StringComparison.OrdinalIgnoreCase)) == 0)
        {
            return;
        }

        var saveResult = _host.Repository.SaveSettings();
        if (!saveResult.Success)
        {
            App.ShowToast(saveResult.Message, InfoBarSeverity.Error);
            return;
        }

        App.ShowToast("已从快捷启动移除。");
        await RefreshAsync();
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        await RefreshAsync(forceDiskScan: true);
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

        if (await ElevationService.EnsureAccessAsync(
                AccessGuard.CheckDirectoryWritable(service.InstallPath),
                "停止服务失败",
                XamlRoot) != AccessDecision.Proceed)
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
