using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyEnv.Core;
using MyEnv.Models;
using MyEnv.Services;

namespace MyEnv;

/// <summary>
/// 应用程序入口。整体只创建一个主窗口，窗口关闭时按设置决定隐藏到托盘还是退出。
/// 启动顺序：解析内部参数 → 提权时等待旧进程退出 → 单实例 → 完成待执行迁移 →
/// 数据根目录权限预检 → 创建 AppHost 与主窗口 → 显示后后台刷新版本清单。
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

    /// <summary>
    /// 提权重启专用退出：不停止后台服务、不触发关闭确认，只清理托盘 / 热键等窗口资源后退出。
    /// </summary>
    public static void ShutdownForElevation()
    {
        Shell?.ShutdownForElevation();
        Current?.Exit();
    }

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
        var startup = StartupOptions.Parse(Environment.GetCommandLineArgs());

        // 提权重启的新进程先等待旧进程自然退出，再参与单实例竞争，避免“先释放 Mutex 再启动”的竞态。
        if (startup.WaitForProcessId is int previousProcessId &&
            !SingleInstanceService.WaitForProcessExit(
                previousProcessId,
                AppConstants.ElevatedRestartWaitTimeoutMilliseconds))
        {
            NativeMessageBox.ShowError("启动失败：等待原程序退出超时，请手动结束原程序后重新启动。");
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

        // 创建 AppHost 前先只读解析数据根目录并无副作用探测可写性；
        // 不可写且未提权时用原生 MessageBox 询问，同意后无路由提权重启。
        if (!EnsureStartupDataRootAccess())
        {
            Exit();
            return;
        }

        try
        {
            AppHost.Create();

            Shell = new MainWindow(startup.Route);
            Shell.Activate();
            SingleInstanceService.MarkReady();

            // 主窗口已经创建，此时才能显示浮动提示。正常迁移结果和启动辅助进程失败
            // 都放到窗口显示后处理，保证用户能看到。
            ShowRelocationNotice(relocationError);
            if (startup.ElevatedRestart)
            {
                ShowToast(ElevationService.ElevatedRestartNotice, InfoBarSeverity.Informational);
            }
        }
        catch (Exception ex)
        {
            AppLog.Error("应用启动失败", ex);
            throw;
        }
    }

    /// <summary>
    /// 启动前数据根目录权限预检。返回 false 表示不能继续启动（已完成提权重启或已提示退出）。
    /// 探测不创建任何目标目录或文件。
    /// </summary>
    private static bool EnsureStartupDataRootAccess()
    {
        var dataRoot = AppPaths.ResolveStartupDataRoot();
        var result = AccessGuard.Combine(
            AccessGuard.CheckDirectoryWritable(dataRoot),
            AccessGuard.CheckDirectoryWritable(AppPaths.GetConfigDirectory(dataRoot)),
            AccessGuard.CheckDirectoryWritable(AppPaths.GetCacheDirectory(dataRoot)),
            AccessGuard.CheckDirectoryWritable(AppPaths.GetLogDirectory(dataRoot)),
            AccessGuard.CheckDirectoryWritable(AppPaths.GetServicesRoot(dataRoot)),
            AccessGuard.CheckDirectoryWritable(AppPaths.GetLanguagesRoot(dataRoot)));

        if (result.IsAllowed)
        {
            return true;
        }

        if (result.RequiresElevation && !ElevationService.IsElevated)
        {
            if (!NativeMessageBox.AskYesNo(ElevationService.ElevationPromptMessage))
            {
                NativeMessageBox.ShowError(
                    $"无法写入数据根目录，程序无法启动：{Environment.NewLine}{dataRoot}{Environment.NewLine}{result.Detail}");
                return false;
            }

            // 启动阶段没有原页面可恢复，提权重启时不带路由参数。
            var restart = ElevationService.StartElevatedProcess(null, out var error);
            if (restart == ElevationRestartResult.Started)
            {
                return false;
            }

            var reason = restart == ElevationRestartResult.Failed && !string.IsNullOrWhiteSpace(error)
                ? $"以管理员身份重新启动失败：{error}{Environment.NewLine}"
                : string.Empty;
            NativeMessageBox.ShowError(
                $"{reason}无法写入数据根目录，程序无法启动：{Environment.NewLine}{dataRoot}{Environment.NewLine}{result.Detail}");
            return false;
        }

        var prefix = result.RequiresElevation
            ? "当前已以管理员身份运行，但仍无法写入数据根目录，程序无法启动："
            : "数据根目录不可用，程序无法启动：";
        NativeMessageBox.ShowError($"{prefix}{Environment.NewLine}{dataRoot}{Environment.NewLine}{result.Detail}");
        return false;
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
