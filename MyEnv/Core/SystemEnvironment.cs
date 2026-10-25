using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;
using MyEnv.Interop;
using MyEnv.Models;

namespace MyEnv.Core;

/// <summary>
/// 系统环境变量（注册表）与提权操作的统一入口。
/// 用户级变量在 HKCU，普通权限即可写入；系统级变量在 HKLM，必须由管理员进程写入。
/// </summary>
public static class SystemEnvironment
{
    public const string UserEnvironmentKeyPath = "Environment";

    public const string MachineEnvironmentKeyPath =
        @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment";

    public const string JavaHomeVariableName = "JAVA_HOME";
    public const string PathVariableName = "Path";

    // 提权子进程的命令行参数：主进程用它们启动自身，子进程写完注册表后直接退出。
    public const string SetJavaHomeCommand = "--set-system-java-home";
    public const string ClearJavaHomeCommand = "--clear-system-java-home";

    /// <summary>窗口消息广播的超时时间；目标无响应时不影响当前操作。</summary>
    private const uint BroadcastTimeoutMilliseconds = 1000;

    /// <summary>UAC 被用户取消时 ShellExecute 返回的错误码。</summary>
    private const int ErrorCancelled = 1223;

    /// <summary>运行提权子进程后，等待注册表出现新值的最长时间。</summary>
    private static readonly TimeSpan ElevationTimeout = TimeSpan.FromSeconds(60);

    /// <summary>读取用户级环境变量；不展开 REG_EXPAND_SZ 中的 %变量%。</summary>
    public static string? ReadUserValue(string name) =>
        ReadValue(Registry.CurrentUser, UserEnvironmentKeyPath, name);

    /// <summary>读取系统级环境变量；不展开 REG_EXPAND_SZ 中的 %变量%。</summary>
    public static string? ReadMachineValue(string name) =>
        ReadValue(Registry.LocalMachine, MachineEnvironmentKeyPath, name);

    public static void WriteUserValue(string name, string value, RegistryValueKind kind)
    {
        using var key = Registry.CurrentUser.CreateSubKey(UserEnvironmentKeyPath, writable: true)
            ?? throw new InvalidOperationException("无法打开用户环境变量注册表项。");
        key.SetValue(name, value, kind);
    }

    public static void DeleteUserValue(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(UserEnvironmentKeyPath, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    private static string? ReadValue(RegistryKey root, string keyPath, string name)
    {
        using var key = root.OpenSubKey(keyPath);
        return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    private static void WriteMachineValue(string name, string value, RegistryValueKind kind)
    {
        using var key = Registry.LocalMachine.CreateSubKey(MachineEnvironmentKeyPath, writable: true)
            ?? throw new InvalidOperationException("无法打开系统环境变量注册表项。");
        key.SetValue(name, value, kind);
    }

    private static void DeleteMachineValue(string name)
    {
        using var key = Registry.LocalMachine.OpenSubKey(MachineEnvironmentKeyPath, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    /// <summary>
    /// 通知系统环境变量已变化。资源管理器收到后会刷新自身环境，
    /// 之后从开始菜单、资源管理器启动的新终端才能读取到新值。
    /// </summary>
    public static void BroadcastChange()
    {
        try
        {
            NativeMethods.SendMessageTimeout(
                NativeMethods.HwndBroadcast,
                NativeMethods.WmSettingChange,
                IntPtr.Zero,
                "Environment",
                NativeMethods.SmtoAbortIfHung,
                BroadcastTimeoutMilliseconds,
                out _);
        }
        catch (Exception ex)
        {
            AppLog.Warn($"广播环境变量变更失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 提权子进程的入口：识别并执行环境变量命令。
    /// 返回 true 表示本次启动是后台命令，不需要创建主窗口。
    /// </summary>
    public static bool TryExecuteCommand(string[] args)
    {
        for (var index = 0; index < args.Length; index++)
        {
            if (string.Equals(args[index], SetJavaHomeCommand, StringComparison.OrdinalIgnoreCase))
            {
                if (index + 1 >= args.Length)
                {
                    AppLog.Error("系统 JAVA_HOME 命令缺少目标路径。");
                    return true;
                }

                var value = args[index + 1];
                try
                {
                    WriteMachineValue(JavaHomeVariableName, value, RegistryValueKind.String);
                    BroadcastChange();
                }
                catch (Exception ex)
                {
                    // 子进程以管理员身份运行，仍然失败时只能写日志；主进程会通过读取注册表判断结果。
                    AppLog.Error($"写入系统 JAVA_HOME 失败：{value}", ex);
                }

                return true;
            }

            if (string.Equals(args[index], ClearJavaHomeCommand, StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    DeleteMachineValue(JavaHomeVariableName);
                    BroadcastChange();
                }
                catch (Exception ex)
                {
                    AppLog.Error("清除系统 JAVA_HOME 失败", ex);
                }

                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 启动自身的管理员实例来设置系统 JAVA_HOME。
    /// 调用方必须已经做过权限和路径预检；这里只负责 UAC、等待和结果校验。
    /// </summary>
    public static async Task<OperationResult> SetMachineJavaHomeElevatedAsync(
        string? javaHome,
        CancellationToken cancellationToken = default)
    {
        var executablePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return OperationResult.Fail("无法确定程序自身的路径，不能请求管理员权限。");
        }

        var command = javaHome is null
            ? ClearJavaHomeCommand
            : $"{SetJavaHomeCommand} \"{javaHome}\"";

        Process? process = null;
        try
        {
            process = await Task.Run(
                () => Process.Start(new ProcessStartInfo
                {
                    FileName = executablePath,
                    Arguments = command,
                    UseShellExecute = true,
                    Verb = "runas"
                }),
                cancellationToken).ConfigureAwait(false);

            if (process is null)
            {
                return OperationResult.Fail("未能启动管理员进程。");
            }

            // 子进程会在启动后立刻写注册表；轮询注册表比只等进程退出更可靠。
            var deadline = DateTime.UtcNow + ElevationTimeout;
            while (DateTime.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var current = ReadMachineValue(JavaHomeVariableName);
                if (javaHome is null)
                {
                    if (string.IsNullOrWhiteSpace(current))
                    {
                        return OperationResult.Ok();
                    }
                }
                else if (AppPaths.PathsEqual(current, javaHome))
                {
                    return OperationResult.Ok();
                }

                if (process.HasExited)
                {
                    break;
                }

                await Task.Delay(150, cancellationToken).ConfigureAwait(false);
            }

            return OperationResult.Fail("管理员进程没有完成环境变量修改，请重试。");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return OperationResult.Fail("已取消管理员授权，环境变量没有修改。");
        }
        catch (OperationCanceledException)
        {
            return OperationResult.Fail("操作已取消，环境变量没有修改。");
        }
        catch (Exception ex)
        {
            AppLog.Error("请求管理员权限失败", ex);
            return OperationResult.Fail($"请求管理员权限失败：{ex.Message}");
        }
        finally
        {
            process?.Dispose();
        }
    }
}
