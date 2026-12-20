using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyEnv.Core;
using MyEnv.Services.FileServers;

namespace MyEnv.Dialogs;

/// <summary>
/// 文件服务器原始 JSON 配置编辑对话框（FTP / WebDAV 共用）：
/// 直接编辑配置文件文本；保存时严格校验，运行中的服务会自动停止、写入并重新启动验证，
/// 新配置无法启动时自动还原本窗口打开前的配置并恢复原来的运行状态。
/// </summary>
public sealed partial class FileServerConfigDialog : ContentDialog
{
    private readonly IFileServerService _service;
    private bool _isApplying;

    public FileServerConfigDialog(IFileServerService service)
    {
        InitializeComponent();

        _service = service;
        Title = $"修改 {service.ProtocolName} 配置文件";
        IntroText.Text = $"配置文件：{service.ConfigPath}";
        ConfigTextBox.Text = service.GetRawConfigText();
    }

    private async void Dialog_PrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        if (_isApplying)
        {
            args.Cancel = true;
            return;
        }

        var content = ConfigTextBox.Text;
        if (string.IsNullOrWhiteSpace(content))
        {
            args.Cancel = true;
            ShowStatus("配置内容不能为空。", isError: true);
            return;
        }

        args.Cancel = true;
        var deferral = args.GetDeferral();
        _isApplying = true;
        try
        {
            var wasRunning = _service.IsRunning;
            var oldRawConfig = _service.GetRawConfigText();

            try
            {
                if (wasRunning)
                {
                    ShowStatus("正在停止服务…", isError: false);
                    await _service.StopAsync();
                }

                _service.SaveRawConfigText(content);

                if (wasRunning)
                {
                    ShowStatus("正在按新配置重新启动服务…", isError: false);
                    await _service.StartAsync();
                }
            }
            catch (Exception ex)
            {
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
                    ShowStatus($"保存失败：{ex.Message}；回滚旧配置时也遇到问题：{rollbackEx.Message}", isError: true);
                    return;
                }

                ShowStatus($"保存失败，已还原旧配置：{ex.Message}", isError: true);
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

    private void ShowStatus(string message, bool isError)
    {
        StatusText.Text = message;
        StatusText.Foreground = ThemeBrushes.Resolve(
            StatusText,
            isError ? ThemeBrushes.StatusCriticalBrush : ThemeBrushes.StatusSecondaryTextBrush);
        StatusText.Visibility = Visibility.Visible;
    }
}
