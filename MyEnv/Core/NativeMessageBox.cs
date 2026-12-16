using MyEnv.Interop;

namespace MyEnv.Core;

/// <summary>主窗口尚未创建时使用的原生消息框，保证启动阶段的权限询问和错误提示可见。</summary>
public static class NativeMessageBox
{
    public static bool AskYesNo(string message, string caption = AppConstants.DefaultAppName)
    {
        var result = NativeMethods.MessageBoxW(
            IntPtr.Zero,
            message,
            caption,
            NativeMethods.MbYesNo | NativeMethods.MbIconQuestion | NativeMethods.MbDefaultButton2);
        return result == NativeMethods.DialogResultYes;
    }

    public static void ShowError(string message, string caption = AppConstants.DefaultAppName) =>
        NativeMethods.MessageBoxW(
            IntPtr.Zero,
            message,
            caption,
            NativeMethods.MbOk | NativeMethods.MbIconError);

    public static void ShowInfo(string message, string caption = AppConstants.DefaultAppName) =>
        NativeMethods.MessageBoxW(
            IntPtr.Zero,
            message,
            caption,
            NativeMethods.MbOk | NativeMethods.MbIconInformation);
}
