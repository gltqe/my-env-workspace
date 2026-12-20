using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services.FileServers;

namespace MyEnv.Dialogs;

/// <summary>
/// 文件服务器常用配置对话框（FTP / WebDAV 共用）：
/// 收集端口、监听地址、IPv6、服务器根目录以及协议专属选项。
/// 保存时如果服务正在运行，会先停止、写入配置再重新启动；启动失败自动回滚到旧配置并恢复运行状态。
/// </summary>
public sealed partial class FileServerCommonConfigDialog : ContentDialog
{
    private readonly IFileServerService _service;
    private bool _isApplying;

    public FileServerCommonConfigDialog(IFileServerService service)
    {
        InitializeComponent();

        _service = service;
        Title = $"{service.ProtocolName} 常用配置";
        IntroText.Text =
            "修改后点击“保存并应用”。服务运行中保存时会自动停止、写入配置并重新启动验证；"
            + "如果新配置启动失败，会自动还原旧配置。";

        BindHintText.Text = service is WebDavFileServerService
            ? "可填 127.0.0.1（仅本机）、0.0.0.0（所有网卡）、localhost 或本机局域网 IPv4 地址。"
            : "必须是 IPv4 地址，如 127.0.0.1（仅本机）或 0.0.0.0（所有网卡）。";
        DefaultRootHintText.Text =
            $"留空或点击“使用默认”会使用数据根目录下的默认目录：{service.DefaultRootDirectory}。";

        PortNumberBox.Value = service.Port;
        BindAddressTextBox.Text = service.BindAddress;
        BindIpv6CheckBox.IsChecked = service.BindIpv6;
        RootDirectoryTextBox.Text = service.RootDirectory;

        switch (service)
        {
            case FtpFileServerService ftp:
                FtpPanel.Visibility = Visibility.Visible;
                WebDavPanel.Visibility = Visibility.Collapsed;
                MaxConnectionsNumberBox.Value = ftp.MaxConnections;
                IdleTimeoutNumberBox.Value = ftp.IdleTimeoutSeconds;
                PasvMinNumberBox.Value = ftp.PasvMinPort;
                PasvMaxNumberBox.Value = ftp.PasvMaxPort;
                break;
            case WebDavFileServerService dav:
                FtpPanel.Visibility = Visibility.Collapsed;
                WebDavPanel.Visibility = Visibility.Visible;
                PathPrefixTextBox.Text = dav.PathPrefix;
                AllowAnonymousCheckBox.IsChecked = dav.AllowAnonymousReadOnly;
                break;
        }
    }

    private void BrowseRootDirectoryButton_Click(object sender, RoutedEventArgs e) =>
        _ = BrowseRootDirectoryAsync();

    private async Task BrowseRootDirectoryAsync()
    {
        var picked = await FolderPickerHelper.PickFolderAsync();
        if (!string.IsNullOrWhiteSpace(picked))
        {
            RootDirectoryTextBox.Text = picked;
        }
    }

    private void UseDefaultRootDirectoryButton_Click(object sender, RoutedEventArgs e) =>
        RootDirectoryTextBox.Text = _service.DefaultRootDirectory;

    private async void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (_isApplying)
        {
            args.Cancel = true;
            return;
        }

        var error = ValidateInput(out var port, out var bindAddress, out var rootDirectory);
        if (error is not null)
        {
            args.Cancel = true;
            ShowError(error);
            return;
        }

        args.Cancel = true;
        var deferral = args.GetDeferral();
        _isApplying = true;
        try
        {
            CloseStatus();
            var wasRunning = _service.IsRunning;
            var oldRawConfig = _service.GetRawConfigText();

            try
            {
                if (wasRunning)
                {
                    StatusText.Text = "正在停止服务…";
                    StatusText.Foreground = ThemeBrushes.Resolve(StatusText, ThemeBrushes.StatusSecondaryTextBrush);
                    StatusText.Visibility = Visibility.Visible;
                    await _service.StopAsync();
                }

                _service.SetRootDirectory(rootDirectory);

                switch (_service)
                {
                    case FtpFileServerService ftp:
                        ftp.UpdateCommonConfig(
                            port,
                            bindAddress,
                            BindIpv6CheckBox.IsChecked == true,
                            ToInt(MaxConnectionsNumberBox.Value, "最大连接数"),
                            ToInt(IdleTimeoutNumberBox.Value, "空闲超时"),
                            ToInt(PasvMinNumberBox.Value, "被动模式最小端口"),
                            ToInt(PasvMaxNumberBox.Value, "被动模式最大端口"));
                        break;
                    case WebDavFileServerService dav:
                        dav.UpdateCommonConfig(
                            port,
                            bindAddress,
                            BindIpv6CheckBox.IsChecked == true,
                            AllowAnonymousCheckBox.IsChecked == true,
                            PathPrefixTextBox.Text);
                        break;
                }

                if (wasRunning)
                {
                    StatusText.Text = "正在按新配置重新启动服务…";
                    StatusText.Visibility = Visibility.Visible;
                    await _service.StartAsync();
                }
            }
            catch (Exception ex)
            {
                // 新配置无效或端口被占用：还原旧配置，并尽量恢复原来的运行状态。
                try
                {
                    if (_service.IsRunning)
                    {
                        await _service.StopAsync();
                    }

                    _service.SaveRawConfigText(oldRawConfig);
                    if (wasRunning)
                    {
                        await _service.StartAsync();
                    }
                }
                catch (Exception rollbackEx)
                {
                    AppLog.Warn($"文件服务配置回滚失败：{rollbackEx.Message}");
                    ShowError($"保存失败：{ex.Message}；回滚旧配置时也遇到问题：{rollbackEx.Message}");
                    return;
                }

                ShowError($"保存失败，已还原旧配置：{ex.Message}");
                return;
            }

            App.ShowToast($"{_service.ProtocolName} 配置已保存并应用。");
            Hide();
        }
        finally
        {
            _isApplying = false;
            deferral.Complete();
        }
    }

    private string? ValidateInput(out int port, out string bindAddress, out string rootDirectory)
    {
        port = 0;
        bindAddress = BindAddressTextBox.Text.Trim();
        rootDirectory = RootDirectoryTextBox.Text.Trim();

        if (double.IsNaN(PortNumberBox.Value))
        {
            return "请填写监听端口。";
        }

        port = (int)PortNumberBox.Value;
        if (!FileServerUtils.IsValidPort(port))
        {
            return $"端口必须在 {FileServerDefaults.MinPort} 到 {FileServerDefaults.MaxPort} 之间。";
        }

        if (string.IsNullOrWhiteSpace(bindAddress))
        {
            return "请填写监听地址。";
        }

        if (_service is WebDavFileServerService)
        {
            if (!FileServerUtils.IsValidWebDavBindAddress(bindAddress))
            {
                return "WebDAV 监听地址必须是 IPv4 地址或 localhost。";
            }

            if (!WebDavFileServerService.TryNormalizePathPrefix(PathPrefixTextBox.Text, out _))
            {
                return "访问路径前缀只能包含字母、数字、'-'、'_'、'.'、'~'，并以 '/' 分隔。";
            }
        }
        else if (!FileServerUtils.IsValidIpBindAddress(bindAddress))
        {
            return "FTP 监听地址必须是合法的 IP 地址，如 127.0.0.1 或 0.0.0.0。";
        }

        if (rootDirectory.Length == 0)
        {
            return "请填写服务器根目录，或点击“使用默认”。";
        }

        if (!Path.IsPathFullyQualified(rootDirectory))
        {
            return "服务器根目录必须是绝对路径。";
        }

        if (_service is FtpFileServerService)
        {
            if (double.IsNaN(MaxConnectionsNumberBox.Value) ||
                double.IsNaN(IdleTimeoutNumberBox.Value) ||
                double.IsNaN(PasvMinNumberBox.Value) ||
                double.IsNaN(PasvMaxNumberBox.Value))
            {
                return "请填写完整的 FTP 配置项。";
            }

            var maxConnections = (int)MaxConnectionsNumberBox.Value;
            if (maxConnections < FtpDefaults.MinMaxConnections || maxConnections > FtpDefaults.MaxMaxConnections)
            {
                return $"最大连接数必须在 {FtpDefaults.MinMaxConnections} 到 {FtpDefaults.MaxMaxConnections} 之间。";
            }

            var idleTimeout = (int)IdleTimeoutNumberBox.Value;
            if (idleTimeout < FtpDefaults.MinIdleTimeoutSeconds || idleTimeout > FtpDefaults.MaxIdleTimeoutSeconds)
            {
                return $"空闲超时必须在 {FtpDefaults.MinIdleTimeoutSeconds} 到 {FtpDefaults.MaxIdleTimeoutSeconds} 秒之间。";
            }

            var pasvMin = (int)PasvMinNumberBox.Value;
            var pasvMax = (int)PasvMaxNumberBox.Value;
            if (!FileServerUtils.IsValidPort(pasvMin) || !FileServerUtils.IsValidPort(pasvMax) || pasvMin > pasvMax)
            {
                return "被动端口范围必须是合法端口，且起始端口不大于结束端口。";
            }
        }

        return null;
    }

    private static int ToInt(double value, string label) =>
        double.IsNaN(value)
            ? throw new InvalidOperationException($"{label}不能为空。")
            : (int)value;

    private void ShowError(string message)
    {
        StatusText.Text = message;
        StatusText.Foreground = ThemeBrushes.Resolve(StatusText, ThemeBrushes.StatusCriticalBrush);
        StatusText.Visibility = Visibility.Visible;
    }

    private void CloseStatus() => StatusText.Visibility = Visibility.Collapsed;
}
