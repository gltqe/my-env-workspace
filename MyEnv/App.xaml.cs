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

        // 上一次退出时如果安排了 MyEnv.exe 迁移，这里先确认辅助进程正在运行。
        // 返回 true 表示辅助进程已经接手（或正在等待当前进程退出），本进程必须立刻退出，
        // 否则辅助进程会一直等下去，exe 也永远搬不到新位置。
        var relocationCompleted = AppRelocationService.TryCompletePendingRelocation(
            out var relocationError);
        if (relocationCompleted)
        {
            Exit();
            return;
        }

        try
        {
            AppHost.Create();

            Shell = new MainWindow();
            Shell.Activate();
            SingleInstanceService.MarkReady();

            // 主窗口已经创建，此时才能显示浮动提示。正常迁移结果和启动辅助进程失败
            // 都放到窗口显示后处理，保证用户能看到。
            ShowRelocationNotice(relocationError);
        }
        catch (Exception ex)
        {
            AppLog.Error("应用启动失败", ex);
            throw;
        }
    }

    /// <summary>
    /// 显示上一次 exe 迁移的结果。两种消息合并成一条，避免后一个提示覆盖前一个。
    /// </summary>
    private static void ShowRelocationNotice(string? startupError)
    {
        var notice = AppRelocationService.TryConsumeResult();

        if (string.IsNullOrWhiteSpace(startupError) && notice is null)
        {
            return;
        }

        var message = string.Join(
            Environment.NewLine,
            new[] { startupError, notice?.Message }
                .Where(text => !string.IsNullOrWhiteSpace(text)));

        var severity = notice is { Success: false } || !string.IsNullOrWhiteSpace(startupError)
            ? InfoBarSeverity.Error
            : InfoBarSeverity.Success;

        ShowToast(message, severity);
    }
}
