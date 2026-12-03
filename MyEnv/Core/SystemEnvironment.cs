using Microsoft.Win32;
using MyEnv.Interop;

namespace MyEnv.Core;

/// <summary>
/// 系统环境变量（注册表）的读取与用户级写入。
/// 用户级变量在 HKCU，普通权限即可写入；系统级变量在 HKLM 只读取不修改，
/// 系统 PATH 抢占问题由界面提示用户手动处理。
/// </summary>
public static class SystemEnvironment
{
    public const string UserEnvironmentKeyPath = "Environment";

    public const string MachineEnvironmentKeyPath =
        @"SYSTEM\CurrentControlSet\Control\Session Manager\Environment";

    public const string JavaHomeVariableName = "JAVA_HOME";
    public const string PathVariableName = "Path";

    /// <summary>窗口消息广播的超时时间；目标无响应时不影响当前操作。</summary>
    private const uint BroadcastTimeoutMilliseconds = 1000;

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
}
