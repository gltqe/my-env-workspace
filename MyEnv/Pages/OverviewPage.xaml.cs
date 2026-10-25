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
public sealed partial class OverviewPage : Page
{
    private readonly AppHost _host;
    private readonly DispatcherQueueTimer _refreshTimer;
    private bool _isRefreshing;

    public ObservableCollection<ServiceVersionItem> RunningServices { get; } = [];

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
        await RefreshAsync();
        _refreshTimer.Start();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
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
            PageInfoBar.IsOpen = false;
        }
        catch (Exception ex)
        {
            AppLog.Error("刷新概览页失败", ex);
            PageInfoBar.Message = ex.Message;
            PageInfoBar.IsOpen = true;
        }
        finally
        {
            _isRefreshing = false;
        }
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
                await ShowMessageAsync("停止服务失败", result.Message);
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

    private async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = "知道了",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };
        await dialog.ShowAsync();
    }
}
