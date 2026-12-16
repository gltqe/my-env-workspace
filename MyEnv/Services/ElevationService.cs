using System.ComponentModel;
using System.Diagnostics;
using System.Security.Principal;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using MyEnv.Core;
using MyEnv.Models;

namespace MyEnv.Services;

/// <summary>权限预检之后调用方应该如何继续。</summary>
public enum AccessDecision
{
    /// <summary>当前身份可以继续执行操作。</summary>
    Proceed,

    /// <summary>操作已取消（用户拒绝、已提权仍无权限或其他错误）。</summary>
    Aborted,

    /// <summary>已经启动提权后的新进程，当前实例即将退出。</summary>
    Restarting
}

public enum ElevationRestartResult
{
    Started,
    CanceledByUser,
    Failed
}

/// <summary>
/// 按需管理员权限服务：仅当无副作用探测返回“访问被拒绝”且当前不是管理员时，
/// 才询问用户并按管理员身份重新运行；已提权仍失败只报错，避免无限循环。
/// </summary>
public static class ElevationService
{
    /// <summary>权限不足时展示给用户的固定询问文案。</summary>
    public const string ElevationPromptMessage =
        "当前操作需要管理员权限，是否同意以管理员身份重新运行本软件？";

    public const string ElevationPromptTitle = "需要管理员权限";
    public const string ElevatedRestartNotice =
        "已以管理员身份重新运行，请重新执行刚才的操作。";

    private const string YesButtonText = "是";
    private const string NoButtonText = "否";
    private const int ErrorCancelled = 1223;

    private static readonly Lazy<bool> Elevated = new(CheckIsElevated);

    public static bool IsElevated => Elevated.Value;

    /// <summary>检查当前 Windows 身份是否属于管理员角色。</summary>
    private static bool CheckIsElevated()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"判断管理员身份失败：{ex.Message}");
            return false;
        }
    }

    /// <summary>
    /// 根据权限探测结果决定继续、报错还是询问提权重启。
    /// 只在“访问被拒绝且尚未提权”时弹窗；预检通过后的实际写入失败不再触发提权。
    /// </summary>
    public static async Task<AccessDecision> EnsureAccessAsync(
        AccessCheckResult result,
        string failurePrefix,
        XamlRoot? xamlRoot = null)
    {
        if (result.IsAllowed)
        {
            return AccessDecision.Proceed;
        }

        if (result.RequiresElevation && !IsElevated)
        {
            var root = xamlRoot ?? App.Shell?.RootXamlRoot;
            if (root is null)
            {
                App.ShowToast($"{failurePrefix}：{result.Detail}", InfoBarSeverity.Error);
                return AccessDecision.Aborted;
            }

            if (!await ConfirmElevationAsync(root))
            {
                return AccessDecision.Aborted;
            }

            var route = App.Shell?.CaptureCurrentRoute();
            var restart = StartElevatedProcess(route, out var startError);
            if (restart == ElevationRestartResult.Started)
            {
                App.ShutdownForElevation();
                return AccessDecision.Restarting;
            }

            // UAC 被取消（错误码 1223）时静默留在当前实例；其他启动错误给出原因。
            if (restart == ElevationRestartResult.Failed)
            {
                App.ShowToast($"以管理员身份重新启动失败：{startError}", InfoBarSeverity.Error);
            }

            return AccessDecision.Aborted;
        }

        var message = result.RequiresElevation
            ? $"{failurePrefix}：当前已经以管理员身份运行，但仍无法访问：{result.Detail}"
            : $"{failurePrefix}：{result.Detail}";
        App.ShowToast(message, InfoBarSeverity.Error);
        return AccessDecision.Aborted;
    }

    /// <summary>显示标准的提权询问对话框，返回用户是否点击“是”。</summary>
    private static async Task<bool> ConfirmElevationAsync(XamlRoot xamlRoot)
    {
        var dialog = new ContentDialog
        {
            Title = ElevationPromptTitle,
            Content = new TextBlock
            {
                Text = ElevationPromptMessage,
                TextWrapping = TextWrapping.Wrap
            },
            PrimaryButtonText = YesButtonText,
            CloseButtonText = NoButtonText,
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = xamlRoot
        };

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    /// <summary>
    /// 安装 / 继续未完成任务前统一探测安装目标与数据根目录相关目录的写入权限。
    /// 自定义安装目录优先，否则按组件类型取默认安装路径。
    /// </summary>
    public static async Task<AccessDecision> EnsureInstallAccessAsync(
        ComponentDefinition definition,
        SupportedVersion version,
        ComponentInstallOptions? options,
        AppRepository repository,
        string failurePrefix,
        XamlRoot? xamlRoot = null)
    {
        var defaultTarget = definition.Kind == ComponentKind.Service
            ? repository.GetServiceInstallPath(definition, version)
            : repository.GetLanguageInstallPath(definition, version);
        var installTarget = !string.IsNullOrWhiteSpace(options?.InstallDirectory)
            ? options!.InstallDirectory!
            : defaultTarget;
        var access = AccessGuard.Combine(
            AccessGuard.CheckDirectoryWritable(installTarget),
            AccessGuard.CheckDirectoryWritable(repository.DataRoot),
            AccessGuard.CheckDirectoryWritable(repository.CacheDirectory),
            AccessGuard.CheckDirectoryWritable(definition.Kind == ComponentKind.Service
                ? repository.ServicesInstallRoot
                : repository.LanguagesInstallRoot));
        return await EnsureAccessAsync(access, failurePrefix, xamlRoot);
    }

    /// <summary>
    /// 以管理员身份启动新的程序实例。使用 UseShellExecute + runas 触发 UAC，
    /// 传入等待当前 PID 退出的参数，新实例会在旧进程退出后接管单实例。
    /// </summary>
    public static ElevationRestartResult StartElevatedProcess(
        NavigationRoute? route,
        out string error)
    {
        error = string.Empty;
        var executablePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            error = "无法确定当前程序路径。";
            return ElevationRestartResult.Failed;
        }

        var options = new StartupOptions(null, NavigationRoute.Overview, false, true);
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = executablePath,
                Arguments = options.BuildArguments(Environment.ProcessId, route),
                UseShellExecute = true,
                Verb = "runas"
            };

            var process = Process.Start(startInfo);
            if (process is null)
            {
                error = "系统未能启动新的程序进程。";
                return ElevationRestartResult.Failed;
            }

            // 新进程由系统创建后立即返回，不需要等待它退出。
            process.Dispose();
            return ElevationRestartResult.Started;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return ElevationRestartResult.CanceledByUser;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return ElevationRestartResult.Failed;
        }
    }
}
