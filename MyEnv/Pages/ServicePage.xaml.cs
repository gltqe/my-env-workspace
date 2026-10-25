using System.Collections.ObjectModel;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using MyEnv.Core;
using MyEnv.Dialogs;
using MyEnv.Models;
using MyEnv.Services;
using MyEnv.ViewModels;

namespace MyEnv.Pages;

/// <summary>
/// 服务详情页：左侧是已安装版本，右侧是选中版本的详情与管理操作。
/// 当前只实现 Nginx，但所有显示内容都取自组件清单，后续可以扩展其他服务。
/// </summary>
public sealed partial class ServicePage : Page, IComponentPage
{
    private readonly AppHost _host;
    private readonly DispatcherQueueTimer _refreshTimer;
    private readonly ObservableCollection<ServiceVersionItem> _versions = [];

    private ComponentDefinition? _definition;
    private ServiceVersionItem? _selectedItem;
    private bool _isRefreshing;
    private bool _isBusy;

    public string ComponentId { get; private set; } = ComponentCatalog.NginxId;

    public ServicePage()
    {
        InitializeComponent();

        _host = AppHost.Current
            ?? throw new InvalidOperationException("应用尚未完成初始化。");

        VersionList.ItemsSource = _versions;

        _refreshTimer = DispatcherQueue.CreateTimer();
        _refreshTimer.Interval = TimeSpan.FromMilliseconds(AppConstants.ServicePageRefreshIntervalMilliseconds);
        _refreshTimer.Tick += async (_, _) => await RefreshStatusesAsync();
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        if (e.Parameter is ComponentPageParameter parameter)
        {
            ComponentId = parameter.ComponentId;
        }

        _definition = ComponentCatalog.Find(ComponentId);
        if (_definition is not null)
        {
            ServiceNameText.Text = _definition.DisplayName;
            ServiceIcon.Glyph = _definition.Glyph;
        }

        LoadVersions();
        _refreshTimer.Start();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _refreshTimer.Stop();
    }

    private void LoadVersions()
    {
        var previousVersion = _selectedItem?.Model.Version;
        var installed = _host.Repository.GetInstalledServices(ComponentId);

        _versions.Clear();
        foreach (var service in installed)
        {
            _versions.Add(new ServiceVersionItem(service));
        }

        NoVersionsPanel.Visibility = _versions.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var target = _versions.FirstOrDefault(item =>
                         string.Equals(item.Version, previousVersion, StringComparison.OrdinalIgnoreCase))
                     ?? _versions.FirstOrDefault();
        VersionList.SelectedItem = target;

        if (target is null)
        {
            ShowNoSelection();
        }

        _ = RefreshStatusesAsync();
    }

    private async Task RefreshStatusesAsync()
    {
        if (_isRefreshing || _versions.Count == 0)
        {
            return;
        }

        _isRefreshing = true;
        try
        {
            foreach (var item in _versions.ToList())
            {
                try
                {
                    item.IsRunning = await _host.ServiceManager.IsRunningAsync(item.Model);
                }
                catch (Exception ex)
                {
                    AppLog.Warn($"刷新服务状态失败：{item.Model.InstallPath}，{ex.Message}");
                }
            }

            if (_selectedItem is not null)
            {
                UpdateStatusVisuals(_selectedItem.IsRunning);
            }
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    private async Task RefreshSingleStatusAsync(ServiceVersionItem item)
    {
        try
        {
            item.IsRunning = await _host.ServiceManager.IsRunningAsync(item.Model);
            if (ReferenceEquals(_selectedItem, item))
            {
                UpdateStatusVisuals(item.IsRunning);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"刷新服务状态失败：{item.Model.InstallPath}，{ex.Message}");
        }
    }

    private void VersionList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (VersionList.SelectedItem is ServiceVersionItem item)
        {
            ShowDetail(item);
        }
        else
        {
            ShowNoSelection();
        }
    }

    private void ShowDetail(ServiceVersionItem item)
    {
        _selectedItem = item;
        DetailPanel.Visibility = Visibility.Visible;
        NoSelectionPanel.Visibility = Visibility.Collapsed;
        PortEditorPanel.Visibility = Visibility.Collapsed;

        DetailVersionText.Text = item.Version;
        DetailSubtitleText.Text = _definition is null
            ? item.DisplayName
            : $"{_definition.DisplayName} 版本详情";
        UpdateDetailTexts();
        UpdateStatusVisuals(item.IsRunning);

        _ = RefreshSingleStatusAsync(item);
    }

    private void UpdateDetailTexts()
    {
        if (_selectedItem is null)
        {
            return;
        }

        var model = _selectedItem.Model;
        DetailPortValue.Text = model.Port.ToString();
        DetailSourceValue.Text = string.IsNullOrWhiteSpace(model.SourceName) ? "-" : model.SourceName;
        DetailInstalledAtValue.Text = model.InstalledAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        DetailExecutableValue.Text = _host.NginxService.GetExecutableFileName(model);
        DetailPathValue.Text = model.InstallPath;
    }

    private void ShowNoSelection()
    {
        _selectedItem = null;
        DetailPanel.Visibility = Visibility.Collapsed;

        var hasInstalledVersions = _versions.Count > 0;
        NoSelectionText.Text = hasInstalledVersions
            ? "选择一个已安装版本查看详情"
            : $"还没有安装 {_definition?.DisplayName ?? "任何服务"}";
        NoSelectionHintText.Visibility = hasInstalledVersions ? Visibility.Collapsed : Visibility.Visible;
        EmptyInstallButton.Visibility = hasInstalledVersions ? Visibility.Collapsed : Visibility.Visible;
        NoSelectionPanel.Visibility = Visibility.Visible;
    }

    private void UpdateStatusVisuals(bool running)
    {
        var activeBrush = ResolveBrush(running ? "SystemFillColorSuccessBrush" : "TextFillColorTertiaryBrush");
        var secondaryBrush = ResolveBrush("TextFillColorSecondaryBrush");

        DetailStatusDot.Fill = activeBrush;
        DetailStatusText.Text = running ? "运行中" : "已停止";
        DetailStatusText.Foreground = running ? activeBrush : secondaryBrush;
        DetailRunStateValue.Text = running ? "运行中" : "已停止";
        DetailRunStateValue.Foreground = running ? activeBrush : secondaryBrush;

        PrimaryActionButton.Content = running ? "停止" : "启动";
        PrimaryActionButton.IsEnabled = !_isBusy;

        // 按钮保持可点击：运行中点击时给出“请先停止服务”的明确提示，
        // 只把按钮置灰会让用户不知道原因。
        RenameExecutableButton.IsEnabled = !_isBusy;

        PortEditorHintText.Text = running
            ? "请先停止服务，再修改端口。"
            : "保存时会检查端口是否被占用。";
        SavePortButton.IsEnabled = !running && !_isBusy;
    }

    private static Brush ResolveBrush(string resourceKey) =>
        Application.Current.Resources.TryGetValue(resourceKey, out var resource) && resource is Brush brush
            ? brush
            : new SolidColorBrush(Colors.Gray);

    private async void PrimaryActionButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _isBusy)
        {
            return;
        }

        _isBusy = true;
        UpdateStatusVisuals(_selectedItem.IsRunning);

        try
        {
            var wasRunning = await _host.ServiceManager.IsRunningAsync(_selectedItem.Model);
            var result = wasRunning
                ? await _host.ServiceManager.StopAsync(_selectedItem.Model)
                : await _host.ServiceManager.StartAsync(_selectedItem.Model);

            if (result.Success)
            {
                App.ShowToast(result.Message);
            }
            else
            {
                await ShowMessageAsync(wasRunning ? "停止服务失败" : "启动服务失败", result.Message);
            }

            await RefreshStatusesAsync();
        }
        finally
        {
            _isBusy = false;
            UpdateStatusVisuals(_selectedItem?.IsRunning ?? false);
        }
    }

    private async void ChangePortButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null)
        {
            return;
        }

        if (_selectedItem.IsRunning)
        {
            await ShowMessageAsync("请先停止服务", "服务运行中不能修改端口，请先停止服务再试。");
            return;
        }

        PortNumberBox.Value = _selectedItem.Model.Port;
        PortEditorPanel.Visibility = Visibility.Visible;
        PortNumberBox.Focus(FocusState.Programmatic);
    }

    private void CancelPortButton_Click(object sender, RoutedEventArgs e)
    {
        PortEditorPanel.Visibility = Visibility.Collapsed;
    }

    private async void SavePortButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _isBusy)
        {
            return;
        }

        if (double.IsNaN(PortNumberBox.Value))
        {
            await ShowMessageAsync("端口无效", "请输入 1 到 65535 之间的端口号。");
            return;
        }

        var newPort = (int)PortNumberBox.Value;
        _isBusy = true;
        SavePortButton.IsEnabled = false;

        try
        {
            var result = await _host.ServiceManager.ChangePortAsync(_selectedItem.Model, newPort);
            if (!result.Success)
            {
                var occupied = result.Message.Contains("已被占用", StringComparison.Ordinal);
                await ShowMessageAsync(occupied ? "端口被占用" : "修改端口失败", result.Message);
                return;
            }

            PortEditorPanel.Visibility = Visibility.Collapsed;
            _selectedItem.NotifyPortChanged();
            UpdateDetailTexts();
            App.ShowToast(result.Message);
        }
        finally
        {
            _isBusy = false;
            SavePortButton.IsEnabled = _selectedItem is { IsRunning: false };
        }
    }

    /// <summary>
    /// 修改主程序文件名。任务管理器没有给普通 exe 设置“友好名称”的接口，
    /// 文件名就是进程列表里的名称，所以重命名是区分多个 Nginx 实例最直接的方式。
    /// </summary>
    private async void RenameExecutableButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _isBusy)
        {
            return;
        }

        if (_selectedItem.IsRunning)
        {
            await ShowMessageAsync("请先停止服务", "服务运行中不能重命名可执行文件，请先停止服务再试。");
            return;
        }

        var service = _host.NginxService;
        var currentFileName = service.GetExecutableFileName(_selectedItem.Model);

        var nameBox = new TextBox
        {
            Header = "可执行文件名",
            // 只显示名称主体，避免用户还要手动删掉 .exe。
            Text = Path.GetFileNameWithoutExtension(currentFileName),
            PlaceholderText = "例如 nginx-8080"
        };

        var hintText = new TextBlock
        {
            Text = "无需输入 .exe，程序会自动补全。建议带上端口或用途，例如 nginx-8080；" +
                   "重命名后任务管理器中的进程名称会随之改变，下次启动生效。",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Opacity = 0.7
        };

        var errorText = new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            FontSize = 12,
            Visibility = Visibility.Collapsed
        };
        if (Application.Current.Resources.TryGetValue(
                "SystemFillColorCriticalBrush",
                out var criticalBrush) &&
            criticalBrush is Brush brush)
        {
            errorText.Foreground = brush;
        }

        var layout = new StackPanel { Spacing = 12 };
        layout.Children.Add(nameBox);
        layout.Children.Add(hintText);
        layout.Children.Add(errorText);

        var dialog = new ContentDialog
        {
            Title = "修改进程名",
            Content = layout,
            PrimaryButtonText = "保存",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = XamlRoot
        };

        dialog.PrimaryButtonClick += (clickedSender, args) =>
        {
            var error = NginxService.ValidateExecutableFileName(nameBox.Text, out _);
            if (error is not null)
            {
                errorText.Text = error;
                errorText.Visibility = Visibility.Visible;
                args.Cancel = true;
            }
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        _isBusy = true;
        RenameExecutableButton.IsEnabled = false;

        try
        {
            var result = await service.RenameExecutableAsync(_selectedItem.Model, nameBox.Text);
            if (!result.Success)
            {
                await ShowMessageAsync("修改进程名失败", result.Message);
                return;
            }

            UpdateDetailTexts();
            App.ShowToast(result.Message);
        }
        finally
        {
            _isBusy = false;
            UpdateStatusVisuals(_selectedItem?.IsRunning ?? false);
        }
    }

    private void EditConfigButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null)
        {
            return;
        }

        ConfigEditorWindow.Show(_selectedItem.Model, _host.NginxService);
    }

    private void ViewLogsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null)
        {
            return;
        }

        var window = new LogViewerWindow(
            _selectedItem.Model,
            _host.NginxService.GetLogFiles(_selectedItem.Model));
        window.Activate();
    }

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is not null)
        {
            FileSystemHelper.OpenInExplorer(_selectedItem.Model.InstallPath);
        }
    }

    private void ServiceWebsiteButton_Click(object sender, RoutedEventArgs e)
    {
        if (_definition is not null)
        {
            FileSystemHelper.OpenUrl(_definition.DownloadPageUrl);
        }
    }

    private async void UninstallButton_Click(object sender, RoutedEventArgs e)
    {
        if (_selectedItem is null || _isBusy)
        {
            return;
        }

        var item = _selectedItem;
        var name = _definition?.DisplayName ?? item.DisplayName;
        var confirm = new ContentDialog
        {
            Title = $"卸载 {name} {item.Version}？",
            Content = item.Model.IsInPlace
                ? "该版本直接使用原目录。卸载会先停止服务，然后只移除安装记录，不会删除原目录中的文件。"
                : "卸载会先停止服务，然后删除安装目录和其中的配置。此操作无法撤销。",
            PrimaryButtonText = "卸载",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = XamlRoot
        };

        if (await confirm.ShowAsync() != ContentDialogResult.Primary)
        {
            return;
        }

        _isBusy = true;
        PrimaryActionButton.IsEnabled = false;

        try
        {
            var result = await _host.ServiceManager.UninstallAsync(item.Model);
            if (!result.Success)
            {
                await ShowMessageAsync("卸载失败", result.Message);
                return;
            }

            LoadVersions();
            App.ShowToast(result.Message);
        }
        finally
        {
            _isBusy = false;
            UpdateStatusVisuals(_selectedItem?.IsRunning ?? false);
        }
    }

    private void InstallVersionButton_Click(object sender, RoutedEventArgs e)
    {
        App.Shell?.NavigateToInstall(ComponentId);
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
