using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using MyEnv.Core;
using MyEnv.Dialogs;
using MyEnv.Models;
using MyEnv.Services.FileServers;
using Windows.ApplicationModel.DataTransfer;

namespace MyEnv.Pages;

/// <summary>
/// 文件服务详情页（FTP / WebDAV 共用）：
/// 显示运行状态、监听地址与连接信息，提供启停、常用配置、配置文件、用户管理、日志等操作。
/// 这两个服务是进程内服务（参考 daen-env 的实现），没有安装版本列表。
/// </summary>
public sealed partial class FileServerPage : Page, IComponentPage
{
    private readonly AppHost _host;
    private readonly DispatcherQueueTimer _refreshTimer;

    private ComponentDefinition? _definition;
    private IFileServerService? _service;
    private bool _isBusy;

    public string ComponentId { get; private set; } = ComponentCatalog.FtpId;

    public FileServerPage()
    {
        InitializeComponent();

        _host = AppHost.Current
            ?? throw new InvalidOperationException("应用尚未完成初始化。");

        _refreshTimer = DispatcherQueue.CreateTimer();
        _refreshTimer.Interval = TimeSpan.FromMilliseconds(AppConstants.ServicePageRefreshIntervalMilliseconds);
        _refreshTimer.Tick += OnRefreshTimerTick;
    }

    protected override void OnNavigatedTo(NavigationEventArgs e)
    {
        base.OnNavigatedTo(e);

        if (e.Parameter is ComponentPageParameter parameter)
        {
            ComponentId = parameter.ComponentId;
        }

        _definition = ComponentCatalog.Find(ComponentId);
        _service = _host.FindFileServer(ComponentId);

        if (_definition is not null)
        {
            ServerNameText.Text = _definition.DisplayName;
            ServerDescriptionText.Text = _definition.Description;
            ServerIconGlyph.Glyph = _definition.Glyph;
            var iconImage = ComponentIcon.CreateImageSource(_definition.IconSource);
            ServerIconImage.Source = iconImage;
            ServerIconImage.Visibility = iconImage is null ? Visibility.Collapsed : Visibility.Visible;
            ServerIconGlyph.Visibility = iconImage is null ? Visibility.Visible : Visibility.Collapsed;
        }

        if (_service is null)
        {
            StatusHintText.Text = "当前组件不是文件服务，无法显示。";
            return;
        }

        _service.StateChanged += OnServiceChanged;
        _service.ConfigChanged += OnServiceChanged;
        RefreshUi();
        _refreshTimer.Start();
    }

    protected override void OnNavigatedFrom(NavigationEventArgs e)
    {
        base.OnNavigatedFrom(e);
        _refreshTimer.Stop();
        if (_service is not null)
        {
            _service.StateChanged -= OnServiceChanged;
            _service.ConfigChanged -= OnServiceChanged;
        }
    }

    private void OnServiceChanged() =>
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_isBusy)
            {
                RefreshUi();
            }
        });

    private async void OnRefreshTimerTick(DispatcherQueueTimer sender, object args)
    {
        if (_isBusy || _service is null)
        {
            return;
        }

        // 连接数等信息会随访问实时变化，定时刷新界面字段。
        RefreshUi();
        await Task.CompletedTask;
    }

    private void RefreshUi()
    {
        if (_service is null)
        {
            return;
        }

        var running = _service.IsRunning;
        RunningDot.Visibility = running ? Visibility.Visible : Visibility.Collapsed;
        StoppedDot.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        StatusBadgeText.Text = running ? "运行中" : "已停止";
        RunStateText.Text = StatusBadgeText.Text;
        ConnectionUrlText.Text = _service.GetConnectionUrl();
        StatusHintText.Text = running
            ? "服务正在运行，可直接使用上方地址连接。"
            : "服务当前已停止，点击右侧按钮启动。";

        ToggleRunningText.Text = running ? "停止" : "启动";
        ToggleRunningIcon.Glyph = running ? "\uE71A" : "\uE768";
        ToggleRunningButton.IsEnabled = !_isBusy;

        var bindDisplay = _service.BindIpv6
            ? $"{_service.BindAddress}（同时监听 IPv6）"
            : _service.BindAddress;
        BindAddressText.Text = bindDisplay;
        PortText.Text = _service.Port.ToString();
        UserCountText.Text = _service.UserCount.ToString();
        RootDirectoryText.Text = _service.RootDirectory;
        ConfigPathText.Text = _service.ConfigPath;
        LogPathText.Text = _service.LogPath;

        // 不同协议在第三行展示的额外信息不同：
        // FTP 展示最大连接数 / 空闲超时 / 被动端口范围；WebDAV 展示访问路径前缀 / 匿名只读 / 活动请求。
        switch (_service)
        {
            case FtpFileServerService ftp:
                ExtraOneLabel.Text = "活动连接";
                ExtraOneText.Text = ftp.ActiveConnections.ToString();
                ExtraTwoLabel.Text = "最大连接数";
                ExtraTwoText.Text = ftp.MaxConnections.ToString();
                ExtraThreeLabel.Text = "空闲超时 / 被动端口范围";
                ExtraThreeText.Text = (ftp.IdleTimeoutSeconds <= 0
                        ? "不限制"
                        : $"{ftp.IdleTimeoutSeconds} 秒")
                    + $" / {ftp.PasvMinPort} - {ftp.PasvMaxPort}";
                break;
            case WebDavFileServerService dav:
                ExtraOneLabel.Text = "活动请求";
                ExtraOneText.Text = dav.ActiveConnections.ToString();
                ExtraTwoLabel.Text = "访问路径前缀";
                ExtraTwoText.Text = dav.PathPrefix;
                ExtraThreeLabel.Text = "匿名只读访问";
                ExtraThreeText.Text = dav.AllowAnonymousReadOnly ? "允许" : "不允许";
                break;
        }
    }

    private async void ToggleRunningButton_Click(object sender, RoutedEventArgs e)
    {
        if (_service is null || _isBusy)
        {
            return;
        }

        var wasRunning = _service.IsRunning;
        _isBusy = true;
        ToggleRunningButton.IsEnabled = false;
        StatusHintText.Text = wasRunning ? "正在停止…" : "正在启动…";
        try
        {
            if (wasRunning)
            {
                await _service.StopAsync();
            }
            else
            {
                await _service.StartAsync();
            }
        }
        catch (Exception ex)
        {
            App.ShowToast(
                $"{(wasRunning ? "停止" : "启动")} {_service.ProtocolName} 失败：{ex.Message}",
                InfoBarSeverity.Error);
        }
        finally
        {
            _isBusy = false;
            RefreshUi();
        }
    }

    private async void CommonConfigButton_Click(object sender, RoutedEventArgs e)
    {
        if (_service is null)
        {
            return;
        }

        var dialog = new FileServerCommonConfigDialog(_service) { XamlRoot = XamlRoot };
        await dialog.ShowAsync();
        RefreshUi();
    }

    private async void EditConfigButton_Click(object sender, RoutedEventArgs e)
    {
        if (_service is null)
        {
            return;
        }

        var dialog = new FileServerConfigDialog(_service) { XamlRoot = XamlRoot };
        await dialog.ShowAsync();
        RefreshUi();
    }

    private async void UsersButton_Click(object sender, RoutedEventArgs e)
    {
        if (_service is null)
        {
            return;
        }

        var dialog = new FileServerUsersDialog(_service) { XamlRoot = XamlRoot };
        await dialog.ShowAsync();
        RefreshUi();
    }

    private async void LogsButton_Click(object sender, RoutedEventArgs e)
    {
        if (_service is null)
        {
            return;
        }

        var dialog = new FileServerLogDialog(_service) { XamlRoot = XamlRoot };
        await dialog.ShowAsync();
    }

    private void CopyConnectionInfoButton_Click(object sender, RoutedEventArgs e)
    {
        if (_service is null)
        {
            return;
        }

        var host = _service.GetConnectionHost();
        if (host.Contains(':') && !host.StartsWith('['))
        {
            host = $"[{host}]";
        }

        var url = _service.GetConnectionUrl();
        var example = _service is WebDavFileServerService dav
            ? $"http://用户名:密码@{host}:{_service.Port}{dav.PathWithTrailingSlash}example.txt"
            : "ftp://用户名:密码@" + host + ":" + _service.Port + "/";

        var text = string.Join(
            Environment.NewLine,
            $"协议：{_service.ProtocolName}",
            $"地址：{url}",
            $"主机：{_service.GetConnectionHost()}",
            $"端口：{_service.Port}",
            $"示例：{example}");

        try
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
            Clipboard.Flush();
            App.ShowToast("连接信息已复制到剪贴板。");
        }
        catch (Exception ex)
        {
            App.ShowToast($"复制失败：{ex.Message}", InfoBarSeverity.Warning);
        }
    }

    private void OpenRootDirectoryButton_Click(object sender, RoutedEventArgs e)
    {
        if (_service is null)
        {
            return;
        }

        Directory.CreateDirectory(_service.RootDirectory);
        FileSystemHelper.OpenInExplorer(_service.RootDirectory);
    }
}
