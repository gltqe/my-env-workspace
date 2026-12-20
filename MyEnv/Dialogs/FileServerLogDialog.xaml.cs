using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyEnv.Core;
using MyEnv.Services.FileServers;

namespace MyEnv.Dialogs;

/// <summary>
/// 文件服务器日志对话框（FTP / WebDAV 共用）：
/// 显示日志文件末尾内容，支持刷新、清空与打开日志目录。
/// 日志文件位于数据根目录的 logs 下，随数据根目录整体迁移。
/// </summary>
public sealed partial class FileServerLogDialog : ContentDialog
{
    private const int LogTailMaxChars = 200_000;

    private readonly IFileServerService _service;

    public FileServerLogDialog(IFileServerService service)
    {
        InitializeComponent();

        _service = service;
        Title = $"{service.ProtocolName} 日志";
        LogPathText.Text = $"日志文件：{service.LogPath}";
        LoadLog();
    }

    private void LoadLog()
    {
        var text = _service.ReadLogTail(LogTailMaxChars);
        LogTextBox.Text = string.IsNullOrWhiteSpace(text) ? "暂无日志。" : text;
        LogTextBox.SelectionStart = LogTextBox.Text.Length;
    }

    private void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        LoadLog();
        ShowStatus("已刷新。", isError: false);
    }

    private void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _service.ClearLog();
            LoadLog();
            ShowStatus("日志已清空。", isError: false);
        }
        catch (Exception ex)
        {
            ShowStatus($"清空日志失败：{ex.Message}", isError: true);
        }
    }

    private void OpenFolderButton_Click(object sender, RoutedEventArgs e)
    {
        var directory = Path.GetDirectoryName(_service.LogPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
            FileSystemHelper.OpenInExplorer(directory);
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
