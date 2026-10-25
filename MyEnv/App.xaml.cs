using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv;

/// <summary>
/// 应用程序入口。整体只创建一个主窗口，窗口关闭时按设置决定隐藏到托盘还是退出。
/// </summary>
public partial class App : Application
{
    /// <summary>主窗口。页面通过它进行安装页导航、全局快捷键验证等操作。</summary>
    public static MainWindow? Shell { get; private set; }

    /// <summary>显示顶部浮动提示。主窗口尚未创建时静默忽略。</summary>
    public static void ShowToast(string message, InfoBarSeverity severity = InfoBarSeverity.Success) =>
        Shell?.ShowToast(message, severity);

    /// <summary>按操作结果自带的级别显示提示，成功但有提醒时使用警告色。</summary>
    public static void ShowResult(OperationResult result) =>
        ShowToast(
            result.Message,
            result.Severity switch
            {
                OperationSeverity.Warning => InfoBarSeverity.Warning,
                OperationSeverity.Error => InfoBarSeverity.Error,
                _ => InfoBarSeverity.Success
            });

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, args) =>
        {
            AppLog.Error("应用发生未处理异常", args.Exception);
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // 提权子进程：只修改系统环境变量，然后直接退出，不创建窗口、不参与单实例检查。
        if (SystemEnvironment.TryExecuteCommand(Environment.GetCommandLineArgs()))
        {
            Exit();
            return;
        }

        // 单实例检查必须放在最前面：第二个进程不读取、不写入任何运行时数据，
        // 只负责把已经运行的窗口叫到前台，然后立刻退出。
        if (!SingleInstanceService.TryAcquire())
        {
            SingleInstanceService.NotifyExistingInstance();
            Exit();
            return;
        }

        try
        {
            AppHost.Create();
            Shell = new MainWindow();
            Shell.Activate();
            SingleInstanceService.MarkReady();
        }
        catch (Exception ex)
        {
            AppLog.Error("应用启动失败", ex);
            throw;
        }
    }
}
